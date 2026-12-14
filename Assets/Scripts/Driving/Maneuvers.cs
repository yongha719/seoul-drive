using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class TrafficCar
    {
        public TrafficPath destination;
        public float speedCap;
        public float targetAcceleration;
        public bool emergencyBrake;
        public bool stopped;
        public int indicator;
        public float cooldown;
        public bool assigned;
        public float Progress => Mathf.Clamp01(elapsed / Mathf.Max(.01f, duration));
        float duration, elapsed;
        bool abort;

        public void Restore()
        {
            lane = initial;
            destination = null;
            planned = null;
            committed = null;
            yieldAt = null;
            turn = null;
            speedCap = float.PositiveInfinity;
            emergencyBrake = false;
            stopped = false;
            targetAcceleration = 0;
            releaseTime = 0;
            curvature = 0;
            rolling = 0;
            indicator = 0;
            cooldown = 0;
            assigned = false;
            elapsed = 0;
            abort = false;

            ResetStops();
        }

        public void Merge(TrafficPath next, float signalLead, float seconds)
        {
            destination = next;
            duration = seconds;
            elapsed = -signalLead;
            abort = false;
            indicator = Vector2.Dot(next.At(travel) - pos, lane.right) > 0 ? 1 : -1;
        }

        public void CancelMerge()
        {
            abort = true;
        }

        public void AdvanceManeuver(float dt)
        {
            cooldown = Mathf.Max(0, cooldown - dt);

            if (destination == null)
            {
                return;
            }

            if (abort)
            {
                elapsed -= dt;

                if (elapsed > 0)
                {
                    return;
                }
            }
            else
            {
                elapsed += dt * Mathf.Clamp(speed / 4, .18f, 1);

                if (elapsed < duration)
                {
                    return;
                }

                lane = destination;
            }

            indicator = 0;
            destination = null;
            cooldown = 14;
            elapsed = 0;
        }

        void ApplyLaneChange()
        {
            if (destination == null || elapsed < 0)
            {
                return;
            }

            // Quintic blend gives zero lateral speed and acceleration at both ends.
            float t = Progress;
            float mix = t * t * t * (10 - 15 * t + 6 * t * t);
            float rate = 30 * t * t * (1 - t) * (1 - t) / duration;
            Vector2 target = destination.At(travel);
            Vector2 shift = (target - pos) * rate * (abort ? -1 : 1);
            Vector2 travelDirection = Vector2.Lerp(direction, destination.Direction(travel), mix);

            pos = Vector2.Lerp(pos, target, mix);
            direction = (travelDirection * Mathf.Max(4, speed) + shift).normalized;
        }
    }

    public sealed partial class Traffic
    {
        public readonly Encounter Hazard = new Encounter();
        public FootTraffic Walkers { get; set; }
        int driverIndex;

        public TrafficPath EastLane(int index)
        {
            return Paths[index * 2];
        }

        public bool NearJunction(Vector2 pos)
        {
            return network.Closest(pos, 47) != null;
        }

        public bool CanCrossAt(TrafficCar car, TrafficPath next)
        {
            return ground.Lines.Crossed(car.pos, next.At(car.travel), out var stripe) &&
                !stripe.solid && stripe.kind == 6;
        }

        public bool SpaceFor(
            TrafficCar driver, TrafficPath next, Vehicle user,
            float front, float rear, out bool userBlocks)
        {
            userBlocks = false;
            var axis = next.axis;
            var location = next.At(driver.travel);
            var delta = user.Position - location;

            if (Mathf.Abs(Vector2.Dot(next.right, delta)) < 2.4f)
            {
                float along = Vector2.Dot(axis, delta);
                float approach = Vector2.Dot(axis, user.Forward * user.Speed) - driver.speed;
                float predicted = along + approach * 1.6f;
                float clearance = rear + Vehicle.HalfLength + driver.halfLength;

                if (along < front + 5 && along > -clearance ||
                    along < 0 && predicted > -3.3f - Vehicle.HalfLength - driver.halfLength ||
                    along > 0 && predicted < 4 + Vehicle.HalfLength + driver.halfLength)
                {
                    userBlocks = true;

                    return false;
                }
            }

            foreach (var other in Cars)
            {
                if (!other.visible || other == driver || other.lane != next && other.destination != next)
                {
                    continue;
                }

                float distance = Vector2.Dot(other.pos - location, axis);
                float length = driver.halfLength + other.halfLength;
                float change = (other.speed - driver.speed) * 1.85f;

                if (distance >= 0 && distance + Mathf.Min(0, change) < front + length ||
                    distance < 0 && -distance - Mathf.Max(0, change) < rear + length)
                {
                    return false;
                }
            }

            return true;
        }

        void ConsiderLaneChange(Vehicle user)
        {
            foreach (var car in Cars)
            {
                if (car.destination == null || car.Progress > .35f)
                {
                    continue;
                }

                if (!SpaceFor(car, car.destination, user, 3.6f, 2.7f, out _))
                {
                    car.CancelMerge();
                }
            }

            for (int i = 0; i < 6; i++)
            {
                var car = Cars[driverIndex++ % Cars.Count];

                if (!car.visible || car.assigned || car.destination != null || car.turn != null || !car.lane.main ||
                    car.cooldown > 0 || car.kind == BodyKind.Bus || car.speed < 5 ||
                    car.travel < 50 || car.travel > car.lane.length - 80)
                {
                    continue;
                }

                float distance = (car.pos - user.Position).magnitude;

                if (distance > 190 || network.Closest(car.pos, 57) != null ||
                    car.pos.y < 120 || car.pos.y > 2640)
                {
                    continue;
                }

                var nextGate = car.lane.NextGate(car.pos);

                if (nextGate != null && nextGate.Distance(car.pos) < 91)
                {
                    continue;
                }

                bool impatient = car.speed < .82f * car.cruise;

                if (random.NextDouble() > (impatient ? .40 : .11))
                {
                    continue;
                }

                int current = Paths.IndexOf(car.lane);
                int target = current + (random.Next(2) == 0 ? -2 : 2);

                if (target < 0 || target >= 8)
                {
                    continue;
                }

                var next = Paths[target];

                if (!CanCrossAt(car, next))
                {
                    continue;
                }

                if (SpaceFor(car, next, user, 10, 8, out _))
                {
                    car.Merge(next, 1.25f, 3.35f);

                    break;
                }
            }
        }

        void ConsiderObstructions(TrafficCar car, ref float gap, ref float leader)
        {
            if (Walkers != null && network.Closest(car.pos, 80) != null)
            {
                foreach (var person in Walkers.Nearby)
                {
                    ConsiderFootTraffic(car, person.Position, person.Moving, ref gap, ref leader);
                }
            }

            if (Hazard.PedestrianVisible)
            {
                ConsiderFootTraffic(car, Hazard.Person, true, ref gap, ref leader);
            }

            if (network.Closest(car.pos, 61) == null)
            {
                return;
            }

            // A driver who still occupies the box must clear before the next stream enters.
            foreach (var other in Cars)
            {
                if (!other.visible || other.lane == car.lane ||
                    Mathf.Abs(Vector2.Dot(other.Axis, car.Axis)) > .45f)
                {
                    continue;
                }

                Vector2 relative = other.pos - car.pos;
                float across = Vector2.Dot(relative, other.Axis);
                float ahead = Vector2.Dot(relative, car.Axis) - car.halfLength - other.halfWidth;

                if (ahead < 0 || ahead > 38 || ahead >= gap)
                {
                    continue;
                }

                float toCenter = ahead + car.halfLength + other.halfWidth;

                if (CrossesFirst(car, ahead, toCenter, across, other.speed, other.halfLength))
                {
                    gap = ahead;
                    leader = 0;
                }
            }
        }

        // A vehicle delayed inside the junction can move again after our light goes green.
        // Yield to the closer front, before the other vehicle actually covers this lane.
        static bool CrossesFirst(
            TrafficCar car, float ahead, float toCenter, float across,
            float otherSpeed, float halfLength)
        {
            float clearance = halfLength + car.halfWidth + 1;
            float eta = Mathf.Min(2.1f, ahead / Mathf.Max(3, car.speed));
            float projected = across + otherSpeed * eta;
            bool alreadyThere = Mathf.Abs(across) < clearance && projected < clearance + .25f;
            bool crossingFirst = across < -clearance && -across < toCenter &&
                otherSpeed > .18f && projected > -clearance - .85f && projected < clearance;

            return alreadyThere || crossingFirst;
        }

        static void ConsiderFootTraffic(
            TrafficCar car, Vector2 person, bool moving, ref float gap, ref float leader)
        {
            Vector2 relative = person - car.pos;
            float ahead = Vector2.Dot(relative, car.Axis) - car.halfLength - .48f;
            float lateral = Mathf.Abs(Plan.Cross(relative, car.Axis));

            if (ahead <= 0 || ahead >= gap || lateral > 6)
            {
                return;
            }

            // Check the actual lane at the crosswalk. A straight ray from the stop line
            // can intersect the opposite pavement on a curved or staggered approach.
            if (!car.Bending && car.destination == null)
            {
                float station = car.lane.Along(person);
                Vector2 center = car.lane.At(station);

                lateral = Mathf.Abs(Vector2.Dot(person - center, car.lane.right));
            }

            float margin = moving ? 1.27f : .79f;

            if (lateral < car.halfWidth + margin)
            {
                gap = ahead;
                leader = 0;
            }
        }
    }
}
