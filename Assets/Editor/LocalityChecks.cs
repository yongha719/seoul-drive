using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class LocalityChecks
    {
        internal static void Run(Ground ground, Junctions junctions, Action<bool, string> expect, Action<string> note)
        {
            VerifyFrames(expect, note);
            VerifyProjection(ground, junctions, expect);
            VerifyLaneCandidates(ground, junctions, expect, note);
            VerifyMovingCells(ground, junctions, expect);
            VerifyConflictRange(ground, junctions, expect, note);
            VerifyCrossingReach(ground, junctions, expect, note);
            VerifyPassingQueue(ground, junctions, expect, note);
            VerifyFacilities(ground, junctions, expect, note);
        }

        static void VerifyProjection(Ground ground, Junctions junctions, Action<bool, string> expect)
        {
            var start = new Vector2(243.227f, 1084.963f);
            var directions = new[]
            {
                Vector2.up, Vector2.down, Vector2.left, Vector2.right, new Vector2(.97f, -.032f),
            };

            foreach (var direction in directions)
            {
                var path = new TrafficPath(
                    ground, junctions, start, start + direction * 179,
                    12, Lateral, fitted: true
                );
                var random = new System.Random(17);
                int errors = 0;

                for (int j = 0; j < 1500; j++)
                {
                    float station = 214 * (float)random.NextDouble() - 18;
                    var reference = Project(station);
                    var axis = (Project(station + 2) - Project(station - 2)).normalized;

                    if (!path.At(station).Equals(reference) || !path.Direction(station).Equals(axis))
                    {
                        errors++;
                    }
                }

                expect(errors == 0, $"Interpolated survey positions and directions on {direction}");

                Vector2 Project(float station)
                {
                    int count = Mathf.CeilToInt(path.length / 3) + 1;
                    float u = Mathf.Clamp(station / 3, 0, count - 1.001f);
                    int i = (int)u;
                    float from = Lateral(start + path.axis * (i * 3));
                    float to = Lateral(start + path.axis * ((i + 1) * 3));
                    float offset = Mathf.Lerp(from, to, u - i);

                    return start + station * path.axis + path.right * offset;
                }
            }

            static float Lateral(Vector2 point)
            {
                return 3.2f + .72f * Mathf.Sin(point.x * .25f + point.y * .37f);
            }
        }

        static void VerifyCrossingReach(
            Ground ground, Junctions junctions, Action<bool, string> expect, Action<string> note)
        {
            var path = new Traffic(ground, junctions).EastLane(0);
            var random = new System.Random(1919);
            var drivers = new List<TrafficCar>();
            int cases = 0;
            int missed = 0;

            foreach (BodyKind kind in Enum.GetValues(typeof(BodyKind)))
            {
                drivers.Add(new TrafficCar(path, kind, 0, 10, random));
            }

            // Sweep the two extremes that can still block us. Either the
            // crossing vehicle already covers our lane, or its centre has
            // less distance left than we do. Include the most skewed paths.
            foreach (var car in drivers)
            {
                foreach (var other in drivers)
                {
                    float occupied = other.halfLength + car.halfWidth + 1;

                    foreach (float gap in new[] { .01f, .2f, 2f, 8f, 25f, 38f, 210f })
                    {
                        float ahead = Mathf.Min(gap, 38);
                        float along = ahead + car.halfLength + other.halfWidth;

                        for (int i = -45; i <= 45; i++)
                        {
                            float dot = i / 100f;
                            var axis = new Vector2(Mathf.Sqrt(1 - dot * dot), dot);
                            var conflict = Vector2.up * along;
                            float limit = Traffic.CrossingRangeSquared(gap);

                            if ((conflict - axis * occupied).sqrMagnitude > limit ||
                                (conflict + axis * occupied).sqrMagnitude > limit ||
                                (conflict - axis * along).sqrMagnitude > limit)
                            {
                                missed++;
                            }

                            cases++;
                        }
                    }
                }
            }

            note($"Crossing reach {cases} angle, distance and vehicle combinations, missed {missed}");
            expect(missed == 0 && Traffic.CrossingRangeSquared(2) < 20 * 20,
                "Reject remote crossing traffic without dropping overhangs or closing vehicles");
        }

        static void VerifyConflictRange(
            Ground ground, Junctions junctions, Action<bool, string> expect, Action<string> note)
        {
            var traffic = new Traffic(ground, junctions, 4083, TrafficDensity.Busy);
            var index = new TrafficIndex();
            var user = new Vehicle();
            int scanned = 0;
            int close = 0;
            int missing = 0;

            user.Place(new Vector2(37, 2245), 0);
            traffic.Reset(user, 4);
            index.Rebuild(traffic.Cars);

            foreach (var driver in traffic.Cars)
            {
                if (!driver.visible)
                {
                    continue;
                }

                var local = index.Local(driver.pos);
                var crossings = local.Crossings;
                int next = 0;

                foreach (var other in local)
                {
                    bool retained = next < crossings.Count && crossings[next] == other;

                    if (retained)
                    {
                        next++;
                    }
                    else if ((other.pos - driver.pos).sqrMagnitude < 85 * 85)
                    {
                        missing++;
                    }
                }

                scanned += local.Count;
                close += next;
                missing += crossings.Count - next;
            }

            note($"Cross-traffic candidates {close}/{scanned}, missing or out of order {missing}");
            expect(missing == 0, "Keep every crossing candidate including three metres of motion");
            expect(close * 4 < scanned * 3, "Skip distant parallel queues in the junction scan");
        }

        static void VerifyPassingQueue(
            Ground ground, Junctions junctions, Action<bool, string> expect, Action<string> note)
        {
            const int districts = 64;
            const int peak = 270;
            var traffic = new Traffic(ground, junctions);
            var cars = traffic.Cars.GetRange(0, districts + peak);
            var index = new TrafficIndex();

            // One observer stays at each site. Send the same group through
            // all sites in sequence to check that peak storage can leave.
            for (int i = 0; i < cars.Count; i++)
            {
                cars[i].visible = true;
                cars[i].pos = new Vector2(i * 640, 1);
            }

            for (int site = 0; site < districts; site++)
            {
                for (int i = districts; i < cars.Count; i++)
                {
                    cars[i].pos = cars[site].pos + new Vector2(i % 5 * 34, i % 7 * 17);
                }

                index.Rebuild(cars);
                expect(index.Local(cars[site].pos).Count == peak + 1, "Handle a passing surge");
            }

            int reserved = 0;

            for (int i = 0; i < districts; i++)
            {
                var window = index.Local(cars[i].pos);

                reserved += window.Capacity + window.Crossings.Capacity;
            }

            note($"Queue storage {reserved} references at {districts} sparse observers, peak {peak}");
            expect(reserved < districts * 80, "Avoid keeping every site's largest queue after it has moved");
        }

        static void VerifyMovingCells(Ground ground, Junctions junctions, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, junctions);
            var index = new TrafficIndex();
            var cars = traffic.Cars.GetRange(0, 5);
            var first = cars[0];
            var late = cars[4];
            var center = new Vector2(1, 2);

            for (int i = 0; i < cars.Count; i++)
            {
                cars[i].visible = true;
                cars[i].pos = center + new Vector2(i * 48, 0);
            }

            late.visible = false;
            index.Rebuild(cars);

            var list = index.Local(center);

            expect(list.Count == 4, "Keep the full 144 m observation horizon");
            index.Rebuild(cars);
            expect(ReferenceEquals(list, index.Local(center)), "A stationary queue reuses its neighbourhood");

            late.pos = center + new Vector2(-131, 0);
            late.visible = true;
            index.Arrive(late);
            expect(!index.Local(center).Crossings.Contains(late), "Keep the full horizon separate from cross traffic");
            late.pos = center + new Vector2(-83, 0);
            late.visible = false;
            index.Rebuild(cars);
            late.visible = true;
            index.Arrive(late);
            expect(index.Local(center).Crossings.Contains(late), "An arrival reaches both horizons immediately");
            expect(index.Local(center).Contains(late), "Immediate arrivals reach existing observers");
            index.Rebuild(cars);
            expect(index.Local(center)[0] == late, "Restore spatial ordering at the next decision");

            first.visible = false;
            late.visible = false;
            index.Rebuild(cars);
            expect(index.Local(center).Count == 3, "Empty camera cell sees only the remaining traffic");

            for (int step = 0; step < 96; step++)
            {
                var location = new Vector2(-800 * step, 1300 * step);

                foreach (var car in cars)
                {
                    car.pos = location;
                }

                index.Rebuild(cars);
            }

            expect(index.Local(center).Count == 0 && index.OccupiedCells == 1,
                "Dormant regions do not keep cars after a long move");
            expect(index.ResidentCount < 30, "Bound the lifetime of recently vacated cells");
        }

        static void VerifyLaneCandidates(
            Ground ground,
            Junctions junctions,
            Action<bool, string> expect,
            Action<string> note)
        {
            var traffic = new Traffic(ground, junctions, 4083, TrafficDensity.Busy);
            var user = new Vehicle();
            int scanned = 0;
            int candidates = 0;
            int lost = 0;

            user.Place(new Vector2(37, 2245), 0);
            traffic.Reset(user, 4);

            for (int frame = 0; frame < 500; frame++)
            {
                traffic.Step(user, 4 + frame * Practice.StepSeconds, Practice.StepSeconds);

                if (frame % 60 != 0)
                {
                    continue;
                }

                foreach (var other in traffic.Cars)
                {
                    other.CollectClaims();
                }

                foreach (var car in traffic.Cars)
                {
                    if (!car.visible || car.lane.block != null)
                    {
                        continue;
                    }

                    var gate = car.lane.NextGate(car.pos);
                    ulong scan = car.ScanFor(gate);

                    foreach (var other in car.neighbors)
                    {
                        if (other == car || !other.visible)
                        {
                            continue;
                        }

                        scanned++;

                        if ((other.claims & scan) != 0)
                        {
                            candidates++;
                        }
                        else if (car.lane.OccupiedBy(other) || car.destination?.OccupiedBy(other) == true ||
                            car.through?.to.OccupiedBy(other) == true || other.request == car.lane ||
                            other.turn?.to == car.lane || other.turn?.from == car.lane ||
                            other.lane.entry?.to == car.lane ||
                            gate != null && gate.alongX && other.turn?.left == true && other.turn.stop == gate)
                        {
                            lost++;
                        }
                    }
                }
            }

            note($"Lane candidates {candidates}/{scanned}, missing {lost}");
            expect(candidates * 3 < scanned && lost == 0, "Retain every interacting lane and prune unrelated traffic");
        }

        static void VerifyFrames(Action<bool, string> expect, Action<string> note)
        {
            var network = DistrictNetwork.Load();
            var local = network.Frame;
            var seolleung = new ProjectedPoint(204330.78, 545007.44);
            Vector2 station = local.Local(seolleung);
            float error = 0;

            expect(Mathf.Abs(station.x) < .001f && Mathf.Abs(station.y - 2019) < .2f, "Seolleung survey anchor");

            // Two independently rotated districts share a boundary. Move the
            // pair far from the base district before projecting the same nodes.
            for (int i = -5; i <= 5; i++)
            {
                double east = network.easting + i * 14000;
                double north = network.northing - i * 11500;
                var source = new DistrictFrame(east, north, network.rotation);
                var adjacent = new DistrictFrame(east + 2410, north + 460, -.182);
                int wrongCell = 0;

                for (int j = 0; j < network.points.Length; j++)
                {
                    Vector2 point = network.points[j].Position;
                    ProjectedPoint world = source.Project(point);
                    Vector2 next = adjacent.Local(world);
                    var restored = adjacent.Project(next);
                    Vector2 back = source.Local(restored);

                    error = Mathf.Max(error, Vector2.Distance(back, point));

                    if (world.Cell(512) != restored.Cell(512))
                    {
                        wrongCell++;
                    }
                }

                expect(wrongCell == 0, "Grid keys agree across neighbouring frames");
            }

            note($"Projected {network.points.Length * 11} road nodes across frames, largest error {error * 1000:F3}mm");
            expect(error < .001f, "Subtract the double-precision origin before converting to floats");
            expect(new ProjectedPoint(-.1, 511.99).Cell(512) == new Vector2Int(-1, 0), "Negative grid indices");
        }

        static void VerifyFacilities(
            Ground ground, Junctions junctions, Action<bool, string> expect, Action<string> note)
        {
            const int tests = 2000;
            var rng = new System.Random(725);
            int failures = 0;
            int nearCount = 0;
            int signalCount = 0;
            int walkCount = 0;

            for (int i = 0; i < tests; i++)
            {
                var gate = junctions.Gates[i % junctions.Gates.Count];
                float advance = rng.Next(-8, 410);
                float lateral = rng.Next(-15, 15);
                Vector2 point = gate.point + gate.right * lateral - gate.forward * advance;
                float radius = rng.Next(1, 81);
                float distance = radius * radius;
                float past = 400;
                Junction near = null;
                StopGate next = null;
                bool onCrossing = false;

                foreach (var node in junctions.All)
                {
                    float d = (node.center - point).sqrMagnitude;

                    if (d < distance)
                    {
                        near = node;
                        distance = d;
                    }
                }

                foreach (var candidate in junctions.Gates)
                {
                    float d = candidate.Distance(point);

                    if (d > -.12f && d < past && candidate.Covers(point, gate.forward))
                    {
                        past = d;
                        next = candidate;
                    }
                }

                foreach (var walk in ground.Road.walks)
                {
                    if (Plan.DistanceTo(walk.a.Position, walk.b.Position, point) < 7.84f)
                    {
                        onCrossing = true;
                    }
                }

                if (junctions.Closest(point, radius) != near || junctions.Ahead(point, gate.forward) != next ||
                    ground.NearCrosswalk(point, 7.84f) != onCrossing)
                {
                    failures++;
                }

                nearCount += junctions.LocalNodes.At(point).Count;
                signalCount += junctions.Approaches.At(point).Count;
                walkCount += ground.Walks.At(point).Count;
            }

            int before = tests * (junctions.All.Count + junctions.Gates.Count + ground.Road.walks.Length);
            int visited = nearCount + signalCount + walkCount;

            note($"Facilities at {tests} sites, {visited}/{before} candidates, {failures} mismatches");
            expect(failures == 0, "Local facilities agree with a full scan");
            expect(visited < before / 10, "Do not scan remote traffic fixtures at every tick");
        }
    }
}
