using System;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static partial class CorridorChecks
    {
        static void TestPassAtCurb(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 3157, TrafficDensity.Busy);
            var lane = traffic.Lane("teheran-4.E");
            var stop = traffic.Stops.Find(place => place.Lane == lane &&
                Mathf.Abs(lane.At(place.At).y - 1787) < 1);
            var user = new Vehicle();

            user.Place(new Vector2(40, 1327), 0);

            void Attempt(float gap, float speed, bool enough, BodyKind kind = BodyKind.Sedan)
            {
                traffic.ClearPopulation();
                stop.Reset(0);

                var parked = Place(traffic, lane, 1787, 0);
                float length = kind == BodyKind.Scooter ? 1.05f : 2.34f;
                float at = 1787 - parked.halfLength - length - gap;
                var driver = Place(traffic, lane, at, speed, kind: kind);

                stop.Reserve(parked, 2);
                parked.Locate(stop.At);

                float straddling = 0;
                float space = 80;
                bool started = false;
                bool signalled = false;
                bool stopped = false;

                for (int tick = 0; tick < 8 * 120; tick++)
                {
                    float time = 2 + tick * Practice.StepSeconds;

                    traffic.Step(user, time, Practice.StepSeconds);

                    signalled |= driver.indicator == -1;
                    stopped |= driver.braking && driver.speed < .2f;

                    if (driver.GoingAround)
                    {
                        started = true;

                        if (driver.Progress > .16f && driver.Progress < .91f && driver.speed < .3f)
                        {
                            straddling += Practice.StepSeconds;
                        }
                    }

                    Vector2 delta = parked.pos - driver.pos;
                    float along = Mathf.Abs(Vector2.Dot(parked.direction, delta));
                    float lateral = Mathf.Abs(Plan.Cross(parked.direction, delta));
                    float c = Mathf.Abs(Vector2.Dot(parked.direction, driver.direction));
                    float s = Mathf.Abs(Plan.Cross(parked.direction, driver.direction));

                    along -= parked.halfLength + c * driver.halfLength + s * driver.halfWidth;
                    lateral -= parked.halfWidth + c * driver.halfWidth + s * driver.halfLength;
                    space = Mathf.Min(space, Mathf.Max(along, lateral));
                }

                bool finished = driver.lane == lane.towardMedian && driver.travel > stop.At;
                bool stayed = !started && driver.lane == lane && driver.travel < stop.At;

                bool observed = enough ? finished && signalled : stayed && stopped;

                expect(space > .32f && straddling < .3f && observed,
                    $"Curb pass {kind} at {gap}m, attempt {started}, complete {finished}, " +
                    $"stationary across lanes {straddling:F2}s, clearance {space:F2}m");
            }

            Attempt(19, 7.5f, true);
            Attempt(8.4f, 4.3f, false);
            Attempt(19, 7.5f, true, BodyKind.Scooter);
            Attempt(8.4f, 4.3f, false, BodyKind.Scooter);
        }

        // A passing leader can accelerate behind a car in the destination
        // lane while still masking a parked vehicle in the original lane.
        static void TestHiddenStop(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 35684, TrafficDensity.Light);
            var lane = traffic.Lane("teheran-4.W");
            var stop = traffic.Stops.Find(place => place.Lane == lane &&
                Mathf.Abs(lane.At(place.At).y - 1628) < 1);
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            stop.Reset(590);

            var parked = Place(traffic, lane, 1628, 0);
            var leader = Place(traffic, lane, 1662.2f, 11.2f, 14.5f);
            var adjacent = Place(traffic, lane.towardMedian, 1649.2f, 14.4f, 14.6f);
            var driver = Place(traffic, lane, 1677.6f, 11.5f, 14.6f);
            float margin = 100;
            float hard = 0;

            stop.Reserve(parked, 594);
            parked.Locate(stop.At);
            leader.Merge(lane.towardMedian, .38f, 2.61f, true);
            adjacent.cooldown = 12;
            driver.cooldown = 12;

            for (int tick = 0; tick < 8 * 120; tick++)
            {
                traffic.Step(user, 594 + tick * Practice.StepSeconds, Practice.StepSeconds);

                float separation = parked.travel - driver.travel - driver.halfLength - parked.halfLength;

                margin = Mathf.Min(margin, separation);
                hard = Mathf.Min(hard, driver.acceleration);
            }

            expect(margin > .7f && hard > -6 && driver.speed < 1.25f,
                $"Curb obstruction behind a changing leader, gap {margin:F2} m, braking {hard:F2} m/s², final {driver.speed:F2} m/s");
        }

        // East of Yeoksam a queue in the curb lane can be more distant
        // than the moving car we are leaving behind in lane three.
        static void TestMergeTowardQueue(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 5550, TrafficDensity.Normal);
            var lane = traffic.Lane("teheran-3.E");
            var next = traffic.Lane("teheran-4.E");
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();

            var queue = Place(traffic, next, 1111.77f, 0);
            var ahead = Place(traffic, lane, 1074.83f, 11.6f, 14.3f);
            var changing = Place(traffic, lane, 1059.89f, 11.6f, 14.3f);
            float margin = float.PositiveInfinity;
            float hard = 0;

            queue.stopped = true;
            ahead.cooldown = 12;
            changing.Merge(next, .28f, 3.08f);

            for (int tick = 0; tick < 9 * 120; tick++)
            {
                traffic.Step(user, 384.4f + tick * Practice.StepSeconds, Practice.StepSeconds);

                float distance = queue.travel - changing.travel - queue.halfLength - changing.halfLength;

                margin = Mathf.Min(margin, distance);
                hard = Mathf.Min(hard, changing.acceleration);
            }

            expect(changing.lane == next && margin > .65f && hard > -5.6f && changing.speed < .72f,
                $"Both lanes observed during merge, gap {margin:F2} m, braking {hard:F2} m/s², final {changing.speed:F2} m/s");
        }

        // A delivery car slows toward the kerb behind a moving leader.
        // A third driver passing it must not conceal the stop from the fourth.
        static void TestCurbIntent(Ground ground, Action<bool, string> expect)
        {
            var network = new Junctions(ground.Road);
            var traffic = new Traffic(ground, network, 6206, TrafficDensity.Light);
            var lane = traffic.Lane("teheran-4.W");
            var stop = traffic.Stops.Find(place => place.Lane == lane &&
                Mathf.Abs(lane.At(place.At).y - 1628) < 1);
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();
            stop.Reset(316);

            var leader = Place(traffic, lane, 1648.05f, 13.8f, 14.5f);
            var stopping = Place(traffic, lane, 1670.8f, 13.4f, 14.3f);
            var passing = Place(traffic, lane, 1696.0f, 13.6f, 14.5f);
            var behind = Place(traffic, lane, 1711.9f, 13.6f, 14.6f);
            float margin = float.PositiveInfinity;
            float arrivalBrake = 0;
            float trailingBrake = 0;

            leader.cooldown = 15;
            passing.cooldown = 15;
            behind.cooldown = 15;
            stop.Reserve(stopping, 317);

            for (int tick = 0; tick < 11 * 120; tick++)
            {
                if (tick == 300)
                {
                    passing.Merge(lane.towardMedian, .38f, 2.61f, true);
                }

                traffic.Step(user, 317 + tick * Practice.StepSeconds, Practice.StepSeconds);

                if (stopping.service != null && !stop.Held)
                {
                    arrivalBrake = Mathf.Min(arrivalBrake, stopping.acceleration);
                }

                float space = stopping.travel - behind.travel - stopping.halfLength - behind.halfLength;

                margin = Mathf.Min(margin, space);
                trailingBrake = Mathf.Min(trailingBrake, behind.acceleration);
            }

            expect(arrivalBrake > -5.4f && stop.Held && Mathf.Abs(stopping.travel - stop.At) < .58f,
                $"Curb arrival behind a moving leader, braking {arrivalBrake:F2} m/s², error {stopping.travel - stop.At:F2} m");
            expect(margin > .68f && trailingBrake > -4.5f && passing.lane == lane.towardMedian,
                $"Curb arrival visible past a moving leader, braking {trailingBrake:F2} m/s², clearance {margin:F2} m");
        }

        static void TestCabFare(CurbStop stop, Vehicle user, Action<bool, string> expect)
        {
            int secondPickup = 0;
            int deliveries = 0;
            int matched = 0;

            for (int i = 0; i < 32; i++)
            {
                var taxi = new TrafficCar(stop.Lane, BodyKind.Taxi, i % 14, 10.5f, new System.Random(32));
                float gap = 200;
                float leadSpeed = 10;

                taxi.decisions = new DriverChoices(124, stop.Lane, i);
                taxi.Restore();
                stop.Reset(0);
                stop.Reserve(taxi, 1, true);
                taxi.Locate(stop.At);
                taxi.speed = 0;
                stop.Plan(taxi, 1, user, ref gap, ref leadSpeed);
                var before = new TrafficPose(taxi, 1);

                stop.Plan(taxi, stop.Due + 1, user, ref gap, ref leadSpeed);

                var after = new TrafficPose(taxi, 16);
                bool skip = !taxi.ReadyForFare;

                if (before.Meter == TaxiMeter.Vacant && after.Meter == TaxiMeter.Occupied && skip)
                {
                    matched++;
                }

                taxi.Locate(stop.At + stop.Return + 1);
                stop.Plan(taxi, 25, user, ref gap, ref leadSpeed);

                taxi.rolling = 2050;
                stop.Reserve(taxi, 300);

                if (stop.Service == StreetActivity.TaxiDropoff)
                {
                    deliveries++;
                }
                else
                {
                    secondPickup++;
                }
            }

            expect(matched == 32, "Replay keeps the vacancy lamp through pickup and the minimum trip");
            expect(deliveries == 32 && secondPickup == 0,
                $"Taxi carries its fare to the next stop, {deliveries} drop-offs, {secondPickup} double bookings");
            stop.Reset(0);
        }

        static void TestCurbTiming(CurbStop stop, Vehicle user, Action<bool, string> expect)
        {
            var first = new TrafficCar(stop.Lane, BodyKind.Taxi, 0, 10.5f, new System.Random(12));
            var second = new TrafficCar(stop.Lane, BodyKind.Taxi, 3, 10.5f, new System.Random(12));
            var durations = new System.Collections.Generic.HashSet<int>();
            var activities = new System.Collections.Generic.HashSet<StreetActivity>();
            bool same = true;
            bool exited = false;

            for (int visit = 0; visit < 64; visit++)
            {
                float duration = BeginVisit(stop, first, user);
                var service = stop.Service;

                if (!exited && service == StreetActivity.TaxiDropoff)
                {
                    var visitCopy = new TaxiExit(first);
                    var early = new PassengerPose(visitCopy, visitCopy.start);
                    var clear = new PassengerPose(visitCopy, visitCopy.start + 5);
                    var record = new PassengerPose(visitCopy, visitCopy.start + 11);

                    first.Restore();
                    first.Locate(stop.At - 52);

                    var replay = new PassengerPose(visitCopy, visitCopy.start + 11);

                    exited = early.approaching > .99f && clear.approaching == 0 &&
                        clear.walking > 1 && record.walking > clear.walking + 6 &&
                        record.waiting == replay.waiting && record.seat == replay.seat;
                }

                float repeat = BeginVisit(stop, second, user);

                same &= duration == repeat && service == stop.Service;
                activities.Add(service);
                durations.Add(Mathf.RoundToInt(duration * 10));
            }

            expect(exited, "The person steps out and keeps walking after the cab is recycled");
            expect(same, "Changing a taxi's paint does not change the passenger or wait time");
            expect(activities.Count == 3 && durations.Count >= 25,
                $"Independent boarding, drop-off and empty-cab waits ({activities.Count}, {durations.Count})");
            stop.Reset(0);
        }

        static float BeginVisit(CurbStop stop, TrafficCar car, Vehicle user)
        {
            float gap = 200;
            float leader = 10;

            car.Restore();
            stop.Reset(0);
            stop.Reserve(car, 1);
            car.Locate(stop.At);
            car.speed = 0;
            stop.Plan(car, 1, user, ref gap, ref leader);

            return stop.Due - stop.Arrival;
        }

        static void TestRankContinuation(Ground ground, Action<bool, string> expect)
        {
            var traffic = new Traffic(ground, new Junctions(ground.Road), 5099);
            var lane = traffic.Lane("teheran-4.E");
            var stop = traffic.Stops.Find(item => item.Rank == "23-051022");
            var user = new Vehicle();

            user.Place(new Vector2(31, 1922), 0);
            traffic.Reset(user, 4);

            expect(stop.Lane.inner == lane && stop.Shift < 3.15f,
                $"The rank at exit 4 serves lane five ({stop.Shift:F2} m offset)");

            if (stop.Driver == null)
            {
                return;
            }

            var taxi = stop.Driver;
            var coach = traffic.Cars.Find(car =>
                car.kind == BodyKind.Bus && car.lane == lane && car.pos.y > 1700 && car.pos.y < 1800);

            expect(taxi.through?.from == stop.Lane && taxi.lane == stop.Lane,
                "A cab must start on the through branch that it rejoins");

            if (coach == null)
            {
                return;
            }

            float gap = float.MaxValue;

            for (int tick = 0; tick < 22 * 120; tick++)
            {
                traffic.Step(user, 4 + tick * Practice.StepSeconds, Practice.StepSeconds);

                float distance = Vector2.Distance(coach.pos, taxi.pos);

                gap = Mathf.Min(gap, distance);
            }

            expect(gap > 6.95f, $"Keep the following bus behind the rank taxi ({gap:F2} m)");
        }

        static void TestTaxiRank(Ground ground, Action<bool, string> expect)
        {
            TestRankContinuation(ground, expect);

            var traffic = new Traffic(ground, new Junctions(ground.Road), 4909);
            var lane = traffic.Lane("teheran-4.W");
            var user = new Vehicle();
            var stop = traffic.Stops.Find(item =>
                item.Lane == lane && Mathf.Abs(lane.At(item.At).y - 1307) < 1);
            var taxi = new TrafficCar(lane, BodyKind.Taxi, 4, 11.9f, new System.Random(93));

            TestCurbTiming(stop, user, expect);
            TestCabFare(stop, user, expect);

            user.Place(new Vector2(31, 1922), 0);
            traffic.ClearPopulation();

            taxi.Restore();
            taxi.slot = 0;
            traffic.Cars.Add(taxi);
            stop.Reserve(taxi, 31);
            taxi.Locate(stop.At);
            taxi.speed = 0;

            float station = lane.At(stop.At).y;
            var following = Place(traffic, lane, station + 11, 6);

            traffic.Step(user, 31, Practice.StepSeconds);
            expect(stop.Held && stop.Shift > 5 && stop.Shift < 6.3f,
                $"Pull all the way into the rank on Teheran-ro ({stop.Shift:F2} m)");
            expect(following.aheadCar != taxi && following.targetAcceleration > -1,
                "A fully recessed taxi leaves a usable through lane");

            following.speed = 0;
            following.Locate(stop.At);

            float ready = stop.Due + 2;

            for (int tick = 0; tick < 20; tick++)
            {
                traffic.Step(user, ready + tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(stop.Held && stop.Door <= .01f && taxi.indicator == -1,
                "Close the rear door and wait for a passing car before rejoining");

            following.Locate(stop.At + 30);
            user.Place(lane.At(stop.At), Mathf.PI);

            for (int tick = 0; tick < 20; tick++)
            {
                traffic.Step(user, ready + 1 + tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(stop.Held, "Hold for the player in the lane even when six metres from the kerb");
            user.Place(new Vector2(31, 1922), 0);

            for (int tick = 0; tick < 38; tick++)
            {
                traffic.Step(user, ready + 2 + tick * Practice.StepSeconds, Practice.StepSeconds);
            }

            expect(stop.Leaving && taxi.indicator == -1, "Pull out after both passing cars clear the rank");
        }
    }
}
