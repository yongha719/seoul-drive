using UnityEngine;

namespace SeoulDrive
{
    // Offsets, lane changes and junctions share a station on the district
    // axis. Velocity, following distance and wheel rotation use arc length.
    internal sealed class TravelDistance
    {
        readonly float[] scale;
        readonly float[] cumulative;
        const float Interval = 3;

        internal TravelDistance(float[] offsets)
        {
            scale = new float[offsets.Length - 1];
            cumulative = new float[offsets.Length];

            double total = 0;

            for (int i = 0; i < scale.Length; i++)
            {
                float side = offsets[i + 1] - offsets[i];
                float distance = Mathf.Sqrt(Interval * Interval + side * side);

                scale[i] = Interval / distance;
                total += distance;
                cumulative[i + 1] = (float)total;
            }
        }

        int Segment(float station)
        {
            return Mathf.Clamp((int)(station / Interval), 0, scale.Length - 1);
        }

        internal float At(float station)
        {
            int segment = Segment(station);

            return cumulative[segment] + (station - segment * Interval) / scale[segment];
        }

        internal float Advance(float station, float metres)
        {
            int segment = Segment(station);
            float next = station + metres * scale[segment];
            float boundary = (segment + 1) * Interval;

            while (next > boundary && segment < scale.Length - 1)
            {
                metres = (next - boundary) / scale[segment];
                segment++;
                next = boundary + metres * scale[segment];
                boundary += Interval;
            }

            return next;
        }
    }

    public sealed partial class TrafficPath
    {
        internal readonly TravelDistance distance;

        internal float Between(float start, float end)
        {
            return distance == null ? end - start : distance.At(end) - distance.At(start);
        }
    }

    public sealed partial class TrafficCar
    {
        internal float MoveAlong(float metres)
        {
            if (lane.distance == null || Bending || !visible)
            {
                return travel + metres;
            }

            float result = lane.distance.Advance(travel, metres);

            if (turn != null && result > turn.begin)
            {
                return turn.begin + metres - lane.Between(travel, turn.begin);
            }

            return result;
        }
    }
}
