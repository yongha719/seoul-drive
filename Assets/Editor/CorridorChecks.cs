using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static partial class CorridorChecks
    {
        static TrafficCar Place(
            Traffic traffic,
            TrafficPath lane,
            float at,
            float speed,
            float cruise = 10,
            BodyKind kind = BodyKind.Sedan)
        {
            var car = new TrafficCar(lane, kind, 3, cruise, new System.Random(256));

            car.Restore();
            car.Locate(lane.Along(lane.guide.Origin(at)));
            car.speed = speed;
            car.slot = traffic.Cars.Count;
            traffic.Cars.Add(car);

            return car;
        }

        internal static void Run(Ground ground, Action<bool, string> expect, Action<string> note)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network);
            var junctions = new HashSet<int>();
            var main = traffic.Lane("teheran-4.E");

            foreach (var move in ground.Guides.turns)
            {
                var link = traffic.Turns.Find(item =>
                    item.stop.node.Site == move.site &&
                    item.from.name == move.incoming && item.to.name == move.outgoing);

                expect(link != null, $"Connect {move.incoming} to {move.outgoing} at {move.site}");
                junctions.Add(move.site);
            }

            expect(main.NextGate(main.At(main.entryOffset))?.node.Site == 2978,
                "Curb lane opens after Jinheung on the eastbound approach");
            expect(traffic.Turns.Exists(t => t.stop.node.Site == 3054 && t.exclusive &&
                t.from == traffic.Lane("teheran-4.W") && !t.left),
                "Fourth westbound lane turns north at Jinheung");
            note($"{traffic.Turns.Count} permitted movements at {junctions.Count} junctions");

            TestParallelSignals(traffic, network, expect, note);
            TestTerminalApproach(traffic, expect);
            TestSweptBodies(ground, traffic, expect, note);
            TestStreetNames(traffic, ground, network, expect, note);
            TestDecisionPacing(traffic, expect);
            TestUpstreamOrder(ground, expect);
            TestEntryCalendar(expect);
            TestSteadyPlatoon(ground, expect, note);
            TestQueueWakeUp(ground, expect, note);
            TestDriverDecisions(traffic, expect);
            TestMeasuredFlows(ground, expect);
            TestCorridorPace(ground, expect);
            TestFlowResponse(ground, expect);
            TestDemandValidation(ground, network, expect);
            TestLeftSplits(traffic, ground, expect);
            TestStationTurn(traffic, ground, expect);
            TestPassingTraffic(ground, expect);
            TestUpstreamZebra(traffic, expect);
            TestInitialSpeeds(ground, network, expect, note);
            TestWaitingSpace(ground, expect);
            TestRollingQueue(ground, expect);
            TestTurningQueue(ground, expect);
            TestClearanceAtSeolleung(ground, expect);
            TestSlowQueueBeforeWalk(ground, expect);
            TestDownstreamMotion(ground, expect);
            TestSharedBusTurn(ground, expect);
            TestDiagonalRight(ground, expect);
            TestStandingQueueInsideBend(ground, expect);
            TestScrambleRelease(ground, expect);
            TestMovingArrow(ground, expect);
            TestDelayedTurn(ground, expect);
            TestLeftBeforeZebra(ground, expect);
            TestArrowAtStoppingDistance(ground, expect);
            TestWaitInsideCorner(ground, expect);
            TestSlowingBeforeCrosswalk(ground, expect);
            TestSkewClearance(ground, expect);
            TestLongTail(ground, expect);
            TestMovingExitQueue(ground, expect);
            TestQueueRelease(ground, expect);
            TestClearedTurn(ground, expect);
            TestSeparateJunctions(ground, expect);
            TestOccupiedIntersection(ground, expect);
            TestLeftWithNoExit(ground, expect);
            TestLongLeftCrossing(ground, expect);
            TestMovingExit(ground, expect);
            TestTailAtCorner(ground, expect);
            TestAlleyLook(ground, expect);
            TestEntryRoutes(ground, traffic, expect);
            TestServiceAreas(ground, traffic, expect);
            TestTaxiRank(ground, expect);
            TestPassAtCurb(ground, expect);
            TestHiddenStop(ground, expect);
            TestMergeTowardQueue(ground, expect);
            TestCurbIntent(ground, expect);
            TestRiderTraffic(ground, expect);
            TestAlleyCrossing(ground, expect);
            TestJoiningTraffic(ground, expect);
            TestOfferInQueue(ground, expect);
            TestBrokenOffer(ground, expect);
            TestDischargingQueue(ground, expect);
            TestOfferOnApproach(ground, expect);
            TestClosingRow(ground, expect);
            TestEarlyOffer(ground, expect, true, BodyKind.Sedan);
            TestEarlyOffer(ground, expect, false, BodyKind.Sedan);
            TestEarlyOffer(ground, expect, true, BodyKind.Scooter);
            TestJoinStoppedRow(ground, expect);
            TestOpenMouth(ground, expect, 12.31f);
            TestQueueAcrossMouth(ground, expect, false);
            TestQueueAcrossMouth(ground, expect, true);
            TestOpenMouth(ground, expect, 11.83f);
            TestShortReceivingSpace(ground, expect, false);
            TestShortReceivingSpace(ground, expect, true);
            TestLastLeft(ground, expect);
            TestDilemmaAtBangbang(ground, expect);
            TestRightBehindThroughCar(ground, expect);
            TestFollowingAtAmber(traffic, expect);
            TestSpeedOnBend(traffic, expect, note);
            TestLaneEnds(traffic, expect);
            TestInterruptedMerge(traffic, expect);
        }

        static void TestParallelSignals(
            Traffic traffic, Junctions network, Action<bool, string> expect, Action<string> note)
        {
            int checks = 0;
            int roads = 0;

            foreach (var lane in traffic.Paths)
            {
                var next = lane.towardCurb;

                if (next == null || lane.main)
                {
                    continue;
                }

                roads++;

                foreach (var gate in network.Gates)
                {
                    var left = lane.StopAt(gate.node.Site);
                    var right = next.StopAt(gate.node.Site);
                    float at = lane.Along(gate.point);

                    if ((gate != left && gate != right) || gate.MedianOnly ||
                        at < Mathf.Max(lane.entryOffset, next.entryOffset) ||
                        at > Mathf.Min(lane.DrivingEnd, next.DrivingEnd))
                    {
                        continue;
                    }

                    checks++;
                    expect(left == right,
                        $"Shared stop at {gate.node.Site} for {lane.name} and {next.name}");
                }
            }

            expect(roads >= 28 && checks > 100,
                "Cover all adjacent through streams including the outer districts");
            note($"Adjacent lane signals {checks} across {roads} directional lane pairs");
        }

        static void TestTerminalApproach(Traffic traffic, Action<bool, string> expect)
        {
            var west = traffic.Lane("teheran-4.W");
            var turn = west.turns[west.StopAt(3054)];
            var adjacent = traffic.Lane("teheran-3.W");
            var probe = new TrafficCar(adjacent, BodyKind.Sedan, 1, 11, new System.Random(502));

            expect(west.SpawnLength + west.entryOffset < turn.begin,
                "No fourth lane starting behind the Jinheung turn");
            expect(adjacent.SpawnLength + adjacent.entryOffset > turn.begin + 120,
                "Third lane continues west on Seocho-daero");

            bool available = false;

            for (float s = turn.begin; s < adjacent.length; s += .5f)
            {
                probe.Locate(s);
                available |= traffic.CanCrossAt(probe, west);
            }

            expect(!available, "A dashed line outside the approach cannot re-open the fourth lane");
        }

        static bool FitsBody(Ground ground, Vector2 center, Vector2 heading, bool coach)
        {
            var half = Plan.Right(heading) * (coach ? 1.24f : .94f);
            var step = heading * (coach ? 5.33f : 2.38f);

            for (int i = -1; i <= 1; i++)
            {
                var p = center + step * i;

                if (!ground.Paved(p + half) || !ground.Paved(p - half))
                {
                    return false;
                }
            }

            return true;
        }

        static void TestSweptBodies(
            Ground ground, Traffic traffic, Action<bool, string> expect, Action<string> note)
        {
            var coachTurns = new HashSet<TurnLink>();
            int poses = 0;

            foreach (var bus in traffic.Cars)
            {
                if (bus.transit?.turn != null)
                {
                    coachTurns.Add(bus.transit.turn);
                }
            }

            foreach (var link in traffic.Turns)
            {
                bool coach = coachTurns.Contains(link);
                int steps = Mathf.CeilToInt(link.length / .1f);
                int outside = 0;

                for (int i = 0; i <= steps; i++)
                {
                    link.Sample(link.length * i / steps, out var point, out var direction);
                    poses++;

                    if (!FitsBody(ground, point, direction, coach))
                    {
                        outside++;
                    }
                }

                expect(outside == 0,
                    $"Swept body at {link.stop.node.Site} from {link.from.name} to {link.to.name}, {outside} outside");
            }

            foreach (var lane in traffic.Paths)
            {
                if (lane.guide == null)
                {
                    continue;
                }

                float end = lane.DrivingEnd;
                int outside = 0;

                for (float s = lane.entryOffset; s < end; s += .24f)
                {
                    poses++;

                    if (!FitsBody(ground, lane.At(s), lane.Direction(s), lane.busLane))
                    {
                        outside++;
                    }
                }

                expect(outside == 0, $"Swept body of {lane.name}, {outside} outside");
            }

            expect(coachTurns.Count >= 3, "Check the full coach overhang on scheduled turns");
            note($"{poses} swept bodies, {traffic.Turns.Count} turns including {coachTurns.Count} coach turns");
        }

        static void TestStreetNames(
            Traffic traffic, Ground ground, Junctions nodes,
            Action<bool, string> expect, Action<string> note)
        {
            int tested = 0;
            int names = 0;
            int correct = 0;
            int reversed = 0;

            foreach (TrafficPath lane in traffic.Paths)
            {
                var avenue = lane.guide?.avenue;

                if (avenue == null || avenue.local || lane.length < 300)
                {
                    continue;
                }

                for (float s = lane.entryOffset + 30; s < lane.length - 30; s += 5)
                {
                    var point = lane.At(s);

                    if (nodes.Closest(point, 33) != null)
                    {
                        continue;
                    }

                    var heading = lane.Direction(s);
                    float station = avenue.alongX ? point.x : point.y;
                    var rule = avenue.At(station);
                    var match = ground.Streets.Find(point, heading);

                    names += match.name == rule.name && match.limit == rule.limit ? 1 : 0;
                    correct += match.wrongWay ? 0 : 1;
                    reversed += ground.Streets.Find(point, -heading).wrongWay ? 1 : 0;
                    tested++;
                }
            }

            note($"Arterial references {names}/{tested} identified, {correct} forward, {reversed} reversed");
            expect(tested > 15000 && names > tested * .997f, "Street and speed across the main roads");
            expect(correct > tested * .999f && reversed > tested * .998f, "Heading on a separated carriageway");
        }

        static void TestDecisionPacing(Traffic traffic, Action<bool, string> expect)
        {
            var user = new Vehicle();
            float dt = Practice.StepSeconds;
            int population = traffic.Cars.Count;
            int decisions = 0;
            int peak = 0;

            user.Place(new Vector2(31, 1922), 0);
            traffic.Reset(user, 4);
            traffic.Step(user, 4, dt);
            expect(traffic.LastDecisions == population, "All cars plan before the first motion");

            for (int i = 1; i <= 120; i++)
            {
                traffic.Step(user, 4 + i * dt, dt);
                decisions += traffic.LastDecisions;
                peak = Math.Max(peak, traffic.LastDecisions);
            }

            expect(decisions == population * 12, "Every driver has twelve decisions per second");
            expect(peak <= (population + 9) / 10, $"Bound the decision batch, peak {peak} for {population}");
        }

        static void TestQueueWakeUp(Ground ground, Action<bool, string> expect, Action<string> note)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 413, TrafficDensity.Light);
            var lane = traffic.Lane("teheran-2.E");
            var next = traffic.Lane("teheran-3.E");
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();

            var back = Place(traffic, lane, 178, 0);
            var lead = Place(traffic, lane, 184.05f, 0);
            int waiting = 0;
            int firstRoll = -1;
            int response = -1;

            lead.stopped = true;

            for (int tick = 0; tick < 6 * 120; tick++)
            {
                if (tick == 2 * 120)
                {
                    expect(back.holdingBrake && back.braking && back.aheadCar == lead,
                        "Stationary followers still see the immediate leader");

                    lead.stopped = false;
                }

                traffic.Step(user, 21 + tick * Practice.StepSeconds, Practice.StepSeconds);

                if (back.holdingBrake)
                {
                    waiting++;
                }

                if (firstRoll < 0 && lead.speed > .05f)
                {
                    firstRoll = tick;
                }

                if (response < 0 && back.speed > .05f)
                {
                    response = tick;
                }
            }

            note($"Queue wake-up, held {waiting} ticks, lead {firstRoll}, follower {response}");
            expect(firstRoll >= 240 && response > firstRoll && response - firstRoll < 200,
                "A brake hold ends when the queue moves after a normal reaction delay");

            traffic.ClearPopulation();

            var driver = Place(traffic, lane, 178, 0);

            driver.stopped = true;

            for (int i = 0; i < 180; i++)
            {
                traffic.Step(user, 29 + i * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(driver.holdingBrake, "Stationary car settled between decisions");
            driver.Merge(next, .5f, 3.7f);
            expect(!driver.holdingBrake && driver.destination == next, "A new merge immediately wakes a held car");
        }

        static void TestSteadyPlatoon(Ground ground, Action<bool, string> expect, Action<string> note)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 413, TrafficDensity.Light);
            var lane = traffic.Lane("teheran-2.E");
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);

            float Follow(float pace, float acceleration, float distance)
            {
                traffic.ClearPopulation();

                var back = Place(traffic, lane, 178, 10, 10);
                var front = Place(traffic, lane, 178 + distance, pace, 10);

                front.acceleration = acceleration;
                traffic.Step(user, 21, Practice.StepSeconds);

                expect(back.aheadCar == front, "Same-lane response uses the actual leader");

                return back.targetAcceleration;
            }

            float steady = Follow(10, 0, 20);
            float braking = Follow(10, -3.5f, 20);
            float closing = Follow(7, 0, 15);

            note($"Platoon acceleration, steady {steady:F2}, braking {braking:F2}, closing {closing:F2}");
            expect(steady >= -.53f && steady <= 0, $"Avoid brake waves at cruise speed, got {steady:F2}");
            expect(braking < steady - .45f, "Restore defensive headway as a lead car starts braking");
            expect(closing < -2, "Continue to brake for a slower leader at short range");
        }

        static void TestMeasuredFlows(Ground ground, Action<bool, string> expect)
        {
            var reference = ground.Flows;
            int links = 0;

            foreach (var row in reference.directions)
            {
                expect(row.positions.Length == row.links.Length + 1,
                    $"Cross section count for {row.road}");

                links += row.links.Length;
            }

            var north = reference.Find("강남대로", false);
            var south = reference.Find("강남대로", true);
            var inner = reference.Find("논현로", true);

            expect(reference.weekdays == 21 && links == 80, "Complete district weekday lookup");
            expect(north.At(TrafficDensity.Busy).flow == 1567 &&
                south.At(TrafficDensity.Busy).flow == 1873 &&
                south.At(TrafficDensity.Light).flow == 826, "D-35 directional count reference");
            expect(inner.At(TrafficDensity.Busy).flow == 0 && inner.At(TrafficDensity.Busy).kph > 10,
                "Speed study without a detector must not generate a measured count");
        }

        static void TestCorridorPace(Ground ground, Action<bool, string> expect)
        {
            var lanes = new Traffic(ground, new Junctions(ground.Road), 3157, TrafficDensity.Busy);
            var east = lanes.Lane("teheran.E").corridorPace;
            var west = lanes.Lane("teheran.W").corridorPace;
            float openRoad = east.FreeSpeed(120, 0);
            float approach = east.FreeSpeed(561, 0);
            float opposite = west.FreeSpeed(-561, 0);

            expect(openRoad > approach + 7 && approach > opposite + 2 && opposite >= 26,
                $"Evening desired pace by link and direction {openRoad:F1}/{approach:F1}/{opposite:F1}");
            expect(east.FreeSpeed(-140, 0) == 50 &&
                Mathf.Abs(east.FreeSpeed(320, 0) - east.FreeSpeed(322, 0)) < .6f,
                "The desired pace varies continuously across two adjacent links");
            expect(approach > ground.Flows.Find("테헤란로", true).At(TrafficDensity.Busy).linkKph[1] &&
                east.FreeSpeed(566, 1) > east.FreeSpeed(566, -1),
                "Moving drivers can exceed the mean including stops and keep their individual pace");
        }

        static void TestFlowResponse(Ground ground, Action<bool, string> expect)
        {
            int Count(string name)
            {
                var traffic = new Traffic(ground, new Junctions(ground.Road));
                var lane = traffic.Lane(name);
                int count = 0;

                foreach (var driver in traffic.Cars)
                {
                    if (driver.lane == lane)
                    {
                        count++;
                    }
                }

                return count;
            }

            var north = ground.Flows.Find("강남대로", false).At(TrafficDensity.Normal);
            var south = ground.Flows.Find("논현로", true).At(TrafficDensity.Normal);
            int cars = north.flow;
            float speed = south.kph;
            int beforeNorth = Count("gangnam.N");
            int beforeSouth = Count("gangnam.S");
            int beforeLocal = Count("nonhyeon.S");

            try
            {
                north.flow = cars * 2 / 3;
                south.kph = speed * .7f;

                expect(Count("gangnam.N") < beforeNorth * .8f,
                    "D-35 controls northbound Gangnam traffic");
                expect(Count("gangnam.S") == beforeSouth,
                    "The opposite approach has an independent count");
                expect(Count("nonhyeon.S") > beforeLocal,
                    "Estimate occupancy from measured journey time off the counted roads");
            }
            finally
            {
                north.flow = cars;
                south.kph = speed;
            }
        }

        static void TestDemandValidation(Ground ground, Junctions network, Action<bool, string> expect)
        {
            LaneGuide pair = Array.Find(ground.Guides.pairs, item => item.key == "gangnam");
            float valid = pair.spacing;

            foreach (float spacing in new[] { 0, -1, .00001f, float.NaN, float.PositiveInfinity })
            {
                bool refused = false;

                try
                {
                    pair.spacing = spacing;
                    _ = new Traffic(ground, network);
                }
                catch (ArgumentException)
                {
                    refused = true;
                }
                finally
                {
                    pair.spacing = valid;
                }

                expect(refused, $"Reject invalid spacing {spacing} before allocating any traffic");
            }
        }

        static void TestDriverDecisions(Traffic traffic, Action<bool, string> expect)
        {
            var seen = new HashSet<ulong>();
            int changes = 0;
            int turns = 0;
            int entries = 0;
            bool independent = true;

            foreach (var car in traffic.Cars)
            {
                var original = car.decisions;
                var altered = car.decisions;

                seen.Add(original.Id);

                for (int i = 0; i < 32; i++)
                {
                    changes += original.Change() < .5 ? 1 : 0;
                    altered.Change();
                    altered.Change();
                    altered.ReturnDelay(97);

                    double reference = original.Turn();
                    int delay = original.ReturnDelay(97);

                    independent &= reference == altered.Turn();
                    turns += reference < .25 ? 1 : 0;
                    entries += delay;
                }
            }

            var main = traffic.Lane("teheran.E");
            var one = new DriverChoices(8167, main, 7);
            var again = new DriverChoices(8167, main, 7);
            var reverse = new DriverChoices(8167, traffic.Lane("teheran.W"), 7);
            int count = traffic.Cars.Count * 32;

            expect(one.Id == again.Id && one.Id != reverse.Id && one.Turn() == again.Turn(),
                "A driver is keyed by their origin lane and local ordinal");
            expect(independent && seen.Count == traffic.Cars.Count,
                $"Independent arrivals, turns and overtakes ({seen.Count}/{traffic.Cars.Count})");
            expect(Mathf.Abs(changes / (float)count - .5f) < .009f &&
                Mathf.Abs(turns / (float)count - .25f) < .009f &&
                Mathf.Abs(entries / (float)count - 48) < .6f, "Driver choices span their intended ranges");
        }

        static void TestStationTurn(Traffic traffic, Ground ground, Action<bool, string> expect)
        {
            var main = traffic.Lane("teheran.W");
            var turn = traffic.Turns.Find(item => item.from.inner == main && item.stop.node.Site == 2978);
            var bus = traffic.Turns.Find(item => item.Scheduled && item.left && item.stop.node.Site == 2978);

            expect(turn != null && turn.from == bus?.from && turn.stop.HasArrow,
                "The 341 bus and left-turning cars share a separate approach at Gangnam Station");
            expect(!main.turns.ContainsKey(main.StopAt(2978)),
                "Drivers staying on the original through lane do not wait for the arrow");

            if (turn == null)
            {
                return;
            }

            bool intact = true;

            for (float at = turn.from.taper; at < turn.begin; at += .25f)
            {
                intact &= ground.Fits(turn.from.At(at), turn.from.Direction(at));
            }

            expect(intact, "Left pocket opens beyond the planted median");
        }

        static void TestLeftSplits(Traffic traffic, Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();

            user.Place(new Vector2(328, 561), 0);

            foreach (var (incoming, site) in new[]
            {
                ("gangnam.S", 1424), ("gangnam.N", 1424),
                ("gangnam.S", 2968), ("gangnam.N", 2968),
                ("gangnam.S", 3984), ("gangnam.N", 3984),
            })
            {
                var parent = traffic.Lane(incoming);
                var branch = traffic.Turns.Find(item =>
                    item.from.inner == parent && item.stop.node.Site == site);
                string title = $"{incoming} turn pocket at {site}";

                expect(branch != null, title);

                if (branch == null)
                {
                    continue;
                }

                var lane = branch.from;
                var bus = traffic.Lane(parent.axis.x > 0 ? "gangnam-bus.S" : "gangnam-bus.N");
                bool paved = true;
                float closest = 99;
                bool diverged = false;
                bool continued = false;
                bool leftSignal = true;

                for (float at = lane.taper; at <= branch.begin; at += .5f)
                {
                    var point = lane.At(at);

                    paved &= ground.Fits(point, lane.Direction(at));
                    closest = Mathf.Min(closest, Mathf.Abs(point.y - bus.At(at).y));
                }

                expect(paved, $"{title} avoids boarding platforms");
                expect(closest > 2.38f, $"{title} leaves the bus lane free ({closest:F2} m)");

                float start = parent.At(lane.taper - 10).x;

                for (int i = 0; i < 80 && (!diverged || !continued); i++)
                {
                    traffic.ClearPopulation();

                    var car = Place(traffic, parent, start, 10);

                    car.decisions = new DriverChoices(3157, parent, i);
                    traffic.Step(user, 0, Practice.StepSeconds);
                    diverged |= car.lane == lane;
                    continued |= car.lane == parent;

                    if (car.lane == lane)
                    {
                        leftSignal &= car.indicator == -1;

                        if (site == 3984 && parent.axis.x > 0 || site == 2968 && parent.axis.x < 0)
                        {
                            expect(car.turn == null && car.lane.NextGate(car.pos)?.node.Site == 631,
                                "Red at the mid-block crossing still controls the new lane");
                        }
                    }
                }

                expect(diverged && continued && leftSignal, $"{title} branches before the taper");
            }
        }

        static void TestPassingTraffic(Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();
            var traffic = new Traffic(ground, new Junctions(ground.Road), 1447);

            user.Place(new Vector2(98, 313), 0);

            foreach (var (from, adjacent) in new[]
            {
                ("gangnam-3.S", "gangnam-2.S"),
                ("gangnam.N", "gangnam-2.N"),
                ("bongeunsa-3.W", "bongeunsa-2.W"),
                ("bongeunsa-2.W", "bongeunsa.W"),
                ("yeoksam.E", "yeoksam-2.E"),
                ("nonhyeon.S", "nonhyeon-2.S"),
                ("nonhyeon-3.S", "nonhyeon-2.S"),
                ("samseong-3.N", "samseong-2.N"),
                ("eonju-3.N", "eonju-2.N"),
                ("dogok-3.E", "dogok-2.E"),
                ("dogok-2.E", "dogok.E"),
            })
            {
                var lane = traffic.Lane(from);
                var next = traffic.Lane(adjacent);
                bool changed = false;
                bool gapSafe = true;
                int opportunities = 0;

                for (float s = 80; s < lane.length - 140 && !changed; s += 13)
                {
                    var point = lane.At(s);

                    if (traffic.NearJunction(point) || traffic.NearJunction(lane.At(s + 43)))
                    {
                        continue;
                    }

                    float station = lane.axis.x == 0 ? point.y : point.x;
                    float step = lane.axis.x + lane.axis.y;

                    traffic.ClearPopulation();

                    var driver = Place(traffic, lane, station, 8);
                    Place(traffic, lane, station + 28 * step, 3);

                    if (!traffic.CanCrossAt(driver, next))
                    {
                        continue;
                    }

                    driver.decisions = new DriverChoices(1447, lane, opportunities);
                    opportunities++;
                    traffic.Step(user, 0, Practice.StepSeconds);

                    if (driver.destination == next)
                    {
                        changed = true;

                        Place(traffic, next, station, 8);

                        driver.neighbors = null;
                        gapSafe = !traffic.SpaceFor(driver, next, user, 8, 7, out _);
                    }
                }

                expect(changed && gapSafe, $"Pass a slow vehicle on {from} with space available ({opportunities} trials)");
            }
        }

        static void TestUpstreamZebra(Traffic traffic, Action<bool, string> expect)
        {
            traffic.ClearPopulation();

            var lane = traffic.Lane("seolleung.N");
            var gate = lane.StopAt(2290);
            var user = new Vehicle();
            var lead = Place(traffic, lane, -301, 0);
            var car = Place(traffic, lane, -255, 8);
            var phase = gate.FirstGreen;
            float begin = phase.at + phase.Length + .2f;

            user.Place(new Vector2(0, -100), 0);
            lead.stopped = true;

            for (int tick = 0; tick < 10 * 120; tick++)
            {
                traffic.Step(user, begin + tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            float distance = gate.Distance(car.pos + car.direction * car.halfLength);

            expect(car.speed < .4f && distance > 15 && distance < 21,
                $"Hold upstream of the skewed crosswalk at Seolleung Park ({distance:F2} m)");
        }

        static void TestWaitingSpace(Ground ground, Action<bool, string> expect)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, 3157, TrafficDensity.Busy);
            var people = new FootTraffic(ground, nodes);
            var lane = traffic.Lane("teheran.W");
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            traffic.Walkers = people;

            var front = Place(traffic, lane, 2968, 0);
            var next = Place(traffic, lane, 2984.5f, 2.4f);

            front.stopped = true;

            for (int tick = 0; tick < 14 * 120; tick++)
            {
                float now = 180 + tick * Practice.StepSeconds;

                people.UpdateAt(now, user.Position, false);
                traffic.Step(user, now, Practice.StepSeconds);
            }

            float nose = next.pos.y - next.halfLength;

            expect(nose > 2975 && next.speed < .2f,
                $"Creeping queue leaves the exit zebra at the trade centre free ({nose:F2} m)");

            front.stopped = false;

            for (int tick = 14 * 120; tick < 46 * 120; tick++)
            {
                float now = 180 + tick * Practice.StepSeconds;

                people.UpdateAt(now, user.Position, false);
                traffic.Step(user, now, Practice.StepSeconds);
            }

            expect(next.pos.y < 2950, "Continue after the exit clears");
        }

        // Start the traffic before warm-up with a physically reachable closing
        // speed, including when the lead vehicle is a bus already at a red.
        static void TestInitialSpeeds(
            Ground ground, Junctions network, Action<bool, string> expect, Action<string> note)
        {
            var user = new Vehicle();
            var nearby = new List<TrafficCar>();
            int moving = 0;
            int stopped = 0;
            int shortfalls = 0;

            user.Place(new Vector2(453, 1922), 0);

            foreach (var density in new[] { TrafficDensity.Light, TrafficDensity.Normal, TrafficDensity.Busy })
            {
                var traffic = new Traffic(ground, network, 7213, density);

                traffic.Reset(user, 4);

                foreach (var path in traffic.Paths)
                {
                    if (path.block != null || path.entry != null)
                    {
                        continue;
                    }

                    nearby.Clear();

                    foreach (var car in traffic.Cars)
                    {
                        if (car.lane == path && car.visible)
                        {
                            nearby.Add(car);
                        }
                    }

                    nearby.Sort((a, b) => a.travel.CompareTo(b.travel));

                    for (int i = 1; i < nearby.Count; i++)
                    {
                        var lead = nearby[i];
                        var rear = nearby[i - 1];
                        float gap = lead.travel - rear.travel - lead.halfLength - rear.halfLength;
                        float brake = rear.speed * .35f + rear.speed * rear.speed / 8;

                        if (lead.speed < .1f && gap < 25)
                        {
                            stopped++;
                        }

                        if (rear.speed >= 6)
                        {
                            moving++;
                        }

                        if (brake > gap + lead.speed * lead.speed / 8 + .01f)
                        {
                            shortfalls++;
                        }
                    }
                }
            }

            note($"Initial flow {moving} moving, {stopped} stopped leaders, {shortfalls} braking shortfalls");
            expect(moving > 1800 && stopped > 10, "Traffic starts with both moving and queued vehicles");
            expect(shortfalls == 0, "Initial following speed leaves braking room behind stopped buses");
        }

        static void TestRollingQueue(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 5181, TrafficDensity.Busy);
            var lane = traffic.Lane("teheran-4.W");
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            Place(traffic, lane, 2969.8f, 4.2f);

            var next = Place(traffic, lane, 2978.4f, 4.2f);

            traffic.Step(user, 152, Practice.StepSeconds);
            expect(next.lastLeadSpeed < .1f && next.clearRoad < 3,
                "Wait for space beyond the crossing when a queue briefly rolls forward");
        }

        static void TestTurningQueue(Ground ground, Action<bool, string> expect)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, 5345, TrafficDensity.Busy);
            var lane = traffic.Lane("teheran.W");
            var turn = lane.turns[lane.StopAt(2214)];
            var user = new Vehicle();
            var people = new FootTraffic(ground, nodes);

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            traffic.Walkers = people;

            var first = Place(traffic, lane, 2761.1f, 5.44f);
            var next = Place(traffic, lane, 2772.84f, 5.1f);

            first.PlanTurn(turn);
            next.PlanTurn(turn);
            people.UpdateAt(337.33f, user.Position, traffic.Hazard);
            traffic.Step(user, 337.33f, Practice.StepSeconds);

            expect(next.clearRoad > 6.8f && next.targetAcceleration > -3,
                "A moving line of left turns already past the Posco bar clears the entrance zebra");

            for (int tick = 1; tick < 8 * 120; tick++)
            {
                float time = 337.33f + tick * Practice.StepSeconds;

                people.UpdateAt(time, user.Position, traffic.Hazard);
                traffic.Step(user, time, Practice.StepSeconds);
            }

            expect(next.pos.y < 2760, "No rear bumper remains in the pedestrian phase");
        }

        static void TestClearanceAtSeolleung(Ground ground, Action<bool, string> expect)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, 6411, TrafficDensity.Busy);
            var lane = traffic.Lane("teheran.W");
            var turn = lane.turns[lane.StopAt(2212)];
            var user = new Vehicle();
            var people = new FootTraffic(ground, nodes);

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            traffic.Walkers = people;

            var first = Place(traffic, lane, 2035.47f, 3.19f);
            var next = Place(traffic, lane, 2044.34f, 3.29f);

            first.PlanTurn(turn);
            next.PlanTurn(turn);
            people.UpdateAt(293.65f, user.Position, traffic.Hazard);
            traffic.Step(user, 293.65f, Practice.StepSeconds);

            expect(next.lastLeadSpeed > 3 && next.targetAcceleration > -3,
                $"Keep moving behind an active left turn at Seolleung ({next.clearRoad:F2} m)");

            for (int tick = 1; tick < 7 * 120; tick++)
            {
                float time = 293.65f + tick * Practice.StepSeconds;

                people.UpdateAt(time, user.Position, traffic.Hazard);
                traffic.Step(user, time, Practice.StepSeconds);
            }

            expect(next.pos.y < 2035, $"Clear the incoming crosswalk during the arrow ({next.pos.y:F2} m)");
        }

        static void TestSkewClearance(Ground ground, Action<bool, string> expect)
        {
            // The near-side walker at this opening steps out at 389.30.
            // Compare clearing the zebra before then with a later arrival.
            ApproachPark(ground, expect, 385.42f, false);
            ApproachPark(ground, expect, 388.06f, true);
        }

        static void ApproachPark(Ground ground, Action<bool, string> expect, float start, bool conflict)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, 6616, TrafficDensity.Busy);
            var people = new FootTraffic(ground, nodes);
            var road = traffic.Lane("seolleung-2.S");
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            traffic.Walkers = people;

            var car = Place(traffic, road, -311, 11.05f, 11.08f);
            float closest = 100;
            float brake = float.PositiveInfinity;

            for (int tick = 0; tick < 7 * 120; tick++)
            {
                float now = start + tick * Practice.StepSeconds;

                people.UpdateAt(now, user.Position, false);
                traffic.Step(user, now, Practice.StepSeconds);

                if (car.acceleration < -.8f)
                {
                    brake = Mathf.Min(brake, now);
                }

                foreach (var person in people.At(car.pos))
                {
                    if (person.zebra.id != "06-0000005696" || !person.Moving)
                    {
                        continue;
                    }

                    var relative = person.Position - car.pos;
                    float nose = Mathf.Abs(Vector2.Dot(relative, car.direction)) - car.halfLength;
                    float side = Mathf.Abs(Plan.Cross(relative, car.direction)) - car.halfWidth;

                    closest = Mathf.Min(closest, Mathf.Max(nose, side));
                }
            }

            if (conflict)
            {
                expect(brake < start + 1.23f && closest > .64f && closest < 6,
                    $"Anticipate people on the skewed park exit ({brake:F2} s, {closest:F2} m)");
            }
            else
            {
                expect(float.IsPositiveInfinity(brake) && closest > 5 && closest < 15,
                    $"Clear the park exit before the first walker moves ({closest:F2} m)");
            }
        }

        static void TestQueueRelease(Ground ground, Action<bool, string> expect)
        {
            var crossing = Array.Find(ground.Guides.refuges, w => w.id == "06-0000007403");
            int original = crossing.sequence;

            try
            {
                CheckQueueAtJinheung(ground, expect);

                // A near-side pedestrian who sets out a second later can
                // be about to step off the kerb as the lead car pulls away.
                crossing.sequence = original - 1;

                CheckQueueAtJinheung(ground, expect);
            }
            finally
            {
                crossing.sequence = original;
            }
        }

        static void CheckQueueAtJinheung(Ground ground, Action<bool, string> expect)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, 34887, TrafficDensity.Busy);
            var lane = traffic.Lane("teheran-2.E");
            var user = new Vehicle();
            var people = new FootTraffic(ground, nodes);

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            traffic.Walkers = people;

            var back = Place(traffic, lane, -317.15f, 2.3f, 13.8f);
            var lead = Place(traffic, lane, -307.51f, 4.9f, 13.8f);
            var queue = Place(traffic, lane, -285.6f, 0);
            float nearest = 99;
            float room = 99;

            lead.acceleration = 1.85f;
            back.acceleration = 1.65f;
            queue.stopped = true;

            for (int i = 0; i < 9 * 120; i++)
            {
                float now = 521.4f + i * Practice.StepSeconds;

                people.UpdateAt(now, user.Position, false);
                traffic.Step(user, now, Practice.StepSeconds);

                foreach (var person in people.At(back.pos))
                {
                    if (!person.Moving || Mathf.Abs(person.Position.y + 307.85f) > .14f)
                    {
                        continue;
                    }

                    var delta = person.Position - back.pos;
                    float gap = Vector2.Dot(delta, back.direction) - back.halfLength;
                    float side = Mathf.Abs(Plan.Cross(delta, back.direction)) - back.halfWidth;

                    if (side < 1)
                    {
                        nearest = Mathf.Min(nearest, gap);
                    }

                    if (now < 527)
                    {
                        room = Mathf.Min(room, gap);
                    }
                }
            }

            expect(nearest > .85f && nearest < 11 && room > .9f,
                $"Hold a usable gap at Jinheung after the lead car briefly speeds up ({nearest:F2}/{room:F2} m)");
        }

        static void TestMovingExitQueue(Ground ground, Action<bool, string> expect)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, 35973, TrafficDensity.Busy);
            var lane = traffic.Lane("bongeunsa-3.E");
            var user = new Vehicle();
            var people = new FootTraffic(ground, nodes);

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            traffic.Walkers = people;

            var lead = Place(traffic, lane, 676.4f, 6.95f);
            var taxi = Place(traffic, lane, 663.83f, 7.67f);

            lead.acceleration = -1.02f;
            people.UpdateAt(569.3f, user.Position, traffic.Hazard);
            traffic.Step(user, 569.3f, Practice.StepSeconds);

            expect(taxi.lastLeadSpeed > 6 && taxi.targetAcceleration > -4,
                $"Clear the crossing when even a hard stop would leave us on it ({taxi.clearRoad:F2} m)");

            for (int frame = 1; frame <= 240; frame++)
            {
                float time = 569.3f + frame * Practice.StepSeconds;

                people.UpdateAt(time, user.Position, false);
                traffic.Step(user, time, Practice.StepSeconds);
            }

            expect(taxi.pos.y - taxi.halfLength > 672,
                $"Exit Bongeunsa-ro before the walk starts ({taxi.pos.y:F2} m)");
        }

        static void TestLongTail(Ground ground, Action<bool, string> expect)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, 5468, TrafficDensity.Busy);
            var lane = traffic.Lane("teheran-4.W");
            var user = new Vehicle();
            var bus = new TrafficCar(lane, BodyKind.Bus, 0, 11, new System.Random(27));

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();

            var leader = Place(traffic, lane, 2967.28f, 5.5f);

            leader.acceleration = -1.14f;
            bus.Restore();
            bus.slot = 1;
            bus.Locate(lane.Along(new Vector2(-12.48f, 2985.44f)));
            bus.speed = 4.6f;
            traffic.Cars.Add(bus);
            traffic.Step(user, 322.4f, Practice.StepSeconds);

            expect(bus.clearRoad < 6.1f && bus.lastLeadSpeed < .1f,
                $"The rear of a coach must also fit beyond the crossing ({bus.clearRoad:F2} m)");
        }

        static void TestSlowingBeforeCrosswalk(Ground ground, Action<bool, string> expect)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, 6206, TrafficDensity.Busy);
            var lane = traffic.Lane("teheran-4.W");
            var user = new Vehicle();
            var people = new FootTraffic(ground, nodes);

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            traffic.Walkers = people;

            var first = Place(traffic, lane, 306.14f, 6.55f);
            var next = Place(traffic, lane, 318.7f, 7.63f);

            first.acceleration = -1.6f;
            people.UpdateAt(325.35f, user.Position, traffic.Hazard);
            traffic.Step(user, 325.35f, Practice.StepSeconds);

            expect(next.lastLeadSpeed < .1f && next.clearRoad > 6f && next.clearRoad < 7.95f,
                $"Allow braking room before the exit crossing ({next.clearRoad:F2} m, {next.lastLeadSpeed:F2} m/s)");
        }

        static void TestSeparateJunctions(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 36308, TrafficDensity.Busy);
            var road = traffic.Lane("yeoksam-2.E");
            var exit = traffic.Lane("gangnam-3.S");
            var turn = traffic.Turns.Find(t => t.from == road && t.to == exit);
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();

            var follower = Place(traffic, road, -184.3f, 4.29f);
            var moving = Place(traffic, road, -173.46f, 6.24f);
            var waiting = Place(traffic, road, -33, 0);

            waiting.PlanTurn(turn);
            waiting.Advance(turn.begin + 5.37f);
            waiting.stopped = true;

            var gate = road.NextGate(follower.pos + follower.Axis * follower.halfLength);

            expect(gate == turn.stop && gate.Distance(follower.pos) > 145 && waiting.Bending,
                $"The second junction is occupied while the first one is clearing ({follower.pos}, {waiting.pos})");

            traffic.Step(user, 426.817f, Practice.StepSeconds);

            expect(follower.aheadCar == moving && follower.lastLeadSpeed > 6 &&
                follower.clearRoad > 5.8f && follower.targetAcceleration > 0,
                $"Follow a moving car past the first zebra ({follower.clearRoad:F2} m, {follower.lastLeadSpeed:F2} m/s)");
        }

        static void TestClearedTurn(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 5140, TrafficDensity.Busy);
            var road = traffic.Lane("yeoksam-2.E");
            var exit = traffic.Lane("gangnam.S");
            var turn = traffic.Turns.Find(t =>
                t.from == traffic.Lane("yeoksam.W") && t.to == exit);
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();

            var other = Place(traffic, turn.from, 18, 0);
            var front = Place(traffic, road, -39.34f, 0);

            var leader = Place(traffic, turn.from, 12, 0);

            leader.PlanTurn(turn);
            leader.Advance(3178);
            leader.stopped = true;
            other.PlanTurn(turn);
            other.Advance(3172);
            other.stopped = true;

            expect(other.pos.x > front.pos.x + 6, "Left turn has already cleared both through lanes");

            traffic.Step(user, 408, Practice.StepSeconds);

            expect(front.clearRoad > 40, $"Depart when a diagonal turn clears our lane ({front.clearRoad:F1})");
        }

        static void TestMovingExit(Ground ground, Action<bool, string> expect)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, 36286, TrafficDensity.Light);
            var turn = traffic.Turns.Find(t =>
                t.stop.node.Site == 1424 && t.left && t.from.inner == traffic.Lane("gangnam.N"));
            var user = new Vehicle();
            var people = new FootTraffic(ground, nodes);

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            traffic.Walkers = people;

            var following = Place(traffic, turn.from, -733.44f, 11.1f, 13.6f);
            var first = Place(traffic, turn.from, -753, 7.1f, 13.8f);

            following.PlanTurn(turn);
            following.acceleration = -1.6f;
            first.PlanTurn(turn);
            first.Advance(turn.begin + turn.length - .18f);

            float brake = 0;

            for (int i = 0; i < 12 * 120; i++)
            {
                float now = 393 + i * Practice.StepSeconds;

                people.UpdateAt(now, user.Position, traffic.Hazard);
                traffic.Step(user, now, Practice.StepSeconds);
                brake = Mathf.Min(brake, following.acceleration);
            }

            expect(following.lane == turn.to && following.travel > turn.exit && brake > -4.5f,
                $"Follow the moving car out of Sinnonhyeon without stranding on the zebra ({brake:F2})");
        }

        static void TestTailAtCorner(Ground ground, Action<bool, string> expect)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, 5550, TrafficDensity.Busy);
            var turn = traffic.Turns.Find(t =>
                t.stop.node.Site == 2214 && t.from == traffic.Lane("samseong-3.S") && !t.left);
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);

            float FrontAfter(float fraction)
            {
                traffic.ClearPopulation();

                var through = Place(traffic, turn.from, -39.4f, 0);
                var yielding = Place(traffic, turn.from, -26, 0);

                through.planned = turn.stop;
                yielding.PlanTurn(turn);
                yielding.Advance(turn.begin + fraction * turn.length);
                yielding.stopped = true;

                for (int i = 0; i < 5 * 120; i++)
                {
                    float now = 189 + i * Practice.StepSeconds;

                    traffic.Step(user, now, Practice.StepSeconds);
                }

                return turn.stop.Distance(through.pos + through.direction * through.halfLength);
            }

            float occupied = FrontAfter(.32f);
            float clear = FrontAfter(.92f);

            expect(occupied > .45f && clear < -2,
                $"Through car behind a right turn at POSCO, bar distances {occupied:F2}m and {clear:F2}m");
        }

        static void TestLongLeftCrossing(Ground ground, Action<bool, string> expect)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, 6083, TrafficDensity.Busy);
            var turn = traffic.Turns.Find(link =>
                link.from == traffic.Lane("yeoksam.W") && link.to == traffic.Lane("gangnam.S"));
            var people = new FootTraffic(ground, nodes);
            var user = new Vehicle();

            traffic.ClearPopulation();
            traffic.Walkers = people;
            user.Place(new Vector2(31, 1922), 0);

            var driver = Place(traffic, turn.from, 43.47f, 6.7f);

            driver.PlanTurn(turn);

            for (int i = 0; i < 12 * 120; i++)
            {
                float now = 387 + i * Practice.StepSeconds;

                people.UpdateAt(now, user.Position, traffic.Hazard);
                traffic.Step(user, now, Practice.StepSeconds);
            }

            float room = turn.stop.Distance(driver.pos + driver.direction * driver.halfLength);

            expect(room > 0 && room < 6 && driver.speed < .1f,
                $"Do not queue across opposing traffic when a long left meets the next walk ({room:F2} m)");
        }

        static void TestLeftWithNoExit(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 6083, TrafficDensity.Busy);
            var turn = traffic.Turns.Find(link =>
                link.from == traffic.Lane("yeoksam.W") && link.to == traffic.Lane("gangnam.S"));
            var gate = turn.stop;
            var user = new Vehicle();

            traffic.ClearPopulation();
            user.Place(new Vector2(31, 1922), 0);

            var car = Place(traffic, turn.from, gate.point.y + 5, 0);
            var first = Place(traffic, turn.from, 18, 2.5f);
            var queue = Place(traffic, turn.to, turn.to.At(turn.exit).x + 13, 0);

            car.PlanTurn(turn);
            first.PlanTurn(turn);
            first.Advance(turn.begin + 3);
            queue.stopped = true;

            float time = gate.Program.turn[0].at;

            for (int i = 0; i < 7 * 120; i++)
            {
                traffic.Step(user, time + i * Practice.StepSeconds, Practice.StepSeconds);
            }

            float room = gate.Distance(car.pos + car.direction * car.halfLength);

            expect(first.pos.x > 595 && room > 0 && room < 5,
                $"Keep the last left turn behind the bar when only its leader fits ({room:F2} m)");

            bool crossed = false;
            bool reached = false;

            queue.stopped = false;

            for (int i = 7 * 120; i < 28 * 120; i++)
            {
                traffic.Step(user, time + i * Practice.StepSeconds, Practice.StepSeconds);

                if (car.lane == turn.to)
                {
                    crossed |= car.travel >= turn.exit && car.travel < turn.exit + .2f;
                }

                if (car.lane == turn.to || car.lane.inner == turn.to)
                {
                    reached |= car.travel > turn.exit + 12;
                }
            }

            // Farther downstream the same driver may enter a new turn pocket.
            expect(crossed && reached && car.pos.x > turn.to.At(turn.exit + 12).x,
                $"Use the next available space without waiting for another cycle ({car.pos})");
        }

        static void TestOccupiedIntersection(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 6452, TrafficDensity.Busy);
            var turn = traffic.Turns.Find(t =>
                t.from == traffic.Lane("yeoksam.W") && t.to == traffic.Lane("gangnam.S"));
            var road = traffic.Lane("yeoksam.E");
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();

            var other = Place(traffic, turn.from, 17, 0);
            var front = Place(traffic, road, -39.7f, 0);
            var gate = road.StopAt(2968);

            front.planned = gate;
            other.PlanTurn(turn);

            for (float into = 0; into < turn.length; into += .05f)
            {
                other.Advance(turn.begin + into);

                if (other.pos.x >= 588.55f)
                {
                    break;
                }
            }

            other.stopped = true;
            traffic.Step(user, 408, Practice.StepSeconds);

            expect(gate.At(408) == LightState.Green && front.clearRoad < 3,
                "Yield to an angled car that still overlaps the through lane on green");
        }

        static void TestAlleyLook(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 5304, TrafficDensity.Busy);
            var lane = traffic.Lane("bongeunsa-3.E");
            var alley = traffic.Paths.Find(path =>
                path.entry?.to == lane && Mathf.Abs(path.origin.y - 1533) < 4);
            var visitor = traffic.Cars.Find(car => car.initial == alley);
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            visitor.Restore();
            visitor.slot = 0;
            visitor.turn = alley.entry;
            visitor.firstLook = 21;
            visitor.Locate(alley.entry.begin - 1);
            visitor.Advance(alley.entry.begin + 1.14f);
            traffic.Cars.Add(visitor);

            var front = Place(traffic, lane, 1528.55f, 0);

            traffic.Step(user, 31, Practice.StepSeconds);
            expect(!visitor.entered && front.clearRoad > 8,
                "A driver still looking out from the alley does not block the main road");
        }

        static void TestServiceAreas(Ground ground, Traffic traffic, Action<bool, string> expect)
        {
            var taxiRoads = new HashSet<string>();
            var queues = new HashSet<string>();

            foreach (var stop in traffic.Stops)
            {
                var path = stop.Lane;
                Vector2 center = path.At(stop.At);
                bool taxi = stop.Service == StreetActivity.TaxiPickup;
                var names = taxi ? taxiRoads : queues;
                string label = $"{path.name} at {center}";

                names.Add(path.guide.road);
                expect(!ground.NearCrosswalk(center, 8), $"Keep zebra clear at {label}");
                expect(stop.At > path.entryOffset + 55 && stop.At < path.length - 35,
                    $"Allow approach and departure at {label}");
                expect(!ground.Paved(stop.Pavement), $"Wait on the footway at {label}");

                var visitor = new TrafficCar(
                    path, taxi ? BodyKind.Taxi : BodyKind.Suv, 4, 12.3f, new System.Random(127)
                );

                stop.Reserve(visitor, 0);

                for (float delta = -stop.Approach - 1; delta <= stop.Return + 1; delta += .25f)
                {
                    visitor.Locate(stop.At + delta);

                    if (!ground.Fits(visitor.pos, visitor.direction))
                    {
                        expect(false, $"Kerb clip {label} at {delta} m");
                        break;
                    }
                }

                stop.Reset(0);
            }

            expect(taxiRoads.Count >= 7 && queues.Count >= 7,
                $"Spread pickups and roadside queues across the map ({taxiRoads.Count}, {queues.Count})");
        }

        static void TestEntryRoutes(Ground ground, Traffic traffic, Action<bool, string> expect)
        {
            var receiving = new HashSet<string>();
            int feeds = 0;

            foreach (var lane in traffic.Paths)
            {
                if (lane.entry == null)
                {
                    continue;
                }

                var turn = lane.entry;

                expect(!turn.left && turn.Usable(ground), $"Usable right turn at {lane.origin}");
                receiving.Add(turn.to.guide.road);
                feeds++;

                for (float along = 0; along <= turn.begin; along += 1)
                {
                    if (!ground.Fits(lane.At(along), lane.axis))
                    {
                        expect(false, $"Approach leaves road at {lane.origin}, {along} m");
                        break;
                    }
                }
            }

            expect(feeds == ground.Guides.entries.Length, "Connect all exported alley turns");
            expect(feeds >= 32 && receiving.Count >= 8,
                $"Distribute alley turns across the district ({feeds} entries on {receiving.Count} roads)");
        }

        static void TestAlleyCrossing(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road));
            var path = traffic.Paths.Find(lane => lane.entry != null &&
                Mathf.Abs(lane.At(lane.entry.begin).y - 2188.6f) < 2);
            var car = traffic.Cars.Find(item => item.lane == path);
            var user = new Vehicle();

            traffic.ClearPopulation();
            traffic.Cars.Add(car);
            car.Restore();
            car.Locate(path.entry.begin - 16);
            car.turn = path.entry;
            car.speed = 1.8f;
            user.Place(path.entry.to.At(path.entry.exit - 4), Mathf.PI);

            for (int tick = 0; tick < 13 * 120; tick++)
            {
                traffic.Step(user, tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(car.LookingForGap && car.pos.x + car.halfLength < -25.6f,
                $"Yield at the alley crossing before moving ({car.pos.x:F2}, wait {car.waitForGap:F2})");
            user.Place(new Vector2(81, 1712), 0);

            for (int tick = 13 * 120; tick < 28 * 120; tick++)
            {
                traffic.Step(user, tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(car.lane == path.entry.to, "Join the avenue when the alley exit is clear");
        }

        static void TestJoiningTraffic(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road));
            var road = traffic.Lane("seolleung-2.S");
            var alley = traffic.Paths.Find(lane => lane.entry?.to == road);
            var join = alley.entry;
            var entrant = traffic.Cars.Find(car => car.initial == alley);
            var user = new Vehicle();

            user.Place(new Vector2(40, 1327), 0);
            traffic.ClearPopulation();
            entrant.Restore();
            entrant.slot = 0;
            entrant.turn = join;
            entrant.entered = true;
            entrant.Locate(join.begin - 1);
            entrant.Advance(join.begin + .3f);
            entrant.speed = 3.25f;
            traffic.Cars.Add(entrant);

            float station = road.At(join.exit).x;
            var following = Place(traffic, road, station - 29.55f, 8);

            traffic.Step(user, 10, Practice.StepSeconds);

            expect(following.aheadCar == entrant && following.clearRoad < 20,
                "A car that has started its alley turn still owns the accepted gap");
        }

        static void TestDischargingQueue(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 5181, TrafficDensity.Busy);
            var lane = traffic.Lane("yeoksam-2.E");
            var alley = traffic.Paths.Find(path =>
                path.entry?.to == lane && Mathf.Abs(path.origin.y + 99) < 5);
            var driver = traffic.Cars.Find(car => car.initial == alley);
            float exit = lane.At(alley.entry.exit).y;
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            driver.Restore();
            driver.slot = 0;
            driver.turn = alley.entry;
            driver.firstLook = 197.2f;
            driver.Locate(alley.entry.begin - 4);
            traffic.Cars.Add(driver);

            var front = Place(traffic, lane, exit - 8.8f, .2f);
            var next = Place(traffic, lane, exit - 14.6f, 0);

            traffic.Step(user, 214, Practice.StepSeconds);

            expect(driver.invitedBy == next && !driver.entered,
                "The second car in a starting queue can keep the alley open");

            for (int tick = 1; tick < 12 * 120; tick++)
            {
                traffic.Step(user, 214 + tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(driver.lane == lane && driver.travel > next.travel + 5 && front.travel > driver.travel + 5,
                "Enter between the moving leader and the driver holding back");
        }

        static void TestBrokenOffer(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 5099, TrafficDensity.Busy);
            var lane = traffic.Lane("gangnam-3.S");
            var alley = traffic.Paths.Find(path =>
                path.entry?.to == lane && Mathf.Abs(path.origin.x - 936) < 4);
            var entering = traffic.Cars.Find(car => car.initial == alley);
            float exit = lane.At(alley.entry.exit).x;
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            entering.Restore();
            entering.slot = 0;
            entering.turn = alley.entry;
            entering.firstLook = 6;
            entering.Locate(alley.entry.begin - 4.5f);
            traffic.Cars.Add(entering);

            var passed = Place(traffic, lane, exit + 7.7f, 3.3f);
            var following = Place(traffic, lane, exit - 22.3f, 3.1f);

            // A driver who has already crossed the mouth cannot keep an
            // invitation alive while the next car still has room to brake.
            entering.invitedBy = passed;
            entering.invitationUntil = 116;
            traffic.Step(user, 92, Practice.StepSeconds);

            expect(entering.invitedBy == following && !entering.entered,
                "A driver past the alley must let the next driver offer space");

            for (int tick = 1; tick < 10 * 120; tick++)
            {
                traffic.Step(user, 92 + tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(entering.lane == lane && entering.travel > following.travel + 5,
                "Hold the offered space while the queue accelerates");
        }

        static void TestEarlyOffer(
            Ground ground, Action<bool, string> expect, bool room, BodyKind kind)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 5263, TrafficDensity.Busy);
            var lane = traffic.Lane("yeoksam-2.E");
            var alley = traffic.Paths.Find(path =>
                path.entry?.to == lane && Mathf.Abs(path.origin.y + 99) < 5);
            var visitor = traffic.Cars.Find(car => car.initial == alley);
            var driver = traffic.Cars.Find(car =>
                car.initial == lane && car.kind == kind && car.patience > .11f && car.patience < .34f);
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            visitor.Restore();
            visitor.turn = alley.entry;
            visitor.firstLook = 188.1f;
            visitor.Locate(alley.entry.begin - 4);
            visitor.slot = 0;
            traffic.Cars.Add(visitor);

            driver.Restore();
            driver.Locate(alley.entry.exit - 51.2f);
            driver.speed = 10.8f;
            driver.slot = 1;
            traffic.Cars.Add(driver);

            var first = Place(traffic, lane, -123.4f, 9.65f);

            Place(traffic, lane, -101.05f, 6.2f);
            Place(traffic, lane, -89.3f, 4.9f);
            Place(traffic, lane, -79.6f, 3.8f);
            Place(traffic, lane, -71.2f, 2.7f);

            if (!room)
            {
                Place(traffic, lane, -63.8f, 1.6f);
            }

            Place(traffic, lane, -57.5f, 0).stopped = true;

            float braking = 0;
            float clearance = 100;
            float when = -1;

            for (int tick = 0; tick < 21 * 120; tick++)
            {
                traffic.Step(user, 217 + tick * Practice.StepSeconds, Practice.StepSeconds);

                if (visitor.invitedBy == driver && when < 0)
                {
                    when = alley.entry.exit - driver.travel;
                }

                braking = Mathf.Min(braking, driver.acceleration);
                float front = Vector2.Distance(visitor.pos, first.pos) - visitor.halfLength - first.halfLength;
                float rear = Vector2.Distance(visitor.pos, driver.pos) - visitor.halfLength - driver.halfLength;

                clearance = Mathf.Min(clearance, Mathf.Min(front, rear));
            }

            expect(when > 43 && visitor.entered == room && braking > -4.1f && clearance > .6f,
                $"Offer before the moving queue closes, {when:F1} m, " +
                $"merged {visitor.entered}, brake {braking:F2} m/s², room {room}, {driver.kind} clearance {clearance:F2} m, " +
                $"cars {first.pos}, {visitor.pos}, {driver.pos}, offer {visitor.invitedBy == driver}");
        }

        static void TestClosingRow(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 5263, TrafficDensity.Busy);
            var lane = traffic.Lane("yeoksam-2.E");
            var alley = traffic.Paths.Find(path =>
                path.entry?.to == lane && Mathf.Abs(path.origin.y + 99) < 5);
            var visitor = traffic.Cars.Find(car => car.initial == alley);
            var driver = traffic.Cars.Find(car =>
                car.initial == lane && car.patience > .11f && car.patience < .25f);
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();

            float exit = lane.At(alley.entry.exit).y;
            float strongest = 0;
            float room = 100;

            visitor.Restore();
            visitor.turn = alley.entry;
            visitor.firstLook = 184.9f;
            visitor.Locate(alley.entry.begin - 1.1f);
            visitor.slot = 0;
            traffic.Cars.Add(visitor);

            driver.Restore();
            driver.Locate(alley.entry.exit - 35.1f);
            driver.speed = 7.3f;
            driver.slot = 1;
            traffic.Cars.Add(driver);

            Place(traffic, lane, exit - 11.5f, 5.9f);
            Place(traffic, lane, exit + 5.4f, 3.4f);
            var first = Place(traffic, lane, exit + 16.95f, 0);

            first.stopped = true;

            for (int tick = 0; tick < 15 * 120; tick++)
            {
                traffic.Step(user, 223 + tick * Practice.StepSeconds, Practice.StepSeconds);

                float gap = Vector2.Distance(visitor.pos, driver.pos) - driver.halfLength - visitor.halfLength;

                room = Mathf.Min(room, gap);
                strongest = Mathf.Min(strongest, driver.acceleration);
            }

            expect(visitor.entered && strongest > -4 && room > .65f,
                $"Closing queue before the alley, merged {visitor.entered}, " +
                $"brake {strongest:F2} m/s², clearance {room:F2} m");
        }

        static void TestOfferOnApproach(Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();
            var traffic = new Traffic(ground, new Junctions(ground.Road), 5755, TrafficDensity.Light);
            var lane = traffic.Lane("gangnam-3.S");
            var alley = traffic.Paths.Find(path =>
                path.entry?.to == lane && Mathf.Abs(path.origin.x - 936) < 4);
            var entering = traffic.Cars.Find(car => car.initial == alley);
            float strongest = 0;

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            entering.Restore();
            entering.slot = 0;
            entering.turn = alley.entry;
            entering.firstLook = 7.7f;
            entering.Locate(alley.entry.begin - 4.5f);
            traffic.Cars.Add(entering);

            var approaching = Place(traffic, lane, 889.72f, 10.92f);
            var queue = Place(traffic, lane, 949.1f, 0);

            queue.stopped = true;
            traffic.Step(user, 91, Practice.StepSeconds);

            expect(entering.invitedBy == approaching && !entering.entered,
                "Consider leaving room before the last comfortable braking point");

            for (int tick = 1; tick < 18 * 120; tick++)
            {
                traffic.Step(user, 91 + tick * Practice.StepSeconds, Practice.StepSeconds);
                strongest = Mathf.Min(strongest, approaching.acceleration);
            }

            float clearance = entering.pos.x - approaching.pos.x - entering.halfLength - approaching.halfLength;

            expect(entering.entered && entering.lane == lane && clearance > .5f && strongest > -4,
                $"Offer a gap without a hard stop ({strongest:F2} m/s2, room {clearance:F2} m)");
        }

        static void TestOfferInQueue(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 5181);
            var lane = traffic.Lane("gangnam-3.S");
            var link = lane.turns[lane.StopAt(3984)];
            var alley = traffic.Paths.Find(path =>
                path.entry?.to == lane && Mathf.Abs(path.origin.x - 936) < 4);
            var entering = traffic.Cars.Find(car => car.initial == alley);
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();

            entering.Restore();
            entering.slot = 0;
            entering.turn = alley.entry;
            entering.firstLook = 10;
            entering.Locate(alley.entry.begin - 4.5f);
            traffic.Cars.Add(entering);

            var next = Place(traffic, lane, 924.4f, 0);
            var blocking = Place(traffic, lane, 930.55f, 0);

            next.PlanTurn(link);
            blocking.stopped = true;
            traffic.Step(user, 70, Practice.StepSeconds);

            expect(!entering.entered && entering.invitedBy == next,
                "Queueing drivers can leave an alley clear before their own right turn");

            blocking.stopped = false;

            for (int tick = 1; tick < 20 * 120; tick++)
            {
                traffic.Step(user, 70 + tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(entering.lane == lane && next.travel < entering.travel - 5,
                "Accept the offered space only after the preceding car moves");
        }

        static void TestShortReceivingSpace(Ground ground, Action<bool, string> expect, bool west)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, west ? 36184 : 5140, TrafficDensity.Busy);
            var lane = traffic.Lane(west ? "teheran-4.W" : "yeoksam-2.E");
            var alley = traffic.Paths.Find(path =>
                path.entry?.to == lane && (west
                    ? Mathf.Abs(lane.At(path.entry.exit).y - 1010) < 3
                    : Mathf.Abs(path.origin.y + 99) < 5));
            var car = traffic.Cars.Find(vehicle => vehicle.initial == alley);
            var user = new Vehicle();

            traffic.ClearPopulation();
            user.Place(new Vector2(31, 1922), 0);
            car.Restore();
            car.slot = 0;
            car.turn = alley.entry;
            car.firstLook = 201.6f;
            car.Locate(alley.entry.begin - 4);
            traffic.Cars.Add(car);

            float exit = lane.At(alley.entry.exit).y;
            var back = Place(traffic, lane, exit + (west ? 16.7f : -13.08f), 0);
            var lead = Place(traffic, lane, exit + (west ? -3.64f : 4.8f), 0);

            float margin = 50;

            lead.stopped = true;

            for (int tick = 0; tick < 16 * 120; tick++)
            {
                traffic.Step(user, 266 + tick * Practice.StepSeconds, Practice.StepSeconds);

                float front = Vector2.Distance(car.pos, lead.pos) - lead.halfLength;
                float rear = Vector2.Distance(car.pos, back.pos) - back.halfLength;

                margin = Mathf.Min(margin, Mathf.Min(front, rear) - car.halfLength);
            }

            expect(margin > .55f, $"Keep a clear front and rear while easing into the row ({margin:F2} m)");
            expect(car.entered && car.speed < .1f && (west ? car.pos.y < exit + 4 : car.pos.y > exit - 3),
                $"Wait on the end of the arc for a standing queue ({car.entered}, {car.pos})");

            lead.stopped = false;

            for (int tick = 0; tick < 18 * 120; tick++)
            {
                traffic.Step(user, 282 + tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(car.lane == lane, $"Join {lane.name} behind the offered space when the lead car moves");
        }

        static void TestOpenMouth(Ground ground, Action<bool, string> expect, float separation)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 5386, TrafficDensity.Light);
            var lane = traffic.Lane("gangnam-3.S");
            var alley = traffic.Paths.Find(path =>
                path.entry?.to == lane && Mathf.Abs(path.origin.x - 936) < 4);
            var user = new Vehicle();
            var car = traffic.Cars.Find(vehicle => vehicle.initial == alley);

            traffic.ClearPopulation();
            user.Place(new Vector2(31, 1922), 0);

            car.Restore();
            car.slot = 0;
            car.turn = alley.entry;
            car.firstLook = 150;
            car.Locate(alley.entry.begin - 4.5f);
            traffic.Cars.Add(car);

            float exit = lane.At(alley.entry.exit).x;
            var back = Place(traffic, lane, exit - separation, 0);
            var lead = Place(traffic, lane, exit + 6.12f, 0);
            var tail = Place(traffic, lane, exit - 18.37f, 0);

            lead.stopped = true;

            traffic.Step(user, 219.99f, Practice.StepSeconds);
            expect(car.invitedBy == back, "An invitation must come from the nearest driver at the mouth");

            for (int tick = 0; tick < 13 * 120; tick++)
            {
                traffic.Step(user, 220 + tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(car.entered && car.pos.x > exit - 3,
                $"The nearest stopped driver can keep the mouth open ({car.entered}, x={car.pos.x:F2})");
            expect(car.pos.x - back.pos.x > 5.3f && tail.pos.x < back.pos.x - 5.15f,
                "A courtesy stop must leave space behind the turning car");
        }

        static void TestQueueAcrossMouth(Ground ground, Action<bool, string> expect, bool moving)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), moving ? 6042 : 5140);
            var road = traffic.Lane("samseong-3.S");
            var alley = traffic.Paths.Find(path =>
                path.entry?.to == road && Mathf.Abs(road.At(path.entry.exit).x + 58) < 4);
            var entering = traffic.Cars.Find(car => car.initial == alley);
            var next = traffic.Cars.Find(car =>
                car.lane == road && car.kind != BodyKind.Bus &&
                (moving ? car.patience > .6f : car.patience < .07f));
            var user = new Vehicle();

            traffic.ClearPopulation();
            user.Place(new Vector2(31, 1922), 0);

            entering.Restore();
            entering.slot = 0;
            entering.turn = alley.entry;
            entering.firstLook = 84.9f;
            entering.waitForGap = 25.1f;
            entering.Locate(alley.entry.begin - 1);
            traffic.Cars.Add(entering);

            next.Restore();
            next.slot = 1;
            next.Locate(alley.entry.exit - (moving ? 44 : 17.3f));
            next.speed = moving ? 8.8f : 0;
            next.turn = traffic.Turns.Find(t => t.from == road && t.to.name == "teheran-4.W");
            traffic.Cars.Add(next);

            var front = Place(traffic, road, -69.64f, 0);
            var blocking = Place(traffic, road, road.At(alley.entry.exit).x, 0);

            front.stopped = true;
            blocking.stopped = true;

            // The lead car was indexed before the waiting one in this row.
            traffic.Cars[0] = front;
            traffic.Cars[2] = entering;
            front.slot = 0;
            entering.slot = 2;
            traffic.Step(user, 110, Practice.StepSeconds);
            expect(entering.invitedBy == next && !entering.entered,
                $"Leave space for a waiting car before a turn, moving {moving}");
        }

        static void TestJoinStoppedRow(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 5468);
            var lane = traffic.Lane("gangnam-3.S");
            var alley = traffic.Paths.Find(path =>
                path.entry?.to == lane && Mathf.Abs(path.origin.x - 936) < 4);
            var user = new Vehicle();
            var driver = new TrafficCar(alley, BodyKind.Suv, 3, 12, new System.Random(5468));

            traffic.ClearPopulation();
            user.Place(new Vector2(31, 1922), 0);
            driver.Restore();
            driver.slot = 0;
            driver.turn = alley.entry;
            driver.firstLook = 139;
            driver.Locate(alley.entry.begin - 4.5f);
            traffic.Cars.Add(driver);

            var downstream = Place(traffic, lane, 948.31f, 0);
            var yielding = Place(traffic, lane, 927.69f, 0);

            driver.invitedBy = yielding;
            driver.invitationUntil = 190;
            downstream.stopped = true;
            yielding.stopped = true;

            float closest = 100;

            for (int i = 0; i < 14 * 120; i++)
            {
                traffic.Step(user, 171 + i * Practice.StepSeconds, Practice.StepSeconds);

                float space = Vector2.Distance(driver.pos, downstream.pos) -
                    driver.halfLength - downstream.halfLength;

                closest = Mathf.Min(closest, space);
            }

            expect(driver.entered && driver.speed < .1f && driver.pos.x > 940,
                "Use a full car-length invitation in a stopped row");
            expect(closest > .58f, $"Follow the queue before the merge finishes ({closest:F2} m)");

            downstream.stopped = false;

            for (int i = 0; i < 12 * 120; i++)
            {
                traffic.Step(user, 185 + i * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(driver.lane == lane && driver.pos.x > 947, "Resume when traffic ahead starts moving");
        }

        static void TestLastLeft(Ground ground, Action<bool, string> expect)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes);
            var lane = traffic.Lane("teheran.W");
            var turn = lane.turns[lane.StopAt(2212)];
            var user = new Vehicle();
            var people = new FootTraffic(ground, nodes);

            user.Place(new Vector2(47, 378), 0);
            traffic.ClearPopulation();
            traffic.Walkers = people;

            var front = Place(traffic, lane, 2048, 3.2f);
            var next = Place(traffic, lane, 2056.34f, 3.7f);

            front.PlanTurn(turn);
            next.PlanTurn(turn);
            front.speedCap = 3.15f;

            for (int tick = 0; tick < 21 * 120; tick++)
            {
                float now = 135 + tick * Practice.StepSeconds;

                people.UpdateAt(now, user.Position, false);
                traffic.Step(user, now, Practice.StepSeconds);
            }

            float room = turn.stop.Distance(next.pos + next.direction * next.halfLength);

            expect(room > 0 && room < 6 && next.speed < .25f,
                $"Do not start a slow left with no time to clear the zebra at Seolleung ({room:F2} m)");
        }

        static void TestDilemmaAtBangbang(Ground ground, Action<bool, string> expect)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, 5796, TrafficDensity.Busy);
            var turn = traffic.Turns.Find(t =>
                t.stop.node.Site == 3984 && t.left && t.to == traffic.Lane("dogok.W"));
            var user = new Vehicle();
            var people = new FootTraffic(ground, nodes);

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            traffic.Walkers = people;

            var car = new TrafficCar(turn.from, BodyKind.Sedan, 3, 12.17f, new System.Random(251));
            var first = new TrafficCar(turn.from, BodyKind.Suv, 7, 12.08f, new System.Random(256));

            car.Restore();
            car.Locate(turn.from.Along(new Vector2(1040.67f, -4)));
            car.speed = 11.08f;
            car.PlanTurn(turn);
            traffic.Cars.Add(car);

            first.Restore();
            first.Locate(turn.begin - 1);
            first.PlanTurn(turn);
            first.Advance(car.travel + 47.75f + car.halfLength + first.halfLength);
            first.slot = 1;
            first.speed = 5.98f;
            first.acceleration = -.75f;
            traffic.Cars.Add(first);

            people.UpdateAt(174.43f, user.Position, traffic.Hazard);
            traffic.Step(user, 174.43f, Practice.StepSeconds);

            expect(car.aheadCar == first && car.clearRoad > 45 && car.targetAcceleration > -4,
                $"No last-second stop when a left turn is already clearing ({car.clearRoad:F2} m)");

            for (int tick = 1; tick < 16 * 120; tick++)
            {
                float time = 174.43f + tick * Practice.StepSeconds;

                people.UpdateAt(time, user.Position, traffic.Hazard);
                traffic.Step(user, time, Practice.StepSeconds);
            }

            expect(car.lane == turn.to && car.travel > turn.exit + 10,
                $"Clear the protected left at Bangbang ({car.pos}, {car.lane.name})");
        }

        static void TestRightBehindThroughCar(Ground ground, Action<bool, string> expect)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, 5058, TrafficDensity.Busy);
            var lane = traffic.Lane("bongeunsa-3.W");
            var gate = lane.StopAt(3305);
            var turn = lane.turns[gate];
            var people = new FootTraffic(ground, nodes);
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            traffic.Walkers = people;

            // The leader can go straight. The following driver sees the
            // pedestrian phase approaching on the near side of a right turn.
            var next = new TrafficCar(lane, BodyKind.Sedan, 3, 13.05f, new System.Random(81));
            var first = new TrafficCar(lane, BodyKind.Sedan, 5, 11.8f, new System.Random(256));

            next.Restore();
            next.Locate(lane.Along(lane.guide.Origin(-272.18f)));
            next.speed = 10.8f;
            next.acceleration = -.7f;
            next.PlanTurn(turn);
            traffic.Cars.Add(next);

            first.Restore();
            first.Locate(lane.Along(lane.guide.Origin(-291.66f)));
            first.slot = 1;
            first.planned = gate;
            first.speed = 11.8f;
            traffic.Cars.Add(first);

            for (int tick = 0; tick < 12 * 120; tick++)
            {
                float time = 149 + tick * Practice.StepSeconds;

                people.UpdateAt(time, user.Position, traffic.Hazard);
                traffic.Step(user, time, Practice.StepSeconds);
            }

            float room = gate.Distance(next.pos + next.direction * next.halfLength);

            expect(first.travel > turn.begin + 15, "The through car clears the approach at Bongeunsa");
            expect(room > 0 && room < 6 && next.speed < .25f,
                $"Do not follow a through car into the next walk phase ({room:F2} m)");
        }

        static void TestFollowingAtAmber(Traffic traffic, Action<bool, string> expect)
        {
            traffic.ClearPopulation();

            var road = traffic.Lane("seolleung.N");
            var gate = road.StopAt(2290);
            var phase = gate.FirstGreen;
            var user = new Vehicle();
            var lead = Place(traffic, road, -278, 8.5f);
            var follower = Place(traffic, road, -263, 8.5f);
            float begin = phase.at + phase.Length;

            user.Place(new Vector2(0, -100), 0);

            for (int tick = 0; tick < 12 * 120; tick++)
            {
                traffic.Step(user, begin + tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            float first = gate.Distance(lead.pos + lead.direction * lead.halfLength);
            float second = gate.Distance(follower.pos + follower.direction * follower.halfLength);

            expect(first > 0 && first < 5 && second > 15 && second < 21,
                $"Only the car too close at amber clears the upstream zebra ({first:F1}, {second:F1} m)");
        }

        static void TestSpeedOnBend(Traffic traffic, Action<bool, string> expect, Action<string> note)
        {
            traffic.ClearPopulation();

            var user = new Vehicle();
            var vehicle = Place(traffic, traffic.Lane("seolleung.S"), -397, 8.4f);
            float travelled = 0;
            float intended = 0;

            user.Place(new Vector2(0, -100), 0);

            for (int tick = 0; tick < 6 * 120; tick++)
            {
                Vector2 before = vehicle.pos;
                float speed = vehicle.speed;

                traffic.Step(user, tick * Practice.StepSeconds, Practice.StepSeconds);
                travelled += (vehicle.pos - before).magnitude;
                intended += .5f * (vehicle.speed + speed) * Practice.StepSeconds;
            }

            note($"Seolleung-ro arc {travelled:F2} m, integrated speed {intended:F2} m");
            expect(travelled > 35 && Mathf.Abs(travelled - intended) < .15f,
                "A bend cannot accelerate traffic by stretching its path");
        }

        static void TestInterruptedMerge(Traffic traffic, Action<bool, string> expect)
        {
            traffic.ClearPopulation();

            var user = new Vehicle();
            var road = traffic.Lane("seoun.S");
            var next = traffic.Lane("seoun-2.S");
            var front = Place(traffic, road, 831.8f, 0);
            var behind = Place(traffic, road, 825.5f, 0);
            var blocker = Place(traffic, next, 838, 0);

            // Both have passed the normal waiting point after the lead
            // driver had to abandon a move into a slowing column.
            user.Place(new Vector2(-12, 1214), 0);
            blocker.stopped = true;

            for (int tick = 0; tick < 3 * 120; tick++)
            {
                traffic.Step(user, tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(behind.destination == null, "An aborted merge cannot give a follower the first gap");
            blocker.stopped = false;

            for (int tick = 3 * 120; tick < 22 * 120; tick++)
            {
                traffic.Step(user, tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(front.lane == next && behind.lane == next && front.pos.x > behind.pos.x + 5,
                "Both drivers retry in order after a queued merge");
        }

        static void TestLaneEnds(Traffic traffic, Action<bool, string> expect)
        {
            traffic.ClearPopulation();

            var user = new Vehicle();
            var road = traffic.Lane("seoun.S");
            var next = traffic.Lane("seoun-2.S");
            var driver = Place(traffic, road, 792, 4);
            bool merged = false;
            bool warned = false;

            user.Place(new Vector2(0, -100), 0);

            var follower = Place(traffic, road, 778, 4);

            for (int i = 780; i < 855; i += 8)
            {
                var parked = Place(traffic, next, i, 0);

                parked.stopped = true;
            }

            for (int tick = 0; tick < 13 * 120; tick++)
            {
                traffic.Step(user, tick * Practice.StepSeconds, Practice.StepSeconds);
                merged |= driver.destination == next;
                warned |= driver.indicator == 1;
            }

            expect(warned && !merged && driver.speed < .3f && driver.pos.x < 836,
                "Wait with a signal at the lane drop when the receiving lane is blocked");

            traffic.Cars.RemoveRange(2, traffic.Cars.Count - 2);

            for (int tick = 13 * 120; tick < 23 * 120; tick++)
            {
                traffic.Step(user, tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(follower.pos.x < driver.pos.x && driver.pos.x - follower.pos.x > 5,
                "Waiting followers leave a gap for the lead car's merge");
            expect(driver.visible && driver.lane == next && driver.pos.x > 830,
                "Enter the single through lane once a real gap opens");
        }
    }
}
