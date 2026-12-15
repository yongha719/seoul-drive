using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class TrafficSweep
    {
        internal enum Group
        {
            Sample, Signals, Departures, All,
        }

        internal readonly struct Trial
        {
            internal readonly int seed;
            internal readonly TrafficDensity density;
            internal readonly int departure;

            internal Trial(int seed, TrafficDensity density, int departure = -1)
            {
                this.seed = seed;
                this.density = density;
                this.departure = departure;
            }

            internal string Name => $"{(departure < 0 ? "traffic" : "departure")}-{density}-{seed}";
        }

        const int Workers = 5;
        const string Header = "seed,density,departure,cars,signals,red,left,right,afterStop,busStops," +
            "contacts,pedestrians,kerbs,longestSeconds,blocked,wrongLane,spillbacks,earlyMerges,pickups," +
            "waiting,departures,alleyJoins,bypasses,yields,dropoffs,rankWaits,userHit,passed";

        internal static List<Trial> Cases(Group group)
        {
            var result = new List<Trial>();
            var densities = new[] { TrafficDensity.Normal, TrafficDensity.Light, TrafficDensity.Busy };

            if (group == Group.Sample)
            {
                result.Add(new Trial(3157, TrafficDensity.Normal));
                result.Add(new Trial(6206, TrafficDensity.Busy));
                result.Add(new Trial(6411, TrafficDensity.Busy));
                result.Add(new Trial(5509, TrafficDensity.Busy));
                result.Add(new Trial(5550, TrafficDensity.Light));
                result.Add(new Trial(34781 + 3 * 31 + 53, TrafficDensity.Light, 3));

                return result;
            }

            if (group == Group.Signals || group == Group.All)
            {
                for (int day = 0; day < 40; day++)
                {
                    foreach (var density in densities)
                    {
                        result.Add(new Trial(5017 + 41 * day, density));
                    }
                }
            }

            if (group == Group.Departures || group == Group.All)
            {
                // Group a complete set of time profiles by departure. Adding
                // a new start preserves all existing indices and seeds.
                for (int place = 0; place < Departure.All.Length; place++)
                {
                    for (int wave = 0; wave < 8; wave++)
                    {
                        foreach (var density in densities)
                        {
                            int seed = 34781 + wave * 211 + place * 31 + (int)density * 53;

                            result.Add(new Trial(seed, density, place));
                        }
                    }
                }
            }

            return result;
        }

        internal static void Run(Group group, string runtime, int start = 0, int count = 0)
        {
            var cases = Cases(group);
            int end = count == 0 ? cases.Count : start + count;

            if (start < 0 || start >= end || end > cases.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(start), $"Use a subset of {cases.Count} cases");
            }

            string folder = Path.Combine("Artifacts", "Sweeps", $"{runtime}-{group}-{start}-{end}");
            int failed = 0;

            Directory.CreateDirectory(folder);

            using var report = new StreamWriter(Path.Combine(folder, "report.csv"));

            report.WriteLine(Header);

            for (int first = start; first < end; first += Workers)
            {
                int length = Math.Min(end - first, Workers);
                var checks = new TrafficAudit[length];
                var results = new (bool ok, string csv)[length];

                // Unity resources must be read on the main thread. After
                // construction each test owns its map, clock, RNG and drivers.
                for (int i = 0; i < length; i++)
                {
                    Trial trial = cases[first + i];

                    checks[i] = new TrafficAudit(trial.seed, trial.density);
                }

                Parallel.For(0, length, i =>
                {
                    results[i] = checks[i].RunCase(cases[first + i].departure, folder);
                });

                for (int i = 0; i < length; i++)
                {
                    var result = results[i];

                    report.WriteLine(result.csv);

                    if (!result.ok)
                    {
                        Debug.Log($"Seoul Drive inspect {cases[first + i].Name}");
                        failed++;
                    }
                }

                report.Flush();
                Debug.Log($"Seoul Drive sweep {first + length - start}/{end - start}, {failed} flagged");
            }

            Debug.Log($"Seoul Drive sweep {folder}/report.csv");

            if (failed > 0)
            {
                throw new InvalidOperationException($"Review {failed} traffic records in {folder}");
            }
        }
    }
}
