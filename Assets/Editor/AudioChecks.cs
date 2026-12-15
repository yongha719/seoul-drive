using System;
using System.IO;

namespace SeoulDrive.EditorTools
{
    internal static class AudioChecks
    {
        static void CheckParkingTone(Action<bool, string> expect)
        {
            const float dt = 1f / 48000;
            var tone = new ParkingTone();
            double previous = 0;

            for (int level = 0; level <= 4; level++)
            {
                double energy = 0;
                float peak = 0;

                for (int i = 0; i < 48000; i++)
                {
                    float sample = tone.Sample(level, dt);

                    energy += sample * sample;
                    peak = Math.Max(peak, Math.Abs(sample));
                }

                bool correct = level == 0 ? energy == 0 : energy > previous * 1.35;

                expect(correct && peak <= .061f, $"Reverse chime level {level} energy {energy:F2}, peak {peak:F3}");
                previous = energy;
            }

            bool available = AllocationMeter.Available();
            long before = GC.GetAllocatedBytesForCurrentThread();
            float last = 0;

            for (int i = 0; i < 48000; i++)
            {
                int level = (i / 2400) % 5;

                last += tone.Sample(level, dt);
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            if (available)
            {
                expect(allocated == 0 && !float.IsNaN(last), $"Parking tone callback allocated {allocated} bytes");
            }

            for (int i = 0; i < 500; i++)
            {
                tone.Sample(0, dt);
            }

            expect(tone.Sample(0, dt) == 0f, "Parking alert silence after selecting D");
        }

        internal static void Run(Action<bool, string> expect, Action<string> note)
        {
            CheckParkingTone(expect);

            var bytes = File.ReadAllBytes("Assets/Resources/Sound/Engines.bytes");
            var bank = new EngineBank(bytes);
            var mixer = new TrafficVoices(bank);
            const float dt = 1f / 48000;
            double left = 0;
            double right = 0;
            float phase = 0;
            float largest = 0;

            for (int block = 0; block < 280; block++)
            {
                var scene = mixer.Begin();

                for (int id = 0; id < 92; id++)
                {
                    scene.Offer(id, Motor.Coach, 840, .001f, 1, 0);
                }

                scene.Offer(227, Motor.Scooter, 2600, .09f, -.91f, 0);
                mixer.Publish();
                mixer.Receive(dt);

                for (int frame = 0; frame < 512; frame++)
                {
                    mixer.Sample(.021f, out float a, out float b);

                    float seat = bank.Seat(ref phase, dt, 800 + block * 18);

                    largest = Math.Max(largest, Math.Abs(seat));
                    left += a * a;
                    right += b * b;
                }
            }

            expect(left > 18 * right && right > .004, "A nearby rider survives distant traffic and pans left");
            expect(largest > .27f && largest < 1, "Steady and changing RPM read the interior sample");

            // The audio callback can run less often than Update. Keep the
            // last published state and never replay a discarded older mix.
            mixer.Begin().Offer(218, Motor.Van, 1300, .22f, -1, 0);
            mixer.Publish();
            mixer.Begin().Offer(312, Motor.Coach, 1200, .27f, .98f, .031f);
            mixer.Publish();
            mixer.Receive(dt);
            mixer.Receive(dt);

            bool available = AllocationMeter.Available();
            long before = GC.GetAllocatedBytesForCurrentThread();

            left = 0;
            right = 0;

            for (int block = 0; block < 128; block++)
            {
                mixer.Receive(dt);

                for (int frame = 0; frame < 512; frame++)
                {
                    mixer.Sample(.13f, out float a, out float b);

                    if (block > 28)
                    {
                        left += a * a;
                        right += b * b;
                    }
                }
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            expect(right > 17 * left && left > .002, "Use the most recent bus on the right");
            if (available)
            {
                expect(allocated == 0, $"Traffic audio callback allocated {allocated} bytes after warmup");
            }
            else
            {
                note("Audio allocation counter unavailable on this runtime");
            }

            mixer.Begin();
            mixer.Publish();
            mixer.Receive(dt);

            float residual = 0;

            for (int i = 0; i < 18000; i++)
            {
                mixer.Sample(.13f, out float a, out float b);

                if (i > 17000)
                {
                    residual += Math.Abs(a) + Math.Abs(b);
                }
            }

            expect(residual < .002f, $"Removed vehicles fade to silence, residual {residual:F6}");
            note($"Traffic audio, {bytes.Length} bytes of PCM and controls, " +
                $"peak seat {largest:F3}, right/left energy {right / left:F1}, " +
                $"up to {TrafficVoices.Limit} nearby sources");
        }
    }
}
