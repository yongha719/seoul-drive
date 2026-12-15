using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class HandlingAudit
    {
        const float Dt = Practice.StepSeconds;

        static Vehicle Accelerate(float kph, float pedal)
        {
            var driver = new Vehicle();
            var input = new Controls { gas = pedal };

            for (int i = 0; i < 2400 && driver.Kph < kph; i++)
            {
                driver.Step(input, 900, 0, Dt);
            }

            return driver;
        }

        public static void Run(Action<bool, string> expect, Action<string> note)
        {
            var rows = new List<string>
            {
                "test,input,seconds,kph,metres,gear,rpm,peakMS2",
            };

            void Sample(string test, float input, float elapsed, Vehicle car, float start, float peak)
            {
                rows.Add(FormattableString.Invariant(
                    $"{test},{input:F3},{elapsed:F3},{car.Kph:F2},{car.Odometer - start:F2},{car.Gear},{car.Rpm:F0},{peak:F3}"
                ));
            }

            var creeping = new Vehicle { AutoHold = false };

            for (int i = 0; i < 120; i++)
            {
                creeping.Step(new Controls { brake = .35f }, 900, 0, Dt);
            }

            for (int i = 1; i <= 1200; i++)
            {
                creeping.Step(default, 900, 0, Dt);

                if (i == 120 || i == 360 || i == 1200)
                {
                    Sample("creep", 0, i * Dt, creeping, 0, creeping.Acceleration);
                }
            }

            expect(creeping.Kph > 3.4f && creeping.Kph < 7.2f, "Low speed creep stabilises");

            float previous = 0;

            foreach (float input in new[] { .08f, .17f, .32f, .55f, .8f, 1 })
            {
                var car = new Vehicle();
                float peak = 0;

                for (int i = 1; i <= 600; i++)
                {
                    car.Step(new Controls { gas = input }, 900, 0, Dt);
                    peak = Mathf.Max(peak, car.Acceleration);

                    if (i == 60 || i == 240 || i == 600)
                    {
                        Sample("launch", input, i * Dt, car, 0, peak);
                    }
                }

                expect(car.Kph > previous, $"Throttle {input} increases speed at five seconds");
                previous = car.Kph;
            }

            var full = new Vehicle();
            float initial = 0;
            float sprint = 0;
            int changes = 0;
            int previousGear = 1;

            for (int i = 1; i <= 2400; i++)
            {
                full.Step(new Controls { gas = 1 }, 900, 0, Dt);

                if (full.Gear != previousGear)
                {
                    changes++;
                    Sample("shift", 1, i * Dt, full, 0, full.Acceleration);
                    previousGear = full.Gear;
                }

                if (full.Kph >= 50 && initial == 0)
                {
                    initial = i * Dt;
                }

                if (full.Kph >= 100)
                {
                    sprint = i * Dt;

                    break;
                }
            }

            expect(initial > 2.5f && initial < 6, "FWD launch to 50 km/h");
            expect(sprint > 7 && sprint < 15, "Midsize acceleration to 100 km/h");
            expect(changes >= 2 && changes < 7, "Stable upshifts during acceleration");
            note($"Full throttle 0-50 {initial:F2}s, 0-100 {sprint:F2}s, {changes} shifts");

            float previousDistance = float.PositiveInfinity;

            foreach (float input in new[] { .1f, .2f, .4f, .65f, 1 })
            {
                var car = Accelerate(50, .64f);
                float start = car.Odometer;
                float peak = 0;
                int step = 0;

                while (car.Speed > .04f && step < 3600)
                {
                    car.Step(new Controls { brake = input }, 900, 0, Dt);
                    peak = Mathf.Max(peak, -car.Acceleration);
                    step++;
                }

                Sample("brake", input, step * Dt, car, start, peak);
                expect(car.Speed <= .04f, $"Continued pedal input {input} stops the vehicle");
                expect(car.Odometer - start < previousDistance, $"Brake modulation {input}");
                previousDistance = car.Odometer - start;
            }

            var steering = Accelerate(50, .58f);
            float peakCorner = 0;
            float along = steering.Odometer;

            for (int i = 0; i < 720; i++)
            {
                float t = i * Dt;
                float wheel = t < 3.2f ? Mathf.Sin(t * Mathf.PI / 1.6f) * 21 : 0;

                steering.Step(new Controls { gas = .12f, steer = wheel / 450 }, 900, 0, Dt);
                peakCorner = Mathf.Max(peakCorner, Mathf.Abs(steering.Cornering));

                if (i % 24 == 0)
                {
                    Sample("weave", wheel, t, steering, along, peakCorner);
                }
            }

            expect(Mathf.Abs(steering.Cornering) < .1f, "Steering settles after a double input");
            expect(peakCorner > .7f && peakCorner < 3, "Gentle double input lateral envelope");
            note($"50 km/h steering peak {peakCorner:F2}m/s2, shift {steering.Position.x:F2}m");
            File.WriteAllLines("Artifacts/handling.csv", rows);
        }
    }
}
