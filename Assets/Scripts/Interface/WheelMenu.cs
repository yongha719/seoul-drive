using UnityEngine;
using UnityEngine.UI;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        sealed partial class Dashboard
        {
            static readonly string[] Steps =
            {
                "휠과 페달의 기본 위치", "왼쪽 끝", "오른쪽 끝", "가속 페달", "브레이크 페달", "입력 값 확인",
            };
            static readonly string[] Instructions =
            {
                "페달을 한 번씩 밟았다 놓고 휠을 중앙에 맞추세요. 두 페달을 모두 놓은 채로 확인하세요.",
                "휠을 왼쪽 끝까지 돌려 유지하세요. 페달은 밟지 마세요.",
                "휠을 오른쪽 끝까지 돌려 유지하세요. 확인한 뒤 중앙으로 되돌리세요.",
                "휠을 중앙에 놓고 가속 페달만 끝까지 밟은 상태에서 확인하세요.",
                "가속 페달을 놓고 브레이크만 확실히 밟은 채로 확인하세요.",
                "막대가 각각 따로 움직이는지 확인한 뒤 휠을 중앙에 맞추고 두 페달을 놓으세요.",
            };
            static readonly string[] BindTitles =
            {
                "좌 지시등", "우 지시등", "왼쪽 보기", "오른쪽 보기",
                "확인", "복귀", "주행 / 후진", "비상등",
            };
            readonly Image[] raw = new Image[8];
            readonly Text[] rawText = new Text[8];
            readonly Image[] levels = new Image[3];
            readonly Text[] live = new Text[3];
            readonly Text[] assign = new Text[BindTitles.Length];
            readonly Text[] adjustment = new Text[4];
            Text deviceName, stage, instruction, wizardError, next, choose, ffb;
            bool calibrating;
            int binding = -1;
            string localNotice = "";
            public bool Binding => binding >= 0;
            bool SetupActive => calibrating || !input.Ready;

            void BuildWheel()
            {
                Label(wheelPage, "휠과 페달", 0, 28, 382, 44, 33, White, true);
                deviceName = Label(wheelPage, "", 1, 75, 643, 27, 17, Accent, true);
                var swap = Button(wheelPage, 633, 38, 196, 48, "", SelectDevice, Border);

                choose = Label(swap.transform, "", 0, 0, 196, 48, 17, White, true, Middle);

                for (int i = 0; i < 8; i++)
                {
                    var box = Card(wheelPage, i * 105, 116, 94, 53, Surface);

                    rawText[i] = Label(box.transform, "", 0, 2, 94, 31, 15, Hint, true, Middle);
                    Block(box.transform, 11, 37, 72, 6, Border);
                    raw[i] = Block(box.transform, 11, 37, 0, 6, Accent);
                }

                var instructions = Card(wheelPage, 0, 188, 404, 225, Surface);

                stage = Label(instructions.transform, "", 17, 11, 373, 37, 21, White, true);
                instruction = Label(instructions.transform, "", 17, 48, 370, 65, 16, Hint);
                instruction.horizontalOverflow = HorizontalWrapMode.Wrap;
                wizardError = Label(instructions.transform, "", 17, 111, 372, 45, 15, Orange);
                wizardError.horizontalOverflow = HorizontalWrapMode.Wrap;
                Button(instructions.transform, 16, 163, 118, 47, "다시 보정", BeginSetup, Border, White, 16);
                var action = Button(instructions.transform, 144, 163, 241, 47, "", Accept, Accent);

                next = Label(action.transform, "", 0, 0, 241, 47, 17, Black, true, Middle);

                string[] axes = { "조향", "가속", "브레이크" };

                for (int i = 0; i < 3; i++)
                {
                    int y = 432 + i * 44;

                    Label(wheelPage, axes[i], 0, y, 74, 32, 17, White, true);
                    Block(wheelPage, 82, y + 12, 231, 8, Border);
                    levels[i] = Block(wheelPage, 82, y + 12, 0, 8, i == 2 ? Red : Accent);
                    live[i] = Label(wheelPage, "", 319, y, 73, 32, 17, Hint, true, End);
                }

                Block(wheelPage, 197, 437, 1, 21, White, .8f);
                ffb = Label(wheelPage, "", 0, 566, 403, 70, 15, Hint);
                ffb.horizontalOverflow = HorizontalWrapMode.Wrap;

                string[] settings = { "회전 범위", "중앙 유격", "제동 반응 지수", "중앙 복원력" };

                for (int i = 0; i < settings.Length; i++)
                {
                    int index = i;
                    int y = 185 + i * 51;

                    Label(wheelPage, settings[i], 433, y, 165, 43, 18, White, true);
                    Button(wheelPage, 611, y, 43, 43, "−", () => Adjust(index, -1), Border, White, 22);
                    adjustment[i] = Label(wheelPage, "", 660, y, 121, 43, 18, Accent, true, Middle);
                    Button(wheelPage, 786, y, 43, 43, "+", () => Adjust(index, 1), Border, White, 21);
                }

                Label(wheelPage, "휠 버튼 지정", 433, 392, 385, 30, 18, White, true);

                for (int i = 0; i < assign.Length; i++)
                {
                    int index = i;
                    int x = 433 + (i % 2) * 204;
                    int y = 425 + (i / 2) * 48;
                    var key = Button(wheelPage, x, y, 192, 44, "", () => Bind(index));

                    Label(key.transform, BindTitles[i], 12, 0, 102, 44, 16, Hint, true);
                    assign[i] = Label(key.transform, "", 106, 0, 74, 44, 15, Accent, true, End);
                }

                Label(wheelPage, "항목을 누른 뒤 휠 버튼을 누르세요. Delete로 해제", 433, 613, 400, 31, 15, Hint);
                Label(wheelPage, "G HUB 회전 범위를 위 설정과 맞추세요. 기본 900°   ·   가속과 제동은 독립된 축을 사용하세요.",
                    0, 652, 829, 31, 16, Hint);
            }

            public void ClearBinding()
            {
                binding = -1;
                localNotice = "";
            }

            void SelectDevice()
            {
                if (!input.UsingWheel && input.Ready && !calibrating)
                {
                    input.WheelSelected = true;
                }
                else
                {
                    input.WheelSelected = false;
                    input.CenteringPercent = 0;
                    calibrating = false;
                }

                localNotice = input.UsingWheel ? "휠이 선택되었습니다" : "키보드가 선택되었습니다";
                app.prompt = "";
                binding = -1;
            }

            void BeginSetup()
            {
                input.Setup.Reset();
                calibrating = true;
                input.CenteringPercent = 0;
                ClearBinding();
                app.prompt = "";
            }

            void Accept()
            {
                if (!input.Connected)
                {
                    input.WheelSelected = false;
                    app.Continue();

                    return;
                }

                if (!SetupActive)
                {
                    input.WheelSelected = true;
                    app.Continue();

                    return;
                }

                var wizard = input.Setup;
                bool saving = wizard.Current == WheelSetup.Stage.Check;

                localNotice = "";

                if (!wizard.Capture(input.Axes, input.Mask, input.Product))
                {
                    return;
                }

                if (!saving)
                {
                    return;
                }

                var values = wizard.Profile.Normalize(input.Axes);

                if (Mathf.Abs(values.steer) > .09f || values.gas > .06f || values.brake > .09f)
                {
                    localNotice = "휠을 중앙에 놓고 가속과 브레이크 페달을 모두 놓으세요.";

                    return;
                }

                input.Save(wizard.Profile);
                calibrating = false;
                localNotice = "보정을 저장했습니다";
                app.prompt = "";
            }

            void Adjust(int option, int direction)
            {
                if (!input.Ready || SetupActive)
                {
                    localNotice = "먼저 휠과 페달의 보정을 완료하세요";

                    return;
                }

                var profile = input.Profile;

                switch (option)
                {
                    case 0:
                        profile.range = Mathf.Clamp(profile.range + direction * 30, 180, 900);
                        break;
                    case 1:
                        profile.deadzone = Mathf.Clamp(profile.deadzone + direction * .002f, 0, .05f);
                        break;
                    case 2:
                        profile.brakePower = Mathf.Clamp(profile.brakePower + direction * .1f, .5f, 2.1f);
                        break;
                    case 3:
                        if (profile.steering != 0 || input.Feedback < 0)
                        {
                            localNotice = "이 장치나 축에서 복원력을 사용할 수 없습니다";

                            return;
                        }

                        input.CenteringPercent = Mathf.Clamp(input.CenteringPercent + direction * 5, 0, 25);
                        break;
                }

                input.Save(profile);
            }

            void Bind(int index)
            {
                if (!input.Ready || SetupActive)
                {
                    localNotice = "먼저 휠과 페달의 보정을 완료하세요";

                    return;
                }

                binding = index;
                localNotice = $"{BindTitles[index]}에 사용할 휠 버튼을 누르세요.";
            }

            static int GetCode(WheelProfile p, int index)
            {
                return index switch
                {
                    0 => p.leftSignal,
                    1 => p.rightSignal,
                    2 => p.lookLeft,
                    3 => p.lookRight,
                    4 => p.confirm,
                    5 => p.reset,
                    6 => p.shift,
                    _ => p.hazards,
                };
            }

            static void SetCode(WheelProfile p, int index, int value)
            {
                switch (index)
                {
                    case 0:
                        p.leftSignal = value;
                        break;
                    case 1:
                        p.rightSignal = value;
                        break;
                    case 2:
                        p.lookLeft = value;
                        break;
                    case 3:
                        p.lookRight = value;
                        break;
                    case 4:
                        p.confirm = value;
                        break;
                    case 5:
                        p.reset = value;
                        break;
                    case 6:
                        p.shift = value;
                        break;
                    case 7:
                        p.hazards = value;
                        break;
                }
            }

            public void WheelKeys(bool enter)
            {
                if (!Binding)
                {
                    if (enter)
                    {
                        Accept();
                    }

                    return;
                }

                if (!input.Ready)
                {
                    ClearBinding();

                    return;
                }

                int code = input.LastButton;

                if (code < 0 && !Press(KeyCode.Delete))
                {
                    return;
                }

                for (int i = 0; i < assign.Length; i++)
                {
                    if (GetCode(input.Profile, i) == code)
                    {
                        SetCode(input.Profile, i, -1);
                    }
                }

                SetCode(input.Profile, binding, code);
                input.Save(input.Profile);
                ClearBinding();
            }

            void UpdateWheel()
            {
                var wizard = input.Setup;
                var profile = SetupActive ? wizard.Profile : input.Profile;
                int step = (int)wizard.Current;
                bool detected = input.Connected;
                bool valid = detected && profile.IsValid(input.Mask, input.Product);
                var values = valid ? profile.Normalize(input.Axes) : default;

                deviceName.text = detected ? input.Name :
                    input.PluginAvailable ? "연결된 휠이 없습니다. 연결하면 자동으로 감지합니다." : "휠 플러그인을 불러오지 못했습니다.";
                choose.text = !input.UsingWheel && input.Ready && !calibrating ? "레이싱 휠 사용" : "키보드 사용";
                stage.text = !detected ? "Logitech G923" :
                    SetupActive ? $"{step + 1} / 6     {Steps[step]}" : input.UsingWheel ? "보정 완료    ·    휠 사용 중" : "보정 완료    ·    키보드 사용 중";
                instruction.text = !detected ?
                    "USB와 전원을 연결하고 G HUB에서 휠이 인식되는지 확인하세요. 연결 전에도 키보드로 주행할 수 있습니다." :
                    SetupActive ? Instructions[step] :
                    $"조향 {DriverInput.AxisLabels[profile.steering]}    가속 {DriverInput.AxisLabels[profile.gas]}    제동 {DriverInput.AxisLabels[profile.brake]}\n페달을 하나씩 밟아 아래 막대를 확인하세요.";
                wizardError.text = localNotice != "" ? localNotice : wizard.Error;
                next.text = !detected ? "키보드로 돌아가기" :
                    !SetupActive ? "휠로 계속하기" : step == 5 ? "보정 저장    Enter" : "위치 확인    Enter";

                for (int i = 0; i < raw.Length; i++)
                {
                    bool active = detected && (input.Mask & (1 << i)) != 0;
                    string label = DriverInput.AxisLabels[i];

                    rawText[i].text = active ? $"{label}  {input.Axes[i]:F2}" : label + "  —";
                    raw[i].rectTransform.sizeDelta = new Vector2(active ? (input.Axes[i] + 1) * 36 : 0, 6);
                }

                levels[0].rectTransform.anchoredPosition = new Vector2(197 + 115 * Mathf.Min(values.steer, 0), -444);
                levels[0].rectTransform.sizeDelta = new Vector2(115 * Mathf.Abs(values.steer), 8);
                levels[1].rectTransform.sizeDelta = new Vector2(231 * values.gas, 8);
                levels[2].rectTransform.sizeDelta = new Vector2(231 * values.brake, 8);
                live[0].text = valid ? $"{values.steer * profile.range * .5f:F0}°" : "—";
                live[1].text = valid ? $"{values.gas * 100:F0}%" : "—";
                live[2].text = valid ? $"{values.brake * 100:F0}%" : "—";

                adjustment[0].text = $"{profile.range}°";
                adjustment[1].text = $"{profile.deadzone * 100:F1}%";
                adjustment[2].text = $"{profile.brakePower:F1}";
                adjustment[3].text = input.CenteringPercent > 0 ? $"{input.CenteringPercent}%" : "꺼짐";
                ffb.text = input.Feedback < 0 ?
                    "장치에서 복원력 요청을 받지 못했습니다. 휠 입력은 계속 사용할 수 있습니다." :
                    "속도와 앞타이어의 미끄러짐에 따라 복원력이 달라집니다. 장치가 지원하면 조향 저항도 적용됩니다. 창을 벗어나면 해제됩니다.";

                for (int i = 0; i < assign.Length; i++)
                {
                    int code = GetCode(profile, i);

                    assign[i].text = binding == i ? "입력 대기" : code >= 0 ? $"{code + 1}번" : "미지정";
                }
            }
        }
    }
}
