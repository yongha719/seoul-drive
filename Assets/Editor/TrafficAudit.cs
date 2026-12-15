using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    public sealed class TrafficAudit
    {
        const float Dt = 1f / 120;
        // Cover two full peak cycles plus a partial cycle from any start.
        const int Seconds = 420;
        const float DischargeAllowance = 8;

        internal static bool FollowsMarking(TrafficCar car, TurnLink bay)
        {
            var move = car.turn;

            if (move == bay)
            {
                return true;
            }

            // A service may leave the same pocket for the median platform
            // rather than the regular lane. Require its actual itinerary.
            return car.kind == BodyKind.Bus && move != null && move == car.transit?.turn &&
                move.Scheduled && move.from == bay.from && move.stop == bay.stop && move.left == bay.left;
        }

        readonly HashSet<(int, int)> Hits = new HashSet<(int, int)>();
        readonly HashSet<int> Encroach = new HashSet<int>();
        readonly HashSet<int> WalkHits = new HashSet<int>();
        int reds;
        int left;
        int right;
        int afterStop;
        int wrongLane;
        int spillbacks;
        int pass;
        int boarding;
        float longestStop;
        int blocked;
        readonly Ground map;
        readonly Traffic traffic;
        readonly Junctions network;
        readonly FootTraffic people;
        readonly int seed;
        int departure = -1;
        readonly TrafficDensity density;
        string summary;
        bool passed;
        bool userHit;
        string folder = "Artifacts";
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

        internal static bool Hit(TrafficCar a, TrafficCar b)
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

        internal TrafficAudit(int seed, TrafficDensity density)
        {
            this.seed = seed;
            this.density = density;
            map = new Ground();

            var nodes = new Junctions(map.Road);

            network = nodes;

            people = new FootTraffic(map, nodes);
            traffic = new Traffic(map, nodes, seed, density) { Walkers = people };
        }

        internal (bool ok, string csv) RunCase(int start, string directory)
        {
            departure = start;
            folder = directory;
            Inspect();

            string seconds = longestStop.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            string row = $"{seed},{density},{departure},{traffic.Cars.Count},{pass},{reds},{left},{right}," +
                $"{afterStop},{boarding},{Hits.Count},{WalkHits.Count},{Encroach.Count},{seconds}," +
                $"{blocked},{wrongLane},{spillbacks},{traffic.PreparedLaneChanges},{traffic.TaxiBoardings}," +
                $"{traffic.RoadsideWaits},{traffic.Departures},{traffic.AlleyEntries},{traffic.Bypasses}," +
                $"{traffic.CooperativeYields},{traffic.TaxiDropoffs},{traffic.TaxiQueues},{userHit},{passed}";

            return (passed, row);
        }

        public static void Run()
        {
            Audit(TrafficDensity.Normal);
        }

        public static void RunDensities()
        {
            Audit(TrafficDensity.Busy, TrafficDensity.Light);
        }

        public static void Audit(params TrafficDensity[] densities)
        {
            var cases = new List<TrafficAudit>();

            foreach (int seed in new[] { 3157, 7213, 1151, 4083, 9314 })
            {
                foreach (TrafficDensity density in densities)
                {
                    cases.Add(new TrafficAudit(seed, density));
                }
            }

            Evaluate(cases);
        }

        public static void Departures(int wave = 0)
        {
            var cases = new List<TrafficAudit>();

            for (int i = 0; i < Departure.All.Length; i++)
            {
                foreach (TrafficDensity density in Enum.GetValues(typeof(TrafficDensity)))
                {
                    int seed = 34781 + wave * 211 + i * 31 + 53 * (int)density;

                    cases.Add(new TrafficAudit(seed, density) { departure = i });
                }
            }

            Evaluate(cases);
        }

        static void Evaluate(List<TrafficAudit> cases)
        {
            var options = new ParallelOptions { MaxDegreeOfParallelism = 5 };

            Parallel.ForEach(cases, options, test => test.Inspect());

            int unacceptable = 0;

            foreach (var test in cases)
            {
                Debug.Log($"Seoul Drive traffic audit {test.summary}");

                if (!test.passed)
                {
                    unacceptable++;
                }
            }

            if (unacceptable > 0)
            {
                throw new InvalidOperationException($"Inspect {unacceptable} traffic reports in Artifacts");
            }
        }

        public static void JunctionTest()
        {
            new TrafficAudit(3157, TrafficDensity.Busy).Trace();
        }

        public static void QueueTest()
        {
            new TrafficAudit(7213, TrafficDensity.Normal).Trace();
        }

        void Trace()
        {
            Inspect(true);
            Debug.Log($"Seoul Drive traffic audit {summary}");

            if (!passed)
            {
                throw new InvalidOperationException("Inspect the traces in Artifacts");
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

            foreach (var walker in traffic.Walkers.At(driver.pos))
            {
                Vector2 delta = walker.Position - driver.pos;

                if (delta.sqrMagnitude < 67 * 67 && Mathf.Abs(Plan.Cross(delta, driver.Axis)) < 6)
                {
                    log.WriteLine($"    pedestrian {walker.Position} moving={walker.Moving}");
                }
            }
        }

        static int DownstreamCycle(TrafficCar driver, StopGate gate)
        {
            // A half-cycle repeater can stay empty on green when the queue
            // at the next full-cycle light fills the space beyond its zebra.
            if (gate == null || driver.turn != null || driver.destination != null)
            {
                return 0;
            }

            var lane = driver.lane;
            float exit = lane.Along(gate.point) + gate.ExitLength;
            var next = lane.NextGate(lane.At(exit + 1));

            if (next == null || next.node.Period <= gate.node.Period)
            {
                return 0;
            }

            float last = lane.Along(next.point);

            if (last - exit > 150)
            {
                return 0;
            }

            int queued = 0;
            float used = 0;
            bool atExit = false;
            bool atStop = false;

            foreach (var car in driver.neighbors)
            {
                if (!car.visible || car.lane != lane || car.speed > .45f ||
                    car.travel < exit - 8 || car.travel > last)
                {
                    continue;
                }

                queued++;
                used += car.halfLength * 2 + car.standstillGap;
                atExit |= car.travel < exit + 11;
                atStop |= car.travel > last - 9;
            }

            return queued >= 3 && atExit && atStop && used > .83f * (last - exit)
                ? next.node.Period
                : 0;
        }

        void Inspect(bool traceWait = false)
        {
            var user = new Vehicle();
            var buckets = new Dictionary<int, List<int>>();
            int count = traffic.Cars.Count;
            var wait = new float[count];
            var stoppedAt = new StopGate[count];
            var lastStop = new float[count];
            var anchor = new Vector2[count];
            var anchorFront = new Vector2[count];
            var anchorLane = new TrafficPath[count];
            var since = new float[count];
            var spillbackCycle = new int[count];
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

            float start = 4;
            string prefix = density == TrafficDensity.Normal ? "traffic" : density.ToString();
            userHit = false;

            int beforeStart = 0;

            void RecordStop(int index, TrafficCar car, StopGate gate, Vector2 front, float time)
            {
                if (gate == null || car.turn?.stop != gate || car.turn.left || car.speed >= .08f)
                {
                    return;
                }

                float distance = gate.Distance(front);

                if (distance >= 0 && distance < 3.5f)
                {
                    stoppedAt[index] = gate;
                    lastStop[index] = time;
                }
            }

            // A vehicle can finish yielding in the final moments of the
            // pre-roll. Require a measured stop under the same conditions.
            void ObserveApproach(float now)
            {
                if (now <= start - 7)
                {
                    return;
                }

                for (int i = 0; i < count; i++)
                {
                    var car = traffic.Cars[i];

                    if (!car.visible || car.turn == null || car.Bending)
                    {
                        continue;
                    }

                    var nose = car.pos + car.direction * car.halfLength;

                    RecordStop(i, car, car.lane.NextGate(nose), nose, now);
                }
            }

            if (departure < 0)
            {
                user.Place(observer, 0);
                traffic.Reset(user, start);
            }
            else
            {
                var point = Departure.All[departure];

                prefix = "departure-" + density;
                start = network.DeparturePeriod + seed % network.DeparturePeriod;
                user.Place(point.Position, point.Heading);
                traffic.StartInTraffic(user, start, ObserveApproach);
            }

            using var log = new StreamWriter(Path.Combine(folder, $"{prefix}-{seed}.txt")) { AutoFlush = true };

            for (int k = 0; k < Seconds * 120; k++)
            {
                float time = start + k * Dt;

                // Keep a stationary driver on the actual starting lane before
                // moving the observer off the road to measure queue recovery.
                if (departure >= 0 && k == 18 * 120)
                {
                    user.Place(observer, 0);
                }

                people.UpdateAt(time, user.Position, traffic.Hazard);
                traffic.Step(user, time, Dt);

                if (k % 12 != 0)
                {
                    continue;
                }

                if (!userHit && departure >= 0 && (traffic.Contact(user) != null || people.Contact(user)))
                {
                    userHit = true;
                    log.WriteLine($"{time:F1} contact at departure {departure}, {user.Position}");
                }

                // Independent collision broad phase for the audit. Any pair within
                // sqrt(135) metres must occupy the same 12 m Z strip or its neighbour.
                foreach (var bucket in buckets.Values)
                {
                    bucket.Clear();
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
                        stoppedAt[i] = null;
                        wait[i] = 0;
                        since[i] = 0;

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

                        RecordStop(i, car, gate, front, time);

                        if (gate != null && gate.Distance(previous[i]) >= 0 && gate.Distance(front) < 0)
                        {
                            float before = gate.Distance(previous[i]);
                            float step = before - gate.Distance(front);
                            float crossing = time - .1f + .1f * before / step;
                            var light = gate.At(crossing);
                            bool allowed = car.turn?.stop == gate && car.turn.left
                                ? gate.LeftAt(crossing)
                                : light == LightState.Green || light == LightState.Yellow;

                            if (car.lane.turns.TryGetValue(gate, out var bay) && bay.exclusive &&
                                !FollowsMarking(car, bay))
                            {
                                wrongLane++;
                                log.WriteLine($"{time:F1} ignored turn arrow at {gate.node.name}, " +
                                    $"{Describe(traffic, car)}");
                            }

                            bool stoppedRight = !allowed && stoppedAt[i] == gate &&
                                time - lastStop[i] < 7 && car.turn?.stop == gate && !car.turn.left &&
                                car.LeavingOnRed && !gate.node.Walking(gate.IncomingZebra, crossing);

                            stoppedAt[i] = null;

                            if (stoppedRight)
                            {
                                afterStop++;

                                if (lastStop[i] < start)
                                {
                                    beforeStart++;
                                }
                            }
                            else if (!allowed)
                            {
                                reds++;
                                log.WriteLine($"{time:F1} signal {gate.node.name} {light} {Describe(traffic, car)}, committed={car.committed == gate}");

                                for (int s = Mathf.Max(0, k / HalfSecond - 12); s < k / HalfSecond; s++)
                                {
                                    log.WriteLine($"   {history[i, s % Samples]}");
                                }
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

                    foreach (var person in people.At(car.pos))
                    {
                        var d = person.Position - car.pos;

                        if (Mathf.Abs(Plan.Cross(d, car.direction)) < car.halfWidth + .19f &&
                            Mathf.Abs(Vector2.Dot(d, car.direction)) < car.halfLength + .19f && WalkHits.Add(i))
                        {
                            log.WriteLine($"{time:F1} pedestrian {person.Position} #{i} {Describe(traffic, car)}");
                        }
                    }

                    int strip = Mathf.FloorToInt(car.pos.y / 12);

                    for (int row = strip - 1; row <= strip + 1; row++)
                    {
                        if (!buckets.TryGetValue(row, out var nearby))
                        {
                            continue;
                        }

                        foreach (int j in nearby)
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
                    }

                    if (!buckets.TryGetValue(strip, out var occupants))
                    {
                        occupants = new List<int>();
                        buckets.Add(strip, occupants);
                    }

                    occupants.Add(i);

                    // Real phases include reds longer than 115 seconds. A car
                    // must advance at least 1.5 m during a complete local cycle.
                    // Creeping a few centimetres cannot reset this test.
                    if (since[i] == 0 || anchorLane[i] != car.lane ||
                        (anchor[i] - car.pos).sqrMagnitude > 2.25f)
                    {
                        since[i] = time;
                        spillbackCycle[i] = 0;
                        anchor[i] = car.pos;
                        anchorFront[i] = front;
                        anchorLane[i] = car.lane;
                    }
                    else if (time - since[i] > 60)
                    {
                        // Compare to the gate originally waiting on. The nose
                        // can cross this bar and already see a shorter cycle.
                        var gate = car.lane.NextGate(anchorFront[i]);
                        int cycle = gate?.node.Period ?? network.DeparturePeriod;

                        if (cycle < network.DeparturePeriod && k % 10 == 0 && spillbackCycle[i] == 0)
                        {
                            spillbackCycle[i] = DownstreamCycle(car, gate);

                            if (spillbackCycle[i] > 0)
                            {
                                spillbacks++;
                            }
                        }

                        cycle = Mathf.Max(cycle, spillbackCycle[i]);

                        if (time - since[i] > cycle + DischargeAllowance)
                        {
                            blocked++;
                            log.WriteLine($"{time:F1} stuck #{i} since {since[i]:F1} cycle {cycle} " +
                                $"{Describe(traffic, car)}");
                            DescribeQueue(log, traffic, car, i, time, time - since[i]);
                            since[i] = time;
                        }
                    }
                }
            }

            summary = $"{density} {count} cars, seed {seed}, {Seconds}s, {pass} signal crossings, {reds} red, {left} left, {right} right, {afterStop} right after stop, " +
                $"{boarding} bus stops, {Hits.Count} contacts, {WalkHits.Count} walkers, " +
                $"{Encroach.Count} kerbs, longest stationary {longestStop:F1}s, {blocked} blocked, {wrongLane} wrong lane, " +
                $"{spillbacks} spillbacks, {traffic.PreparedLaneChanges} early merges, " +
                $"{traffic.TaxiBoardings} pickups, {traffic.TaxiDropoffs} drop-offs, {traffic.TaxiQueues} rank waits, " +
                $"{traffic.RoadsideWaits} waiting, {traffic.Departures} departures, " +
                $"{traffic.AlleyEntries} alley joins, {traffic.Bypasses} bypass attempts, {traffic.CooperativeYields} yields";

            if (departure >= 0)
            {
                summary += $", departure {departure} at {start}s, user collision {userHit}, {beforeStart} stops in pre-roll";
            }

            log.WriteLine(summary);

            passed = !userHit && Hits.Count + WalkHits.Count + Encroach.Count + reds == 0 &&
                blocked == 0 && wrongLane == 0 && longestStop <= network.DeparturePeriod + DischargeAllowance &&
                left > 0 && right > 0 && boarding > 0;
        }
    }
}
