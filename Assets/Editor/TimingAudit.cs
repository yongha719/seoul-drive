using System;
using System.Globalization;
using System.IO;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace SeoulDrive.EditorTools
{
    // Dedicated CPU probe. The same driver holds the brake at Seolleung
    // Station. No rendering, timestamps or counters influence traffic.
    internal static class TimingAudit
    {
        const int Hz = 120;
        const int Warmup = 20;
        const int Seconds = 90;
        const int Seed = 4083;
        const double Microseconds = 1000000.0;

        internal static void Run(string name = "simulation")
        {
            var ground = new Ground();
            var drive = new Practice(ground, new Junctions(ground.Road));

            using var file = new StreamWriter($"Artifacts/{name}.csv");

            file.WriteLine("density,seed,actors,seconds,initialMs,usMean,usMedian,us95,us99,captureUs,allocated,peakLocal,fingerprint");

            foreach (var density in new[] { TrafficDensity.Light, TrafficDensity.Normal, TrafficDensity.Busy })
            {
                string row = Measure(drive, density);

                file.WriteLine(row);
                Debug.Log("Seoul Drive simulation " + row);
            }
        }

        static string Measure(Practice drive, TrafficDensity density)
        {
            const int count = Hz * Seconds;
            var times = new long[count];
            var frame = new ScenePose();
            var controls = new Controls { brake = 1 };
            long start = Stopwatch.GetTimestamp();

            drive.StartRecorded(Route.Free, density, 2, Seed);

            double initial = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;

            for (int i = 0; i < Warmup * Hz; i++)
            {
                drive.Step(controls, 900);
                frame.Capture(drive);
            }

            int peak = 0;
            long elapsed = 0;
            long captures = 0;
            long digest = 0;
            bool counter = AllocationMeter.Available();
            long before = GC.GetAllocatedBytesForCurrentThread();

            for (int i = 0; i < count; i++)
            {
                start = Stopwatch.GetTimestamp();
                drive.Step(controls, 900);

                long step = Stopwatch.GetTimestamp();

                frame.Capture(drive);
                captures += Stopwatch.GetTimestamp() - step;
                times[i] = step - start;
                elapsed += times[i];
                peak = Math.Max(peak, frame.Cars.Count);

                if (drive.Done)
                {
                    throw new InvalidOperationException($"Run ended early at {i} ticks, {drive.Result}");
                }

                if ((i + 1) % Hz == 0)
                {
                    digest = Fingerprint(digest, drive.Traffic);
                }
            }

            long allocated = counter ? GC.GetAllocatedBytesForCurrentThread() - before : -1;
            double us = Microseconds / Stopwatch.Frequency;

            Array.Sort(times);

            return string.Format(CultureInfo.InvariantCulture,
                "{0},{1},{2},{3},{4:F2},{5:F2},{6:F2},{7:F2},{8:F2},{9:F2},{10},{11},{12:x16}",
                density, Seed, drive.Traffic.Cars.Count, Seconds, initial, elapsed * us / count,
                times[count / 2] * us, times[count * 95 / 100] * us, times[count * 99 / 100] * us,
                captures * us / count, allocated, peak, digest);
        }

        static long Fingerprint(long hash, Traffic traffic)
        {
            unchecked
            {
                foreach (var car in traffic.Cars)
                {
                    hash = hash * 31 + BitConverter.SingleToInt32Bits(car.pos.x);
                    hash = hash * 31 + BitConverter.SingleToInt32Bits(car.pos.y);
                    hash = hash * 31 + BitConverter.SingleToInt32Bits(car.speed);
                    hash = hash * 31 + car.indicator;
                }
            }

            return hash;
        }
    }
}
