using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    public static class TrafficAudit
    {
        const float Dt = 1f / 120;
        const int Seconds = 240;
        static readonly HashSet<(int, int)> Hits = new HashSet<(int, int)>();
        static readonly HashSet<int> Encroach = new HashSet<int>();
        static readonly HashSet<int> WalkHits = new HashSet<int>();
        static int reds;
        static int left;
        static int right;
        static int pass;
        static int boarding;
        static float longestStop;
        const int Samples = 32;
        const int HalfSecond = 60;

        readonly struct Observation
        {
            readonly float time;
            readonly Vector2 point;
            readonly float speed;
            readonly float demand;
            readonly float acceleration;
            readonly int lane;

            public Observation(Traffic stream, TrafficCar car, float at)
            {
                time = at;
                point = car.pos;
                speed = car.speed;
                demand = car.targetAcceleration;
                acceleration = car.acceleration;
                lane = stream.Paths.IndexOf(car.lane);
            }

            public override string ToString()
            {
                return $"{time:F1}s L{lane} {point:F2} v={speed:F2} a={acceleration:F2} goal={demand:F2}";
            }
        }

        static bool Separates(TrafficCar a, TrafficCar b, Vector2 axis)
        {
            float first = a.halfLength * Mathf.Abs(Vector2.Dot(axis, a.direction)) +
                a.halfWidth * Mathf.Abs(Plan.Cross(axis, a.direction));
            float second = b.halfLength * Mathf.Abs(Vector2.Dot(axis, b.direction)) +
                b.halfWidth * Mathf.Abs(Plan.Cross(axis, b.direction));

            return Mathf.Abs(Vector2.Dot(b.pos - a.pos, axis)) > first + second - .11f;
        }

        static bool Hit(TrafficCar a, TrafficCar b)
        {
            return !Separates(a, b, a.direction) && !Separates(a, b, b.direction) &&
                !Separates(a, b, Plan.Right(a.direction)) && !Separates(a, b, Plan.Right(b.direction));
        }

        static string Describe(Traffic t, TrafficCar c)
        {
            int index = t.Paths.IndexOf(c.lane);
            string turn = c.turn != null ? $"to {t.Paths.IndexOf(c.turn.to)}" : "";
            string change = c.destination != null ? $"chg {t.Paths.IndexOf(c.destination)}" : "";

            return $"{c.kind} lane{index} {turn}{change} {c.pos:F1} {c.speed:F1}m/s";
        }

        public static void Run()
        {
            int unacceptable = 0;

            foreach (int seed in new[] { 3157, 7213, 1151, 4083, 9314 })
            {
                if (!Inspect(seed))
                {
                    unacceptable++;
                }
            }

            if (unacceptable > 0)
            {
                throw new InvalidOperationException($"Inspect {unacceptable} traffic reports in Artifacts");
            }
        }

        public static void RunDensities()
        {
            int unacceptable = 0;

            foreach (int seed in new[] { 3157, 7213, 1151, 4083, 9314 })
            {
                if (!Inspect(seed, TrafficDensity.Busy))
                {
                    unacceptable++;
                }

                if (!Inspect(seed, TrafficDensity.Light))
                {
                    unacceptable++;
                }
            }

            if (unacceptable > 0)
            {
                throw new InvalidOperationException($"Inspect {unacceptable} density reports in Artifacts");
            }
        }

        public static void JunctionTest()
        {
            if (!Inspect(3157, TrafficDensity.Busy))
            {
                throw new InvalidOperationException("Inspect the vehicle traces in Artifacts/Busy-3157.txt");
            }
        }

        public static void QueueTest()
        {
            if (!Inspect(7213, TrafficDensity.Normal, true))
            {
                throw new InvalidOperationException("Inspect the queue traces in Artifacts/traffic-7213.txt");
            }
        }

        static void DescribeQueue(
            StreamWriter log, Traffic traffic, TrafficCar driver, int id, float time, float waiting)
        {
            var gate = driver.lane.NextGate(driver.pos + driver.Axis * driver.halfLength);

            log.WriteLine($"{time:F1} #{id} waited {waiting:F1}s {Describe(traffic, driver)}, " +
                $"{gate?.node.name} {gate?.At(time)}, demand {driver.targetAcceleration:F2}");

            if (gate == null || gate.At(time) == LightState.Red)
            {
                return;
            }

            foreach (var other in traffic.Cars)
            {
                Vector2 delta = other.pos - driver.pos;

                if (other == driver || !other.visible || delta.sqrMagnitude > 67 * 67 ||
                    Vector2.Dot(delta, driver.Axis) < 0)
                {
                    continue;
                }

                if (other.lane == driver.lane || other.turn != null || driver.turn?.to == other.lane ||
                    Mathf.Abs(Plan.Cross(delta, driver.Axis)) < 6)
                {
                    log.WriteLine($"    {Describe(traffic, other)}");
                }
            }

            foreach (var walker in traffic.Walkers.Nearby)
            {
                Vector2 delta = walker.Position - driver.pos;

                if (delta.sqrMagnitude < 67 * 67 && Mathf.Abs(Plan.Cross(delta, driver.Axis)) < 6)
                {
                    log.WriteLine($"    pedestrian {walker.Position} moving={walker.Moving}");
                }
            }
        }

        static bool Inspect(int seed, TrafficDensity density = TrafficDensity.Normal, bool traceWait = false)
        {
            var map = new Ground();
            var nodes = new Junctions(map.Road);
            var user = new Vehicle();
            var people = new FootTraffic(map, nodes);
            var traffic = new Traffic(map, nodes, seed, density) { Walkers = people };
            int count = traffic.Cars.Count;
            var wait = new float[count];
            var previous = new Vector2[count];
            var previousPath = new TrafficPath[count];
            var previousTurn = new TurnLink[count];
            var bus = new bool[count];
            var history = new Observation[count, Samples];

            var observer = seed switch
            {
                4083 => new Vector2(40, 1327),
                9314 => new Vector2(39, 965),
                7213 => new Vector2(453, 1922),
                1151 => new Vector2(47, 378),
                _ => new Vector2(31, 1922),
            };

            user.Place(observer, 0);
            traffic.Reset(user, 4);
            string prefix = density == TrafficDensity.Normal ? "traffic" : density.ToString();
            using var log = new StreamWriter($"Artifacts/{prefix}-{seed}.txt") { AutoFlush = true };

            Hits.Clear();
            WalkHits.Clear();
            Encroach.Clear();
            pass = 0;
            left = 0;
            right = 0;
            boarding = 0;
            reds = 0;
            longestStop = 0;

            for (int k = 0; k < Seconds * 120; k++)
            {
                float time = 4 + k * Dt;

                people.UpdateAt(time, user.Position, traffic.Hazard);
                traffic.Step(user, time, Dt);

                if (k % 12 != 0)
                {
                    continue;
                }

                for (int i = 0; i < count; i++)
                {
                    var car = traffic.Cars[i];
                    Vector2 front = car.pos + car.direction * car.halfLength;

                    if (k % HalfSecond == 0)
                    {
                        history[i, k / HalfSecond % Samples] = new Observation(traffic, car, time);
                    }

                    if (!car.visible)
                    {
                        previousPath[i] = null;

                        continue;
                    }

                    wait[i] = car.speed > .25f ? 0 : wait[i] + .1f;
                    longestStop = Mathf.Max(wait[i], longestStop);

                    if (traceWait && wait[i] > 32 && k % 360 == 0)
                    {
                        DescribeQueue(log, traffic, car, i, time, wait[i]);
                    }

                    if (car.Boarding && !bus[i])
                    {
                        boarding++;
                    }

                    bus[i] = car.Boarding;

                    if (previousPath[i] == car.lane && !car.Bending)
                    {
                        var gate = car.lane.NextGate(previous[i]);

                        if (gate != null && gate.Distance(previous[i]) >= 0 && gate.Distance(front) < 0)
                        {
                            var light = gate.At(time - .05f);
                            bool allowed = car.turn != null && car.turn.left
                                ? light == LightState.Left
                                : light == LightState.Green || light == LightState.Yellow;

                            if (!allowed)
                            {
                                reds++;
                                log.WriteLine($"{time:F1} signal {gate.node.name} {light} {Describe(traffic, car)}");
                            }

                            pass++;
                        }
                    }

                    if (previousTurn[i] != null && previousTurn[i].to == car.lane)
                    {
                        if (previousTurn[i].left)
                        {
                            left++;
                        }
                        else
                        {
                            right++;
                        }
                    }

                    previousPath[i] = car.lane;
                    previousTurn[i] = car.turn;
                    previous[i] = front;

                    if (!map.Fits(car.pos, car.direction) && Encroach.Add(i))
                    {
                        log.WriteLine($"{time:F1} curb #{i} {Describe(traffic, car)}");
                    }

                    foreach (var person in people.Nearby)
                    {
                        var d = person.Position - car.pos;

                        if (Mathf.Abs(Plan.Cross(d, car.direction)) < car.halfWidth + .19f &&
                            Mathf.Abs(Vector2.Dot(d, car.direction)) < car.halfLength + .19f && WalkHits.Add(i))
                        {
                            log.WriteLine($"{time:F1} pedestrian {person.Position} #{i} {Describe(traffic, car)}");
                        }
                    }

                    for (int j = i + 1; j < count; j++)
                    {
                        var other = traffic.Cars[j];

                        if (other.visible && (other.pos - car.pos).sqrMagnitude < 135 &&
                            Hit(car, other) && Hits.Add((i, j)))
                        {
                            log.WriteLine($"{time:F1} #{i} {Describe(traffic, car)} vs #{j} {Describe(traffic, other)}");

                            for (int s = Mathf.Max(0, k / HalfSecond - Samples + 1); s < k / HalfSecond; s++)
                            {
                                log.WriteLine($"   {history[i, s % Samples]} | {history[j, s % Samples]}");
                            }
                        }
                    }

                    if (wait[i] > 115 && wait[i] < 115.1f)
                    {
                        log.WriteLine($"{time:F1} stuck #{i} {Describe(traffic, car)}");
                    }
                }
            }

            string summary = $"{density} {count} cars, seed {seed}, {Seconds}s, {pass} signal crossings, {reds} red, {left} left, {right} right, " +
                $"{boarding} bus stops, {Hits.Count} contacts, {WalkHits.Count} walkers, " +
                $"{Encroach.Count} kerbs, longest stationary {longestStop:F1}s";

            log.WriteLine(summary);
            Debug.Log($"Seoul Drive traffic audit {summary}");

            return Hits.Count + WalkHits.Count + Encroach.Count + reds == 0 &&
                longestStop <= 115 && left > 0 && right > 0 && boarding > 0;
        }
    }
}
