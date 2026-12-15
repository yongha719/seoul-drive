using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class SurfaceChecks
    {
        internal static void Run(Action<bool, string> expect, Action<string> note)
        {
            Directory.CreateDirectory("Artifacts");

            var source = SurfaceGrid.Read();
            string file = SurfaceBake.Output;

            var ground = new Ground(source);
            var city = City.Source();
            var kerbs = new KerbPlan(ground, new Junctions(ground.Road), city);
            var paths = WalkingSource.Read(new ConcoursePlan(ground, city, kerbs));

            SurfaceBake.Write(source, paths);

            using var tiles = SurfaceTiles.Open(file);
            var random = new System.Random(5186);
            int heights = 0;
            int edges = 0;
            int mismatches = 0;
            float difference = 0;

            void Compare(Vector2 p)
            {
                float error = Mathf.Abs(source.Height(p) - tiles.Height(p));

                difference = Mathf.Max(difference, error);
                heights++;

                if (source.Paved(p) != tiles.Paved(p))
                {
                    mismatches++;
                }

                edges++;
            }

            // The last sample in a tile is shared by both neighbours.
            // Exercise exactly-on-border and sub-centimetre offsets.
            for (int z = 0; z < source.Length; z++)
            {
                for (int x = 0; x < source.Width; x++)
                {
                    var point = new Vector2(
                        source.X + x * source.Step,
                        source.Z + z * source.Step
                    );

                    Compare(point);

                    if (x % 96 == 0 || z % 96 == 0)
                    {
                        Compare(point + new Vector2(.004f, -.004f));
                        Compare(point - new Vector2(.004f, -.004f));
                    }

                    if (random.Next(5) == 0)
                    {
                        var offset = new Vector2(
                            (float)random.NextDouble(), (float)random.NextDouble()
                        );

                        Compare(point + offset * source.Step);
                    }
                }
            }

            for (int row = 0; row < source.Strips.Length; row++)
            {
                float z = source.MinZ + row * source.RowSize;

                foreach (float x in source.Strips[row])
                {
                    Compare(new Vector2(x - .002f, z));
                    Compare(new Vector2(x, z));
                    Compare(new Vector2(x + .002f, z));
                }
            }

            expect(difference == 0 && heights > 1000000, "Height and slope inputs match the editor source");
            expect(mismatches == 0, $"Identical pavement limits for {edges} samples ({mismatches} changed)");
            expect(tiles.Resident <= SurfaceTiles.Capacity && tiles.Resident < tiles.Count,
                "Roadbed storage is bounded by the number of resident tiles");
            expect(tiles.BufferBytes < new FileInfo(SurfaceGrid.Source).Length * .6,
                "Reusable tile buffers use less than 60 percent of the source file");

            int loads = tiles.Loads;

            // Revisit the occupied area after distant reads. New pages must
            // overwrite old contents, including the final, shorter row.
            for (int i = 0; i < 3000; i++)
            {
                Compare(new Vector2((i % 5) - 2, i % 1000 - 120));
            }

            expect(tiles.Loads - loads <= 8 && mismatches == 0 && difference == 0,
                "Nearby movement reuses verified roadbed pages");

            bool counter = AllocationMeter.Available();
            long bytes = GC.GetAllocatedBytesForCurrentThread();

            for (int i = 0; i < 512; i++)
            {
                Compare(new Vector2(source.X + i % 8 * 384 + 4, source.Z + i / 8 % 12 * 384 + 4));
            }

            long churn = GC.GetAllocatedBytesForCurrentThread() - bytes;
            string allocation = counter ? $"{churn} steady B" : "allocation counter unavailable";

            if (counter)
            {
                expect(churn == 0, $"Paging after warm-up must not allocate managed memory ({churn})");
            }

            expect(mismatches == 0 && difference == 0, "A reused page keeps exact source values");

            string report = $"Roadbed {tiles.Resident}/{tiles.Count} resident, {tiles.BufferBytes} bytes, " +
                $"{heights} height and {edges} surface probes, height delta {difference:F5}m, " +
                $"{mismatches} pavement mismatches, {tiles.Loads} loads, {allocation}";

            note(report);
            CheckHumps(source, tiles, expect, note);
            CheckRide(source, tiles, expect, note);
            CheckWalks(tiles, paths, expect, note);
            TestDamage(file, expect);
        }

        static void CheckRide(
            SurfaceGrid source,
            SurfaceTiles tiles,
            Action<bool, string> expect,
            Action<string> note)
        {
            var test = Array.Find(source.Humps.humps, h =>
                h.rise > 0 && h.width > 5 && h.length > 3.5f && h.length < 3.72f);
            var paint = Array.Find(source.Humps.humps, h =>
                h.rise == 0 && h.width > 5 && h.length > 3.3f && h.length < 4);

            float Cross(RoadHump hump, float speed, float lateral = 0)
            {
                var chassis = new Suspension();
                const float dt = Practice.StepSeconds;
                float highest = 0;
                float lowest = 0;
                float pitch = 0;
                float roll = 0;
                float first = -1;
                float second = -1;
                float maximum = 0;
                float slope = 0;
                float reaction = 0;
                float end = 3.5f + 14 / Mathf.Abs(speed);

                for (int i = 0; i * dt < end; i++)
                {
                    float seconds = i * dt;
                    float distance = Mathf.Sign(speed) * (seconds * Mathf.Abs(speed) - 7);
                    var position = hump.Center + hump.Along * distance + hump.Right * lateral;

                    chassis.Step(tiles, position, hump.Along, dt);

                    if (chassis.FrontRoad > .01f && first < 0)
                    {
                        first = seconds;
                    }

                    if (chassis.RearRoad > .01f && second < 0)
                    {
                        second = seconds;
                    }

                    highest = Mathf.Max(highest, chassis.Lift);
                    lowest = Mathf.Min(lowest, chassis.Lift);
                    roll = Mathf.Max(roll, Mathf.Abs(chassis.Roll));
                    pitch = Mathf.Max(pitch, Mathf.Abs(chassis.Pitch));
                    maximum = Mathf.Max(maximum, Mathf.Abs(chassis.VerticalAcceleration));
                    slope = Mathf.Max(slope, Mathf.Abs(chassis.Grade));
                    reaction = Mathf.Max(reaction, chassis.Steering);
                }

                float wheelbase = speed * (second - first);

                note($"Hump {speed * 3.6f:F0}km/h offset {lateral:F2} wheelbase {wheelbase:F3} " +
                    $"heave {lowest:F3}..{highest:F3}m pitch {pitch:F2} roll {roll:F2} " +
                    $"peak {maximum:F2}m/s² slope {slope:F3} steering {reaction:F2}");

                if (hump.rise == 0)
                {
                    expect(highest == 0 && maximum == 0 && reaction == 0 && slope == 0,
                        "Painted humps produce no wheel input, jolt or added resistance");

                    return maximum;
                }

                expect(first > 0 && second > 0 && Mathf.Abs(wheelbase - Vehicle.WheelBase) < dt * Mathf.Abs(speed) + .002f,
                    "Front and rear contacts follow wheelbase and direction");
                expect(highest > .022f && highest < .205f && lowest > -.095f && pitch < 6.5f,
                    "Body follows the tyre inputs within normal travel");
                expect(Mathf.Abs(chassis.Lift) < .001f && Mathf.Abs(chassis.Pitch) < .05f,
                    "The body settles after the rear leaves the hump");
                expect(slope > .008f && slope < .13f && reaction > .025f && reaction <= 1,
                    "The rolling incline and front response are bounded");
                expect(lateral == 0 ? roll < .01f : roll > .25f,
                    "Roll only on a one-sided contact");

                return maximum;
            }

            float slow = Cross(test, 2);
            float brisk = Cross(test, 8);

            expect(slow < brisk && slow < 3, "Crawling over a hump reduces vertical acceleration");
            Cross(test, -3);
            Cross(test, 4, test.width * .5f);
            Cross(test, 16);
            Cross(paint, 8);
        }

        static void CheckHumps(
            SurfaceGrid source,
            SurfaceTiles tiles,
            Action<bool, string> expect,
            Action<string> note)
        {
            int raised = 0;
            int painted = 0;
            int seam = 0;
            int samples = 0;
            int unsupported = 0;
            float error = 0;

            foreach (var hump in source.Humps.humps)
            {
                if (hump.rise > 0)
                {
                    raised++;
                }
                else
                {
                    painted++;
                }

                error = Mathf.Max(error, Mathf.Abs(tiles.Rise(hump.Center) - hump.rise));

                var first = Page(hump.Center);

                for (int i = -6; i <= 6; i++)
                {
                    for (int j = -10; j <= 10; j++)
                    {
                        var p = hump.Center + hump.Along * (i * hump.length * .08f) +
                            hump.Right * (j * hump.width * .049f);
                        float height = tiles.Rise(p);

                        samples++;
                        error = Mathf.Max(error, Mathf.Abs(height - source.Rise(p)));

                        if (height > 0 && first != Page(p))
                        {
                            seam++;
                        }

                        if (!tiles.Paved(p))
                        {
                            unsupported++;
                        }
                    }
                }
            }

            // A067 16-0000003007 now fits the asymmetric 26-gil cross section.
            var yeoksam = new Vector2(118.077f, 754.402f);

            expect(raised == 61 && painted == 118, "Retain the two A067 classes after kerb checks");
            expect(tiles.Paved(yeoksam) && Mathf.Abs(tiles.Rise(yeoksam) - .1f) < .001f,
                "The raised section beyond the Teheran-ro 26-gil parking bays is traversable");
            expect(unsupported == 0 && error < .00001f, "The painted and physical extents agree across streamed tiles");
            note($"Humps {raised} raised, {painted} flat, {samples} probes, {seam} across borders, " +
                $"error {error:F6}m, unsupported {unsupported}");

            Vector2Int Page(Vector2 p)
            {
                var offset = p - new Vector2(source.X, source.Z);

                return Vector2Int.FloorToInt(offset / SurfaceTiles.Side);
            }
        }

        static void CheckWalks(
            SurfaceTiles tiles, WalkingSource source, Action<bool, string> expect, Action<string> note)
        {
            var local = new List<WalkingStrip>();
            var random = new System.Random(140);
            int checks = 0;
            int missing = 0;
            int duplicate = 0;
            int longest = 0;
            float error = 0;

            for (int id = 0; id < source.paths.Length; id++)
            {
                var path = source.paths[id];

                for (int index = 0; index < path.p.Length; index++)
                {
                    float position = (index + .37f) * path.step;
                    Vector2 expected = path.At(position);
                    float angle = (float)random.NextDouble() * 2 * Mathf.PI;
                    Vector2 eye = expected + Plan.Forward(angle) * 113.98f;
                    int matches = 0;

                    tiles.Sidewalks(eye, local);
                    longest = Math.Max(longest, local.Count);

                    foreach (var part in local)
                    {
                        if (part.Id != id || !part.Owns(position))
                        {
                            continue;
                        }

                        matches++;
                        error = Mathf.Max(error, Vector2.Distance(expected, part.At(position)));

                        for (int step = -1; step <= 1; step += 2)
                        {
                            float test = position + step * .75f;

                            error = Mathf.Max(error, Vector2.Distance(part.At(test), path.At(test)));
                        }
                    }

                    checks++;
                    missing += matches == 0 ? 1 : 0;
                    duplicate += Math.Max(0, matches - 1);
                }
            }

            expect(checks > 90000 && missing == 0 && duplicate == 0,
                "A walker belongs to one strip, even at a turn or page boundary");
            expect(error < .0001f && longest < source.paths.Length / 3,
                "Preserve tangent samples without looking up all sidewalks");
            note($"Sidewalks {checks} probes, {missing} absent, {duplicate} duplicate, " +
                $"position error {error:F6} m, peak {longest} strips");
        }

        static void TestDamage(string path, Action<bool, string> expect)
        {
            var bytes = File.ReadAllBytes(path);
            string corrupt = "Artifacts/invalid-surface.tmp";
            bool detected = false;

            bytes[^1] ^= 1;
            File.WriteAllBytes(corrupt, bytes);

            try
            {
                using var tiles = SurfaceTiles.Open(corrupt);

                tiles.Height(new Vector2(32000, 32000));
            }
            catch (InvalidDataException)
            {
                detected = true;
            }
            finally
            {
                File.Delete(corrupt);
            }

            expect(detected, "A corrupt page cannot silently change a kerb or height");
        }
    }
}
