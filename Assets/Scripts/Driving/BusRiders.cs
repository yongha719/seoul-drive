using UnityEngine;

namespace SeoulDrive
{
    internal readonly struct RiderStep
    {
        internal readonly Vector2 position;
        internal readonly Vector2 facing;
        internal readonly float height, stride, cadence;
        internal readonly bool walking;
        readonly float step;
        readonly int climb;
        internal readonly bool stairs;

        internal RiderStep(
            Vector2 point, Vector2 direction, float phase, bool moving,
            float cadence, float threshold, int climb)
        {
            position = point;
            facing = direction;
            stairs = false;
            this.climb = climb;
            step = threshold;
            height = Level(step, climb);
            stride = phase;
            walking = moving;
            this.cadence = cadence;
        }

        internal RiderStep(float distanceFromLanding, int direction)
        {
            this = default;
            step = distanceFromLanding;
            climb = direction;
            stairs = true;
            walking = true;
            height = Mathf.Lerp(
                0, -StationStair.Rise * StationStair.Count,
                (-step + .5f * StationStair.Tread) / StationStair.Length
            );
        }

        static float Level(float threshold, int direction)
        {
            float inside = direction * threshold;

            return Mathf.Lerp(.14f, .306f, Mathf.InverseLerp(-.32f, .08f, inside));
        }

        internal float FootHeight(float advance)
        {
            if (stairs)
            {
                float along = step + advance * climb;
                float left = StationStair.Height(along - .041f);
                float right = StationStair.Height(along + .041f);

                // A stance foot stays at the centre of a tread. Only a
                // swinging ankle crosses the softened step edge.
                float part = Mathf.Repeat(along + .041f, StationStair.Tread);
                float blend = Mathf.SmoothStep(0, 1, part / .082f);

                return Mathf.Lerp(left, right, blend) - height;
            }

            return climb == 0 ? 0 : Level(step + advance, climb) - height;
        }
    }

    internal readonly partial struct BusVisit
    {
        // Two staggered files advance one place for every passenger served.
        // The head steps inside only after the two sliding leaves have parted.
        internal bool Boarding(int index, out RiderStep rider)
        {
            rider = default;
            float age = elapsed - index * BusService.BoardingSeconds;
            float gathered = Mathf.InverseLerp(305, 35, distance);

            if (age > 3.27f || elapsed < 0 && index >= Mathf.CeilToInt(board * gathered))
            {
                return false;
            }

            const float cycle = BusService.BoardingSeconds;
            float time = Mathf.Max(0, elapsed - .65f);
            int served = Mathf.FloorToInt(time / cycle);
            int ahead = Mathf.Max(0, index - served);
            float response = Mathf.Min(.83f, ahead * .066f);
            float duration = .71f + (index + style) % 5 * .047f;
            float phase = Mathf.Clamp01((time - cycle * served - response) / duration);
            float step = ahead > 0 ? Mathf.SmoothStep(0, 1, phase) : 0;
            float rank = ahead - step;

            if (!station.LinePosition(rank, index, out var place))
            {
                return false;
            }

            var forward = station.Forward;
            var right = station.Right;
            float attention = Mathf.InverseLerp(4, .25f, rank);
            var facing = (-forward - right * (.32f + attention)).normalized;
            float sweep = Mathf.InverseLerp(.79f, 3.27f, age);
            var location = place;
            float threshold = -1;
            float cadence = Mathf.PI / .44f;
            float stride = (index - rank) * Mathf.PI + ((index + style) % 2) * Mathf.PI;
            bool walking = ahead > 0 && phase > 0 && phase < 1;

            if (sweep > 0)
            {
                var inside = front - right * 1.16f;
                var track = inside - place;
                float through = Mathf.SmoothStep(0, 1, sweep);
                float outward = Vector2.Dot(place - front, right);
                threshold = through * (outward + 1.16f) - outward;

                location += track * through;
                facing = Vector2.Lerp(facing, track.normalized, Mathf.Clamp01(6 * sweep)).normalized;
                cadence = 4.81f + index % 3 * .17f;
                stride += through * track.magnitude * cadence;
                walking = true;
            }

            rider = new RiderStep(location, facing, stride, walking, cadence, threshold, 1);

            return true;
        }

        internal bool Alighting(int index, out RiderStep rider)
        {
            rider = default;
            float age = elapsed - index * BusService.AlightingSeconds;

            if (age < .78f || age > 9.7f)
            {
                return false;
            }

            var forward = station.Forward;
            var right = station.Right;
            var outside = station.Curb - forward * (BusCall.DoorOffset - .66f);
            var landing = outside + right * (.86f + .13f * (index % 3));
            var origin = rear - right * 1.37f;
            float cross = Mathf.InverseLerp(.78f, 2.96f, age);
            float run = Mathf.Max(0, age - 2.43f);
            float distance = run * 1.28f;
            float available = Mathf.Clamp(station.Footway - 1.6f, .035f, 1.46f);
            float sideways = Mathf.SmoothStep(0, available, Mathf.InverseLerp(2, 6.8f, distance));
            var location = Vector2.Lerp(origin, landing, cross) - forward * distance + right * sideways;
            var facing = Vector2.Lerp(right, -forward, Mathf.InverseLerp(2.18f, 3.07f, age)).normalized;
            float step = Vector2.Dot(location - rear, right);
            float travel = cross * (landing - origin).magnitude + distance;
            float cadence = 4.46f + index % 4 * .14f;

            rider = new RiderStep(location, facing, travel * cadence, true, cadence, step, -1);

            return true;
        }
    }
}
