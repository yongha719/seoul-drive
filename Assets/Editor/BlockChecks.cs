using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class BlockChecks
    {
        internal static void Run(Ground ground, Action<bool, string> expect, Action<string> note)
        {
            var network = ground.Blocks;

            BlockBake.Write(network);

            using var atlas = BlockAtlas.Open(BlockBake.Output);

            expect(atlas.Count == network.routes.Length && atlas.Loads == 0,
                "Open the local-traffic directory without reading any street");

            int mismatches = 0;

            for (int i = 0; i < network.routes.Length; i++)
            {
                var source = network.routes[i];
                var restored = atlas.Read(i);

                if (source.metres != restored.metres || source.p.Length != restored.p.Length ||
                    source.stop.station != restored.stop.station ||
                    source.stop.weight != restored.stop.weight ||
                    source.stop.inset != restored.stop.inset)
                {
                    mismatches++;

                    continue;
                }

                for (float at = 0; at < source.metres; at += .5f)
                {
                    float limit = source.Limit(at, out int signal);

                    if (restored.At(at) != source.At(at) ||
                        restored.Direction(at) != source.Direction(at) ||
                        restored.Limit(at, out int indicator) != limit || indicator != signal)
                    {
                        mismatches++;
                    }
                }
            }

            expect(mismatches == 0, $"Recover full-resolution corners and signals ({mismatches} differences)");
            BlockServiceChecks.Run(ground, expect, note);
            CheckHumpPace(ground, expect, note);
            CheckJourney(ground, atlas, expect, note);
            CheckScale(ground, network, expect, note);
            CheckCorruption(expect);
        }

        static void CheckHumpPace(Ground ground, Action<bool, string> expect, Action<string> note)
        {
            int encounters = 0;
            int strikes = 0;
            int relaxed = 0;

            foreach (var road in ground.Blocks.routes)
            {
                for (float s = 0; s < road.metres; s += .4f)
                {
                    var p = road.At(s);
                    var d = Plan.Right(road.Direction(s)) * .79f;

                    if (ground.Rise(p + d) < .055f && ground.Rise(p - d) < .055f)
                    {
                        continue;
                    }

                    encounters++;

                    for (float delta = -2; delta <= 1.5f; delta += .5f)
                    {
                        float t = Mathf.Repeat(s + delta, road.metres);

                        if (road.Limit(t, out _) > 4.3f)
                        {
                            strikes++;
                        }
                    }

                    if (road.Limit(Mathf.Repeat(s + 16, road.metres), out _) > 5.5f)
                    {
                        relaxed++;
                    }
                }
            }

            note($"Alley hump approach {encounters} contacts, {strikes} too fast, {relaxed} accelerate after");
            expect(encounters > 60 && strikes == 0 && relaxed > 35,
                "Alley drivers slow for both axles and accelerate again downstream of the hump");

            var traffic = new Traffic(ground, new Junctions(ground.Road));
            var lane = traffic.Lane("seoun-2.S");
            var user = new Vehicle();

            traffic.ClearPopulation();
            user.Place(new Vector2(31, 1922), 0);

            var driver = new TrafficCar(lane, BodyKind.Sedan, 4, 8.1f, new System.Random(112));
            float peak = 0;
            int wheels = 0;

            driver.Restore();
            driver.Locate(16);
            driver.speed = 8.1f;
            traffic.Cars.Add(driver);

            for (int i = 0; i < 1200 && driver.travel < 54; i++)
            {
                traffic.Step(user, 4 + i * Practice.StepSeconds, Practice.StepSeconds);

                var p = driver.pos;
                var d = Plan.Right(driver.direction) * .79f;

                if (ground.Rise(p + d) > .02f || ground.Rise(p - d) > .02f)
                {
                    wheels++;
                    peak = Mathf.Max(peak, driver.speed);
                }
            }

            note($"Seoun-ro hump crossing peak {peak * 3.6f:F1} km/h over {wheels} steps");
            expect(wheels > 30 && peak < 4.9f, "A through driver slows before the first Seoun-ro hump");
        }

        static void CheckJourney(
            Ground ground, BlockAtlas atlas, Action<bool, string> expect, Action<string> note)
        {
            var cars = new List<TrafficCar>();
            var user = new Vehicle();
            var stream = new LocalTraffic(ground, atlas, 2687, TrafficDensity.Busy, 0);
            var route = ground.Blocks.routes[0];
            var anchor = route.At(0);

            user.Place(anchor, 0);
            stream.Reset(cars, user, 40);

            var frame = new ScenePose();
            var before = new Dictionary<int, TrafficPose>();
            var stations = new Dictionary<int, float>();

            foreach (var car in cars)
            {
                frame.Add(car, 40);
                before.Add(car.slot, frame.Cars[^1]);
                stations.Add(car.slot, car.travel);
            }

            expect(cars.Count > 0 && cars.Count < stream.Population,
                $"A local start instantiates only nearby streets ({cars.Count}/{stream.Population})");

            int reads = atlas.Loads;

            for (int i = 1; i <= 100; i++)
            {
                user.Place(anchor + new Vector2(i % 3, 1), 0);
                stream.Focus(cars, user, 40 + .01f * i);
            }

            expect(atlas.Loads == reads, "Do not reload a street during small steering movements");

            user.Place(new Vector2(-7000, 8000), 0);
            stream.Focus(cars, user, 41);

            expect(cars.Count == 0 && stream.Active == 0 && stream.Stored == before.Count,
                "Release distant traffic objects while keeping compact route positions");

            user.Place(anchor, 0);
            stream.Focus(cars, user, 79);

            bool recovered = cars.Count == before.Count;
            int advanced = 0;

            foreach (var car in cars)
            {
                if (!before.TryGetValue(car.slot, out var old))
                {
                    recovered = false;

                    continue;
                }

                float expected = Mathf.Repeat(stations[car.slot] + 38 * car.lane.block.Pace, car.lane.length);

                recovered &= car.kind == old.kind && car.color == old.color &&
                    Mathf.Abs(car.travel - expected) < .002f && car.visible;
                advanced += (old.position - car.pos).sqrMagnitude > .25f ? 1 : 0;
            }

            expect(recovered && advanced > 0,
                $"Return to the same moving fleet with saved replay variants ({advanced}/{cars.Count})");

            int holes = 0;
            int peak = 0;
            int maxCars = 0;

            for (int i = 0; i <= 900; i++)
            {
                var eye = new Vector2(895 * Mathf.Sin(.027f * i), -360 + i * 3.75f);

                user.Place(eye, 0);
                stream.Focus(cars, user, 100 + i);

                // Compare to all directory records, including ones that a
                // faulty spatial index might never return in Near().
                for (int id = 0; id < atlas.Count; id++)
                {
                    if (atlas.InRange(id, eye, ScenePose.Visibility + 8) && !stream.Contains(id))
                    {
                        holes++;
                    }
                }

                peak = Math.Max(peak, stream.Active);
                maxCars = Math.Max(maxCars, cars.Count);
            }

            note($"Local traffic {peak}/{atlas.Count} active streets, {maxCars}/{stream.Population} drivers, " +
                $"{stream.Stored} saved stations, {holes} holes on 901 samples");
            expect(holes == 0 && peak * 2 < atlas.Count && maxCars * 2 < stream.Population,
                "Stay within a local working set before entering mirror range");
        }

        static BlockNetwork RepeatNetwork(BlockNetwork source, int copies)
        {
            var circuits = new List<BlockLine>(source.routes.Length * copies);

            circuits.AddRange(source.routes);

            for (int region = 1; region < copies; region++)
            {
                float east = region % 10 * 4100;
                float north = region / 10 * 5000;

                foreach (var original in source.routes)
                {
                    var line = new BlockLine
                    {
                        metres = original.metres,
                        junctions = original.junctions,
                        stop = original.stop,
                        p = new MapPoint[original.p.Length],
                    };

                    for (int i = 0; i < line.p.Length; i++)
                    {
                        var point = original.p[i];

                        line.p[i] = new MapPoint { x = point.x + east, z = point.z + north };
                    }

                    circuits.Add(line);
                }
            }

            return new BlockNetwork { routes = circuits.ToArray() };
        }

        static void CheckScale(
            Ground ground, BlockNetwork network, Action<bool, string> expect, Action<string> note)
        {
            var user = new Vehicle();
            int reference = 0;
            int candidates = 0;
            int streets = 0;

            user.Place(new Vector2(31, 1922), 0);

            foreach (int copies in new[] { 1, 10, 100 })
            {
                using var atlas = new BlockAtlas(RepeatNetwork(network, copies));
                var cars = new List<TrafficCar>();
                var stream = new LocalTraffic(ground, atlas, 519, TrafficDensity.Busy, 0);

                stream.Reset(cars, user, 78);

                if (copies == 1)
                {
                    reference = cars.Count;
                    candidates = atlas.Near(user.Position).Count;
                    streets = atlas.Loads;
                }

                expect(candidates == atlas.Near(user.Position).Count && streets == atlas.Loads,
                    $"Distant streets do not add candidates at scale {copies}");
                note($"Local scale x{copies} circuits {atlas.Count}, candidates {atlas.Near(user.Position).Count}, " +
                    $"loaded {atlas.Loads}, drivers {cars.Count}/{stream.Population}");
                expect(reference > 0 && reference == cars.Count && atlas.Loads == stream.Active,
                    $"Distant districts do not add local drivers at scale {copies}");
            }
        }

        static void CheckCorruption(Action<bool, string> expect)
        {
            const string path = "Artifacts/invalid-local.tmp";
            byte[] payload = File.ReadAllBytes(BlockBake.Output);
            bool rejected = false;

            payload[^1] ^= 1;
            File.WriteAllBytes(path, payload);

            try
            {
                using var atlas = BlockAtlas.Open(path);

                atlas.Read(atlas.Count - 1);
            }
            catch (InvalidDataException)
            {
                rejected = true;
            }

            expect(rejected, "Detect corrupted local geometry before activating a driver");
        }
    }
}
