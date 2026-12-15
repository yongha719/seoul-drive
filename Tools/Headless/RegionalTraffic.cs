using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace SeoulDrive
{
    // This is a scalability and conservation test. Trips follow regional
    // routes. The departures, speeds and delays are controlled test loads.
    internal sealed class RegionalTraffic
    {
        const int Width = 2048;
        const int WavePeriod = 6000;

        readonly record struct Boundary(int East, int North, int Direction);
        readonly record struct Section(int lane, int milliseconds);
        readonly record struct Visit(int driver, int leg);
        readonly record struct Request(Visit visit, double due);

        readonly Dictionary<Boundary, int> gates = new Dictionary<Boundary, int>();
        readonly List<Section[]> routes = new List<Section[]>();
        readonly List<int> spacing = new List<int>();

        int Entrance(ProjectedPoint point, int direction, bool major)
        {
            var key = new Boundary(
                (int)Math.Round(point.East),
                (int)Math.Round(point.North),
                direction);

            if (!gates.TryGetValue(key, out int lane))
            {
                lane = gates.Count;
                gates.Add(key, lane);
                spacing.Add(major ? 760 : 1600);
            }

            return lane;
        }

        // Split at projected grid lines even if an individual source
        // segment spans more than a district. Only charge its length once.
        static void GridCuts(double start, double end, List<double> cuts)
        {
            if (start == end)
            {
                return;
            }

            double left = Math.Min(start, end);
            double right = Math.Max(start, end);
            double first = Width * (1 + Math.Floor(left / Width));

            for (double line = first; line < right; line += Width)
            {
                cuts.Add((line - start) / (end - start));
            }
        }

        void BuildRoute(DistrictFrame frame, List<StreetGraph.Piece> path)
        {
            var legs = new List<Section>();
            var cuts = new List<double>();
            double seconds = 0;

            foreach (var piece in path)
            {
                var a = frame.Project(piece.start);
                var b = frame.Project(piece.end);
                double dx = b.East - a.East;
                double dy = b.North - a.North;
                double duration = piece.length / (piece.major ? 12.0 : 6.0);
                double start = 0;

                cuts.Clear();
                GridCuts(a.East, b.East, cuts);
                GridCuts(a.North, b.North, cuts);
                cuts.Sort();

                foreach (double t in cuts)
                {
                    if (t - start < 1e-9)
                    {
                        continue;
                    }

                    seconds += (t - start) * duration;

                    var end = new ProjectedPoint(a.East + dx * t, a.North + dy * t);
                    int direction = Math.Abs(dx) > Math.Abs(dy) ? Math.Sign(dx) : Math.Sign(dy) * 2;
                    int lane = Entrance(end, direction, piece.major);

                    legs.Add(new Section(lane, Math.Max(1, (int)Math.Round(1000 * seconds))));
                    seconds = 0;
                    start = t;
                }

                seconds += (1 - start) * duration;
            }

            int terminal = Entrance(frame.Project(path[^1].end), 0, true);

            legs.Add(new Section(terminal, Math.Max(1, (int)Math.Round(1000 * seconds))));
            routes.Add(legs.ToArray());
        }

        Section[] PathFor(int driver) => routes[driver % routes.Count];

        double First(int driver)
        {
            int wave = driver / routes.Count;
            int phase = driver % routes.Count * 977 % WavePeriod;

            return wave * WavePeriod + phase + PathFor(driver)[0].milliseconds;
        }

        static double Green(int lane, double at)
        {
            // Force the front of some queues to wait at a closed exit,
            // leaving other routes free to progress during the same time.
            const int period = 91000;
            double position = (at + 751 * lane) % period;

            return lane % 5 == 0 && position < 18000 ? at + 18000 - position : at;
        }

        // Independent reference. Process requests in order of earliest
        // arrival, then reserve a future service time on the receiving link.
        // The game instead processes actual releases and holds blocked heads.
        long[] Reference(int count)
        {
            var queue = new PriorityQueue<Request, (double, double, int, int)>(count);
            var open = new double[gates.Count];
            var history = new long[count];

            for (int i = 0; i < count; i++)
            {
                var request = new Request(new Visit(i, 0), First(i));

                queue.Enqueue(request, (request.due, -1, -1, i));
            }

            while (queue.TryDequeue(out var request, out _))
            {
                var visit = request.visit;
                int id = visit.driver;
                var path = PathFor(id);
                int lane = path[visit.leg].lane;
                double at = Green(lane, Math.Max(request.due, open[lane]));

                open[lane] = at + spacing[lane];
                history[id] = Stamp(history[id], lane, at);

                int next = visit.leg + 1;

                if (next < path.Length)
                {
                    var later = new Request(new Visit(id, next), at + path[next].milliseconds);

                    queue.Enqueue(later, (later.due, at, lane, id));
                }
            }

            return history;
        }

        static long Stamp(long history, int lane, double at)
        {
            return unchecked((history * 1000003 + lane) * 1000033 + (long)at);
        }

        void Measure(int waves, StreamWriter file)
        {
            int count = waves * routes.Count;
            var expected = Reference(count);
            var history = new long[count];
            var watch = new Stopwatch();
            int completed = 0;
            int transfers = 0;
            int holds = 0;
            int peak = 0;
            long memory = GC.GetTotalMemory(true);

            watch.Start();

            var calendar = new FlowCalendar<Visit>();
            var lines = new FlowCalendar<Visit>.Line[gates.Count];

            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = calendar.AddLine();
            }

            for (int driver = 0; driver < count; driver++)
            {
                var leg = PathFor(driver)[0];
                var lane = lines[leg.lane];

                calendar.Schedule(lane, new Visit(driver, 0), First(driver), 0);
            }

            watch.Stop();

            int initial = calendar.Active;
            double setup = watch.Elapsed.TotalMilliseconds;
            long retained = GC.GetTotalMemory(true) - memory;
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            double last = 0;

            watch.Restart();

            while (calendar.Pending > 0)
            {
                double now = calendar.Next;

                if (now < last || !calendar.Ready(now, out var entry))
                {
                    throw new InvalidDataException("Calendar time reversed or an arrival was lost");
                }

                last = now;

                var visit = entry.driver;
                int id = visit.driver;
                var path = PathFor(id);
                int lane = path[visit.leg].lane;
                double opens = Green(lane, now);

                if (opens > now)
                {
                    calendar.Hold(opens);
                    holds++;

                    continue;
                }

                history[id] = Stamp(history[id], lane, now);
                calendar.Release(now + spacing[lane]);
                transfers++;

                int next = visit.leg + 1;

                if (next < path.Length)
                {
                    var approaching = path[next];
                    double due = now + approaching.milliseconds;

                    calendar.Schedule(lines[approaching.lane], new Visit(id, next), due, 0);
                }
                else
                {
                    completed++;
                }

                peak = Math.Max(calendar.Active, peak);

                if (calendar.Pending + completed != count || calendar.Active > gates.Count)
                {
                    throw new InvalidDataException("Number of journeys changed during handoff");
                }
            }

            watch.Stop();

            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            int errors = 0;

            for (int i = 0; i < history.Length; i++)
            {
                if (history[i] != expected[i])
                {
                    errors++;
                }
            }

            double elapsed = watch.Elapsed.TotalMilliseconds;
            string row = $"{routes.Count},{gates.Count},{count},{initial},{peak},{transfers},{holds}," +
                $"{completed},{errors},{setup:F2},{elapsed:F2},{retained},{bytes},{last / 1000:F2}";

            Console.WriteLine(row);
            file.WriteLine(row);
            file.Flush();

            if (errors > 0 || calendar.Active != 0 || completed != count || holds == 0)
            {
                throw new InvalidDataException($"Failed handoffs, {errors} differing histories");
            }
        }

        internal static void Run()
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

            var study = new RegionalTraffic();

            RegionalStudy.ReadTrafficPaths(study.BuildRoute);

            using var file = new StreamWriter("Artifacts/Metro/traffic.csv");

            file.WriteLine("routes,gates,journeys,initialActive,peakActive,transfers,holds,completed," +
                "differences,setupMs,processingMs,initialManaged,allocated,simulatedSeconds");

            foreach (int waves in new[] { 1, 10, 100, 1000 })
            {
                study.Measure(waves, file);
            }
        }
    }
}
