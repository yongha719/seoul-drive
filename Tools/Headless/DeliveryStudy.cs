using System;
using System.Collections.Generic;
using System.IO;
using SeoulDrive.EditorTools;
using UnityEngine;

namespace SeoulDrive
{
    // A local interaction test. Do not count these controlled manoeuvres
    // as deliveries observed on the road or in the city traffic study.
    internal static class DeliveryStudy
    {
        const string Header =
            "route,case,release,arrival,leaving,complete,passers,contact,firstContact,userHit,offRoad," +
            "waitSeconds,braking,latAccel,clearance,brakeTime,brakeDriver,brakeStation,curveTime,curveDriver,curveStation,passed";

        static TrafficCar Spawn(
            Traffic sim, TrafficPath lane, BodyKind kind, float offset, int key, int seed, float speed)
        {
            var car = new TrafficCar(lane, kind, key + 3, 6.82f, new System.Random(seed));

            car.Restore();
            car.slot = key;
            car.decisions = new DriverChoices(seed, lane, key);
            car.Locate(lane.block.stop.station + offset);
            float curveLimit = lane.block.Limit(car.travel, out _);

            car.speed = Mathf.Min(speed, curveLimit * .9f);
            sim.Cars.Add(car);

            return car;
        }

        static bool Run(
            Traffic sim, Ground ground, int index, int test, TextWriter output)
        {
            var road = ground.Blocks.routes[index];
            var site = road.stop;
            var path = new TrafficPath(road);
            var user = new Vehicle();
            int seed = 1801 + index * 43 + test;
            int release = test switch
            {
                1 => 26,
                2 => 43,
                3 => 74,
                5 => 32,
                _ => 0,
            };

            sim.ClearPopulation();

            var van = Spawn(sim, path, BodyKind.Suv, -39, 0, seed, 5.8f);
            float gap = test == 4 ? 23 : 38;
            var shape = test == 5 ? BodyKind.Scooter : BodyKind.Sedan;

            path.delivery = new DeliveryStop(van);
            Spawn(sim, path, shape, -39 - gap, 1, seed + 31, 6.31f);
            Spawn(sim, path, BodyKind.Suv, -57 - gap, 2, seed + 71, 5.55f);

            if (test == 4 && road.metres > 154)
            {
                Spawn(sim, path, BodyKind.Taxi, -78 - gap, 3, seed + 91, 4.87f);
            }

            // On a second lap the van may be following a slower car that
            // has not quite reached the frontage. It needs to continue.
            TrafficCar leading = null;

            if (test == 6)
            {
                leading = Spawn(sim, path, BodyKind.Sedan, -26.5f, 3, seed + 91, 3.93f);
            }

            var behind = sim.Cars[1];
            float heading = Plan.Heading(-road.Direction(site.station));
            var waiting = site.Point(road, -1, true);
            var away = new Vector2(-5000, -5000);
            var overtook = new HashSet<int>();
            bool userHit = false;
            bool contact = false;
            bool offRoad = false;
            float first = -1;
            float braking = 0;
            float lateral = 0;
            float distance = 99;
            float brakeAt = 0;
            float brakeStation = 0;
            float bendAt = 0;
            float bendStation = 0;
            int brakeDriver = 0;
            int bendDriver = 0;
            float dwell = 0;
            float complete = 0;
            float departing = 0;

            user.Place(waiting, heading);

            for (int tick = 0; tick < 160 * 120; tick++)
            {
                float time = tick * Practice.StepSeconds;

                if (tick == release * 120)
                {
                    user.Place(away, 0);
                }

                sim.Step(user, time, Practice.StepSeconds);

                if (path.delivery.Stage == DeliveryStage.Joining && departing == 0)
                {
                    departing = time;
                }

                for (int i = 0; i < sim.Cars.Count; i++)
                {
                    var car = sim.Cars[i];

                    if (time < release && car.Overlaps(user))
                    {
                        userHit = true;
                    }

                    for (int j = i + 1; j < sim.Cars.Count; j++)
                    {
                        var other = sim.Cars[j];

                        if ((car.pos - other.pos).sqrMagnitude < 64 && TrafficAudit.Hit(car, other))
                        {
                            if (!contact)
                            {
                                first = time;
                            }

                            contact = true;
                        }
                    }

                    if (car.passingVan && Mathf.Abs(site.Relative(car.travel, road.metres)) < .2f)
                    {
                        overtook.Add(car.slot);
                        float clean = (car.pos - van.pos).magnitude - car.halfWidth - van.halfWidth;

                        distance = Mathf.Min(distance, clean);
                    }

                    if (car == behind && car.speed < .1f && time < release)
                    {
                        dwell += Practice.StepSeconds;
                    }

                    if (car.speed > .5f)
                    {
                        float across = Mathf.Abs(car.curvature * car.speed * car.speed);

                        if (car.acceleration < braking)
                        {
                            braking = car.acceleration;
                            brakeDriver = i;
                            brakeAt = time;
                            brakeStation = site.Relative(car.travel, road.metres);
                        }

                        if (across > lateral)
                        {
                            lateral = across;
                            bendDriver = i;
                            bendAt = time;
                            bendStation = site.Relative(car.travel, road.metres);
                        }
                    }

                    if (tick % 6 == 0 && !ground.Fits(car.pos, car.direction))
                    {
                        offRoad = true;
                    }
                }

                if (departing > 0 && time > departing + 8 && !path.delivery.Active)
                {
                    complete = time;

                    break;
                }
            }

            bool cleared = leading == null || path.delivery.Arrival > 0 && path.delivery.Arrival < 32;
            bool passed = cleared && !userHit && !contact && !offRoad && complete > 0 &&
                braking > -4.6f && lateral < 3.5f &&
                departing >= path.delivery.Ready && (test == 3 || overtook.Count > 0) &&
                (test == 0 || test == 4 || test == 6 || dwell > 3);

            string a = FormattableString.Invariant(
                $"{index},{test},{release},{path.delivery.Arrival:F2},{departing:F2},{complete:F2},{overtook.Count}");
            string b = FormattableString.Invariant(
                $"{contact},{first:F2},{userHit},{offRoad},{dwell:F2},{braking:F3},{lateral:F3},{distance:F3}");
            string c = FormattableString.Invariant(
                $"{brakeAt:F2},{brakeDriver},{brakeStation:F2},{bendAt:F2},{bendDriver},{bendStation:F2},{passed}");

            output.WriteLine(a + "," + b + "," + c);

            return passed;
        }

        internal static void Measure()
        {
            Directory.CreateDirectory("Artifacts");

            var ground = new Ground();
            var sim = new Traffic(ground, new Junctions(ground.Road));
            int cases = 0;
            int failures = 0;

            using var output = new StreamWriter("Artifacts/delivery-study.csv");

            output.WriteLine(Header);

            for (int i = 0; i < ground.Blocks.routes.Length; i++)
            {
                if (!ground.Blocks.routes[i].stop.Present)
                {
                    continue;
                }

                for (int test = 0; test < 7; test++)
                {
                    if (!Run(sim, ground, i, test, output))
                    {
                        failures++;
                    }

                    cases++;
                }
            }

            Console.WriteLine($"Local delivery visits {cases}, failures {failures}");

            if (cases < 150 || failures != 0)
            {
                throw new InvalidDataException("Check Artifacts/delivery-study.csv");
            }
        }
    }
}
