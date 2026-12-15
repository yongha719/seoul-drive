using System;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class SignalChecks
    {
        internal static void Lamps(Junctions network, Action<bool, string> expect, Action<string> note)
        {
            var densities = new[] { TrafficDensity.Light, TrafficDensity.Normal, TrafficDensity.Busy };
            int faces = 0;
            int walkers = 0;
            int wrong = 0;
            int flash = 0;
            int dark = 0;
            int conflicts = 0;

            foreach (var density in densities)
            {
                network.Configure(density);

                foreach (var gate in network.Gates)
                {
                    var node = gate.node;
                    int arm = gate.approach;

                    for (int t = 0; t < 4 * node.Period; t++)
                    {
                        float clock = t * .25f;
                        var lamps = LampPhase.Vehicle(node, arm, clock);
                        var state = gate.At(clock);
                        bool turn = gate.LeftAt(clock);
                        bool caution = state == LightState.Yellow ||
                            state == LightState.Red && node.LeftClearance(arm, clock);

                        if (lamps.Go != (state == LightState.Green) ||
                            lamps.Arrow != turn || lamps.Amber != caution ||
                            lamps.Stop != (state == LightState.Red || state == LightState.Left))
                        {
                            wrong++;
                        }

                        faces++;
                    }
                }

                foreach (var node in network.All)
                {
                    for (int side = 0; side < 4; side++)
                    {
                        if (node.Approach(side).walk.Length == 0)
                        {
                            continue;
                        }

                        for (int t = 0; t < 4 * node.Period; t++)
                        {
                            float clock = t * .25f;
                            var phase = node.WalkAt(side, clock);
                            var lamps = LampPhase.Pedestrian(node, side, clock);

                            if (lamps.Stop != !phase.Active ||
                                lamps.Go != (phase.Active && (!phase.Flashing || t % 2 == 0)) ||
                                lamps.Amber || lamps.Arrow)
                            {
                                conflicts++;
                            }

                            walkers++;
                            flash += phase.Flashing ? 1 : 0;
                            dark += lamps.Stop || lamps.Go ? 0 : 1;
                        }
                    }
                }
            }

            expect(faces > 400000 && wrong == 0, $"Vehicle signal and arrow errors {wrong}/{faces}");
            expect(walkers > 300000 && conflicts == 0, $"Pedestrian indication errors {conflicts}/{walkers}");
            expect(flash > 0 && dark * 2 == flash, "Alternating beacon during pedestrian clearance");
            note($"Lamp checks {faces} vehicle, {walkers} pedestrian, {dark}/{flash} dark, " +
                $"{wrong + conflicts} disagreements");

            network.Configure(TrafficDensity.Normal);

            var morning = network.All.Find(n => n.Site == 2219);

            expect(morning.Approach(2).turn.Length == 0 && morning.HasTurnLens(2) &&
                morning.HasTurnLens(3), "A dawn-only arrow still has a lens in the morning build");
        }

        public static void Run(Junctions network, Action<bool, string> expect, Action<string> note)
        {
            int tested = 0;
            int recorded = 0;

            Lamps(network, expect, note);

            foreach (var density in new[] { TrafficDensity.Light, TrafficDensity.Normal, TrafficDensity.Busy })
            {
                network.Configure(density);

                foreach (var node in network.All)
                {
                    bool safe = true;

                    for (int s = 0; s < node.Period; s++)
                    {
                        safe &= Compatible(node, s + .5f);
                        tested++;
                    }

                    expect(safe, $"No crossing phases at {node.name}, {density}");
                    recorded += node.MeasuredTime ? 1 : 0;
                }

                foreach (var gate in network.Gates)
                {
                    bool periodic = true;
                    bool green = false;
                    bool red = false;

                    for (int s = 0; s < gate.node.Period; s++)
                    {
                        var state = gate.At(s);

                        green |= state == LightState.Green;
                        red |= state == LightState.Red;
                        periodic &= state == gate.At(s + gate.node.Period);
                    }

                    expect(green && red && periodic, $"Signal service each cycle at {gate.node.name} {gate.forward} {density}");
                }
            }

            var split = network.Closest(new Vector2(472, 2018));
            var school = network.Closest(new Vector2(475, 1843));
            var seolleung = network.Closest(new Vector2(0, 2019));

            expect(network.All.Count == 123, "All district signals including Hanti and Seonjeongneung");
            expect(recorded == network.All.Count * 3, "Each of the three programs uses the local controller");
            expect(network.Closest(new Vector2(173, 2750)).Site == 4165, "Ibis uses the active controller ID");
            expect(split.State(0, 70) == LightState.Green && split.LeftRemaining(0, 70) > 0 &&
                split.State(1, 70) == LightState.Red, "Doseong eastbound straight and left together");
            expect(split.State(1, 32) == LightState.Green && split.State(0, 32) == LightState.Red,
                "Doseong westbound green has a separate phase");
            expect(school.State(0, 34) == LightState.Green && school.State(0, 100) == LightState.Red &&
                school.State(0, 130) == LightState.Green, "Two greens per full cycle by Doseong school");
            expect(seolleung.Period == 170 && seolleung.State(0, 22) == LightState.Green &&
                seolleung.State(0, 85) == LightState.Yellow && seolleung.State(0, 115) == LightState.Left,
                "Seolleung evening sequence");
            expect(seolleung.State(2, 11) == LightState.Red && seolleung.State(3, 11) == LightState.Green,
                "Seolleung northbound continues after opposing traffic stops");

            network.Configure(TrafficDensity.Light);
            expect(network.All[0].Period == 150 && seolleung.Period == 140, "Different dawn cycle lengths");

            var gangnam = network.All[0];

            expect(gangnam.State(0, 41) == LightState.Red && gangnam.LeftClearance(0, 41) &&
                gangnam.LeftClearance(0, 193) && !gangnam.LeftClearance(0, 44),
                "End the arrow with red and amber without granting a through movement");

            network.Configure(TrafficDensity.Normal);
            expect(seolleung.Period == 160, "Morning peak timing restored");

            expect(network.All[0].Gates.Count == 6 && network.All[0].Gates.TrueForAll(gate => gate.measured),
                "Separate median bus stop lines on Gangnam-daero");
            var marks = new System.Collections.Generic.HashSet<string>();
            int inferred = 0;

            foreach (var gate in network.Gates)
            {
                if (gate.measured)
                {
                    expect(marks.Add(gate.source), $"Stop bar is unique at {gate.node.name} {gate.source}");
                }
                else
                {
                    inferred++;
                    expect(string.IsNullOrEmpty(gate.source), $"Inferred bar has no survey ID at {gate.node.name}");
                }
            }

            expect(marks.Count == 308 && inferred == 13, "308 surveyed stop bars and 13 inferred bars");
            note($"Signal cycles {tested} seconds checked, {recorded} observed site-hours");
        }

        public static void TestBay(Ground ground, Action<bool, string> expect)
        {
            TestPickupPlacement(ground, expect);
            TestUpstreamQueue(ground, expect);
            TestOuterApproaches(ground, expect);
            TestGuidance(ground, expect);
            TestWidening(ground, expect);
            TestMedianTurn(ground, expect);
            TestLaneChoice(ground, expect);
            TestThroughDemand(ground, expect);
            TestTaper(ground, expect);
            TestClosingArrow(ground, expect);
            TestPairedTurns(ground, expect);
            TestQueue(ground, true, expect);
            TestQueue(ground, false, expect);

            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 1151, TrafficDensity.Busy);
            var driver = new Vehicle();
            var lane = traffic.Paths[0];
            var first = traffic.Cars.Find(car => car.lane == lane && car.kind == BodyKind.Sedan);
            var gate = lane.NextGate(new Vector2(4, 1350));
            float opening = gate.FirstGreen.at;

            driver.Place(new Vector2(51, 1188), 0);
            traffic.Reset(driver, opening);
            traffic.ClearPopulation();
            traffic.Cars.Add(first);
            first.Restore();
            first.Locate(lane.Along(gate.point) - 39);
            first.speed = 6.3f;

            for (int tick = 0; tick < 103 * 120; tick++)
            {
                float now = opening + tick * Practice.StepSeconds;

                traffic.Step(driver, now, Practice.StepSeconds);

                if (first.lane != lane)
                {
                    break;
                }

                if (tick == 30 * 120)
                {
                    float distance = gate.Distance(first.pos) - first.halfLength;

                    expect(first.speed < .1f && distance > 0 && distance < 4,
                        "A committed left-lane car must wait through the straight green");
                }
            }

            expect(first.lane == traffic.Paths[17], "Complete the protected turn into Eonju-ro");
        }

        static void TestClosingArrow(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 4083, TrafficDensity.Normal);
            var driver = new Vehicle();
            var random = new System.Random(10);
            var turn = traffic.Turns.Find(link => link.from == traffic.Paths[1] && link.stop.node.Site == 2219);
            var stop = turn.stop;
            float end = stop.Program.turn[0].EndGreen + stop.node.Period;
            int late = 0;
            int hard = 0;
            int passed = 0;

            driver.Place(new Vector2(118, 1172), 0);

            for (int i = 0; i < 28; i++)
            {
                var car = new TrafficCar(turn.from, BodyKind.Suv, 3, 13, random);
                float start = end - 6;
                bool harsh = false;

                traffic.ClearPopulation();
                traffic.Cars.Add(car);
                car.Restore();
                car.PlanTurn(turn);
                car.Locate(turn.from.Along(stop.point) - 56 - i * 1.35f);
                car.speed = 13;

                for (int tick = 0; tick < 9 * 120; tick++)
                {
                    float now = start + tick * Practice.StepSeconds;

                    traffic.Step(driver, now, Practice.StepSeconds);

                    if (stop.Distance(car.pos) < car.halfLength)
                    {
                        late += stop.LeftAt(now) ? 0 : 1;
                        passed++;

                        break;
                    }

                    if (car.acceleration < -4.2f && car.speed > 2 && !harsh)
                    {
                        hard++;
                        harsh = true;
                    }
                }
            }

            expect(passed > 1 && late == 0 && hard == 0,
                $"Anticipate the closing arrow, {passed} crossed, {late} late, {hard} harsh stops");
        }

        static void TestTaper(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 3157, TrafficDensity.Busy);
            var link = traffic.Connections.Find(item => item.gate.node.Site == 2219 &&
                item.from.inner == traffic.Paths[7]);
            var random = new System.Random(34);
            var driver = new Vehicle();
            var merging = new TrafficCar(traffic.Paths[5], BodyKind.Suv, 3, 13, random);
            var following = new TrafficCar(link.from, BodyKind.Taxi, 11, 13, random);
            float place = link.open + 6;
            float closest = 100;

            driver.Place(new Vector2(179, 2345), 0);
            traffic.ClearPopulation();
            traffic.Cars.Add(merging);
            traffic.Cars.Add(following);
            merging.Restore();
            merging.Locate(place);
            merging.Merge(link.from.inner, 0, 3);
            merging.speed = 5;
            merging.AdvanceManeuver(2.7f);
            merging.Locate(place);
            merging.speed = 0;
            merging.stopped = true;
            following.Restore();
            following.Locate(place - 21);
            following.speed = 9;

            for (int tick = 0; tick < 4 * 120; tick++)
            {
                traffic.Step(driver, 188 + tick * Practice.StepSeconds, Practice.StepSeconds);

                float gap = merging.travel - following.travel - merging.halfLength - following.halfLength;

                closest = Mathf.Min(closest, gap);
            }

            expect(closest > .65f && following.speed < .5f,
                $"Stop for a merge before the turn lane separates ({closest:F2} m)");
        }

        static void TestThroughDemand(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 7213, TrafficDensity.Normal);
            var driver = new Vehicle();
            var road = traffic.Paths[37];
            var link = road.approachOnly;
            var demand = traffic.Cars.FindAll(item => item.lane == road);
            float closest = 99;

            driver.Place(new Vector2(22, 2219), 0);
            traffic.Reset(driver, 4);

            foreach (var car in demand)
            {
                if (!car.visible)
                {
                    continue;
                }

                foreach (var other in demand)
                {
                    if (!other.visible || other == car)
                    {
                        continue;
                    }

                    float gap = Vector2.Distance(car.pos, other.pos) - car.halfLength - other.halfLength;

                    closest = Mathf.Min(closest, gap);
                }
            }

            int visible = demand.FindAll(car => car.visible).Count;

            expect(demand.Count > 16 && visible >= 2 && closest > 3,
                $"Extra demand queues upstream of the short feed ({demand.Count}, {visible}, {closest:F1} m)");

            var probe = demand[0];

            probe.Restore();
            probe.PlanTurn(link);
            probe.Advance(link.begin + link.length + .1f);

            expect(probe.lane.main && probe.cruise > 11.5f,
                "A turning car adopts the pace of the road it has joined");
            probe.Restore();
            expect(probe.lane == road && probe.cruise < 10, "Restore the original side-street pace");
        }

        static void TestGuidance(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road));

            foreach (var link in traffic.Connections)
            {
                var gate = link.gate;
                var approach = link.from.At(link.begin - 43);
                var hint = traffic.ApproachLane(approach, gate);
                int exit = traffic.Paths.IndexOf(link.to) / 2 + 1;
                var inside = traffic.Paths[gate.approach];
                var first = traffic.ApproachLane(inside.At(link.begin - 43), gate);

                expect(hint.Incoming == exit + 1 && hint.Outgoing == exit,
                    $"Read the changing lane number at {gate.node.Site} in lane {exit + 1}");
                expect(first.LeftOnly, $"First lane before {gate.node.Site} is protected");
            }

            var linkAhead = traffic.Connections[0];
            var elsewhere = linkAhead.from.At(linkAhead.begin - 300);

            expect(traffic.ApproachLane(elsewhere, linkAhead.gate).Incoming == 0,
                "Do not show a later intersection's lanes too early");
        }

        static void TestPickupPlacement(Ground ground, Action<bool, string> expect)
        {
            var driver = new Vehicle();
            var network = new Junctions(ground.Road);

            driver.Place(new Vector2(37, 2245), 0);

            foreach (int seed in new[] { 3157, 4083, 7213 })
            {
                var traffic = new Traffic(ground, network, seed, TrafficDensity.Busy);

                traffic.Reset(driver, 4);
                expect(traffic.Cars.TrueForAll(c =>
                    c.service == null || c.through == c.service.Continuation && c.lane == c.service.Lane),
                    $"Initial curbside visits must clear previous lane choices, seed {seed}");
            }
        }

        static void TestUpstreamQueue(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road));
            var path = traffic.Paths[3];
            var driver = new Vehicle();
            var queue = traffic.Cars.FindAll(c => c.lane == path);
            var first = queue[0];
            var second = queue[1];
            var third = queue[2];

            driver.Place(new Vector2(21, 2219), 0);
            traffic.Reset(driver, 4);
            traffic.ClearPopulation();

            foreach (var car in new[] { first, second, third })
            {
                car.Restore();
                car.speed = 10;
                car.Locate(-.01f);
                traffic.Cars.Add(car);
            }

            first.Locate(11);
            first.speed = 0;
            first.stopped = true;
            traffic.Step(driver, 4, Practice.StepSeconds);

            expect(second.visible && second.speed < 3.5f && !third.visible,
                "One incoming driver should slow to join the existing queue at the boundary");

            float closest = 20;

            for (int step = 1; step <= 420; step++)
            {
                traffic.Step(driver, 4 + step * Practice.StepSeconds, Practice.StepSeconds);
                closest = Mathf.Min(closest, first.travel - second.travel - first.halfLength - second.halfLength);
            }

            expect(closest > .55f && second.speed < .3f && !third.visible,
                $"Keep a safe gap to a stopped car on entry ({closest:F2} m)");
        }

        static void TestOuterApproaches(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road));

            foreach (int site in new[] { 2214, 2978 })
            {
                foreach (int side in new[] { 0, 1 })
                {
                    var target = traffic.Paths[6 + side];
                    var incoming = traffic.Turns.Find(turn =>
                        turn.stop.node.Site == site && turn.to == target && !turn.left);
                    var through = traffic.Paths[(site == 2214 ? 14 : 32) + 1 - side];

                    expect(incoming != null && incoming.from != through,
                        $"A separate outside lane for a right turn at {site} to {side}");

                    if (incoming == null)
                    {
                        continue;
                    }

                    float travel = incoming.from.Along(incoming.stop.point);
                    var start = incoming.from.At(travel);
                    var inside = through.At(through.Along(start));
                    float spacing = Vector2.Dot(start - inside, through.right);

                    expect(spacing > 2.75f && incoming.Usable(ground),
                        $"Outside the straight queue by {spacing:F2} m at {site} to {side}");
                    expect(incoming.stop.Distance(incoming.from.At(incoming.begin)) < 1.4f,
                        "Front bumper must cross the bar before the car starts turning");
                }
            }
        }

        static void TestLaneChoice(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 7213, TrafficDensity.Normal);
            var driver = new Vehicle();
            var random = new System.Random(620);
            var movement = traffic.Connections.Find(link => link.gate.node.Site == 2219 &&
                link.from == traffic.Paths[4]);
            var car = new TrafficCar(movement.from, BodyKind.Sedan, 2, 13.2f, random);
            float start = movement.gate.FirstGreen.at;
            float line = movement.from.Along(movement.gate.point);
            bool signaled = false;
            bool returned = false;

            driver.Place(new Vector2(22, 2219), 0);
            traffic.ClearPopulation();
            traffic.Cars.Add(car);
            car.Restore();
            car.speed = 11;
            car.Locate(line - 12);

            for (int tick = 0; tick < 22 * 120; tick++)
            {
                traffic.Step(driver, start + tick * Practice.StepSeconds, Practice.StepSeconds);
                signaled |= car.lane == movement.to && car.indicator > 0 && car.Progress == 0;
                returned |= signaled && car.lane == movement.from;
            }

            expect(returned, $"Rejoin a preferred lane in clear traffic away from the player ({car.pos})");
        }

        static void TestMedianTurn(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network);
            var turn = traffic.MedianTurns.Find(link => link.stop.node.Site == 2217);

            expect(turn != null && turn.left && turn.from.inner == traffic.Paths[0] &&
                turn.to == traffic.Paths[7], "Yeoksam median return starts before the protected turn");

            if (turn == null)
            {
                return;
            }

            var random = new System.Random(812);
            var observer = new Vehicle();
            var start = turn.from.At(turn.begin);
            var end = turn.to.At(turn.exit);
            var heading = turn.from.Direction(turn.begin);
            var hint = traffic.ApproachLane(turn.from.At(turn.begin - 6), turn.stop);

            expect(hint.UTurnOnly && !hint.LeftOnly, "Yeoksam U-turn pocket guidance");

            float leastDot = 1;
            bool paved = true;

            for (int i = 0; i <= 400; i++)
            {
                float into = i * turn.length / 400;

                turn.Sample(into, out var position, out var forward);

                if (i == 0 || i == 400)
                {
                    paved &= (position - (i == 0 ? start : end)).magnitude < .03f;
                }

                leastDot = Mathf.Min(leastDot, Vector2.Dot(heading, forward));
                paved &= ground.Fits(position, forward);
                heading = forward;
            }

            expect(paved && leastDot > .999f && Vector2.Dot(heading, turn.to.Direction(turn.exit)) > .998f,
                $"Yeoksam median return, paved tangents from {start} to {end}, minimum dot {leastDot:F5}");

            foreach (var level in new[] { TrafficDensity.Light, TrafficDensity.Normal, TrafficDensity.Busy })
            {
                network.Configure(level);
                traffic.ClearPopulation();

                var waiting = new TrafficCar(turn.from, BodyKind.Sedan, 2, 12, random);
                var stop = turn.stop;
                var walk = stop.node.Approach(stop.IncomingZebra).walk[0];
                float first = walk.at;
                float began = -1;
                bool held = true;

                waiting.Restore();
                waiting.Locate(turn.begin - 45);
                waiting.speed = 9;
                waiting.PlanTurn(turn);
                traffic.Cars.Add(waiting);

                // The driver on the receiving lane blocks the swept arc even
                // after the near-side zebra opens. The main arrow is separate.
                observer.Place(end, Mathf.PI);

                for (int i = -24 * 120; i < 27 * 120; i++)
                {
                    float now = first + i * Practice.StepSeconds;

                    if (i == 5 * 120)
                    {
                        observer.Place(new Vector2(58, 922), 0);
                    }

                    traffic.Step(observer, now, Practice.StepSeconds);

                    if (i < 5 * 120)
                    {
                        held &= waiting.lane == turn.from && waiting.travel + waiting.halfLength < turn.begin;
                    }

                    if (began < 0 && waiting.Bending)
                    {
                        began = now - first;
                    }

                    held &= ground.Fits(waiting.pos, waiting.direction);
                }

                expect(held && began > 5 && began < 14 && waiting.lane == turn.to &&
                    waiting.travel > turn.exit + 15,
                    $"Yeoksam median wait {level}, entered {began:F2}s after walk, exit {waiting.pos}");
            }
        }

        static void TestWidening(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 7213, TrafficDensity.Normal);
            var driver = new Vehicle();
            var random = new System.Random(622);

            driver.Place(new Vector2(58, 920), 0);

            foreach (int site in new[] { 2217, 2219, 2212 })
            {
                int approaches = site == 2217 ? 1 : 2;

                for (int side = 0; side < approaches; side++)
                {
                    var turn = traffic.Turns.Find(link => link.stop.node.Site == site &&
                        link.stop.approach == side && !link.left);
                    var stop = turn.stop;
                    var lanes = traffic.Paths;
                    float start = stop.FirstGreen.at;
                    float bar = turn.from.Along(stop.point);
                    float closest = 100;
                    bool paved = true;

                    expect(stop.Program.throughLanes == 4 && stop.Program.leftLanes == 1,
                        $"Four through lanes plus a left at {site} approach {side}");
                    var leftLane = traffic.ApproachLane(lanes[side].At(bar - 21), stop);

                    expect(leftLane.LeftOnly, $"First lane waits for its own protected turn at {site} approach {side}");
                    expect(Mathf.Abs(turn.from.At(bar).x) > 16,
                        $"Right turn uses the additional outside lane at {site} approach {side}");
                    var outer = lanes[6 + side].AtGate(stop).outside.from;

                    if (site == 2217)
                    {
                        var rightLane = traffic.ApproachLane(turn.from.At(bar - 8), stop);

                        expect(turn.exclusive && turn.from.inner == outer && turn.from.At(bar).x > 19 &&
                            rightLane.Incoming == 6 && rightLane.Outgoing == 0 && !rightLane.LeftOnly,
                            "Yeoksam curb pocket is separate from all four through lanes");
                    }

                    traffic.ClearPopulation();

                    for (int i = 0; i < 4; i++)
                    {
                        var lane = i == 3 ? outer : lanes[side + 2 * (i + 1)];
                        var kind = i == 3 ? BodyKind.Bus : BodyKind.Sedan;
                        var car = new TrafficCar(lane, kind, 0, 11, random);

                        car.Restore();
                        car.Locate(bar - 32);
                        car.cooldown = 22;
                        car.speed = 10;
                        car.planned = stop;
                        traffic.Cars.Add(car);
                    }

                    for (int tick = 0; tick < 13 * 120; tick++)
                    {
                        float now = start + tick * Practice.StepSeconds;

                        traffic.Step(driver, now, Practice.StepSeconds);

                        for (int i = 0; i < 4; i++)
                        {
                            var car = traffic.Cars[i];

                            paved &= ground.Fits(car.pos, car.direction);

                            if (i > 0)
                            {
                                var inner = traffic.Cars[i - 1];
                                float delta = Mathf.Abs(car.pos.x - inner.pos.x);
                                float space = delta - car.halfWidth - inner.halfWidth;

                                closest = Mathf.Min(closest, space);
                            }
                        }
                    }

                    expect(paved && closest > .46f,
                        $"Four simultaneous streams at {site} approach {side}, least space {closest:F2} m");

                    for (int i = 0; i < 4; i++)
                    {
                        var car = traffic.Cars[i];

                        expect(car.lane == lanes[side + 2 * i] && car.travel > bar + 65,
                            $"Outlet at {site} approach {side} lane {i}");
                    }
                }
            }
        }

        static void TestPairedTurns(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 7213, TrafficDensity.Busy);
            var driver = new Vehicle();
            var north = traffic.Paths[35];
            var south = traffic.Paths[34];
            var gate = north.approachOnly.stop;
            var phase = gate.Program.turn[0];
            var random = new System.Random(1348);
            float start = phase.at - 3;

            driver.Place(new Vector2(77, 229), 0);
            traffic.Reset(driver, start);
            traffic.ClearPopulation();

            foreach (var lane in new[] { north, south })
            {
                float station = lane.Along(lane.approachOnly.stop.point);

                for (int i = 0; i < 8; i++)
                {
                    var car = new TrafficCar(lane, BodyKind.Suv, 1, 10.6f, random);

                    car.Restore();
                    car.Locate(station - car.halfLength - 1.8f - 6.8f * i);
                    traffic.Cars.Add(car);
                }
            }

            for (int tick = 0; tick < (phase.green + 3) * 120; tick++)
            {
                traffic.Step(driver, start + tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            int a = traffic.Cars.FindAll(car => car.initial == north && (car.Bending || car.lane.main)).Count;
            int b = traffic.Cars.FindAll(car => car.initial == south && (car.Bending || car.lane.main)).Count;

            expect(a >= 6 && b >= 6, $"Paired Gangnam-daero protected queues both discharge ({a}, {b})");
        }

        static void TestQueue(Ground ground, bool left, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 3157, TrafficDensity.Normal);
            var driver = new Vehicle();
            var lane = traffic.Paths[left ? 1 : 3];
            var gate = lane.NextGate(new Vector2(-5, 2830));
            var phase = left ? gate.Program.turn[0] : gate.FirstGreen;
            var cars = traffic.Cars.FindAll(car => car.lane == lane && car.kind == BodyKind.Sedan);
            float start = phase.at + gate.node.Period - 4;
            float station = lane.Along(gate.point);

            driver.Place(new Vector2(80, 2520), 0);
            traffic.Reset(driver, start);
            traffic.ClearPopulation();

            for (int i = 0; i < 10; i++)
            {
                var car = cars[i];

                car.Restore();
                car.Locate(station - car.halfLength - 1.8f - 6.55f * i);
                car.speed = 0;
                car.acceleration = 0;
                car.cooldown = 2 * gate.node.Period;
                traffic.Cars.Add(car);
            }

            float closest = 100;
            float fourth = 0;
            float ninth = 0;
            int released = 0;

            for (int tick = 0; tick < (4 + phase.green) * 120; tick++)
            {
                float now = start + tick * Practice.StepSeconds;

                traffic.Step(driver, now, Practice.StepSeconds);

                for (int i = 1; i < traffic.Cars.Count; i++)
                {
                    var front = cars[i - 1];
                    var rear = cars[i];
                    float gap = Vector2.Distance(front.pos, rear.pos) - front.halfLength - rear.halfLength;

                    closest = Mathf.Min(closest, gap);
                }

                if (released == traffic.Cars.Count)
                {
                    break;
                }

                var first = cars[released];

                if (gate.Distance(first.pos) < first.halfLength)
                {
                    released++;

                    if (released == 4)
                    {
                        fourth = now;
                    }
                    else if (released == 9)
                    {
                        ninth = now;
                    }
                }
            }

            expect(closest > .4f, $"Keep space in the POSCO queue ({closest:F2} m)");

            if (left)
            {
                expect(released >= 6, $"Follow one another during a protected turn ({released}/{phase.green}s)");

                return;
            }

            float headway = (ninth - fourth) / 5;

            expect(released == 10 && headway > 1.5f && headway < 2.05f,
                $"Straight queue headway, vehicles 4–9 ({headway:F2} s)");
        }

        public static void TurnLanes(Traffic traffic, Action<bool, string> expect)
        {
            int[] leftBay = { 2978, 2219, 2212, 2214 };

            foreach (int site in leftBay)
            {
                foreach (int path in new[] { 0, 1 })
                {
                    var link = traffic.Turns.Find(item =>
                        (item.from.inner ?? item.from) == traffic.Paths[path] &&
                        item.stop.node.Site == site && item.left && !item.Scheduled);

                    expect(link != null && link.stop.HasArrow && link.stop.Program.leftLanes > 0,
                        $"Measured left connection {site} lane {path}");
                }
            }

            foreach (int path in new[] { 0, 1 })
            {
                bool turn = traffic.Turns.Exists(item => item.from == traffic.Paths[path] &&
                    item.stop.node.Site == 2217 && item.left);

                expect(turn == (path == 0), "Yeoksam west approach only has a mapped left lane");
            }

            foreach (int site in new[] { 2978, 2214 })
            {
                var entries = traffic.Turns.FindAll(item => item.stop.node.Site == site &&
                    !item.from.main && item.to.main && item.left);

                expect(entries.Count == 4, $"Two protected lanes in each direction at {site}");

                for (int side = 0; side < 2; side++)
                {
                    var first = traffic.Paths[side];
                    var second = traffic.Paths[side + 2];

                    expect(entries.Exists(link => link.to == first) && entries.Exists(link => link.to == second),
                        $"Separate protected outlets {site} approach {side}");
                }
            }
        }

        static int CrossedZebra(int approach)
        {
            // A turning car also passes the crossing at its own stop bar.
            return approach switch
            {
                0 => 2,
                1 => 3,
                2 => 1,
                _ => 0,
            };
        }

        static bool Compatible(Junction node, float time)
        {
            for (int i = 0; i < 4; i++)
            {
                var main = node.State(i, time);
                var opposite = node.State(i ^ 1, time);
                bool through = main == LightState.Green || main == LightState.Yellow;
                bool turn = node.LeftRemaining(i, time) > 0;

                if (turn && (opposite == LightState.Green || opposite == LightState.Yellow))
                {
                    return false;
                }

                if (!through && !turn)
                {
                    continue;
                }

                int across = (i ^ 2) & ~1;

                if (node.State(across, time) != LightState.Red || node.State(across + 1, time) != LightState.Red)
                {
                    return false;
                }

                if (through && (node.Walking(across, time) || node.Walking(across + 1, time)))
                {
                    return false;
                }

                if (turn && (node.Walking(i ^ 1, time) || node.Walking(CrossedZebra(i), time)))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
