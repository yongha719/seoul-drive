using UnityEngine;

namespace SeoulDrive
{
    // Geometric estimate at three points on the bumper. Use the same oriented
    // rectangles as the traffic contacts, including perpendicular vehicles.
    internal struct RearClearance
    {
        const float Reach = 1.46f;

        internal float Left;
        internal float Middle;
        internal float Right;

        internal static RearClearance Empty => new RearClearance
        {
            Left = float.PositiveInfinity,
            Middle = float.PositiveInfinity,
            Right = float.PositiveInfinity,
        };

        internal float Nearest => Mathf.Min(Left, Mathf.Min(Middle, Right));
        internal int SoundLevel => Level(Nearest);
        internal int Pattern => Level(Left) | (Level(Middle) << 3) | (Level(Right) << 6);

        internal static int Level(float distance)
        {
            if (distance > Reach)
            {
                return 0;
            }

            if (distance > .96f)
            {
                return 1;
            }

            if (distance > .58f)
            {
                return 2;
            }

            return distance > .31f ? 3 : 4;
        }

        internal static RearClearance Scan(Practice sim)
        {
            var result = Empty;
            var car = sim.User;
            var parking = sim.Traffic.Parking;

            foreach (var other in sim.Traffic.Around(car.Position))
            {
                if (other.visible && (other.pos - car.Position).sqrMagnitude < 100)
                {
                    result.Check(car, other.pos, other.direction, other.halfLength, other.halfWidth);
                }
            }

            foreach (var bay in parking.Map.Near(car.Position))
            {
                if ((bay.Point - car.Position).sqrMagnitude > 64 || !parking.Occupied(bay, out var other))
                {
                    continue;
                }

                float halfLength = other.kind == BodyKind.Suv ? 2.38f : 2.34f;

                result.Check(car, other.position, other.forward, halfLength, .93f);
            }

            foreach (var walker in sim.People.Nearby)
            {
                if ((walker.Position - car.Position).sqrMagnitude < 25)
                {
                    result.Check(car, walker.Position, walker.Forward, .21f, .23f);
                }
            }

            if (sim.Hazard.PedestrianVisible)
            {
                result.Check(car, sim.Hazard.Person, Vector2.left, .21f, .23f);
            }

            return result;
        }

        internal void Check(Vehicle car, Vector2 point, Vector2 axis, float halfLength, float halfWidth)
        {
            var forward = car.Forward;
            var side = car.Right;
            var origin = car.Position - forward * Vehicle.HalfLength;
            var across = Plan.Right(axis);

            float Range(Vector2 sensor)
            {
                var offset = sensor - point;
                float along = Mathf.Clamp(Vector2.Dot(offset, axis), -halfLength, halfLength);
                float lateral = Mathf.Clamp(Vector2.Dot(offset, across), -halfWidth, halfWidth);
                var delta = axis * along + across * lateral - offset;
                float depth = -Vector2.Dot(delta, forward);
                float width = Mathf.Abs(Vector2.Dot(delta, side));

                if (depth < -.002f || depth > Reach || width > .24f + depth * .65f)
                {
                    return float.PositiveInfinity;
                }

                return delta.magnitude;
            }

            Left = Mathf.Min(Left, Range(origin - side * .72f));
            Middle = Mathf.Min(Middle, Range(origin));
            Right = Mathf.Min(Right, Range(origin + side * .72f));
        }
    }
}
