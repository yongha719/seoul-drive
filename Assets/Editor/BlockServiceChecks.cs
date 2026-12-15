using System;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class BlockServiceChecks
    {
        internal static void Run(Ground ground, Action<bool, string> expect, Action<string> note)
        {
            CheckSweeps(ground, expect, note);
            CheckVisit(ground, expect, note);
            CheckReturn(ground, expect, note);
        }

        static void CheckReturn(Ground ground, Action<bool, string> expect, Action<string> note)
        {
            var line = ground.Blocks.routes[7];
            var network = new BlockNetwork { routes = new[] { line } };
            var path = new TrafficPath(line);
            var user = new Vehicle();
            var cars = new System.Collections.Generic.List<TrafficCar>();
            var anchor = line.At(line.stop.station) + new Vector2(151, 0);
            var far = new Vector2(-6000, 6000);
            int seed = 800;

            using var atlas = new BlockAtlas(network);

            while (seed < 1200 && !DeliveryStop.Assigned(path, seed, TrafficDensity.Busy))
            {
                seed++;
            }

            var local = new LocalTraffic(ground, atlas, seed, TrafficDensity.Busy, 0);

            user.Place(anchor, 0);
            local.Reset(cars, user, 12);

            var van = cars[0];
            var other = cars[1];
            var stop = van.lane.delivery;
            float s = line.stop.station;
            float limit = 6;

            // Save at the instant the two centres are at the same station.
            // They have different lateral offsets and must remain distinct.
            van.Locate(s - 25);
            stop.Observe(van, user, 15, ref limit);
            van.Locate(s);
            van.speed = 0;
            stop.Observe(van, user, 23, ref limit);

            for (int i = 2; i < cars.Count; i++)
            {
                cars[i].Locate(s + 20 * i);
            }

            other.Locate(s - 28);
            stop.Observe(other, user, 24, ref limit);
            other.Locate(s);

            var start = van.pos;
            var alongside = other.pos;
            var choices = van.decisions;
            float ready = stop.Ready;
            var pulling = new TrafficPose(van, 23);
            var working = new TrafficPose(van, 34);
            var finished = new TrafficPose(van, ready - 1.2f);

            expect(pulling.Freight && pulling.entry == 0 && pulling.exit == 0 &&
                working.Unloading && !working.brake && working.entry == 255 && working.exit == 255 &&
                finished.entry == 0 && finished.exit == 0,
                "Show brake release and both rear doors only while unloading");
            float next = ready + 105 + 156 * choices.Visit();

            expect(other.passingVan && (alongside - start).magnitude > 2.6f, "Set up two drivers side by side");

            user.Place(far, 0);
            local.Focus(cars, user, 32);
            expect(cars.Count == 0, "No vehicles retained while a delivery is out of sight");

            user.Place(anchor, 0);
            local.Focus(cars, user, 52);

            van = cars[0];
            other = cars[1];
            stop = van.lane.delivery;

            var restored = new TrafficPose(van, 34);

            expect(working.door == restored.door && working.sign == restored.sign &&
                working.entry == restored.entry && working.exit == restored.exit,
                "The recorded parcel visit does not depend on a live vehicle");

            expect(stop.Ready == ready && stop.Stage == DeliveryStage.Unloading &&
                van.pos == start && van.speed == 0 && other.pos == alongside && other.passingVan,
                "Restore a short absence with the original stop clock and offset paths");

            user.Place(far, 0);
            local.Focus(cars, user, 53);
            user.Place(anchor, 0);
            local.Focus(cars, user, ready + 65);

            van = cars[0];
            stop = van.lane.delivery;
            float nearest = line.metres;

            foreach (var car in cars)
            {
                foreach (var ahead in cars)
                {
                    if (car != ahead)
                    {
                        float gap = Mathf.Repeat(ahead.travel - car.travel, line.metres);

                        nearest = Mathf.Min(nearest, gap - car.halfLength - ahead.halfLength);
                    }
                }
            }

            note($"Delivery return {cars.Count} drivers, next in {stop.Next - ready:F1} s, min gap {nearest:F2} m");
            expect(!stop.Active && !cars[1].passingVan && nearest > 2 && (van.pos - start).magnitude > 4,
                "Clear an expired visit and separate the drivers when returning after a long absence");
            expect(Mathf.Abs(next - stop.Next) < .01f && choices.Visit() == van.decisions.Visit(),
                "Preserve the driver's independent sequence of service and return times");
        }

        static void CheckSweeps(Ground ground, Action<bool, string> expect, Action<string> note)
        {
            int locations = 0;
            int outside = 0;
            int samples = 0;
            float closest = float.MaxValue;

            foreach (var line in ground.Blocks.routes)
            {
                var bay = line.stop;

                if (!bay.Present)
                {
                    continue;
                }

                locations++;

                for (int i = -200; i <= 200; i++)
                {
                    float along = i * .1f;

                    bay.Sample(line, along, true, out var driving, out var forward);
                    bay.Sample(line, along, false, out var van, out var face);

                    if (!Grounded(ground, driving, forward) || !Grounded(ground, van, face))
                    {
                        outside++;
                    }

                    if (Mathf.Abs(along) < 5)
                    {
                        var centre = bay.Point(line, 0, false);
                        float side = Mathf.Abs(Plan.Cross(forward, centre - driving));

                        closest = Mathf.Min(closest, side - 1.86f);
                    }

                    samples++;
                }
            }

            note($"Delivery approaches {locations}, {samples} swept pairs, {outside} outside, lateral gap {closest:F3} m");
            expect(locations >= 25 && outside == 0 && closest > .45f, "Both paths fit at every loading site");
        }

        static bool Grounded(Ground ground, Vector2 centre, Vector2 axis)
        {
            var span = Plan.Right(axis) * .93f;
            var extent = axis * 2.38f;

            return ground.Paved(centre + extent + span) && ground.Paved(centre + extent - span) &&
                ground.Paved(centre - extent + span) && ground.Paved(centre - extent - span);
        }

        static TrafficCar Place(
            Traffic traffic, TrafficPath lane, BodyKind shape, float offset, float speed, int id)
        {
            var car = new TrafficCar(lane, shape, 1, 6.55f, new System.Random(248 + id));

            car.Restore();
            car.slot = id;
            car.Locate(lane.block.stop.station + offset);
            float curveLimit = lane.block.Limit(car.travel, out _);

            car.speed = Mathf.Min(speed, curveLimit * .9f);
            traffic.Cars.Add(car);

            return car;
        }

        static void CheckVisit(Ground ground, Action<bool, string> expect, Action<string> note)
        {
            var road = ground.Blocks.routes[7];
            var lane = new TrafficPath(road);
            var traffic = new Traffic(ground, new Junctions(ground.Road));
            var user = new Vehicle();
            var bay = road.stop;

            traffic.ClearPopulation();

            var van = Place(traffic, lane, BodyKind.Suv, -38, 6, 0);
            var tail = Place(traffic, lane, BodyKind.Sedan, -79, 5.9f, 1);
            float yaw = Mathf.Atan2(-road.Direction(bay.station).x, -road.Direction(bay.station).y);
            float waiting = 0;
            float elapsed = 0;
            float vanWait = 0;
            float separation = 0;
            bool touched = false;
            bool seenVan = false;
            bool completed = false;

            lane.delivery = new DeliveryStop(van);
            user.Place(bay.Point(road, -1, true), yaw);

            for (int tick = 0; tick < 146 * 120; tick++)
            {
                elapsed = tick * Practice.StepSeconds;

                if (tick == 27 * 120)
                {
                    user.Place(new Vector2(-5000, -5000), 0);
                }

                traffic.Step(user, elapsed, Practice.StepSeconds);

                float a = bay.Relative(van.travel, road.metres);
                float b = bay.Relative(tail.travel, road.metres);

                touched |= TrafficAudit.Hit(van, tail) || tail.Overlaps(user) || van.Overlaps(user);

                if (Mathf.Abs(a) < 1 && van.speed < .1f)
                {
                    vanWait += Practice.StepSeconds;
                    seenVan |= van.indicator == 2;
                }

                if (b < -9 && b > -34 && elapsed < 27 && tail.speed < .18f)
                {
                    waiting += Practice.StepSeconds;
                }

                if (Mathf.Abs(a) < 1 && Mathf.Abs(b) < .1f)
                {
                    separation = (van.pos - tail.pos).magnitude;
                }

                if (seenVan && a > 21 && van.speed > 2)
                {
                    completed = true;

                    break;
                }
            }

            note($"Delivery wait {vanWait:F1} s, held {waiting:F1} s, spacing {separation:F2} m, clear {elapsed:F1} s");
            expect(seenVan && vanWait > 40 && completed, "Driver pulls in, unloads and leaves");
            expect(!touched && waiting > 3 && separation > 2.5f, "Yield to the oncoming driver and pass after clearance");
        }
    }
}
