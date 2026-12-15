using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace SeoulDrive.EditorTools
{
    internal static class RouteChecks
    {
        static double Cost(List<StreetGraph.Piece> pieces)
        {
            double cost = 0;

            for (int i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];

                cost += piece.length * (piece.major ? 1 : 1.37);

                if (i > 0 && Vector2.Dot(pieces[i - 1].direction, piece.direction) < .72f)
                {
                    var right = Plan.Right(pieces[i - 1].direction);

                    cost += Vector2.Dot(right, piece.direction) > 0 ? 22 : 51;
                }
            }

            return cost;
        }

        static Vector2 Pick(DistrictNetwork network, System.Random random, out Vector2 direction)
        {
            var arc = network.arcs[random.Next(network.arcs.Length)];
            var a = network.points[arc.a].Position;
            var b = network.points[arc.b].Position;

            direction = (b - a).normalized;

            return Vector2.Lerp(a, b, .2f + .6f * (float)random.NextDouble());
        }

        static void CheckContext(RouteAtlas atlas, StreetGraph reference, Action<bool, string> expect)
        {
            // The final few metres on Nonhyeon-ro have distinct turn
            // restrictions depending on the incoming way at Yeoksam Station.
            var from = new Vector2(547.62f, 2705.47f);
            var to = new Vector2(-2.78f, 878.32f);
            var classic = new List<StreetGraph.Piece>();
            var regional = new List<StreetGraph.Piece>();

            foreach (Vector2 heading in new[] { Vector2.up, Vector2.down, Vector2.left, Vector2.right })
            {
                expect(reference.Find(from, heading, to, classic) &&
                    atlas.Find(from, heading, to, regional) && Math.Abs(Cost(classic) - Cost(regional)) < .04,
                    "Stop on a restricted section without taking its banned exit");
            }
        }

        static void CheckParkingApproaches(
            RouteAtlas atlas,
            StreetGraph reference,
            Action<bool, string> expect,
            Action<string> note)
        {
            var map = new ParkingSpaces();
            var classic = new List<StreetGraph.Piece>();
            var regional = new List<StreetGraph.Piece>();
            int routed = 0;
            int mismatch = 0;
            int wrongSide = 0;

            foreach (var start in Departure.All)
            {
                var heading = Plan.Forward(start.Heading);

                foreach (var bay in map.Spaces)
                {
                    if (bay.lot == 0 || bay.reserved)
                    {
                        continue;
                    }

                    bool local = reference.Find(start.Position, heading, bay.Point, classic, bay.Axis);
                    bool found = atlas.Find(start.Position, heading, bay.Point, regional, bay.Axis);

                    if (!local || !found || Math.Abs(Cost(classic) - Cost(regional)) >= .04)
                    {
                        mismatch++;

                        continue;
                    }

                    var final = regional[^1];
                    var side = Vector2.Dot(bay.Point - final.end, Plan.Right(final.direction));

                    routed++;

                    if (side < .9f || side > 6.6f || Vector2.Dot(final.direction, bay.Axis) < .97f)
                    {
                        wrongSide++;
                    }
                }
            }

            note($"Parking routes {routed}, mismatches {mismatch}, wrong side {wrongSide}");
            expect(mismatch == 0 && routed == Departure.All.Length * 59, "Route to every ordinary public bay");
            expect(wrongSide == 0, "Finish beside the selected parking bay on the approaching driver's right");
        }

        static void CheckDepartures(RouteAtlas atlas, Action<bool, string> expect, Action<string> note)
        {
            var ground = new Ground();
            var plan = new DrivePlan(ground, atlas);
            int trips = 0;

            for (int start = 0; start < Departure.All.Length; start++)
            {
                plan.Open(start, TrafficDensity.Normal, 71);

                for (int stop = 0; stop < Departure.All.Length; stop++)
                {
                    if (stop == start)
                    {
                        continue;
                    }

                    var goal = Departure.All[stop].Position;
                    bool found = plan.Pin(goal);

                    expect(found && plan.Target?.Point == goal && plan.Nav.Guide.Active &&
                        plan.Nav.Remaining > 10, $"Cross-town trip {start} to {stop}");
                    trips += found ? 1 : 0;
                }
            }

            plan.Open(4, TrafficDensity.Busy, 4521);

            var street = new Vector2(-845, 1861);

            expect(!plan.Target.HasValue && plan.Pin(street), "Fresh departure with an optional pin");
            expect(plan.Choose(6) && plan.Target?.Point == street &&
                plan.Nav.Guide.Destination == "선릉로112길", "Changing departure retains a valid road");

            float saved = plan.Nav.Remaining;

            expect(!plan.Pin(new Vector2(9000, 9000)) && plan.Nav.Remaining == saved &&
                plan.Target?.Point == street, "Invalid click retains prior route");

            expect(plan.Nav.DisplayStreet == "도곡로57길" && plan.Nav.Road == "도곡로",
                "Cabin navigation names the imminent turn on a minor street");

            plan.Clear();

            expect(plan.Nav.DisplayStreet == "도곡로", "Cancelling navigation restores the current road name");
            expect(!plan.Nav.Guide.Active && !plan.Target.HasValue, "Open-ended drive after clearing a pin");
            foreach (var lot in ground.Parking.Lots)
            {
                int count = plan.Parking.Available(lot, plan.Car, out var chosen);

                expect(count > 0 && chosen.facility == lot && !chosen.reserved &&
                    !plan.Parking.Occupied(chosen, out _), $"Find a free ordinary bay at {lot.name}");
                expect(plan.Pin(new RouteTarget(chosen)) && plan.Nav.Guide.Target.Bay == chosen &&
                    plan.Choose(1) && plan.Nav.Guide.Target.Bay == chosen,
                    "Keep the same bay after changing departure");

                var guide = plan.Nav.Guide;
                int before = guide.Searches;
                var detour = Departure.All[5];

                plan.Car.Place(detour.Position, detour.Heading, true);
                guide.Update(plan.Car);

                var approach = (guide.Path[^1] - guide.Path[^2]).normalized;

                expect(guide.Searches > before && guide.Target.Bay == chosen &&
                    Vector2.Dot(approach, chosen.Axis) >= .97f, $"Preserve arrival direction at {lot.name}");
                plan.Clear();
            }

            note($"Planned trips {trips} between {Departure.All.Length} departures");
        }

        static void CheckLongSegments(Action<bool, string> expect)
        {
            const string file = "Artifacts/route-bounds.sdn";
            var points = new List<MapPoint>();
            var arcs = new List<DistrictNetwork.Arc>();

            void Loop(int x, int extent)
            {
                int first = points.Count;

                points.Add(new MapPoint { x = x, z = 100 });
                points.Add(new MapPoint { x = x, z = 210 });
                points.Add(new MapPoint { x = x, z = extent });
                points.Add(new MapPoint { x = x + 85, z = extent });
                points.Add(new MapPoint { x = x + 85, z = 100 });

                for (int i = 0; i < 5; i++)
                {
                    int next = first + (i + 1) % 5;

                    arcs.Add(new DistrictNetwork.Arc { road = 0, a = first + i, b = next, next = new[] { next } });
                }
            }

            Loop(71, 3730);

            for (int i = -3; i <= 3; i++)
            {
                if (i != 0)
                {
                    Loop(71 + i * RouteAtlas.Width, 410);
                }
            }

            var source = new DistrictNetwork
            {
                points = points.ToArray(),
                arcs = arcs.ToArray(),
                roads = new[] { new DistrictNetwork.Way { name = "테스트", major = true } },
            };
            var path = new List<StreetGraph.Piece>();

            RouteBake.Write(source, file);

            using var atlas = RouteAtlas.Open(file);
            var from = new Vector2(71, 141);

            bool local = atlas.Find(from, Vector2.up, new Vector2(70, 196), path);

            expect(local && path.Count == 1 && atlas.Loads <= 2,
                $"A single long link must not widen every local lookup ({atlas.Loads} reads)");

            bool distant = atlas.Find(from, Vector2.up, new Vector2(86, 3660), path);

            expect(distant && path.Count == 2 && path[^1].end == new Vector2(71, 3660),
                "Snap at the far end of a link whose owner is three sectors away");
        }

        static void CheckCorruption(Action<bool, string> expect)
        {
            string file = "Artifacts/invalid-routes.tmp";
            var bytes = File.ReadAllBytes(RouteBake.Output);
            bool detected = false;

            bytes[^1] ^= 1;
            File.WriteAllBytes(file, bytes);

            try
            {
                using var invalid = RouteAtlas.Open(file);
            }
            catch (InvalidDataException)
            {
                detected = true;
            }

            expect(detected, "Detect a damaged regional index before starting a trip");
        }

        internal static void Run(Action<bool, string> expect, Action<string> note, int count = 256)
        {
            var network = DistrictNetwork.Load();
            var random = new System.Random(1215);
            var reference = new StreetGraph(network);
            var expected = new List<StreetGraph.Piece>();
            var actual = new List<StreetGraph.Piece>();
            int changed = 0;
            int cuts = 0;
            int trips = 0;
            int altered = 0;
            int nearby = 0;
            int peak = 0;
            int maximum = 0;
            var elapsed = new long[count];

            RouteBake.Write(network);

            using var atlas = RouteAtlas.Open(RouteBake.Output);

            expect(atlas.Resident == 0 && atlas.Count > 20, "Read the route index before any detail pages");
            expect(atlas.Portals < network.arcs.Length / 4, "A minority of arcs connect sectors");
            expect(!atlas.Find(new Vector2(-8000, 0), Vector2.right, Vector2.zero, actual), "Reject an off-map origin");

            for (int i = 0; i < count; i++)
            {
                Vector2 start = Pick(network, random, out var direction);
                Vector2 finish = Pick(network, random, out _);
                bool found = reference.Find(start, direction, finish, expected);
                int loads = atlas.Loads;
                long t = Stopwatch.GetTimestamp();
                bool routed = atlas.Find(start, direction, finish, actual);

                elapsed[i] = Stopwatch.GetTimestamp() - t;
                maximum = Math.Max(maximum, atlas.Loads - loads);
                peak = Math.Max(peak, atlas.Resident);

                if (found != routed)
                {
                    changed++;

                    continue;
                }

                if (!routed)
                {
                    if (Vector2.Distance(start, finish) < 5.01f)
                    {
                        nearby++;
                    }

                    continue;
                }

                trips++;
                cuts += atlas.LastShortcuts;

                double originalCost = Cost(expected);
                double queryCost = Cost(actual);

                if (Math.Abs(originalCost - queryCost) > .04 ||
                    (expected[0].start - actual[0].start).sqrMagnitude > .01f ||
                    (expected[^1].end - actual[^1].end).sqrMagnitude > .01f)
                {
                    if (++changed <= 4)
                    {
                        note($"Route mismatch {i} {start} to {finish}, {originalCost:F3} vs {queryCost:F3}");
                    }
                }

                for (int j = 1; j < actual.Count; j++)
                {
                    if (Vector2.Distance(actual[j - 1].end, actual[j].start) > .02f)
                    {
                        altered++;
                    }
                }
            }

            Array.Sort(elapsed);

            double scale = 1000d / Stopwatch.Frequency;
            double p95 = elapsed[count * 95 / 100] * scale;

            note($"Navigator {atlas.Count} sectors, {atlas.Portals}/{network.arcs.Length} portals, " +
                $"{trips}/{count} trips, {nearby} too close, {cuts} shortcuts, {changed} different, {altered} seams, " +
                $"{peak} resident, {maximum} reads peak, {atlas.Loads} total, {p95:F3}ms p95");

            expect(trips + nearby == count, "A distant point on the graph must be reachable");
            expect(trips >= count * .97 && cuts > trips, "Exercise routes across multiple sectors");
            expect(changed == 0 && altered == 0, "Regional search preserves turn costs, direction and continuity");
            expect(peak <= 8 && maximum < atlas.Count, "A long trip must not open the entire district");

            CheckContext(atlas, reference, expect);
            CheckDepartures(atlas, expect, note);
            CheckParkingApproaches(atlas, reference, expect, note);
            CheckCorruption(expect);
            CheckLongSegments(expect);
        }
    }
}
