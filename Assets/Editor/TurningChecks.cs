using System;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static partial class CorridorChecks
    {
        static Traffic EmptyJunction(Ground ground, Vehicle user, int seed, TrafficDensity density)
        {
            var nodes = new Junctions(ground.Road);
            var traffic = new Traffic(ground, nodes, seed, density);

            traffic.ClearPopulation();
            traffic.Walkers = new FootTraffic(ground, nodes);
            user.Place(new Vector2(31, 1922), 0);

            return traffic;
        }

        static void RunJunction(Traffic traffic, Vehicle user, float start, int seconds)
        {
            for (int sample = 0; sample < seconds * 120; sample++)
            {
                float time = start + sample * Practice.StepSeconds;

                traffic.Walkers.UpdateAt(time, user.Position, traffic.Hazard);
                traffic.Step(user, time, Practice.StepSeconds);
            }
        }

        static void TestStandingQueueInsideBend(Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();
            var traffic = EmptyJunction(ground, user, 5837, TrafficDensity.Busy);
            var turn = traffic.Turns.Find(link => link.from.name == "samseong-3.S" &&
                link.to.name == "yeoksam-2.W");

            // A through car is already across the intersection, but stops
            // before the mathematical end of the right turn. Its side still
            // occupies the swept path when both headings become diagonal.
            var driver = Place(traffic, turn.from, 439.78f, 3.1f);
            var queue = Place(traffic, turn.to, 2745.39f, 0);
            var obstacle = new Vehicle();

            obstacle.Place(queue.pos, Plan.Heading(queue.direction));
            queue.stopped = true;
            driver.PlanTurn(turn);

            bool contact = false;

            for (int frame = 0; frame < 1200; frame++)
            {
                traffic.Step(user, 109 + frame * Practice.StepSeconds, Practice.StepSeconds);
                contact |= driver.Overlaps(obstacle);
            }

            float progress = driver.travel - turn.begin;

            expect(!contact && driver.turn == turn && driver.speed < .1f,
                $"Wait for the standing queue across the bend at Daechi ({progress:F2} m, contact {contact})");

            queue.stopped = false;
            RunJunction(traffic, user, 119, 18);

            expect(driver.lane == turn.to && queue.travel > driver.travel + 5,
                $"Both drivers leave in order after the gap opens ({driver.lane.name})");
        }

        static void TestDiagonalRight(Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();
            var traffic = EmptyJunction(ground, user, 5550, TrafficDensity.Light);
            var lane = traffic.Lane("seoun-2.N");
            var gate = lane.StopAt(3006);
            var turn = lane.turns[gate];
            var car = Place(traffic, lane, 603.76f, 0);

            car.PlanTurn(turn);
            car.HasStoppedAtBar(190, 1.07f);
            RunJunction(traffic, user, 192, 12);

            float distance = gate.Distance(car.pos + car.direction * car.halfLength);

            expect(distance > 0 && car.speed < .1f && turn.HoldLength < 0,
                $"A diagonal crossing has no safe waiting space at Seoi school ({distance:F2} m)");
        }

        static void TestScrambleRelease(Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();
            var traffic = EmptyJunction(ground, user, 36370, TrafficDensity.Busy);
            var lane = traffic.Lane("seoun-2.N");
            var gate = lane.StopAt(3055);

            // A rolling queue approaches the school. The last taxi still
            // has room to wait, while its leader must finish crossing.
            var lead = Place(traffic, lane, -168.1f, 6.1f);
            var second = Place(traffic, lane, -157.12f, 5.4f);
            var last = Place(traffic, lane, -148f, 4.7f, 10, BodyKind.Taxi);

            lead.acceleration = .4f;
            second.acceleration = .7f;
            last.acceleration = .9f;
            traffic.Step(user, 670.5f, Practice.StepSeconds);

            expect(last.targetAcceleration < 0 && second.lastLeadSpeed > 5,
                $"School scramble lets a committed driver clear, holds a late arrival ({last.targetAcceleration:F2}, {second.lastLeadSpeed:F2})");

            RunJunction(traffic, user, 670.51f, 20);
            float gap = gate.Distance(last.pos + last.direction * last.halfLength);

            expect(last.speed < .1f && gap > .1f && gap < 4 && second.pos.x < -201,
                $"School scramble queue stays behind the bar throughout the walk ({gap:F2}, leader {second.pos.x:F2})");

            RunJunction(traffic, user, 690.51f, 58);
            expect(last.pos.x < -202, $"School scramble releases with next green ({last.pos.x:F2})");

            traffic = EmptyJunction(ground, user, 36370, TrafficDensity.Busy);
            lane = traffic.Lane("seoun-2.N");
            Place(traffic, lane, -157.12f, 5.4f);
            last = Place(traffic, lane, -148f, 4.7f, 10, BodyKind.Taxi);
            traffic.Step(user, 658, Practice.StepSeconds);

            expect(last.lastLeadSpeed > 5, "School scramble allows the same queue earlier in green");
        }

        static void TestMovingArrow(Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();
            var traffic = EmptyJunction(ground, user, 34927, TrafficDensity.Light);
            var move = traffic.Turns.Find(link =>
                link.stop.node.Site == 2968 && link.from.name == "gangnam.S" && link.left);
            var front = Place(traffic, move.from, 561.9f, 5.32f);
            var driver = Place(traffic, move.from, 550.7f, 5.78f);

            front.PlanTurn(move);
            driver.PlanTurn(move);
            RunJunction(traffic, user, 591.3f, 5);

            expect(driver.travel > move.EntryZebra + driver.halfLength + 2.4f,
                $"A protected platoon clears the WooSung entrance ({driver.pos})");
        }

        static void TestDelayedTurn(Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();
            var traffic = EmptyJunction(ground, user, 34927, TrafficDensity.Light);
            var move = traffic.Turns.Find(link =>
                link.stop.node.Site == 2968 && link.from.name == "gangnam.S" && link.left);
            var driver = Place(traffic, move.from, 555.09f, 0);

            driver.PlanTurn(move);
            RunJunction(traffic, user, 627, 10);
            expect(driver.pos.x < 556 && driver.speed < .15f,
                $"Recheck an expired arrow when stopped before the first zebra ({driver.pos})");

            RunJunction(traffic, user, 731, 16);
            expect(driver.lane == move.to, "Use the next arrow after waiting before the box");
        }

        static void TestDownstreamMotion(Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();
            var traffic = EmptyJunction(ground, user, 35191, TrafficDensity.Busy);
            var lane = traffic.Lane("bongeunsa-3.E");
            var front = Place(traffic, lane, 678.31f, 7.5f);
            var tail = Place(traffic, lane, 663.22f, 8.5f);

            front.acceleration = -1.4f;
            tail.acceleration = -.8f;
            traffic.Walkers.UpdateAt(570, user.Position, traffic.Hazard);
            traffic.Step(user, 570, Practice.StepSeconds);

            expect(tail.clearRoad > 9 && tail.targetAcceleration > -4,
                $"Use available braking distance beyond a crossing ({tail.clearRoad:F2} m)");

            RunJunction(traffic, user, 570 + Practice.StepSeconds, 4);
            expect(tail.pos.y > 678, $"Do not invent a stationary queue on Bongeunsa-ro ({tail.pos})");
        }

        static void TestSharedBusTurn(Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();
            var traffic = EmptyJunction(ground, user, 34927, TrafficDensity.Light);
            var busTurn = traffic.Turns.Find(link =>
                link.stop.node.Site == 2978 && link.Scheduled && link.left);
            var regular = traffic.Turns.Find(link =>
                link.from == busTurn.from && !link.Scheduled && link.stop == busTurn.stop);
            var bus = new TrafficCar(busTurn.from, BodyKind.Bus, 3, 12, new System.Random(43));
            var driver = new TrafficCar(regular.from, BodyKind.Suv, 4, 12, new System.Random(14));
            bool hit = false;
            float closest = 100;

            traffic.Cars.Add(bus);
            traffic.Cars.Add(driver);
            bus.Restore();
            driver.Restore();
            bus.Locate(busTurn.begin);
            driver.Locate(regular.begin);
            bus.PlanTurn(busTurn);
            driver.PlanTurn(regular);
            bus.Advance(3191f);
            driver.Advance(3177.3f);
            bus.speed = 4.3f;
            driver.speed = 4.2f;
            driver.slot = 1;

            for (int tick = 0; tick < 15 * 120; tick++)
            {
                float time = 633 + tick * Practice.StepSeconds;

                traffic.Walkers.UpdateAt(time, user.Position, traffic.Hazard);
                traffic.Step(user, time, Practice.StepSeconds);
                if (tick == 0)
                {
                    expect(driver.aheadCar == bus && driver.clearRoad < 7.2f,
                        $"Keep the bus as a leader while the two turn curves fan out ({driver.clearRoad:F1} m)");
                }

                hit |= TrafficAudit.Hit(driver, bus);
                closest = Mathf.Min(closest, Vector2.Distance(bus.pos, driver.pos));
            }

            expect(!hit && closest > 8.1f && driver.visible,
                $"Follow route 341 through the shared left turn at Gangnam ({closest:F2} m)");
            expect(bus.lane == busTurn.to && driver.lane == regular.to,
                "Bus and SUV arrive in their respective lanes");
        }

        static void TestSlowQueueBeforeWalk(Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();
            var traffic = EmptyJunction(ground, user, 6124, TrafficDensity.Busy);
            var lane = traffic.Lane("teheran.W");
            var turn = lane.turns[lane.StopAt(2212)];
            var first = Place(traffic, lane, 2046.49f, 3.2f);
            var last = Place(traffic, lane, 2064.62f, 7.2f);

            first.PlanTurn(turn);
            first.speedCap = 3.2f;
            last.PlanTurn(turn);
            last.acceleration = -1.3f;

            RunJunction(traffic, user, 292, 11);

            float distance = turn.stop.Distance(last.pos + last.direction * last.halfLength);

            expect(distance > 0 && distance < 6 && last.speed < .1f,
                $"Reserve crossing time at the queue's pace at Seolleung ({distance:F2} m)");
            expect(first.pos.y < 2035, "The first turning driver continues to clear the crossing");
        }

        static void TestLeftBeforeZebra(Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();
            var traffic = EmptyJunction(ground, user, 5140, TrafficDensity.Normal);
            var move = traffic.Turns.Find(link =>
                link.stop.node.Site == 2219 && link.from.name == "teheran.W" && link.left);
            var turner = Place(traffic, move.from, 1464.94f, 0);
            var north = Place(traffic, traffic.Lane("eonju.N"), 40.56f, 0);
            var south = Place(traffic, traffic.Lane("eonju-3.S"), -41.37f, 0);

            north.planned = north.lane.StopAt(2219);
            south.planned = south.lane.StopAt(2219);
            turner.PlanTurn(move);
            RunJunction(traffic, user, 158, 10);

            float room = move.stop.Distance(turner.pos + turner.direction * turner.halfLength);

            expect(room < 0 && turner.pos.y > 1464 && turner.speed < .1f,
                $"Wait on the apron when the arrow expires ({room:F2} m)");
            expect(north.pos.x < 0 && south.pos.x > 0,
                $"An occupied apron must not close Eonju-ro ({north.pos}, {south.pos})");
        }

        static void TestArrowAtStoppingDistance(Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();
            var traffic = EmptyJunction(ground, user, 5140, TrafficDensity.Normal);
            var move = traffic.Turns.Find(link =>
                link.stop.node.Site == 2219 && link.from.name == "teheran.W" && link.left);
            var driver = Place(traffic, move.from, 1468.7f, 5.38f);
            float lowest = 0;

            driver.PlanTurn(move);

            for (int i = 0; i < 120; i++)
            {
                float now = 134.7f + i * Practice.StepSeconds;

                traffic.Walkers.UpdateAt(now, user.Position, traffic.Hazard);
                traffic.Step(user, now, Practice.StepSeconds);
                lowest = Mathf.Min(lowest, driver.acceleration);
            }

            expect(driver.pos.y < 1464 && lowest > -3.9f && move.stop.LeftAt(135.7f),
                $"Keep the last protected left smooth if past braking distance ({driver.pos}, {lowest:F1})");
        }

        static void TestWaitInsideCorner(Ground ground, Action<bool, string> expect)
        {
            var user = new Vehicle();
            var traffic = EmptyJunction(ground, user, 5509, TrafficDensity.Busy);
            var lane = traffic.Lane("seoun-2.N");
            var gate = lane.StopAt(3980);
            var turn = lane.turns[gate];
            var queue = Place(traffic, turn.to, -301.73f, 0);
            var driver = Place(traffic, lane, 1021.75f, 0);

            driver.PlanTurn(turn);
            queue.stopped = true;
            RunJunction(traffic, user, 353, 12);

            float rear = driver.travel - driver.halfLength - turn.EntryZebra;
            float nose = turn.HoldLength + 6.5f - rear - 2 * driver.halfLength;

            expect(rear > 3 && nose > 2.35f && driver.speed < .1f,
                $"Fit between the two crossings on Dogok-ro ({rear:F2}, {nose:F2}, {driver.speed:F2}, {driver.pos}, {driver.clearRoad:F2})");

            queue.stopped = false;
            RunJunction(traffic, user, 365, 34);
            expect(driver.lane == turn.to, "Leave the Dogok corner when the people clear");
        }
    }
}
