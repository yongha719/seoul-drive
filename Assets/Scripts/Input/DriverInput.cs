using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace SeoulDrive
{
    public sealed class DriverInput : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Sample
        {
            public float x, y, z, rx, ry, rz, slider0, slider1;
            public uint low, high;
            public int pov, mask, product, feedback;
        }

        [DllImport("SeoulWheel", CallingConvention = CallingConvention.Cdecl)]
        static extern int WheelReadV2(out Sample frame, int spring, int damping);

        [DllImport("SeoulWheel", CallingConvention = CallingConvention.Cdecl)]
        static extern void WheelClose();

        [DllImport("SeoulWheel", CallingConvention = CallingConvention.Cdecl,
            CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int WheelName(StringBuilder name, int capacity);

        public static readonly string[] AxisLabels = { "X", "Y", "Z", "Rx", "Ry", "Rz", "S1", "S2" };
        public readonly float[] Axes = new float[8];
        public readonly WheelSetup Setup = new WheelSetup();
        public WheelProfile Profile { get; private set; }
        public bool Connected { get; private set; }
        public bool ConnectedNow { get; private set; }
        public bool Lost { get; private set; }
        public string Name { get; private set; } = "";
        public int Mask { get; private set; }
        public int Product { get; private set; }
        public int Feedback { get; private set; }
        public int CenteringPercent { get; set; }
        public bool WheelSelected { get; set; }
        public bool PluginAvailable { get; private set; } = true;
        public bool Ready => Connected && Profile != null && Profile.IsValid(Mask, Product);
        public bool UsingWheel => WheelSelected && Ready;
        public int Rotation => UsingWheel ? Profile.range : 900;
        public int Hat { get; private set; } = -1;
        public bool NewHat { get; private set; }
        public bool IsNeutral => !UsingWheel || Profile.Normalize(Axes).gas < .06f;
        public int LastButton { get; private set; } = -1;

        ulong buttons;
        ulong pressed;
        Controls keyboard;
        bool hadFocus;
        bool hasPolled;
        bool closed;
        float feedbackRamp;

        public void Poll(bool enabled, Vehicle car)
        {
            if (closed || !PluginAvailable)
            {
                ClearTransitions();

                return;
            }

            if (!Application.isFocused)
            {
                ClearTransitions();

                if (hadFocus)
                {
                    Suspend();
                }

                return;
            }

            hadFocus = true;
            bool allowSpring = enabled && UsingWheel && Profile.steering == 0 && CenteringPercent > 0;

            feedbackRamp = allowSpring ? Mathf.Min(1, feedbackRamp + Time.unscaledDeltaTime * 1.55f) : 0;

            var load = new WheelLoad(
                CenteringPercent, feedbackRamp, car.Speed, car.FrontSlip,
                car.Acceleration, car.SteeringLoad, car.FrontWeight, car.Ride.Steering
            );

            try
            {
                int result = WheelReadV2(out Sample sample, load.spring, load.damper);
                string name = Name;
                var profile = Profile;

                if (result == 1 && (!Connected || sample.product != Product))
                {
                    var nameBuffer = new StringBuilder(260);

                    WheelName(nameBuffer, nameBuffer.Capacity);
                    name = nameBuffer.ToString();
                    profile = LoadProfile(sample.product);
                }

                ApplySample(result, sample, name, profile);
            }
            catch (Exception exception) when (
                exception is DllNotFoundException ||
                exception is EntryPointNotFoundException ||
                exception is BadImageFormatException)
            {
                Debug.LogWarning($"Wheel plug-in unavailable: {exception.Message}");
                PluginAvailable = false;
                ApplySample(0, default);
            }
        }

        void ClearTransitions()
        {
            ConnectedNow = false;
            Lost = false;
            NewHat = false;
            LastButton = -1;
            pressed = 0;
        }

        internal void ApplySample(int result, Sample sample, string name = null, WheelProfile profile = null)
        {
            ClearTransitions();

            if (result != 1)
            {
                Lost = Connected && WheelSelected;

                if (Connected)
                {
                    Setup.Reset();
                }

                Connected = false;
                feedbackRamp = 0;
                CenteringPercent = 0;
                Hat = -1;
                buttons = 0;
                Mask = 0;
                Feedback = 0;

                return;
            }

            bool changed = Product != sample.product;

            ConnectedNow = !Connected || changed;
            Connected = true;
            Mask = sample.mask;
            Product = sample.product;
            Feedback = sample.feedback;

            if (ConnectedNow)
            {
                Name = name ?? "";

                if (changed || !hasPolled)
                {
                    Profile = profile;
                    WheelSelected = Ready;
                    CenteringPercent = 0;
                    feedbackRamp = 0;
                    Setup.Reset();
                    hasPolled = true;
                }
            }

            Axes[0] = sample.x;
            Axes[1] = sample.y;
            Axes[2] = sample.z;
            Axes[3] = sample.rx;
            Axes[4] = sample.ry;
            Axes[5] = sample.rz;
            Axes[6] = sample.slider0;
            Axes[7] = sample.slider1;

            ulong down = sample.low | ((ulong)sample.high << 32);

            pressed = ConnectedNow ? 0 : down & ~buttons;
            buttons = down;
            NewHat = !ConnectedNow && Hat != sample.pov;
            Hat = sample.pov;

            for (int i = 0; i < 64 && pressed != 0; i++)
            {
                if (Tapped(i))
                {
                    LastButton = i;

                    break;
                }
            }
        }

        static WheelProfile LoadProfile(int id)
        {
            string stored = PlayerPrefs.GetString($"wheel.v1.{id}", "");

            return ReadProfile(stored);
        }

        internal static WheelProfile ReadProfile(string stored)
        {
            if (string.IsNullOrWhiteSpace(stored))
            {
                return null;
            }

            try
            {
                var profile = new WheelProfile();

                // Keep -1 for buttons that did not exist in older profiles.
                JsonUtility.FromJsonOverwrite(stored, profile);

                return profile;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        public bool Tapped(int index)
        {
            return index >= 0 && index < 64 && (pressed & (1UL << index)) != 0;
        }

        public bool Held(int index)
        {
            return index >= 0 && index < 64 && (buttons & (1UL << index)) != 0;
        }

        public void Save(WheelProfile profile)
        {
            if (!Connected || !profile.IsValid(Mask, Product))
            {
                return;
            }

            Profile = profile;
            PlayerPrefs.SetString($"wheel.v1.{Product}", JsonUtility.ToJson(profile));
            PlayerPrefs.Save();
            WheelSelected = true;
        }

        public Controls Read(float dt, float speed)
        {
            bool stop = Input.GetKey(KeyCode.Space);

            if (WheelSelected)
            {
                return WheelControls(stop);
            }

            bool left = Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A);
            bool right = Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D);
            bool gasPressed = Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W);
            bool gas = gasPressed || Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.W);
            bool brake = Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.S);
            int direction = (right ? 1 : 0) - (left ? 1 : 0);
            float steeringLimit = Mathf.Clamp(1f / (1 + speed * speed * .044f), .065f, 1f);
            float rate = direction == 0 ? 2.8f : 1.15f;

            // A quick keyboard tap can span a single frame at high refresh rates.
            // Keep its small initial pedal stroke independent of the frame duration.
            if (gasPressed && !brake && !stop)
            {
                keyboard.gas = Mathf.Max(keyboard.gas, .071f);
            }

            keyboard.steer = Mathf.MoveTowards(
                keyboard.steer,
                direction * steeringLimit,
                rate * Mathf.Max(.26f, steeringLimit) * dt
            );
            keyboard.gas = Mathf.MoveTowards(keyboard.gas, gas ? .78f : 0, dt * (gas ? 1.6f : 4.5f));
            keyboard.brake = Mathf.MoveTowards(keyboard.brake, brake ? .86f : 0, dt * (brake ? 1.9f : 6f));
            keyboard.handbrake = stop;

            return keyboard;
        }

        internal Controls WheelControls(bool emergency)
        {
            if (!Ready)
            {
                return new Controls { brake = 1, handbrake = true };
            }

            Controls result = Profile.Normalize(Axes);

            result.handbrake = emergency;

            return result;
        }

        public void ClearKeys()
        {
            keyboard = default;
        }

        public void Suspend()
        {
            if (PluginAvailable && hadFocus)
            {
                WheelClose();
            }

            hadFocus = false;
            Connected = false;
            buttons = 0;
            pressed = 0;
            Hat = -1;
            Feedback = 0;
            CenteringPercent = 0;
            feedbackRamp = 0;
            ClearKeys();
        }

        public void Dispose()
        {
            Suspend();
            closed = true;
        }
    }
}
