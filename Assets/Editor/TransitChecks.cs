using System;
using System.Linq;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class TransitChecks
    {
        public static void Run(Ground ground, Junctions junctions, Action<bool, string> expect)
        {
            TestPedestrianLocality(ground, junctions, expect);
            TestCrossingWaves(ground, expect);
            TestScrambles(ground, expect);
            TestWalkerHeading(ground, expect);
            TestFirstStep(ground, expect);
            TestClearingTraffic(ground, expect);
            // The Gaenari zebra lies on the arc. The Eonju-ro crossing
            // starts several metres after the steering has straightened.
            TestRightTurnAtExit(ground, expect, TrafficDensity.Busy, 22, 27, 98, 15.96f);
            TestRightTurnAtExit(ground, expect, TrafficDensity.Normal, 7, 23, 235, 12.3f);
            TestStopBeforeRight(ground, expect);
            TestEnteringThroughTraffic(ground, expect);
            TestStoppedAtTurnLine(ground, expect);
            TestSkewFrontAtDogok(ground, expect);
            TestServiceMerge(ground, junctions, expect);
            TestBayMerge(ground, junctions, expect);
            TestCalls(ground, junctions, expect);
            TestConnections(ground, expect);
            TestDispatch(ground, expect);
        }

        static void TestDispatch(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var early = new Traffic(ground, network, 164, TrafficDensity.Light);
            var peak = new Traffic(ground, network, 164, TrafficDensity.Busy);

            foreach (var traffic in new[] { early, peak })
            {
                var lane = traffic.Lane("teheran-4.W");
                int buses = traffic.Cars.FindAll(car => car.lane == lane && car.kind == BodyKind.Bus).Count;

                expect(buses == ground.Transit.CoachCount(lane, traffic.Density),
                    $"The westbound fleet uses hourly stop counts at {Commute.Hour(traffic.Density)}");
                expect(buses >= 7, "Maintain service even when there are few passenger cars");
            }
        }

        static void TestConnections(Ground ground, Action<bool, string> expect)
        {
            var junctions = new Junctions(ground.Road);
            var traffic = new Traffic(ground, junctions);
            var west = traffic.Lane("teheran-4.W");
            var user = new Vehicle();
            var random = new System.Random(56);

            user.Place(new Vector2(126, 839), 0);

            foreach (var trip in ground.Transit.trips)
            {
                if (trip.origin != west.name)
                {
                    continue;
                }

                var bus = new TrafficCar(west, BodyKind.Bus, TransitData.Variant(trip.number), 11, random);
                var target = traffic.Lane(trip.outgoing);
                var station = ground.Transit.Stop(trip.after);
                int next = Array.IndexOf(trip.calls, station.id) + 1;
                int changes = 0;
                bool served = false;
                bool crossed = false;
                bool servedOrigin = false;

                traffic.ClearPopulation();
                traffic.Cars.Add(bus);
                // This sample includes a request at both consecutive stops.
                bus.transit = new BusService(ground, bus, traffic.Density, 1412, traffic);
                bus.Restore();

                if (trip.number == 341)
                {
                    var service = bus.transit.turn;
                    var ordinary = service.from.turns[service.stop];

                    bus.PlanTurn(service);
                    expect(service != ordinary && TrafficAudit.FollowsMarking(bus, ordinary),
                        "Confirm the service-specific outlet of a marked left turn");

                    var opposite = traffic.Lane("teheran.E").turns[traffic.Lane("teheran.E").StopAt(2978)];

                    expect(!TrafficAudit.FollowsMarking(bus, opposite),
                        "The same arrow on a different approach cannot serve this route");
                    bus.Restore();
                }

                bus.Locate(west.Along(station.Curb) - BusCall.DoorOffset);
                bus.speed = 0;

                for (int i = 0; i < 440 * 30 && !served; i++)
                {
                    var lane = bus.lane;
                    float now = i / 30f;

                    traffic.Step(user, now, 1f / 30);

                    if (bus.lane.mainIndex != lane.mainIndex && lane.main && bus.lane.main)
                    {
                        changes++;
                    }

                    servedOrigin |= bus.Boarding && bus.transit.Current.station == station;
                    crossed |= bus.lane == target;
                    served = bus.Boarding && bus.transit.Current.station.id == trip.calls[next];
                }

                int expected = trip.number == 341 ? 3 : trip.number == 740 ? 1 : 0;

                expect(servedOrigin && crossed && changes == expected && served,
                    $"Line {trip.number} changes {changes}/{expected} lanes and serves {trip.calls[next]} " +
                    $"after {station.id}, end {bus.lane.name} {bus.pos:F1}");
            }
        }

        static void TestPedestrianLocality(Ground ground, Junctions junctions, Action<bool, string> expect)
        {
            var people = new FootTraffic(ground, junctions);
            var near = new Vector2(-20, 2020.14f);
            var far = new Vector2(26, 121);
            var node = junctions.Closest(near);
            float time = node.Period + node.Approach(1).walk[0].at + 7;

            // Cars turning at Seolleung must already see people on the far
            // zebra when the camera approaches this district.
            people.UpdateAt(time, near, false);
            bool occupied = people.InPath(near, Vector2.left, 11);

            people.UpdateAt(time, far, false);
            bool visibleToCar = people.InPath(near, Vector2.left, 11);

            expect(occupied, "Seolleung north crosswalk occupied in the reference frame");
            expect(visibleToCar, "A turning driver sees walkers outside the player camera");
        }

        static void TestCrossingWaves(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var people = new FootTraffic(ground, network);
            int early = 0;

            foreach (var level in new[] { TrafficDensity.Light, TrafficDensity.Busy, TrafficDensity.Normal })
            {
                network.Configure(level);

                int total = 0;
                int opposing = 0;
                int groups = 0;
                int bothEnds = 0;
                bool clear = true;
                float narrowest = 10;

                foreach (var light in network.All)
                {
                    people.UpdateAt(0, light.center, false);

                    var queues = people.Nearby
                        .Where(person => person.node == light)
                        .GroupBy(person => person.zebra);

                    foreach (var queue in queues)
                    {
                        var group = queue.ToArray();
                        var way = queue.Key;
                        var direction = way.b.Position - way.a.Position;
                        int channel = light.Crossing(way.a.Position, way.b.Position);
                        var phase = light.Approach(channel).walk[0];
                        int along = 0;

                        total += group.Length;

                        if (group.Length >= 2)
                        {
                            groups++;
                        }

                        foreach (var person in group)
                        {
                            person.UpdateAt(phase.at + 5);

                            if (Vector2.Dot(person.Forward, direction) > 0)
                            {
                                along++;
                            }
                        }

                        if (along > 0 && along < group.Length)
                        {
                            opposing++;
                        }

                        if (group.Length >= 5)
                        {
                            bothEnds += Mathf.Min(along, group.Length - along);
                        }

                        for (int tick = 0; tick <= phase.Length * 2; tick++)
                        {
                            float now = phase.at + tick * .5f;

                            for (int i = 0; i < group.Length; i++)
                            {
                                var person = group[i];

                                person.UpdateAt(now);

                                if (tick == phase.Length * 2 && person.Moving)
                                {
                                    clear = false;
                                }

                                for (int j = 0; j < i; j++)
                                {
                                    float gap = (group[j].Position - person.Position).magnitude;

                                    narrowest = Mathf.Min(narrowest, gap);
                                }
                            }
                        }
                    }
                }

                if (level == TrafficDensity.Light)
                {
                    early = total;
                }

                expect(opposing == groups && opposing > 0,
                    $"{level} zebra groups arriving from both ends {opposing}/{groups}");
                expect(clear && narrowest > .72f,
                    $"{level} walkers clear the road in time, nearest on a shared zebra {narrowest:F3}m");
                expect(level == TrafficDensity.Light || total > 1.5f * early && bothEnds > 20,
                    $"{level} zebra travellers {total} against {early} early, near stations {bothEnds}");
            }
        }

        static void TestWalkerHeading(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var people = new FootTraffic(ground, network);
            int checks = 0;
            float dot = 1;
            bool aligned = true;

            foreach (var light in network.All)
            {
                people.UpdateAt(0, light.center, false);

                foreach (var person in people.Nearby)
                {
                    if (person.node != light)
                    {
                        continue;
                    }

                    var walk = person.zebra;
                    int lane = light.Crossing(walk.a.Position, walk.b.Position);
                    var phase = light.Approach(lane).walk[0];

                    person.UpdateAt(phase.at);

                    for (int i = 1; i < (phase.Length + 3) * 24; i++)
                    {
                        var last = person.Facing;

                        person.UpdateAt(phase.at + i / 24f);

                        var face = person.Facing;

                        dot = Mathf.Min(dot, Vector2.Dot(last, face));

                        if (person.Moving)
                        {
                            aligned &= Vector2.Dot(face, person.Forward) > .999f;
                        }
                        else if (Vector2.Dot(face, person.Forward) < 0)
                        {
                            aligned &= person.Forecast(.2f) == person.Position;
                            checks++;
                        }
                    }
                }
            }

            expect(checks > 500 && dot > .961f && aligned,
                $"Turn on the sidewalk without reversing the forecast ({checks} poses, minimum dot {dot:F3})");
        }

        static void TestScrambles(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var people = new FootTraffic(ground, network);

            foreach (var level in new[] { TrafficDensity.Light, TrafficDensity.Normal, TrafficDensity.Busy })
            {
                network.Configure(level);

                foreach (int site in new[] { 3006, 3055 })
                {
                    var node = network.All.Find(junction => junction.Site == site);
                    var gate = node.Approach(0).walk[0];

                    people.UpdateAt(0, node.center, false);

                    var walkers = people.Nearby.Where(person => person.node == node).ToArray();
                    float minimum = 30;

                    for (int cycle = 0; cycle < 64; cycle++)
                    {
                        float start = cycle * node.Period + gate.at;

                        for (int tick = 0; tick < 10 * gate.Length; tick++)
                        {
                            for (int i = 0; i < walkers.Length; i++)
                            {
                                var person = walkers[i];

                                person.UpdateAt(start + tick * .1f);

                                for (int j = 0; j < i; j++)
                                {
                                    var delta = person.Position - walkers[j].Position;

                                    minimum = Mathf.Min(minimum, delta.sqrMagnitude);
                                }
                            }
                        }
                    }

                    float closest = Mathf.Sqrt(minimum);

                    expect(closest >= .69f && closest < 4,
                        $"{level} scramble at {site} over 64 openings, nearest pedestrian {closest:F3}m");
                }
            }
        }

        static void TestFirstStep(Ground ground, Action<bool, string> expect)
        {
            var junctions = new Junctions(ground.Road);
            var people = new FootTraffic(ground, junctions);
            var traffic = new Traffic(ground, junctions, 6370, TrafficDensity.Busy) { Walkers = people };
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.Reset(user, 4);

            int checkedCars = 0;
            var insufficient = new System.Collections.Generic.List<int>();

            foreach (var car in traffic.Cars)
            {
                if (!car.visible || car.speed <= 1 || car.lane.block != null)
                {
                    continue;
                }

                float stopping = car.speed * .24f + car.speed * car.speed / 9;
                float sight = car.halfLength + stopping;
                var nose = car.pos + car.direction * (.5f * sight);

                checkedCars++;

                if (ground.NearCrosswalk(nose, .5f * sight))
                {
                    insufficient.Add(car.slot);
                }
            }

            expect(checkedCars > 250 && insufficient.Count == 0,
                $"Initial braking distance for {checkedCars} cars, missing room {string.Join(", ", insufficient)}");
        }

        static void TestClearingTraffic(Ground ground, Action<bool, string> expect)
        {
            var junctions = new Junctions(ground.Road);
            var people = new FootTraffic(ground, junctions);
            var traffic = new Traffic(ground, junctions, 6698) { Walkers = people };
            var user = new Vehicle();
            var path = traffic.Paths[22];
            var subject = traffic.Cars.Find(car => car.lane == path && car.kind == BodyKind.Sedan);
            var node = path.NextGate(new Vector2(-70, 1419)).node;
            float start = node.Period + node.Approach(0).walk[0].at - 3;
            float nearest = 10;

            user.Place(new Vector2(31, 1922), 0);
            traffic.Reset(user, start);

            foreach (var car in traffic.Cars)
            {
                car.Restore();
                car.Locate(-5000);
            }

            subject.Locate(path.Along(new Vector2(-7.53f, 1418.42f)));
            subject.speed = 9;

            for (int step = 0; step < 6 * 120; step++)
            {
                float now = start + step * Practice.StepSeconds;

                people.UpdateAt(now, user.Position, false);
                traffic.Step(user, now, Practice.StepSeconds);

                foreach (var walker in people.At(subject.pos))
                {
                    var delta = walker.Position - subject.pos;
                    float ahead = Mathf.Abs(Vector2.Dot(delta, subject.direction)) - subject.halfLength;
                    float side = Mathf.Abs(Plan.Cross(delta, subject.direction)) - subject.halfWidth;

                    nearest = Mathf.Min(nearest, Mathf.Max(ahead, side));
                }
            }

            expect(nearest > .4f, $"Predict pedestrians starting across Eonju-ro, margin {nearest:F2}m");
        }

        static void TestStoppedAtTurnLine(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 3157, TrafficDensity.Busy);
            var turn = traffic.Turns.Find(link =>
                link.stop.node.Site == 2217 && link.stop.approach == 0 && !link.left);
            var random = new System.Random(25);
            var driver = new Vehicle();
            var queued = new TrafficCar(turn.from, BodyKind.Taxi, 3, 12, random);
            var crossing = new TrafficCar(turn.to, BodyKind.Suv, 2, 11, random);
            var gate = turn.to.StopAt(turn.stop.node.Site);

            driver.Place(new Vector2(50, 2211), 0);
            traffic.ClearPopulation();
            traffic.Cars.Add(queued);
            traffic.Cars.Add(crossing);
            queued.Restore();
            queued.Locate(turn.from.Along(turn.stop.point) - queued.halfLength);
            queued.Locate(queued.travel + turn.stop.Distance(queued.pos) - queued.halfLength + .015f);
            queued.PlanTurn(turn);
            queued.stopped = true;
            crossing.Restore();
            crossing.Locate(turn.to.Along(gate.point) - crossing.halfLength - 2);
            crossing.planned = gate;

            for (int i = 0; i < 5 * 120; i++)
            {
                traffic.Step(driver, 120 + i * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(crossing.rolling > 6 && queued.rolling < .1f,
                $"Taxi stopped on the bar does not occupy the box ({crossing.rolling:F1} m)");
        }

        static void TestSkewFrontAtDogok(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 4083, TrafficDensity.Normal);
            var turn = traffic.Turns.Find(link => link.stop.node.Site == 3019 &&
                link.stop.approach == 1 && !link.left);
            var random = new System.Random(2250);
            var driver = new Vehicle();
            var waiting = new TrafficCar(turn.from, BodyKind.Sedan, 1, 11, random);
            var crossing = new TrafficCar(turn.to, BodyKind.Sedan, 3, 11, random);
            var gate = turn.to.StopAt(turn.stop.node.Site);

            driver.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            traffic.Cars.Add(waiting);
            traffic.Cars.Add(crossing);

            waiting.Restore();
            waiting.Locate(turn.from.Along(turn.stop.point) - waiting.halfLength);
            waiting.PlanTurn(turn);
            waiting.stopped = true;

            for (int i = 0; i < 3; i++)
            {
                var front = waiting.pos + waiting.Axis * waiting.halfLength;

                waiting.Locate(waiting.travel + turn.stop.Distance(front) + .0385f);
            }

            var nose = waiting.pos + waiting.Axis * waiting.halfLength;

            crossing.Restore();
            crossing.Locate(turn.to.Along(gate.point) - crossing.halfLength - 1.2f);
            crossing.planned = gate;

            for (int i = 0; i < 6 * 120; i++)
            {
                traffic.Step(driver, gate.FirstGreen.at + i * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(waiting.lane.NextGate(nose) == turn.stop && crossing.rolling > 10,
                $"Dogok skew bar, queued nose {turn.stop.Distance(nose):F4}m, " +
                $"cross-traffic advanced {crossing.rolling:F1}m");
        }

        static void TestEnteringThroughTraffic(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 7213, TrafficDensity.Normal);
            var driver = new Vehicle();
            var turn = traffic.Turns.Find(link => link.from == traffic.Paths[24] && link.to == traffic.Paths[7]);
            var through = traffic.Connections.Find(link => link.gate.node == turn.stop.node &&
                link.from.inner == turn.to);
            var random = new System.Random(17);
            var taxi = new TrafficCar(through.from, BodyKind.Taxi, 1, 12.43f, random);
            var waiting = new TrafficCar(turn.from, BodyKind.Sedan, 2, 10.7f, random);
            float closest = 100;
            float crossed = 0;
            float exit = 0;

            driver.Place(new Vector2(390, 1640), 0);
            traffic.ClearPopulation();
            traffic.Cars.Add(taxi);
            traffic.Cars.Add(waiting);
            taxi.Restore();
            taxi.Locate(through.from.Along(new Vector2(-14, 2131)));
            taxi.speed = 12.43f;
            taxi.planned = through.gate;
            waiting.Restore();
            waiting.PlanTurn(turn);
            waiting.Locate(turn.from.Along(turn.stop.point) - waiting.halfLength - 1.74f);

            for (int i = 0; i < 36 * 120; i++)
            {
                float now = 251 + i * Practice.StepSeconds;

                traffic.Step(driver, now, Practice.StepSeconds);

                if (exit == 0 && taxi.travel > turn.exit)
                {
                    exit = now;
                }

                if (crossed == 0 && turn.stop.Distance(waiting.pos) < waiting.halfLength)
                {
                    crossed = now;
                }

                closest = Mathf.Min(closest, Vector2.Distance(taxi.pos, waiting.pos));
            }

            expect(exit > 0 && crossed > exit && closest > 6,
                $"Seolleung right turn yields to the through lane ({crossed:F1}s vs {exit:F1}s, {closest:F2}m)");
        }

        static void TestStopBeforeRight(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var people = new FootTraffic(ground, network);
            var traffic = new Traffic(ground, network, 7213, TrafficDensity.Busy) { Walkers = people };
            var driver = new Vehicle();
            var turn = traffic.Turns.Find(link => link.from == traffic.Paths[26] && link.to == traffic.Paths[22]);
            var car = traffic.Cars.Find(item => item.lane == turn.from && item.kind == BodyKind.Sedan);
            float stopped = 0;
            float crossed = 0;
            bool sawWalker = false;

            // Start during the near zebra's green. The driver must make
            // a full stop even if the crossing would be clear at arrival.
            driver.Place(new Vector2(453, 1922), 0);
            traffic.Reset(driver, 99);
            traffic.ClearPopulation();
            traffic.Cars.Add(car);
            car.Restore();
            car.turn = turn;
            car.indicator = 1;
            car.Locate(turn.from.Along(turn.stop.point) - car.halfLength - 8);
            car.speed = 3.5f;

            for (int step = 0; step < 60 * 120; step++)
            {
                float now = 99 + step * Practice.StepSeconds;

                people.UpdateAt(now, turn.stop.point, false);
                traffic.Step(driver, now, Practice.StepSeconds);

                float distance = turn.stop.Distance(car.pos + car.direction * car.halfLength);

                if (distance >= 0 && distance < 3.5f && car.speed < .06f)
                {
                    stopped += Practice.StepSeconds;
                }

                if (distance < 0 && crossed == 0)
                {
                    crossed = now;
                    sawWalker = people.InPath(car.pos, turn.from.axis, 17);
                }

                if (car.lane == turn.to)
                {
                    break;
                }
            }

            expect(crossed > 0 && stopped > .6f && turn.stop.At(crossed) == LightState.Red,
                $"Right on red only from a standstill, stopped {stopped:F2}s, crossing at {crossed:F1}");
            expect(car.lane == turn.to && !sawWalker && crossed >= 108,
                "Wait for the pedestrian and complete the turn when the receiving road clears");
        }

        static void TestRightTurnAtExit(
            Ground ground, Action<bool, string> expect,
            TrafficDensity density, int from, int to, float start, float remaining)
        {
            var network = new Junctions(ground.Road);
            var people = new FootTraffic(ground, network);
            var traffic = new Traffic(ground, network, 9314, density) { Walkers = people };
            var driver = new Vehicle();
            var turn = traffic.Turns.Find(link =>
                (link.from.inner ?? link.from) == traffic.Paths[from] && link.to == traffic.Paths[to]);
            var car = new TrafficCar(turn.from, BodyKind.Sedan, 0, 11, new System.Random(42));
            float closest = 30;
            bool yielded = false;

            driver.Place(new Vector2(453, 1922), 0);
            traffic.Reset(driver, start);
            traffic.ClearPopulation();
            traffic.Cars.Add(car);
            car.Restore();
            car.Locate(turn.begin);
            car.PlanTurn(turn);
            car.Advance(turn.begin + turn.length - remaining);
            car.speed = 4.4f;

            for (int tick = 0; tick < 28 * 120; tick++)
            {
                float now = start + tick * Practice.StepSeconds;

                people.UpdateAt(now, driver.Position, false);
                traffic.Step(driver, now, Practice.StepSeconds);
                yielded |= now < start + 18 && car.speed < .3f;

                foreach (var walker in people.At(car.pos))
                {
                    if (!walker.Moving)
                    {
                        continue;
                    }

                    var difference = walker.Position - car.pos;
                    float side = Mathf.Abs(Plan.Cross(difference, car.direction)) - car.halfWidth;
                    float length = Mathf.Abs(Vector2.Dot(difference, car.direction)) - car.halfLength;

                    closest = Mathf.Min(closest, Mathf.Max(side, length));
                }
            }

            expect(yielded && closest > .5f && car.lane == turn.to,
                $"Yield at exit {from}–{to}, then complete the right turn, clearance {closest:F2}m");
        }

        static void TestCalls(Ground ground, Junctions junctions, Action<bool, string> expect)
        {
            var stations = ground.Transit.stops;
            var traffic = new Traffic(ground, junctions, 3157);
            var lane = traffic.Paths[6];
            var seolleung = Array.Find(stations, station => station.id == 23259);
            var posco = Array.Find(stations, station => station.id == 23260);
            var line = seolleung.Find(146);

            expect(stations.Length == 22 && ground.Transit.weekdays == 21, "22 stops and 21 weekdays");
            TestPlatforms(ground, traffic, expect);
            expect(line.At(TrafficDensity.Normal).On > 22 && line.At(TrafficDensity.Busy).On < 3,
                "Load direction changes at the same stop by time of day");

            var bus = new TrafficCar(lane, BodyKind.Bus, 0, 11, new System.Random(27));
            float gap = 200;
            float leader = 10;
            float point = lane.Along(seolleung.Curb) - BusCall.DoorOffset;

            bus.transit = new BusService(ground, bus, TrafficDensity.Normal, 98);
            bus.speed = 1;
            bus.Locate(point - .4f);
            bus.ServeStop(12, ref gap, ref leader);
            expect(!bus.Boarding, "No exchange on a rolling bus");
            bus.speed = 0;
            bus.Locate(point);
            bus.ServeStop(13, ref gap, ref leader);

            var service = bus.transit;
            var frame = new ScenePose();
            float duration = Mathf.Max(service.Board * 1.93f, service.Alight * 1.53f) + 3;

            expect(bus.Boarding && service.Board > 10 && service.Alight > 0, "Morning stop with two passenger streams");
            expect(Mathf.Abs(duration - service.Dwell) < .02f, "Front and rear doors work at the same time");
            frame.Add(bus, 15);

            TestPassengers(ground, bus, expect);
            bus.ServeStop(13 + duration + .01f, ref gap, ref leader);
            expect(!bus.Boarding, "Leave only after both doors have closed");

            var pose = frame.Cars[0];
            var visit = frame.Buses[0];

            expect(pose.entry == 255 && pose.exit == 255 && visit.board == service.Board &&
                visit.station == seolleung && visit.elapsed == 2, "Replay retains the open doors and rider counts");

            var sign = ground.Transit.trips[pose.sign];

            expect(sign.number == 146 && sign.origin == lane.name && sign.via == "선릉역  삼성역",
                "The replay keeps the direction of the original trip");

            bus.transit = new BusService(ground, bus, TrafficDensity.Light, 55);
            bus.Locate(lane.Along(posco.Curb) - BusCall.DoorOffset);
            bus.ServeStop(120, ref gap, ref leader);
            pose = new TrafficPose(bus, 122);

            expect(bus.transit.Board == 0 && bus.transit.Alight > 0, "Early alighting-only reference stop");
            expect(pose.entry == 0 && pose.exit == 255, "Do not open the front door without boarding");
        }

        static void TestPlatforms(Ground ground, Traffic traffic, Action<bool, string> expect)
        {
            int platforms = 0;

            foreach (var station in ground.Transit.stops)
            {
                var lane = traffic.Lane(station.lane);
                var call = new BusCall(ground, lane, station, station.lines[0], TrafficDensity.Normal);
                var center = lane.At(call.travel) + call.shift * lane.right;
                var door = center + lane.Direction(call.travel) * BusCall.DoorOffset + lane.right * 1.24f;
                float opening = Vector2.Dot(station.Curb - door, lane.right);

                expect(lane.axis == station.Forward && !ground.Paved(station.Shelter),
                    $"Shelter on the correct side of stop {station.id}");
                expect(station.LinePosition(1, 0, out var place) && !ground.Paved(place),
                    $"Room to wait at stop {station.id}");
                expect(opening > .01f && opening < 1.85f,
                    $"Boarding gap at stop {station.id} is {opening:F2} m");

                if (station.Median)
                {
                    expect(opening < .68f, $"Close approach at central platform {station.id}");
                    platforms++;
                }
            }

            var central = Array.Find(ground.Transit.stops, stop => stop.id == 22009);

            expect(platforms == 6, "Both platforms at three median stops");
            expect(!central.Find(421).At(TrafficDensity.Light).Operating &&
                central.Find(421).At(TrafficDensity.Normal).Operating,
                "No southbound 421 service sampled on weekdays at 06:00");
        }

        static void TestQueueRhythm(TrafficCar bus, Action<bool, string> expect)
        {
            int pauses = 0;
            int staggered = 0;
            int advances = 0;
            float maximumSpeed = 0;
            var previous = new BusVisit(bus, bus.transit.Arrival);

            for (int tick = 1; tick <= 180; tick++)
            {
                var now = new BusVisit(bus, bus.transit.Arrival + tick / 30f);

                if (now.Boarding(5, out var fifth) && now.Boarding(8, out var eighth) &&
                    previous.Boarding(5, out var earlier))
                {
                    float speed = (fifth.position - earlier.position).magnitude * 30;

                    maximumSpeed = Mathf.Max(maximumSpeed, speed);

                    if (tick > 45 && !fifth.walking && speed < .015f)
                    {
                        pauses++;
                    }

                    if (fifth.walking != eighth.walking)
                    {
                        staggered++;
                    }

                    if (fifth.walking && speed > .28f)
                    {
                        advances++;
                    }
                }

                previous = now;
            }

            expect(pauses > 30 && advances > 22 && staggered > 8 && maximumSpeed < 1.55f,
                $"Advance in turns, then rest both feet, pauses {pauses}, steps {advances}, " +
                $"distinct rhythms {staggered}, peak {maximumSpeed:F2} m/s");
        }

        static void TestPassengers(Ground ground, TrafficCar bus, Action<bool, string> expect)
        {
            var approach = new BusVisit(bus, bus.transit.Arrival);
            var open = new BusVisit(bus, bus.transit.Arrival + 2);
            var finished = new BusVisit(bus, bus.transit.Arrival + bus.transit.Dwell - .5f);

            expect(approach.Boarding(0, out var head) && !ground.Paved(head.position),
                "Line starts on the pavement");
            expect(open.Boarding(0, out var step) && step.walking &&
                (step.position - open.front).sqrMagnitude < .25f, "Step through the front portal");
            expect(!approach.Alighting(0, out _) && open.Alighting(0, out var exit) &&
                exit.walking && (exit.position - open.rear).sqrMagnitude < 2,
                "Step down through the rear portal");
            expect(!finished.Boarding(bus.transit.Board - 1, out _), "Last boarding finishes before closing");

            TestQueueRhythm(bus, expect);

            int visible = 0;
            int blocked = 0;

            foreach (var station in ground.Transit.stops)
            {
                for (int i = 0; i < 48; i++)
                {
                    if (!station.LinePosition(i, i, out Vector2 position))
                    {
                        continue;
                    }

                    visible++;

                    if (ground.Paved(position))
                    {
                        blocked++;
                    }
                }
            }

            expect(visible > 450 && blocked == 0, $"Queue spots on the footway {visible - blocked}/{visible}");
        }

        static void TestServiceMerge(Ground ground, Junctions junctions, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, junctions, 5468, TrafficDensity.Busy);
            var source = traffic.Lane("teheran-4.W");
            var receiving = traffic.Lane("teheran-3.W");
            var user = new Vehicle();
            var bus = new TrafficCar(source, BodyKind.Bus, TransitData.Variant(740), 11, new System.Random(4));
            var follower = new TrafficCar(receiving, BodyKind.Sedan, 0, 12, new System.Random(256));
            float position = source.Along(new Vector2(-13.2f, -243.45f));
            float closest = 100;
            float braking = 0;

            traffic.ClearPopulation();
            user.Place(new Vector2(31, 1922), 0);
            bus.transit = new BusService(ground, bus, traffic.Density, 1412, traffic);
            bus.Restore();
            bus.Locate(position);
            traffic.Cars.Add(bus);

            follower.Restore();
            follower.slot = 1;
            follower.Locate(position - 19.8f);
            follower.speed = 5;
            traffic.Cars.Add(follower);

            for (int i = 0; i < 14 * 120; i++)
            {
                traffic.Step(user, 138 + i * Practice.StepSeconds, Practice.StepSeconds);

                float space = bus.travel - follower.travel - bus.halfLength - follower.halfLength;

                closest = Mathf.Min(closest, space);
                braking = Mathf.Min(braking, follower.acceleration);
            }

            expect(bus.lane == receiving && closest > .6f && braking > -4.3f,
                $"Leave a usable space for line 740 through its merge ({closest:F2} m, {braking:F2} m/s²)");
        }

        static void TestBayMerge(Ground ground, Junctions junctions, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, junctions, 34949, TrafficDensity.Busy);
            var user = new Vehicle();
            var lane = traffic.Paths[7];
            var bus = traffic.Cars.Find(car => car.lane == lane && car.kind == BodyKind.Bus);
            var thru = traffic.Cars.FindAll(car => car.lane == lane && car.kind == BodyKind.Sedan);
            var station = Array.Find(ground.Transit.stops, item => item.id == 23218);
            float travel = lane.Along(station.Curb) - BusCall.DoorOffset;
            float time = 290;
            float gap = 200;
            float leader = 12;

            user.Place(new Vector2(31, 1922), 0);
            traffic.Reset(user, time);

            foreach (var car in traffic.Cars)
            {
                car.Restore();
                car.Locate(-5000);
                car.speed = 0;
            }

            bus.Locate(travel);
            bus.ServeStop(time, ref gap, ref leader);
            bus.Locate(travel);
            expect(bus.transit.InBay && bus.transit.Dwell > 3, "The bus has stopped in bay 23218");

            var beside = thru[0];
            var behind = thru.FindLast(car => car.patience > .35f);

            beside.Locate(travel);
            float tight = bus.halfLength + behind.halfLength + .45f;
            float ready = time + bus.transit.Dwell + 6;

            behind.Locate(travel - tight);
            expect(!bus.transit.OffersRoom(bus, behind, ready),
                "With just 45 cm behind the bus a stopped car must clear the bay first");

            behind.Locate(travel - 17);
            behind.speed = 1;
            time += bus.transit.Dwell + 6;

            traffic.Step(user, time, Practice.StepSeconds);
            expect(bus.Boarding && beside.clearRoad > 15, "Wait in bay until the car alongside clears");
            expect(behind.aheadCar == bus && behind.clearRoad > 7 && behind.clearRoad < 11,
                $"Leave room for the signalling bus, found {behind.clearRoad:F2}m");

            // Rebuild the approach with a car arriving at about 39 km/h.
            // The first driver is still beside the bus. A courtesy stop
            // must survive the initial lag between pedal and deceleration.
            traffic.ClearPopulation();
            traffic.Cars.Add(bus);
            traffic.Cars.Add(beside);
            traffic.Cars.Add(behind);
            bus.slot = 0;
            beside.slot = 1;
            behind.slot = 2;
            beside.stopped = true;
            behind.Restore();
            behind.Locate(travel - 39.5f);
            behind.speed = 10.8f;
            behind.cooldown = 12;

            for (int tick = 0; tick < 10 * 120; tick++)
            {
                traffic.Step(user, time + tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            float rear = bus.travel - behind.travel - bus.halfLength - behind.halfLength;

            expect(bus.Boarding && rear > .75f && rear < 3 && behind.speed < .15f,
                $"Hold the bus gap under braking ({rear:F2} m, {behind.speed:F2} m/s)");

            beside.Locate(travel + 23);
            time += 10;
            gap = 200;
            bus.ServeStop(time + 1, ref gap, ref leader);
            expect(!bus.Boarding, "Take the opening after that car has cleared the bay");
        }
    }
}
