using UnityEngine;

namespace SeoulDrive
{
    internal enum DeliveryStage : byte
    {
        Driving,
        PullingIn,
        Unloading,
        Joining,
    }

    // A visit belongs to one lane. The same person who drove the van into
    // the neighbourhood leaves it, without adding a new traffic participant.
    internal sealed class DeliveryStop
    {
        internal readonly TrafficCar van;
        readonly BlockLine line;
        readonly LoadingBay bay;

        internal DeliveryStage Stage { get; private set; }
        internal float Next { get; private set; }
        internal float Arrival { get; private set; }
        internal float Ready { get; private set; }
        internal bool Active => Stage != DeliveryStage.Driving;

        internal DeliveryStop(TrafficCar driver)
        {
            van = driver;
            line = driver.lane.block;
            bay = line.stop;

            Reset();
        }

        internal static bool Assigned(TrafficPath lane, int seed, TrafficDensity density)
        {
            var site = lane.block.stop;

            if (!site.Present)
            {
                return false;
            }

            // A scenario mix. The municipal data only indicate that this
            // stretch sees repeated stops, not who was there or how often.
            float share = density switch
            {
                TrafficDensity.Light => .24f,
                TrafficDensity.Normal => .76f,
                _ => .63f,
            };
            var choices = new DriverChoices(seed ^ 0x21fa71, lane, 0);

            return choices.FleetSample < share * site.weight;
        }

        internal void Reset()
        {
            Stage = DeliveryStage.Driving;
            Arrival = 0;
            Ready = 0;
            Next = float.NegativeInfinity;
        }

        // Keep station numbers and scalar state in a released street. Do not
        // retain the road mesh, drivers, neighbourhood, or a spatial index.
        internal struct SuspendedVisit
        {
            DriverChoices choices;
            DeliveryStage stage;
            uint passing;
            float arrival;
            float ready;
            float next;
            float leaves;

            internal SuspendedVisit(DeliveryStop visit, TrafficCar[] cars, float now)
            {
                choices = visit.van.decisions;
                stage = visit.Stage;
                passing = 0;
                arrival = visit.Arrival;
                ready = visit.Ready;
                next = visit.Next;
                leaves = now;

                if (stage == DeliveryStage.PullingIn)
                {
                    float distance = -visit.bay.Relative(visit.van.travel, visit.line.metres);
                    var estimate = choices;

                    arrival = now + Mathf.Max(0, distance) / 3.6f + 1;
                    ready = arrival + Dwell(ref estimate);
                }

                if (stage != DeliveryStage.Driving)
                {
                    leaves = Mathf.Max(now, ready) + 8;
                }

                for (int i = 1; i < cars.Length; i++)
                {
                    if (cars[i].passingVan)
                    {
                        passing |= 1u << i;
                    }
                }
            }

            internal float Progress(BlockLine line, float[] stations, float since, float now)
            {
                // During a visit keep the relative station of the queue.
                // The service clock runs even when its driver is unloaded.
                if (stage == DeliveryStage.Driving)
                {
                    return (now - since) * line.Pace;
                }

                if (now >= leaves)
                {
                    if (stage == DeliveryStage.PullingIn)
                    {
                        ready = arrival + Dwell(ref choices);
                    }

                    stage = DeliveryStage.Driving;
                    next = leaves - 8 + Interval(ref choices);
                    Unstack(stations, line.metres);

                    return line.stop.station - stations[0] + 15 + (now - leaves) * line.Pace;
                }

                if (stage == DeliveryStage.PullingIn && now >= arrival && FreeBay(stations, line))
                {
                    stage = DeliveryStage.Unloading;
                    stations[0] = line.stop.station;
                    ready = arrival + Dwell(ref choices);
                }

                return 0;
            }

            static bool FreeBay(float[] stations, BlockLine line)
            {
                float remaining = -line.stop.Relative(stations[0], line.metres);

                for (int i = 1; i < stations.Length; i++)
                {
                    float ahead = Mathf.Repeat(stations[i] - stations[0], line.metres);

                    if (ahead < remaining + 8)
                    {
                        return false;
                    }
                }

                return true;
            }

            void Unstack(float[] stations, float length)
            {
                // Passing cars can be exactly alongside the van. Order the
                // group with committed overtakers in front, then open safe
                // gaps in both directions, including across the loop seam.
                const float spacing = 8.5f;
                float origin = stations[0];
                float previous = 0;
                uint sorted = 1;

                for (int rank = 1; rank < stations.Length; rank++)
                {
                    int first = 0;
                    float nearest = length;

                    for (int i = 1; i < stations.Length; i++)
                    {
                        if ((sorted & (1u << i)) != 0)
                        {
                            continue;
                        }

                        float offset = Mathf.Repeat(stations[i] - origin, length);

                        if ((passing & (1u << i)) != 0 && offset > length * .5f)
                        {
                            offset -= length;
                        }

                        if (offset < nearest)
                        {
                            nearest = offset;
                            first = i;
                        }
                    }

                    float last = length - (stations.Length - rank) * spacing;

                    previous = Mathf.Clamp(nearest, previous + spacing, last);
                    sorted |= 1u << first;
                    stations[first] = origin + previous;
                }

                passing = 0;
            }

            internal void Resume(TrafficCar car, int index)
            {
                if (index == 0)
                {
                    var visit = car.lane.delivery;

                    car.decisions = choices;
                    visit.Stage = stage;
                    visit.Next = next;
                    visit.Arrival = arrival;
                    visit.Ready = ready;
                }

                if (stage == DeliveryStage.Driving)
                {
                    return;
                }

                car.passingVan = (passing & (1u << index)) != 0;
                car.Locate(car.travel);

                if (index == 0)
                {
                    car.speed = 0;
                    car.indicator = stage == DeliveryStage.Unloading ? 2 : stage == DeliveryStage.Joining ? -1 : 1;
                }
            }
        }

        static float Dwell(ref DriverChoices random) => 63 + 51 * random.Visit();

        static float Interval(ref DriverChoices random) => 105 + 156 * random.Visit();

        // Positive on the way to the rear and negative on the way back to
        // the cab. The middle repeats a whole number of sorting cycles.
        // A pose contains everything the replay needs, including the clock.
        internal float LoadingTime(float time)
        {
            const float approach = 9;
            float elapsed = time - Arrival;
            float remains = Ready - time;

            if (elapsed < approach)
            {
                return Mathf.Max(0, elapsed);
            }

            if (remains <= approach)
            {
                return -Mathf.Max(0, remains);
            }

            float interval = Ready - Arrival - 2 * approach;
            int cycles = Mathf.Max(1, Mathf.RoundToInt(interval / 15));
            float phase = (elapsed - approach) * cycles / interval;

            return approach + 15 * Mathf.Repeat(phase, 1);
        }

        internal bool Apart(TrafficCar first, TrafficCar second)
        {
            return first == van && second.passingVan || second == van && first.passingVan;
        }

        internal void Pose(TrafficCar car, float at, ref Vector2 position, ref Vector2 axis)
        {
            if (!car.passingVan && (car != van || !Active))
            {
                return;
            }

            float distance = bay.Relative(at, line.metres);

            if (Mathf.Abs(distance) < 19.5f)
            {
                bay.Sample(line, distance, car.passingVan, out position, out axis);
            }
        }

        internal float Observe(TrafficCar car, Vehicle user, float time, ref float limit)
        {
            float station = bay.Relative(car.travel, line.metres);

            if (car == van)
            {
                return Serve(station, user, time, ref limit);
            }

            if (car.passingVan)
            {
                if (station > 20)
                {
                    car.passingVan = false;
                }
                else
                {
                    Bypass(car, station, ref limit);
                }

                return float.PositiveInfinity;
            }

            // Commit before the start of the lateral transition. A driver
            // who followed the van too closely must queue behind it.
            if (station < -43 || station > -19.55f ||
                Stage == DeliveryStage.Driving || Stage == DeliveryStage.Joining)
            {
                return float.PositiveInfinity;
            }

            // On a later lap there can be traffic *ahead* of the arriving
            // van. Holding that driver at the bypass entry would also
            // prevent the van behind it from ever reaching the bay.
            if (Stage == DeliveryStage.PullingIn && station >= bay.Relative(van.travel, line.metres))
            {
                return float.PositiveInfinity;
            }

            if (Stage == DeliveryStage.Unloading && Ready - time > 10 &&
                station >= -32 && !Occupied(user, true))
            {
                car.passingVan = true;
                Bypass(car, station, ref limit);

                return float.PositiveInfinity;
            }

            // Keep space to pull out after the opposing stream has passed.
            // A departing van goes first, then the rest of the queue.
            return -station - 20.4f;
        }

        static void Bypass(TrafficCar car, float station, ref float limit)
        {
            float pace = 3.73f + .71f * (1 - car.patience);
            float approach = Mathf.Max(0, -station - 18);

            car.indicator = station < -8 ? -1 : station > 1 && station < 17 ? 1 : 0;
            limit = Mathf.Min(limit, Mathf.Sqrt(pace * pace + 2.9f * approach));
        }

        float Serve(float station, Vehicle user, float time, ref float limit)
        {
            if (Stage == DeliveryStage.Driving)
            {
                if (station < -37 || station > -21 || time < Next)
                {
                    return float.PositiveInfinity;
                }

                Stage = DeliveryStage.PullingIn;
            }

            if (Stage == DeliveryStage.PullingIn)
            {
                van.indicator = 1;
                limit = Mathf.Min(limit, Mathf.Max(1.4f, Mathf.Sqrt(Mathf.Max(0, -2.3f * station))));

                if (station < -.78f || van.speed > .31f)
                {
                    return -station;
                }

                Arrival = time;
                Ready = time + Dwell(ref van.decisions);
                Stage = DeliveryStage.Unloading;
            }

            if (Stage == DeliveryStage.Unloading)
            {
                van.indicator = time < Ready - 2.5f ? 2 : -1;

                if (time < Ready || Passing() || Occupied(user, false))
                {
                    return 0;
                }

                Stage = DeliveryStage.Joining;
            }

            van.indicator = -1;
            limit = Mathf.Min(limit, 3.63f);

            if (station > 15)
            {
                van.indicator = 0;
                Stage = DeliveryStage.Driving;
                Next = time + Interval(ref van.decisions);
            }

            return float.PositiveInfinity;
        }

        bool Passing()
        {
            foreach (var other in van.neighbors)
            {
                if (other.visible && other.lane == van.lane && other.passingVan)
                {
                    return true;
                }
            }

            return false;
        }

        bool Occupied(Vehicle user, bool overtaking)
        {
            if ((van.pos - user.Position).sqrMagnitude > 150 * 150)
            {
                return false;
            }

            Vector2 axis = line.Direction(bay.station);
            Vector2 origin = line.At(bay.station);
            Vector2 delta = user.Position - origin;
            float along = Vector2.Dot(delta, axis);
            float side = Vector2.Dot(Plan.Right(axis), delta);
            float heading = Vector2.Dot(user.Forward, axis);
            float speed = heading * user.Speed;
            float near = overtaking ? -23 : -4.8f;
            float far = overtaking ? 19 : 9;
            float clearance = overtaking ? 8.1f : 3.55f;
            float target = overtaking ? bay.inset - 2.8f : bay.inset * .4f;
            float tolerance = Mathf.Abs(heading) > .76f ? 2.42f : 3.5f;

            if (Mathf.Abs(side - target) > tolerance)
            {
                return false;
            }

            if (along < near - Vehicle.HalfLength)
            {
                // A car following in the queue is allowed to wait. A moving
                // car drawing alongside the queue still has priority.
                return speed > .8f && side < -.66f && along + speed * clearance > near;
            }

            if (along > far + Vehicle.HalfLength)
            {
                return speed < -.2f && along + speed * clearance < far;
            }

            return true;
        }
    }

    public sealed partial class TrafficPath
    {
        internal DeliveryStop delivery;
    }

    public sealed partial class TrafficCar
    {
        internal bool passingVan;
        internal bool Delivers => lane.delivery?.van == this;
    }
}
