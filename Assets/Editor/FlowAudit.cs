using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    // D-42, 37.505483 N 127.052134 E projected into our local road coordinates.
    // Sample the same section in both directions and keep stopped time in speed estimates.
    public static class FlowAudit
    {
        const float Detector = 2317.3834f;
        const int Warmup = 150;
        const int Hz = 120;
        static readonly float[] Boundaries = { -5, 321, 875, 1430, 2019, 2741 };

        sealed class Passages
        {
            internal readonly int[] Started = new int[10];
            internal readonly int[] Finished = new int[10];
            internal readonly double[] Seconds = new double[10];

            readonly int[] track;
            readonly float[] entered;
            internal int Pending { get; private set; }

            internal Passages(int count)
            {
                track = new int[count];
                entered = new float[count];
            }

            void Forget(int car)
            {
                if (track[car] != 0)
                {
                    track[car] = 0;
                    Pending--;
                }
            }

            internal void Sample(int car, int sign, float old, float z, float now, bool recording)
            {
                if (sign == 0 || Mathf.Abs(z - old) >= 10)
                {
                    Forget(car);

                    return;
                }

                if (z == old || !recording && track[car] == 0)
                {
                    return;
                }

                for (int i = 0; i < Boundaries.Length; i++)
                {
                    float line = Boundaries[i];

                    if (sign * (old - line) >= 0 || sign * (z - line) < 0)
                    {
                        continue;
                    }

                    int end = sign > 0 ? i - 1 : 5 + i;
                    int start = end + sign;
                    float at = now - .2f * (z - line) / (z - old);

                    if (track[car] != 0 && track[car] == end + 1)
                    {
                        Finished[end]++;
                        Seconds[end] += at - entered[car];
                    }

                    Forget(car);

                    if (recording && (sign > 0 ? i < 5 : i > 0))
                    {
                        track[car] = start + 1;
                        entered[car] = at;
                        Started[start]++;
                        Pending++;
                    }

                    return;
                }
            }

            internal void Append(StringBuilder table, TrafficDensity density, int seed, int seconds)
            {
                for (int slot = 0; slot < 10; slot++)
                {
                    string direction = slot < 5 ? "east" : "west";
                    int count = Finished[slot];
                    double kph = count > 0
                        ? 3.6 * (Boundaries[slot % 5 + 1] - Boundaries[slot % 5]) * count / Seconds[slot]
                        : 0;

                    table.AppendLine(FormattableString.Invariant(
                        $"{density},{seed},{direction},{seconds},{slot % 5},{Started[slot]},{count},{Seconds[slot]:F3},{kph:F3}"));
                }
            }
        }

        internal static void TestTiming(Action<bool, string> expect)
        {
            var times = new Passages(4);

            times.Sample(0, 1, -6, -4, 3, true);
            times.Sample(1, -1, 324, 320, 8, true);
            times.Sample(2, 1, 318, 324, 16, true);
            times.Sample(3, 1, 400, 401, 34, true);
            times.Sample(2, 0, 413, 413, 42, true);
            times.Sample(2, 1, 874, 877, 78, true);
            times.Sample(3, 1, 874, 876, 79, true);
            times.Sample(0, 1, 320, 322, 93, true);
            times.Sample(1, -1, -3, -7, 108, false);

            expect(times.Finished[0] == 1 && Math.Abs(times.Seconds[0] - 90) < .001,
                "Include the entire signal wait between consecutive eastbound crossings");
            expect(times.Finished[5] == 1 && Math.Abs(times.Seconds[5] - 99.95) < .001,
                "Interpolate westbound crossings and follow them after the counting window");
            expect(times.Finished[1] == 0 && times.Started[1] == 2,
                "Discard interrupted or partially observed journeys");
        }

        sealed class Trial
        {
            readonly Traffic traffic;
            readonly Vehicle observer = new Vehicle();
            readonly int seed;
            readonly int seconds;
            readonly float[] previous;
            readonly Passages passages;
            readonly DistrictStudy district;
            readonly int[] direction;
            readonly int[] hits = new int[2];
            readonly int[] stops = new int[10];
            readonly int[] samples = new int[10];
            readonly double[] velocity = new double[10];

            int violent;
            int interventions;
            int samplesTaken;

            public Trial(TrafficDensity density, int seed, int seconds)
            {
                var surface = new Ground();
                var nodes = new Junctions(surface.Road);

                this.seed = seed;
                this.seconds = seconds;
                traffic = new Traffic(surface, nodes, seed, density)
                {
                    Walkers = new FootTraffic(surface, nodes),
                };
                previous = new float[traffic.Cars.Count];
                passages = new Passages(traffic.Cars.Count);
                district = new DistrictStudy(surface.Flows, traffic);
                direction = new int[traffic.Cars.Count];

                observer.Place(new Vector2(37, 2245), 0);
                traffic.Reset(observer, 4);
            }

            public void Run()
            {
                int end = (Warmup + seconds) * Hz;

                // Admit for exactly the same interval as the detector. Follow
                // late entrants for up to two more complete evening cycles.
                for (int tick = 0; tick < end + 340 * Hz; tick++)
                {
                    if (tick >= end && passages.Pending == 0 && district.Pending == 0)
                    {
                        break;
                    }

                    float now = 4 + (float)tick / Hz;

                    traffic.Walkers.UpdateAt(now, observer.Position, traffic.Hazard);
                    traffic.Step(observer, now, Practice.StepSeconds);

                    if (tick % 24 == 0 && tick >= Warmup * Hz)
                    {
                        Observe(now, tick < end);
                    }
                }
            }

            public void TravelTimes(StringBuilder target, StringBuilder area)
            {
                passages.Append(target, traffic.Density, seed, seconds);
                district.Append(area, traffic.Density, seed, seconds);
            }

            void Observe(float now, bool recording)
            {
                for (int i = 0; i < traffic.Cars.Count; i++)
                {
                    TrafficCar car = traffic.Cars[i];
                    district.Observe(i, car, now, recording);

                    int prior = direction[i];
                    int sign = car.lane.axis.y > 0 ? 1 : -1;
                    float old = previous[i];
                    float z = car.pos.y;

                    direction[i] = 0;

                    if (!car.visible || !car.lane.main || car.Bending)
                    {
                        passages.Sample(i, 0, 0, 0, now, false);

                        continue;
                    }

                    bool passengerCar = car.kind != BodyKind.Bus && car.kind != BodyKind.Scooter;

                    if (passengerCar)
                    {
                        passages.Sample(i, prior == sign ? sign : 0, old, z, now, recording);
                    }

                    direction[i] = sign;
                    previous[i] = z;
                    if (!recording)
                    {
                        continue;
                    }

                    int side = sign == 1 ? 0 : 1;

                    if (prior == sign && (old - Detector) * sign < 0 && (z - Detector) * sign >= 0 &&
                        Mathf.Abs(z - old) < 10)
                    {
                        hits[side]++;
                    }

                    if (z < Boundaries[0] || z >= Boundaries[5])
                    {
                        continue;
                    }

                    int link = 0;

                    while (link < 4 && z > Boundaries[link + 1])
                    {
                        link++;
                    }

                    int slot = link + side * 5;

                    samples[slot]++;
                    velocity[slot] += car.speed * 3.6;
                    samplesTaken++;

                    if (car.speed < .35f)
                    {
                        stops[slot]++;
                    }

                    if (car.acceleration < -4 && car.speed > 1)
                    {
                        violent++;
                    }

                    if (car.destination != null && car.Progress > 0 && car.Progress < 1)
                    {
                        interventions++;
                    }
                }
            }

            public string Summary()
            {
                var summary = new StringBuilder();

                for (int side = 0; side < 2; side++)
                {
                    int count = 0;
                    int queued = 0;
                    double sum = 0;
                    var speeds = new List<string>();

                    for (int i = 0; i < 5; i++)
                    {
                        int k = side * 5 + i;

                        count += samples[k];
                        queued += stops[k];
                        sum += velocity[k];

                        if (samples[k] == 0)
                        {
                            throw new InvalidOperationException("An arterial link has no measurements");
                        }

                        speeds.Add((velocity[k] / samples[k]).ToString("F2", CultureInfo.InvariantCulture));
                    }

                    string way = side == 0 ? "east" : "west";
                    float flow = hits[side] * 3600f / seconds;
                    double occupancy = count * .2 / seconds;
                    double mean = sum / count;
                    double stationary = 100.0 * queued / count;
                    double hard = 100.0 * violent / samplesTaken;
                    double shifting = 100.0 * interventions / samplesTaken;

                    summary.AppendLine(FormattableString.Invariant(
                        $"{traffic.Density},{seed},{way},{seconds},{hits[side]},{flow:F1},{occupancy:F2},{mean:F2},{stationary:F2},{hard:F3},{shifting:F3},{string.Join(",", speeds)}"));
                }

                return summary.ToString();
            }
        }

        public static void Run(int seconds, int[] seeds, string report)
        {
            var trials = new List<Trial>();
            var text = new StringBuilder();
            var timings = new StringBuilder();
            var area = new StringBuilder();

            area.AppendLine(DistrictStudy.Headings);

            timings.AppendLine("density,seed,direction,seconds,link,entered,finished,travelSeconds,kph");
            text.AppendLine("density,seed,direction,seconds,hits,hourly,cars,kph,stoppedPercent,hardBrakeBothPercent,mergingBothPercent,gangnam,gukgiwon,yeoksam,centerfield,seolleung");

            foreach (int seed in seeds)
            {
                foreach (var density in new[] { TrafficDensity.Light, TrafficDensity.Normal, TrafficDensity.Busy })
                {
                    trials.Add(new Trial(density, seed, seconds));
                }
            }

            // Loading resources is restricted to the editor thread. Each worker then
            // advances an independent, pure C# simulation with its own map and state.
            var options = new ParallelOptions { MaxDegreeOfParallelism = 5 };

            Parallel.ForEach(trials, options, trial => trial.Run());

            foreach (Trial trial in trials)
            {
                string line = trial.Summary();

                trial.TravelTimes(timings, area);
                text.Append(line);
                Debug.Log("Seoul Drive flow " + line.TrimEnd());
            }

            File.WriteAllText($"Artifacts/{report}.csv", text.ToString());
            File.WriteAllText($"Artifacts/{report}-travel.csv", timings.ToString());
            File.WriteAllText($"Artifacts/{report}-district.csv", area.ToString());
        }
    }
}
