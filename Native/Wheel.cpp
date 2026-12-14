#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#define DIRECTINPUT_VERSION 0x0800
#include <windows.h>
#include <dinput.h>
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cwchar>
#include <string>

namespace
{
    constexpr int AxisCount = 8;
    constexpr LONG NormalizedMax = 65535;
    constexpr DWORD SpringLifetime = 180000;
    constexpr DWORD SpringRefreshMs = 32;

    struct AxisRange
    {
        LONG min = 0;
        LONG max = NormalizedMax;
    };

    struct Candidate
    {
        DIDEVICEINSTANCEW info = {};
        int score = 0;
    };

    struct WheelState
    {
        float axes[AxisCount];
        uint32_t buttonsLow;
        uint32_t buttonsHigh;
        int pov;
        int mask;
        int productId;
        int feedback;
    };

    static_assert(sizeof(WheelState) == 56, "The C# polling struct must match the native ABI");

    IDirectInput8W* input = nullptr;
    IDirectInputDevice8W* wheel = nullptr;
    IDirectInputEffect* spring = nullptr;
    IDirectInputEffect* damper = nullptr;
    DIDEVICEINSTANCEW current = {};
    std::array<AxisRange, AxisCount> ranges = {};
    int available = 0;
    bool exclusive = false;
    bool feedbackBlocked = false;
    bool damperUnavailable = false;
    ULONGLONG nextScan = 0;
    ULONGLONG refreshAt = 0;
    HWND window = nullptr;

    int DeviceScore(const DIDEVICEINSTANCEW& device)
    {
        const auto vendor = LOWORD(device.guidProduct.Data1);
        const auto product = HIWORD(device.guidProduct.Data1);
        std::wstring name(device.tszProductName);

        std::transform(name.begin(), name.end(), name.begin(), towlower);

        if (name.find(L"g923") != std::wstring::npos)
        {
            return 100;
        }

        if (vendor != 0x046d)
        {
            return 0;
        }

        if (product == 0xc266 || product == 0xc267 || product == 0xc26d || product == 0xc26e)
        {
            return 90;
        }

        if (name.find(L"wheel") != std::wstring::npos ||
            name.find(L"driving force") != std::wstring::npos ||
            GET_DIDEVICE_TYPE(device.dwDevType) == DI8DEVTYPE_DRIVING)
        {
            return 50;
        }

        return 0;
    }

    BOOL CALLBACK SelectWheel(const DIDEVICEINSTANCEW* info, void* context)
    {
        auto& best = *static_cast<Candidate*>(context);
        const int score = DeviceScore(*info);

        if (score > best.score)
        {
            best.info = *info;
            best.score = score;
        }

        return DIENUM_CONTINUE;
    }

    void RemoveEffect(IDirectInputEffect*& effect)
    {
        if (effect)
        {
            effect->Stop();
            effect->Unload();
            effect->Release();
            effect = nullptr;
        }
    }

    void StopFeedback()
    {
        RemoveEffect(spring);
        RemoveEffect(damper);

        refreshAt = 0;
    }

    void CloseDevice()
    {
        StopFeedback();

        if (wheel)
        {
            wheel->Unacquire();
            wheel->Release();
            wheel = nullptr;
        }

        available = 0;
        current = {};
        window = nullptr;
        exclusive = false;
    }

    void ReadRanges()
    {
        available = 0;

        for (int i = 0; i < AxisCount; ++i)
        {
            const DWORD offset = static_cast<DWORD>(i * sizeof(LONG));
            DIDEVICEOBJECTINSTANCEW object = {};
            object.dwSize = sizeof(object);

            if (FAILED(wheel->GetObjectInfo(&object, offset, DIPH_BYOFFSET)) ||
                !(object.dwType & DIDFT_AXIS))
            {
                continue;
            }

            DIPROPRANGE range = {};
            range.diph = {sizeof(range), sizeof(DIPROPHEADER), offset, DIPH_BYOFFSET};
            range.lMin = 0;
            range.lMax = NormalizedMax;

            if (FAILED(wheel->SetProperty(DIPROP_RANGE, &range.diph)) &&
                FAILED(wheel->GetProperty(DIPROP_RANGE, &range.diph)))
            {
                continue;
            }

            if (range.lMin < range.lMax)
            {
                ranges[i] = {range.lMin, range.lMax};
                available |= 1 << i;
            }
        }
    }

    bool OpenDevice(HWND handle, bool requestForce)
    {
        Candidate best;

        if (FAILED(input->EnumDevices(DI8DEVCLASS_GAMECTRL, SelectWheel, &best, DIEDFL_ATTACHEDONLY)) ||
            best.score == 0)
        {
            return false;
        }

        if (FAILED(input->CreateDevice(best.info.guidInstance, &wheel, nullptr)))
        {
            return false;
        }

        current = best.info;
        window = handle;
        exclusive = requestForce;
        const DWORD access = DISCL_FOREGROUND | (requestForce ? DISCL_EXCLUSIVE : DISCL_NONEXCLUSIVE);

        if (FAILED(wheel->SetDataFormat(&c_dfDIJoystick2)) ||
            FAILED(wheel->SetCooperativeLevel(handle, access)))
        {
            CloseDevice();

            return false;
        }

        ReadRanges();

        if (!available || FAILED(wheel->Acquire()))
        {
            CloseDevice();

            return false;
        }

        return true;
    }

    bool Condition(IDirectInputEffect*& handle, const GUID& kind, LONG scale, DWORD limit)
    {
        DICONDITION condition = {};
        condition.lPositiveCoefficient = scale;
        condition.lNegativeCoefficient = scale;
        condition.dwPositiveSaturation = limit;
        condition.dwNegativeSaturation = limit;
        condition.lDeadBand = 35;

        DWORD axis = DIJOFS_X;
        LONG direction = DI_FFNOMINALMAX;
        DIEFFECT effect = {};
        effect.dwSize = sizeof(effect);
        effect.dwFlags = DIEFF_CARTESIAN | DIEFF_OBJECTOFFSETS;
        effect.dwDuration = SpringLifetime;
        effect.dwGain = DI_FFNOMINALMAX;
        effect.dwTriggerButton = DIEB_NOTRIGGER;
        effect.cAxes = 1;
        effect.rgdwAxes = &axis;
        effect.rglDirection = &direction;
        effect.cbTypeSpecificParams = sizeof(condition);
        effect.lpvTypeSpecificParams = &condition;

        if (!handle && FAILED(wheel->CreateEffect(kind, &effect, &handle, nullptr)))
        {
            return false;
        }

        return SUCCEEDED(handle->SetParameters(
            &effect,
            DIEP_TYPESPECIFICPARAMS | DIEP_DURATION | DIEP_START
        ));
    }

    bool RefreshFeedback(int center, int resistance, ULONGLONG now)
    {
        if (center <= 0)
        {
            StopFeedback();

            return true;
        }

        if (now < refreshAt)
        {
            return true;
        }

        // Use short, passive effects with no nonzero force target. If the game stalls
        // the wheel stops receiving updates and the effects expire on the device.
        refreshAt = now + SpringRefreshMs;
        const auto stiffness = static_cast<DWORD>(std::clamp(center, 0, 2500));
        const auto damping = static_cast<DWORD>(std::clamp(resistance, 0, 2500 - int(stiffness)));

        if (!Condition(spring, GUID_Spring, LONG(stiffness), stiffness))
        {
            return false;
        }

        if (damping == 0 || damperUnavailable)
        {
            RemoveEffect(damper);
        }
        else if (!Condition(damper, GUID_Damper, LONG(damping), damping))
        {
            RemoveEffect(damper);
            damperUnavailable = true;
        }

        return true;
    }

    bool Poll(DIJOYSTATE2& state)
    {
        if (FAILED(wheel->Poll()))
        {
            if (FAILED(wheel->Acquire()) || FAILED(wheel->Poll()))
            {
                return false;
            }
        }

        return SUCCEEDED(wheel->GetDeviceState(sizeof(state), &state));
    }
}

#define API extern "C" __declspec(dllexport)

API void WheelClose()
{
    CloseDevice();

    if (input)
    {
        input->Release();
        input = nullptr;
    }

    nextScan = 0;
    feedbackBlocked = false;
    damperUnavailable = false;
}

API int WheelName(wchar_t* name, int capacity)
{
    if (!name || capacity < 1 || !wheel)
    {
        return 0;
    }

    wcsncpy_s(name, capacity, current.tszProductName, _TRUNCATE);

    return 1;
}

API int WheelReadV2(WheelState* output, int requestedStrength, int resistance)
{
    if (!output)
    {
        return -1;
    }

    *output = {};
    HWND focused = GetForegroundWindow();
    DWORD processId = 0;

    GetWindowThreadProcessId(focused, &processId);

    if (!focused || processId != GetCurrentProcessId())
    {
        CloseDevice();

        return -2;
    }

    if (!input && FAILED(DirectInput8Create(
        GetModuleHandleW(nullptr),
        DIRECTINPUT_VERSION,
        IID_IDirectInput8W,
        reinterpret_cast<void**>(&input),
        nullptr
    )))
    {
        return -1;
    }

    const auto now = GetTickCount64();
    const bool requestForce = requestedStrength > 0 && !feedbackBlocked;

    if (wheel && (focused != window || requestForce != exclusive))
    {
        CloseDevice();
        nextScan = 0;
    }

    if (!wheel)
    {
        if (now < nextScan)
        {
            return 0;
        }

        nextScan = now + 1200;

        if (!OpenDevice(focused, requestForce))
        {
            if (!requestForce || !OpenDevice(focused, false))
            {
                return 0;
            }

            feedbackBlocked = true;
        }
    }

    DIJOYSTATE2 state = {};

    if (!Poll(state))
    {
        CloseDevice();

        return 0;
    }

    const LONG values[AxisCount] = {
        state.lX, state.lY, state.lZ,
        state.lRx, state.lRy, state.lRz,
        state.rglSlider[0], state.rglSlider[1],
    };

    for (int i = 0; i < AxisCount; ++i)
    {
        const auto range = ranges[i];
        const double fraction = (double(values[i]) - range.min) / (double(range.max) - range.min);

        output->axes[i] = static_cast<float>(std::clamp(fraction * 2.0 - 1.0, -1.0, 1.0));
    }

    for (int i = 0; i < 64; ++i)
    {
        if (state.rgbButtons[i] & 0x80)
        {
            auto& mask = i < 32 ? output->buttonsLow : output->buttonsHigh;
            mask |= uint32_t(1) << (i & 31);
        }
    }

    if (exclusive && !RefreshFeedback(requestedStrength, resistance, now))
    {
        StopFeedback();
        feedbackBlocked = true;
    }

    output->mask = available;
    output->productId = HIWORD(current.guidProduct.Data1);
    output->pov = LOWORD(state.rgdwPOV[0]) == 0xffff ? -1 : int(state.rgdwPOV[0] / 100);
    output->feedback = feedbackBlocked ? -1 : (damper ? 2 : (spring ? 1 : 0));

    return 1;
}

API int WheelDetect(wchar_t* name, int capacity)
{
    IDirectInput8W* probe = nullptr;

    if (FAILED(DirectInput8Create(
        GetModuleHandleW(nullptr),
        DIRECTINPUT_VERSION,
        IID_IDirectInput8W,
        reinterpret_cast<void**>(&probe),
        nullptr
    )))
    {
        return -1;
    }

    Candidate best;
    const HRESULT result = probe->EnumDevices(
        DI8DEVCLASS_GAMECTRL, SelectWheel, &best, DIEDFL_ATTACHEDONLY
    );

    probe->Release();

    if (FAILED(result))
    {
        return -1;
    }

    if (name && capacity > 0)
    {
        wcsncpy_s(name, capacity, best.info.tszProductName, _TRUNCATE);
    }

    return best.score > 0 ? 1 : 0;
}
