using System;
using System.Collections;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        float SceneCameraHeight(Vector2 position, float requested)
        {
            float elevation = requested;

            foreach (var car in sim.Traffic.Cars)
            {
                if (!car.visible)
                {
                    continue;
                }

                Vector2 delta = position - car.pos;
                float forward = Mathf.Abs(Vector2.Dot(delta, car.direction));
                float sideways = Mathf.Abs(Plan.Cross(delta, car.direction));

                if (forward < car.halfLength + .95f && sideways < car.halfWidth + .49f)
                {
                    float roof = car.kind switch
                    {
                        BodyKind.Bus => 3.81f,
                        BodyKind.Suv => 2.18f,
                        BodyKind.Scooter => 2.12f,
                        _ => 1.97f,
                    };

                    elevation = Mathf.Max(elevation, roof);
                }
            }

            return elevation;
        }

        IEnumerator CaptureStationAccess()
        {
            var location = new Vector2(-25.45f, 913.53f);

            scenery?.Focus(location, true);

            var path = pedestrians.Stations.Find(item => (item.Top - location).sqrMagnitude < .1f);

            if (path == null)
            {
                throw new InvalidOperationException("Missing Yeoksam station path after streaming");
            }

            var stop = new Controls { brake = 1 };

            foreach (var density in new[] { TrafficDensity.Normal, TrafficDensity.Busy })
            {
                sim.StartRecorded(Route.Free, density, 1, 4101);

                bool leaving = density == TrafficDensity.Normal;
                int passengers = 0;

                for (int tick = 0; tick < 48 * 120; tick++)
                {
                    var wave = new StationWave(path, density, leaving, sim.Clock);

                    passengers = 0;

                    for (int i = wave.First; i <= wave.Last; i++)
                    {
                        float along = wave.PositionAt(sim.Clock - wave.TimeOf(i));

                        if (along > -3.5f && along < 1.85f)
                        {
                            passengers++;
                        }
                    }

                    if (passengers >= 3)
                    {
                        break;
                    }

                    sim.Step(stop, 900);

                    if (tick % 240 == 0)
                    {
                        yield return null;
                    }
                }

                if (passengers < 2)
                {
                    throw new InvalidOperationException("No incoming or outgoing group at Yeoksam");
                }

                string label = leaving ? "station-am" : "station-pm";

                Debug.Log($"Seoul Drive {label} group {passengers}, clock {sim.Clock:F2}");
                yield return CaptureRoad(label, new Vector2(-22.11f, 917.66f), 2.65f, -147.97f, 19);
                yield return CaptureRoad(label + "-door", new Vector2(-25.1f, 916.07f), 1.75f, -55, 3);
                yield return CaptureRoad(label + "-street", new Vector2(-15.8f, 921), 1.51f, -118, 0);
            }
        }

        IEnumerator CaptureDeliveries()
        {
            // One ordinary departure at Teheran-ro 64-gil. The van and
            // the following car are selected by the regular fleet generator.
            sim.StartRecorded(Route.Free, TrafficDensity.Normal, 3, 209);
            ui.Hide();

            var van = sim.Traffic.Cars.Find(car => car.Delivers && (car.lane.block.At(car.lane.block.stop.station) - new Vector2(153, 2398)).sqrMagnitude < 9);
            var waiting = new Controls { brake = 1 };

            if (van == null)
            {
                throw new InvalidOperationException("Missing delivery driver on Teheran-ro 70-gil");
            }

            var visit = van.lane.delivery;
            bool handles = false;
            bool load = false;
            bool passed = false;
            bool door = false;
            bool open = false;

            for (int tick = 0; tick < 58 * 120; tick++)
            {
                sim.Step(waiting, 900);

                if (tick % 360 == 0)
                {
                    yield return null;
                }

                if (visit.Stage != DeliveryStage.Unloading)
                {
                    continue;
                }

                var phase = new TrafficPose(van, sim.Clock);
                var axis = van.direction;
                var side = Plan.Right(axis);
                float heading = Plan.Heading(axis) * Mathf.Rad2Deg;
                float duration = sim.Clock - visit.Arrival;

                if (!door && duration > 3.24f)
                {
                    yield return CaptureRoad("cargo-cab", van.pos - axis * 6.45f - side * 2.37f, 1.76f, heading + 14, 7);
                    door = true;
                }

                if (!handles && phase.entry > 171)
                {
                    var behind = van.pos - axis * 5.46f - side * 1.63f;

                    yield return CaptureRoad("cargo-handle", behind, 1.65f, heading + 30, 10);
                    handles = true;
                }

                if (!open && phase.door > 10.63f)
                {
                    var rear = van.pos - axis * 5.23f + side * .77f;

                    yield return CaptureRoad("cargo-open", rear, 1.66f, heading - 11, 10);
                    open = true;
                }

                if (!load && phase.door > 15.25f)
                {
                    yield return CaptureRoad("cargo", van.pos - axis * 6.62f + side * 1.53f, 1.54f, heading - 23, 6);
                    yield return CaptureRoad("cargo-label", van.pos - axis * 5.44f + side * 1.54f, 1.53f, heading - 33, 7);
                    yield return CaptureRoad("cargo-road", van.pos - axis * 8.91f - side * 1.69f, 1.42f, heading + 11, 1);
                    load = true;
                }

                if (!load || tick % 3 != 0)
                {
                    continue;
                }

                foreach (var car in sim.Traffic.Cars)
                {
                    if (car.lane != van.lane || !car.passingVan ||
                        Mathf.Abs(Vector2.Dot(car.pos - van.pos, axis)) > .3f)
                    {
                        continue;
                    }

                    Debug.Log($"Seoul Drive delivery pass after {duration:F2}s at {(car.pos - van.pos).magnitude:F2}m");
                    yield return CaptureRoad("cargo-pass", van.pos - axis * 8.64f - side * 2.22f, 1.73f, heading + 7, 5);

                    passed = true;

                    break;
                }

                if (passed)
                {
                    break;
                }
            }

            if (!door || !handles || !load || !open || !passed)
            {
                throw new InvalidOperationException("Incomplete loading or bypass sequence");
            }
        }

        IEnumerator CaptureStreetLife()
        {
            sim.StartRecorded(Route.Free, TrafficDensity.Busy, 2, 688);
            yield return CaptureRoad("seolleung", new Vector2(7.8f, 2317.38f), 1.5f, .9f, 1);
            yield return CaptureRoad("bikes", new Vector2(20, 2364.75f), 1.65f, 43, 7);
            yield return CaptureRoad("jinheung", new Vector2(-12.44f, -265), 2.41f, 188, 4);
            yield return CaptureRoad("nonhyeon", new Vector2(54, 869.86f), 1.53f, 82, -1);

            var median = ground.Transit.Stop(22009);
            var eye = median.SignPost - median.Forward * 2.75f - median.Right * .44f;

            yield return CaptureRoad("median", eye, 1.87f, 98, -14);
            yield return CaptureRoad("taxi-post", new Vector2(-408.33f, 18.69f), 1.74f, -116, -1);
            yield return CaptureRoad("taxi-rank", new Vector2(12.6f, 268.1f), 1.81f, 41, 2);
            yield return CaptureRoad("rank-approach", new Vector2(12.28f, 1905), 1.52f, 12, 1);
            yield return CaptureRoad("station-refuge", new Vector2(-29.7f, 2082), 7.2f, 73, 12);
            yield return CaptureRoad("hanti", new Vector2(962.6f, 2056.5f), 1.69f, 207, -9);
            yield return CaptureRoad("department", new Vector2(986.4f, 2099), 2.85f, -97, -17);
            yield return CaptureRoad("park", new Vector2(-468, 1877), 1.51f, 39, -5);
            yield return CaptureRoad("park-gate", new Vector2(-287, 2031), 1.61f, -88, -4);
            yield return CaptureRoad("park-trail", new Vector2(-658.4f, 2086), 1.78f, 14, -1);
            yield return CaptureRoad("west-exit", new Vector2(-18.63f, 2119), 1.45f, 203, -12);
            yield return CaptureRoad("bongeunsa", new Vector2(-753, 1629), 1.49f, -2, 1);
            yield return CaptureRoad("dogok", new Vector2(1002, 990), 1.45f, -2, 1);
            yield return CaptureRoad("d42-start", new Vector2(9, 2317.38f), 2.85f, 180, 7);
            yield return CaptureRoad("station", new Vector2(-6.1f, 2120), 1.48f, 181, 3);
            yield return CaptureRoad("posco", new Vector2(7.8f, 2611), 1.58f, -1, -3);
            yield return CaptureRoad("centerfield", new Vector2(8.2f, 1245), 1.55f, 6, -3);
            yield return CaptureRoad("yeoksam", new Vector2(8, 699), 1.58f, 2.5f, -4);

            yield return CaptureRoad("posco-towers", new Vector2(-8, 2798), 2.38f, 150, -23);
            yield return CaptureRoad("centerfield-towers", new Vector2(12, 1489), 3.3f, 213, -22);
            yield return CaptureRoad("finance-tower", new Vector2(-37, 1024), 3.1f, 151, -21);
            yield return CaptureRoad("posco-crossing", new Vector2(7, 2820), 44, 178, 32);

            yield return CaptureRoad("seoun-rise", new Vector2(-227.34f, -327.11f), 1.36f, 89, 5);
            yield return CaptureRoad("seoun-paint", new Vector2(-266.2f, -328.04f), 1.8f, 91, 8);
            yield return CaptureRoad("alley-rise", new Vector2(800.1f, -170.1f), 1.51f, 86, 3);
            yield return CaptureRoad("yeoksam-lanes", new Vector2(11.2f, 814.2f), 16, 0, 32);
            yield return CaptureRoad("yeoksam-pocket", new Vector2(6.5f, 766.4f), 3.5f, -4, 7);
            yield return CaptureRoad("paint", new Vector2(8.3f, 1231.6f), 4.1f, 1, 12);
            yield return CaptureRoad("school", new Vector2(481.1f, 1668), 3, 2, 10);

            yield return CapturePlatoon();
            yield return CaptureCouriers();
            yield return CaptureStationAccess();
            yield return CaptureDeliveries();

            sim.StartRecorded(Route.Free, TrafficDensity.Light, 3, 700);
            yield return CaptureRoad("alley", sim.User.Position, 1.35f, -89, 3);

            var local = sim.Traffic.Cars.Find(c =>
                c.lane.block != null && c.visible && c.kind != BodyKind.Scooter
            );

            if (local == null)
            {
                throw new InvalidOperationException("Missing neighbourhood traffic");
            }

            Vector2 street = local.lane.At(local.travel - 11);
            float bearing = Plan.Heading(local.pos - street) * Mathf.Rad2Deg;

            yield return CaptureRoad("backstreet", street, 1.78f, bearing, 2);

            sim.StartRecorded(Route.East, TrafficDensity.Normal, 0, 0);

            var stand = sim.Traffic.Stops[0];
            var taxi = stand.Driver;
            var waiting = new Controls { brake = 1 };
            bool open = false;
            bool seated = false;
            bool left = false;

            for (int i = 0; i < 32 * 120 && !sim.Done; i++)
            {
                sim.Step(waiting, 900);

                if (!open && stand.Driver == taxi && stand.Held && sim.Clock - stand.Arrival > 1.68f)
                {
                    live.Capture(sim);

                    if (stand.Door < .95f || live.Passengers.Count == 0 || taxi.speed > .25f)
                    {
                        throw new InvalidOperationException("Unexpected taxi door or passenger pose");
                    }

                    open = true;
                    Debug.Log($"Seoul Drive taxi boarding at {sim.Duration:F2}s {taxi.pos} curb {stand.Shift:F2}m");

                    float angle = Plan.Heading(taxi.direction) * Mathf.Rad2Deg;
                    var front = taxi.pos + taxi.direction * 5.92f + taxi.lane.right * 1.84f;

                    yield return CaptureRoad("taxi-meter", front, 1.51f, angle + 198, 7);
                    yield return CaptureRoad("boarding", taxi.pos + new Vector2(4.75f, -3.6f), 1.56f, -47, 7);
                    yield return CaptureRoad("pickup", taxi.pos + new Vector2(-2.2f, -7.75f), 2.14f, 17, 8);
                }

                if (open && !seated && sim.Clock - stand.Arrival > 2.43f)
                {
                    seated = true;

                    yield return CaptureRoad("taxi-entry", taxi.pos + new Vector2(4.75f, -3.6f), 1.56f, -47, 7);
                }

                if (open && stand.Leaving && taxi.speed > .7f)
                {
                    left = true;

                    if (stand.Door > .01f || taxi.indicator != -1)
                    {
                        throw new InvalidOperationException("Taxi drove off with the door open or without a signal");
                    }

                    Debug.Log($"Seoul Drive taxi departing at {sim.Duration:F2}s");
                    break;
                }

                if (i % 180 == 0)
                {
                    yield return null;
                }
            }

            if (!open || !seated || !left)
            {
                throw new InvalidOperationException("Missing taxi boarding or re-entry");
            }

            yield return CaptureBusStop();
            yield return CaptureDropoff();
        }

        IEnumerator CaptureDropoff()
        {
            sim.StartRecorded(Route.East, TrafficDensity.Busy, 0, 0);

            var waiting = new Controls { brake = 1 };

            for (int tick = 0; tick < 54 * 120 && !sim.Done; tick++)
            {
                sim.Step(waiting, 900);

                if (tick % 12 != 0)
                {
                    continue;
                }

                foreach (var stop in sim.Traffic.Stops)
                {
                    if (stop.Service != StreetActivity.TaxiDropoff || !stop.Held || stop.Door < .98f ||
                        sim.Clock - stop.Arrival < 2.39f || sim.Clock - stop.Arrival > 2.68f)
                    {
                        continue;
                    }

                    var car = stop.Driver;
                    var observer = car.pos + car.lane.right * 4.75f - car.direction * 4;
                    float yaw = Plan.Heading(car.direction) * Mathf.Rad2Deg;

                    live.Capture(sim, observer);

                    if (!live.Passengers.Exists(rider => rider.alighting && rider.approaching > .25f))
                    {
                        throw new InvalidOperationException("Missing taxi drop-off passenger");
                    }

                    yield return CaptureRoad("dropoff", observer, 1.71f, yaw - 46, 6);

                    for (int i = 0; i < 415; i++)
                    {
                        sim.Step(waiting, 900);
                    }

                    yield return CaptureRoad("walk-away", observer, 1.71f, yaw - 58, 6);
                    yield break;
                }

                if (tick % 180 == 0)
                {
                    yield return null;
                }
            }

            throw new InvalidOperationException("Expected a passenger getting out of a taxi");
        }

        IEnumerator CaptureCouriers()
        {
            var waiting = new Controls { brake = 1 };
            bool stationary = false;
            bool moving = false;

            for (int step = 0; step < 25 * 120 && !sim.Done; step++)
            {
                if (step % 48 == 0)
                {
                    foreach (var car in sim.Traffic.Cars)
                    {
                        if (!car.visible || car.kind != BodyKind.Scooter || !car.lane.main ||
                            car.Bending || car.pos.y < 80 || car.pos.y > 2740)
                        {
                            continue;
                        }

                        bool parked = car.speed < .04f && car.braking;

                        if (parked ? stationary : moving || car.speed < 4)
                        {
                            continue;
                        }

                        var back = car.direction * (parked ? 1.15f : 3.91f);
                        var eye = car.pos - back - Plan.Right(car.direction) * 2.16f;
                        float height = parked ? .98f : 1.41f;

                        if (SceneCameraHeight(eye, height) > height)
                        {
                            continue;
                        }

                        var frame = new TrafficPose(car, sim.Clock);

                        if (frame.entry != (parked ? 255 : 0))
                        {
                            throw new InvalidOperationException("Courier foot support in recorded frame");
                        }

                        float yaw = Plan.Heading(car.pos - eye) * Mathf.Rad2Deg;
                        string label = parked ? "courier-stop" : "courier-cruise";

                        yield return CaptureRoad(label, eye, height, yaw, parked ? 3 : 7);

                        stationary |= parked;
                        moving |= !parked;

                        if (stationary && moving)
                        {
                            yield break;
                        }
                    }

                    yield return null;
                }

                sim.Step(waiting, 900);
            }

            throw new InvalidOperationException($"Expected both courier states, stopped {stationary}, moving {moving}");
        }

        IEnumerator CapturePlatoon()
        {
            var waiting = new Controls { brake = 1 };
            var eye = new Vector2(8.3f, 2317.38f);

            for (int step = 0; step < 108 * 120 && !sim.Done; step++)
            {
                sim.Step(waiting, 900);

                if (step % 60 != 0)
                {
                    continue;
                }

                int count = 0;

                foreach (var car in sim.Traffic.Cars)
                {
                    bool east = car.lane.main && car.direction.y > .94f;
                    float range = eye.y - car.pos.y;

                    if (car.visible && east && range > 3 && range < 105)
                    {
                        count++;
                    }
                }

                if (count >= 10)
                {
                    Debug.Log($"Seoul Drive D42 platoon {count} eastbound, elapsed {sim.Duration:F1}s");

                    break;
                }

                yield return null;
            }

            yield return CaptureRoad("d42", eye, 2.85f, 180, 7);
        }

        IEnumerator CaptureBusStop()
        {
            // Boarding and the taxi's departure can overlap. Replay the
            // same start instead of skipping buses while photographing
            // an unrelated taxi on the other side of the district.
            sim.StartRecorded(Route.East, TrafficDensity.Normal, 0, 0);

            var waiting = new Controls { brake = 1 };

            for (int step = 0; step < 180 * 120 && !sim.Done; step++)
            {
                sim.Step(waiting, 900);

                if (step % 24 != 0)
                {
                    continue;
                }

                foreach (var car in sim.Traffic.Cars)
                {
                    var service = car.transit;

                    if (!car.Boarding || service.Board < 8 || service.Alight < 2 ||
                        sim.Clock - service.Arrival < 1.83f || sim.Clock - service.Arrival > 2.1f)
                    {
                        continue;
                    }

                    live.Capture(sim, car.pos);
                    var station = service.Current.station;

                    if (!live.Buses.Exists(b => b.station == station && b.elapsed > 0) ||
                        !live.Cars.Exists(p => p.slot == car.slot && p.entry == 255 && p.exit == 255))
                    {
                        throw new InvalidOperationException("Bus service missing from the captured frame");
                    }

                    Vector2 forward = car.direction;
                    Vector2 right = Plan.Right(forward);
                    float yaw = Plan.Heading(forward) * Mathf.Rad2Deg;

                    Debug.Log($"Seoul Drive bus {station.id} boarding {service.Board} alighting {service.Alight} " +
                        $"dwell {service.Dwell:F1}s at {car.pos}");

                    yield return CaptureRoad("bus-stop", car.pos + right * 5.83f + forward * 9.1f,
                        1.74f, yaw - 144, 4);
                    yield return CaptureRoad("bus-entry", car.pos + right * 3.89f + forward * 2.15f,
                        1.58f, yaw - 57, 8);
                    yield return CaptureRoad("bus-queue", car.pos + right * 2.73f - forward * 4.82f,
                        1.72f, yaw - 8, 4);
                    yield return CaptureRoad("bus-front", car.pos - right * 4.81f + forward * 11.7f,
                        1.74f, yaw + 152, 2);
                    yield break;
                }

                if (step % 168 == 0)
                {
                    yield return null;
                }
            }

            throw new InvalidOperationException("Expected a busy stop with both doors open");
        }
    }
}
