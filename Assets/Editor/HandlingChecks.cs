using System.Runtime.InteropServices;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    public static partial class Checks
    {
        static void TestDeviceFrames()
        {
            using var input = new DriverInput();
            var map = new WheelProfile
            {
                productId = 0xc266,
                steering = 0,
                left = -1,
                right = 1,
                gas = 1,
                idleGas = 1,
                fullGas = -1,
                brake = 5,
                idleBrake = 1,
                fullBrake = -1,
                deadzone = 0,
                leftSignal = 3,
                confirm = 55,
            };
            var reading = new DriverInput.Sample
            {
                product = map.productId,
                x = .4f,
                y = -.6f,
                rz = 1,
                mask = 0b_100011,
                low = 1 << 3,
                pov = 90,
            };

            Expect(Marshal.SizeOf<DriverInput.Sample>() == 56, "DirectInput ABI");
            input.ApplySample(1, reading, "Synthetic wheel", map);
            Expect(input.UsingWheel && input.ConnectedNow && !input.IsNeutral, "Throttle active at startup");
            Expect(!input.Tapped(3) && !input.NewHat, "Ignore a held button at startup");
            Expect(input.Held(3) && !input.Held(-1) && !input.Held(64), "Button limits");

            var controls = input.WheelControls(false);
            var car = new Vehicle();

            car.Step(controls, input.Rotation, 0, Dt);
            Expect(Mathf.Abs(car.WheelAngle - 180) < .001f, "Physical steering tracks one to one");
            Expect(controls.gas > .79f && controls.brake == 0, "Independent accelerator");

            reading.x = -.2f;
            reading.y = 1;
            reading.rz = -.44f;
            reading.low = 0;
            reading.high = 1u << 23;
            reading.pov = 270;
            input.ApplySample(1, reading);

            controls = input.WheelControls(false);
            Expect(input.IsNeutral && input.Tapped(55) && !input.Tapped(3), "High 32 buttons");
            Expect(input.NewHat && input.Hat == 270 && input.LastButton == 55, "POV and button transitions");
            Expect(controls.brake > .71f && controls.gas == 0, "Brake inversion");
            Expect(input.WheelControls(true).handbrake, "Keyboard emergency brake remains available");
            input.ApplySample(1, reading);
            Expect(!input.NewHat && !input.Tapped(55) && input.LastButton == -1, "Reject repeated edges");

            var legacy = DriverInput.ReadProfile("{\"leftSignal\":2,\"rightSignal\":3}");

            Expect(legacy.shift == -1 && legacy.hazards == -1 && legacy.leftSignal == 2,
                "Legacy wheel profiles never bind new actions to button zero");

            map.shift = 0;
            map.hazards = 62;

            var updated = DriverInput.ReadProfile(JsonUtility.ToJson(map));

            Expect(updated.shift == 0 && updated.hazards == 62 && updated.IsValid(reading.mask, map.productId),
                "Persist direction and hazard bindings without losing calibration");

            reading.low = 1;
            reading.high |= 1u << 30;
            input.ApplySample(1, reading);
            Expect(input.Tapped(map.shift) && input.Tapped(map.hazards), "Wheel shift and hazard button edges");
            input.ApplySample(1, reading);
            Expect(!input.Tapped(map.shift) && !input.Tapped(map.hazards), "Do not repeat a held wheel switch");

            input.CenteringPercent = 20;
            input.ApplySample(0, default);
            Expect(input.Lost && !input.Ready && input.CenteringPercent == 0, "Unplug clears feedback");
            Expect(input.WheelControls(false).brake == 1 && !input.Held(55), "Unplug braking");
            input.ApplySample(1, reading, "Synthetic wheel", map);
            Expect(input.Ready && input.ConnectedNow && !input.Tapped(55), "Reconnect is edge free");

            reading.product++;
            input.ApplySample(1, reading, "Other device");
            Expect(!input.UsingWheel && !input.Ready && input.Profile == null, "Reject another device's profile");
        }

        static Vehicle EnterCorner(float steering, float brake)
        {
            var car = new Vehicle();
            var straight = new Controls { gas = .57f };

            for (int i = 0; i < 10 * 120 && car.Kph < 50; i++)
            {
                car.Step(straight, 900, 0, Dt);
            }

            for (int i = 0; i < 72; i++)
            {
                var command = new Controls { steer = Mathf.Clamp01(i / 21f) * steering, brake = brake };

                car.Step(command, 900, 0, Dt);
            }

            return car;
        }

        static void TestSteeringAndBrake()
        {
            var left = EnterCorner(-.16f, 0);
            var right = EnterCorner(.16f, 0);
            var braking = EnterCorner(.16f, .86f);
            var locked = EnterCorner(.96f, 0);
            var straight = EnterCorner(0, 0);

            Expect(right.Heading > 0 && left.Heading < 0, "Both directions respond to steering");
            Expect(Mathf.Abs(right.Heading + left.Heading) < .0004f, "Symmetric steering response");
            Expect(Mathf.Abs(right.Position.x + left.Position.x) < .01f, "Symmetric corner position");
            Expect(locked.Kph < straight.Kph - 1, "Tyre scrub at large slip");
            Expect(braking.Kph < right.Kph - 8 && braking.Heading > 0, "Braking while steering");
            Expect(Mathf.Abs(locked.Cornering) < 10, "Cornering grip bound");

            float finalAngle = right.Heading;

            for (int i = 0; i < 250; i++)
            {
                right.Step(default, 900, 0, Dt);
            }

            Expect(Mathf.Abs(right.Cornering) < .05f, "Yaw settles on return to centre");
            Expect(right.Heading - finalAngle < .18f, "No sustained spin after lane change");
            Note($"50 km/h turn, 72 degrees at the wheel, yaw at 0.6 s {finalAngle * Mathf.Rad2Deg:F2} deg, " +
                $"with 86% brake {braking.Heading * Mathf.Rad2Deg:F2} deg");
        }
    }
}
