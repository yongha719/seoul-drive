using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using SeoulDrive.EditorTools;
using UnityEngine;

namespace SeoulDrive
{
    // This test never copies the large graph to the player. Both searches
    // use the classes linked directly from the Unity project.
    internal static class RegionalStudy
    {
        const string Folder = "Artifacts/Metro/";
        const string Atlas = Folder + "Metro.sdn";
        const string Baseline = Folder + "reference.json";

        sealed class Station
        {
            public string name;
            public float x;
            public float z;

            internal Vector2 Position => new Vector2(x, z);
        }

        sealed class RoadPoint
        {
            public string station;
            public string road;
            public float x;
            public float y;
            public float headingX;
            public float headingY;
            public float offset;

            internal Vector2 Position => new Vector2(x, y);
            internal Vector2 Heading => new Vector2(headingX, headingY);
        }

        sealed class Trip
        {
            public RoadPoint origin;
            public RoadPoint goal;
            public double cost;
            public double distance;
            public double milliseconds;
        }

        static RoadPoint Snap(Station station, DistrictNetwork graph)
        {
            Vector2 here = station.Position;
            var result = new RoadPoint { station = station.name, offset = 900 };

            // Pick a nearby major road (including connector and fallback
            // labels) and the heading of one of its real directed segments.
            foreach (var arc in graph.arcs)
            {
                var road = graph.roads[arc.road];

                if (!road.major || !road.name.EndsWith("로", StringComparison.Ordinal))
                {
                    continue;
                }

                Vector2 a = graph.points[arc.a].Position;

                if ((here - a).sqrMagnitude > 1000000)
                {
                    continue;
                }

                Vector2 b = graph.points[arc.b].Position;
                Vector2 middle = (a + b) * .5f;
                float distance = Vector2.Distance(here, middle);

                if (distance >= result.offset || (b - a).sqrMagnitude < 64)
                {
                    continue;
                }

                Vector2 direction = (b - a).normalized;

                result.road = road.name;
                result.x = middle.x;
                result.y = middle.y;
                result.headingX = direction.x;
                result.headingY = direction.y;
                result.offset = distance;
            }

            if (result.road == null)
            {
                throw new InvalidOperationException($"No arterial near {station.name}");
            }

            Console.WriteLine($"{result.station} {result.road} offset {result.offset:F0} m");

            return result;
        }

        static (double length, double cost) Score(Trip trip, List<StreetGraph.Piece> path)
        {
            if (path.Count == 0 ||
                Vector2.Distance(trip.origin.Position, path[0].start) > .02f ||
                Vector2.Distance(trip.goal.Position, path[^1].end) > .02f)
            {
                throw new InvalidDataException($"Wrong endpoint {trip.origin.station} to {trip.goal.station}");
            }

            double length = 0;
            double cost = 0;

            for (int i = 0; i < path.Count; i++)
            {
                var piece = path[i];

                length += piece.length;
                cost += piece.length * (piece.major ? 1 : 1.37);

                if (i == 0)
                {
                    continue;
                }

                var last = path[i - 1];

                if (Vector2.Distance(last.end, piece.start) > .02f)
                {
                    throw new InvalidDataException($"Broken seam at segment {i}");
                }

                if (Vector2.Dot(last.direction, piece.direction) < .72f)
                {
                    cost += Vector2.Dot(Plan.Right(last.direction), piece.direction) > 0 ? 22 : 51;
                }
            }

            return (length, cost);
        }

        internal static void Bake()
        {
            var watch = Stopwatch.StartNew();
            var network = JsonUtility.FromJson<DistrictNetwork>(File.ReadAllText(Folder + "Metro.json"));
            var stops = JsonUtility.FromJson<Station[]>(File.ReadAllText(Folder + "stops.json"));

            Console.WriteLine($"{network.points.Length} points, {network.arcs.Length} directed arcs");
            RouteBake.Write(network, Atlas);
            Console.WriteLine($"Read and bake {watch.Elapsed.TotalSeconds:F1}s, {new FileInfo(Atlas).Length} bytes");
            watch.Restart();

            var markers = Array.ConvertAll(stops, item => Snap(item, network));
            var direct = new StreetGraph(network);
            var path = new List<StreetGraph.Piece>();
            var trips = new List<Trip>();

            foreach (var from in markers)
            {
                foreach (var to in markers)
                {
                    if (from == to)
                    {
                        continue;
                    }

                    long start = Stopwatch.GetTimestamp();
                    bool found = direct.Find(from.Position, from.Heading, to.Position, path);
                    var sample = new Trip
                    {
                        origin = from,
                        goal = to,
                        milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                    };

                    if (!found)
                    {
                        throw new InvalidDataException($"No route {from.station} to {to.station}");
                    }

                    (sample.distance, sample.cost) = Score(sample, path);
                    trips.Add(sample);
                }

                Console.WriteLine($"Reference complete through {from.station}, {watch.Elapsed.TotalSeconds:F1}s");
            }

            var options = new JsonSerializerOptions { IncludeFields = true };

            File.WriteAllText(Baseline, JsonSerializer.Serialize(trips, options));
        }

        internal static void ReadTrafficPaths(Action<DistrictFrame, List<StreetGraph.Piece>> include)
        {
            var trips = JsonUtility.FromJson<Trip[]>(File.ReadAllText(Baseline));
            var path = new List<StreetGraph.Piece>();

            using var atlas = RouteAtlas.Open(Atlas);

            foreach (var trip in trips)
            {
                var origin = trip.origin;

                if (!atlas.Find(origin.Position, origin.Heading, trip.goal.Position, path))
                {
                    throw new InvalidDataException($"No connection from {origin.station}");
                }

                var (distance, cost) = Score(trip, path);

                if (Math.Abs(cost - trip.cost) > .1 || distance <= 0)
                {
                    throw new InvalidDataException($"Check the route to {trip.goal.station} before testing traffic");
                }

                include(atlas.Frame, path);
            }
        }

        internal static void Measure(int first, int count)
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

            var trips = JsonUtility.FromJson<Trip[]>(File.ReadAllText(Baseline));
            int end = count > 0 ? first + count : trips.Length;

            if (end > trips.Length || end <= first)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }

            long before = GC.GetTotalMemory(true);
            var watch = Stopwatch.StartNew();

            using var atlas = RouteAtlas.Open(Atlas);

            watch.Stop();

            long retained = GC.GetTotalMemory(true) - before;
            double boot = watch.Elapsed.TotalMilliseconds;

            Console.WriteLine($"Opened in {boot:F2} ms, {retained} managed bytes, {atlas.Count} sectors, " +
                $"{atlas.Portals} entries, {atlas.Resident} resident");

            var path = new List<StreetGraph.Piece>();
            var times = new List<double>();
            var volumes = new List<long>();
            int errors = 0;
            int peakReads = 0;
            string tag = first == 0 && end == trips.Length ? "report" : $"report-{first}-{end}";

            using var log = new StreamWriter(Folder + tag + ".csv");

            log.WriteLine("start,end,startStreet,endStreet,metres,referenceMetres,costDelta,arcs,reads," +
                "resident,shortcuts,managedBytes,ms,referenceMs");

            for (int i = first; i < end; i++)
            {
                var trip = trips[i];
                var origin = trip.origin;
                var goal = trip.goal;
                int loaded = atlas.Loads;
                long startBytes = GC.GetAllocatedBytesForCurrentThread();

                watch.Restart();

                bool found = atlas.Find(origin.Position, origin.Heading, goal.Position, path);

                watch.Stop();

                long bytes = GC.GetAllocatedBytesForCurrentThread() - startBytes;
                int reads = atlas.Loads - loaded;
                double ms = watch.Elapsed.TotalMilliseconds;

                if (!found || atlas.Resident > 8)
                {
                    throw new InvalidDataException($"Route or cache failed {origin.station} to {goal.station}");
                }

                var (distance, cost) = Score(trip, path);
                double error = cost - trip.cost;

                if (Math.Abs(error) > .10)
                {
                    errors++;
                }

                peakReads = Math.Max(peakReads, reads);
                times.Add(ms);
                volumes.Add(bytes);
                log.WriteLine($"{origin.station},{goal.station},{origin.road},{goal.road}," +
                    $"{distance:F2},{trip.distance:F2},{error:F4},{path.Count},{reads}," +
                    $"{atlas.Resident},{atlas.LastShortcuts},{bytes},{ms:F3},{trip.milliseconds:F3}");
            }

            times.Sort();
            volumes.Sort();

            int p95 = (int)Math.Ceiling(.95 * times.Count) - 1;

            Console.WriteLine($"{times.Count} trips, {errors} differences, {atlas.Loads} reads, max {peakReads}, " +
                $"median {times[times.Count / 2]:F3} ms, p95 {times[p95]:F3} ms and {volumes[p95]} bytes");

            if (errors > 0)
            {
                throw new InvalidDataException("Route costs do not agree with the reference network");
            }
        }
    }
}
