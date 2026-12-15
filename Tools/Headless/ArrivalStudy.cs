using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace SeoulDrive
{
    // Measure the first frame of actual free driving and the next six
    // seconds with the brake held. These are geometric windows in the
    // driver's frame. They do not simulate visibility or occlusion.
    internal static class ArrivalStudy
    {
        const int Waves = 24;
        const string Header =
            "place,hour,seed,clock,light,nearestGap,ahead,same,slow,rear,deferred,overlap," +
            "rearAfter,queuedAfter,followingAfter,result,kph";

        struct Window
        {
            public int ahead;
            public int same;
            public int slow;
            public int rear;
            public int queued;
            public int following;
        }

        static Window Sample(Practice run)
        {
            Vehicle user = run.User;
            var frame = new Window();

            foreach (TrafficCar car in run.Traffic.Cars)
            {
                if (!car.visible)
                {
                    continue;
                }

                Vector2 delta = car.pos - user.Position;
                float along = Vector2.Dot(delta, user.Forward);
                float across = Math.Abs(Vector2.Dot(delta, user.Right));
                bool sameDirection = Vector2.Dot(car.direction, user.Forward) > .75f;

                if (across < 14 && along > 0 && along <= 145)
                {
                    frame.ahead++;

                    if (sameDirection)
                    {
                        frame.same++;

                        if (car.speed < 1.3f)
                        {
                            frame.slow++;
                        }
                    }
                }

                if (across < 8 && along < -2 && along > -44)
                {
                    frame.rear++;

                    if (car.speed < 1)
                    {
                        frame.queued++;

                        if (sameDirection && across < 1.9f)
                        {
                            frame.following++;
                        }
                    }
                }
            }

            return frame;
        }

        static (string record, bool ok) Run(Practice run, int index)
        {
            int home = index % Departure.All.Length;
            int slot = index / Departure.All.Length;
            int wave = slot / 3;
            int seed = 51163 + wave * 239 + home * 131;
            var density = (TrafficDensity)(slot % 3);

            run.StartRecorded(Route.Free, density, home, seed);

            string place = Departure.All[home].Title;
            int hour = Commute.Hour(density);
            var light = run.Next?.At(run.Clock);
            var first = Sample(run);
            int deferred = run.Traffic.DeferredAtStart;
            bool overlap = run.Traffic.Contact(run.User) != null;
            float gap = float.IsFinite(run.Following) ? run.Following : -1;
            float time = run.Clock;
            var pedals = new Controls { brake = 1 };

            for (int i = 0; i < 720 && !run.Done; i++)
            {
                run.Step(pedals, 900);
            }

            var last = Sample(run);
            string start = FormattableString.Invariant($"{place},{hour},{seed},{time:F1},{light},{gap:F2}");
            string rear = FormattableString.Invariant($"{last.rear},{last.queued},{last.following},{run.Result},{run.User.Kph:F2}");
            string csv = $"{start},{first.ahead},{first.same},{first.slow},{first.rear},{deferred},{overlap},{rear}";

            return (csv, !overlap && !run.Done && run.User.Kph < .1f);
        }

        internal static void Measure(int start, int count)
        {
            int size = Departure.All.Length * 3 * Waves;
            int end = count == 0 ? size : start + count;

            if (start < 0 || start >= end || end > size)
            {
                throw new ArgumentOutOfRangeException(nameof(start), $"Use a subset of {size} free starts");
            }

            int workers = Math.Min(6, end - start);
            var results = new (string record, bool ok)[end - start];
            var settings = new ParallelOptions { MaxDegreeOfParallelism = workers };

            Parallel.For(0, workers, settings, worker =>
            {
                var ground = new Ground();
                var run = new Practice(ground, new Junctions(ground.Road), 1208);

                for (int i = worker; i < results.Length; i += workers)
                {
                    results[i] = Run(run, start + i);
                }
            });

            Directory.CreateDirectory("Artifacts");

            string path = Path.Combine("Artifacts", $"arrivals-{start}-{end}.csv");
            int failures = 0;

            using var writer = new StreamWriter(path);

            writer.WriteLine(Header);

            foreach (var row in results)
            {
                writer.WriteLine(row.record);

                if (!row.ok)
                {
                    failures++;
                }
            }

            Console.WriteLine($"{results.Length} starts tested, {failures} flagged. See {path}");

            if (failures != 0)
            {
                throw new InvalidOperationException("Review the flagged free starts");
            }
        }
    }
}
