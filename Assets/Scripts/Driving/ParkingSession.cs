using UnityEngine;

namespace SeoulDrive
{
    // Occupancy is fixed for one departure. Neither revisiting a street nor
    // reviewing a frame can re-roll a bay or advance a traffic RNG.
    internal sealed class ParkingSession
    {
        internal readonly ParkingSpaces Map;

        readonly uint seed;
        readonly TrafficDensity density;

        internal ParkingSession(ParkingSpaces map, TrafficDensity density, int seed)
        {
            Map = map;
            this.density = density;
            this.seed = (uint)seed;
        }

        static uint Mix(uint value)
        {
            unchecked
            {
                value = (value ^ (value >> 16)) * 0x7feb352du;
                value = (value ^ (value >> 15)) * 0x846ca68bu;

                return value ^ (value >> 16);
            }
        }

        internal bool Occupied(ParkingSpace bay, out TrafficPose pose)
        {
            pose = default;

            if (bay.reserved)
            {
                return false;
            }

            // Leave one ordinary bay free in each paid lot for practice.
            if (bay.lot != 0 && bay.ordinal == Mix(seed ^ (uint)bay.lot) % bay.count)
            {
                return false;
            }

            // Assumed occupancy, not a live parking feed. Residential
            // streets can still have cars alongside them before rush hour.
            int chance = density switch
            {
                TrafficDensity.Light => bay.lot == 0 ? 58 : 41,
                TrafficDensity.Normal => 68,
                _ => 88,
            };
            uint value = Mix(seed ^ (uint)bay.slot);

            if (value % 100 >= chance)
            {
                return false;
            }

            uint appearance = Mix(value);
            float bias = (.5f - (appearance & 255) / 255f) * .53f;
            float inset = ((appearance >> 8) & 255) / 255f * .105f - .042f;
            float angle = (((appearance >> 16) & 255) / 255f - .5f) * .026f;
            var position = bay.Point + bay.Axis * bias + bay.Outward * inset;
            var heading = (bay.Axis + bay.Outward * angle).normalized;
            var kind = (appearance >> 24) < 98 ? BodyKind.Suv : BodyKind.Sedan;
            var color = (byte)((value >> 11) % 14);

            pose = new TrafficPose(bay.slot, kind, color, position, heading);

            return true;
        }

        internal int Available(ParkingLot lot, Vehicle driver, out ParkingSpace choice)
        {
            var bays = lot.row;
            float best = float.NegativeInfinity;
            int count = 0;

            choice = null;

            for (int i = 0; i < bays.Length; i++)
            {
                var bay = bays[i];

                if (bay.reserved || Occupied(bay, out _))
                {
                    continue;
                }

                count++;

                // Prefer extra space at either end for the reversing arc.
                // Do not rely on a reserved bay or an open driveway.
                float score = bay.length;

                if (!bay.first && !bays[i - 1].reserved && !Occupied(bays[i - 1], out _))
                {
                    score += 2;
                }

                if (!bay.last && !bays[i + 1].reserved && !Occupied(bays[i + 1], out _))
                {
                    score += 2;
                }

                var offset = bay.Point - driver.Position;

                if (offset.sqrMagnitude < 120 * 120 && Mathf.Abs(Plan.Cross(offset, bay.Axis)) < 10)
                {
                    bool ahead = Vector2.Dot(offset, bay.Axis) > 5;

                    if (ahead && Vector2.Dot(bay.Axis, driver.Forward) > .82f)
                    {
                        score += 8;
                    }
                    else if (offset.sqrMagnitude < 8 * 8)
                    {
                        score -= 12;
                    }
                }

                if (score > best)
                {
                    best = score;
                    choice = bay;
                }
            }

            return count;
        }

        internal bool Contact(Vehicle car)
        {
            foreach (var space in Map.Near(car.Position))
            {
                if ((space.Point - car.Position).sqrMagnitude > 36 || !Occupied(space, out var other))
                {
                    continue;
                }

                float halfLength = other.kind == BodyKind.Suv ? 2.38f : 2.34f;

                if (TrafficCar.Overlaps(car, other.position, other.forward, halfLength, .93f))
                {
                    return true;
                }
            }

            return false;
        }

        internal ParkingSpace InSpace(Vehicle car)
        {
            foreach (var space in Map.Near(car.Position))
            {
                if (space.Contains(car) && !Occupied(space, out _))
                {
                    return space;
                }
            }

            return null;
        }
    }
}
