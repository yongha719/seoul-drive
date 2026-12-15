using UnityEngine;

namespace SeoulDrive
{
    // Deterministic arrival process. Only the mean hourly entry and exit
    // rates come from card counts. Headway, grouping and speed are estimates.
    internal readonly struct StationWave
    {
        const float FlightSpeed = .576f;
        const float Start = -StationStair.Length + .16f;
        const float Ramp = 1.27f;
        readonly int key;
        readonly float strideSpeed;
        readonly float interval;
        readonly float origin;
        readonly int group;
        readonly float headway;
        readonly float jitter;
        internal readonly int First;
        internal readonly int Last;
        internal readonly bool Outbound;
        internal readonly float Duration;

        internal StationWave(StationRoute path, TrafficDensity density, bool outbound, float now)
        {
            Outbound = outbound;
            key = path.key ^ (outbound ? 0x121b9 : 0x62f0);
            interval = 3600 / path.Rate(density, outbound);
            origin = Mix(key) * 327;
            strideSpeed = 1.22f + .235f * Mix(key + 13);

            // Several passengers come up together after a train, while
            // arrivals from the street are distributed more evenly.
            float nominal = outbound ? 115 + 36 * Mix(key + 71) : 29;

            group = Mathf.Clamp(Mathf.RoundToInt(nominal / interval), 2, 45);
            headway = Mathf.Lerp(1.46f, interval, outbound ? .46f : .91f);
            jitter = Mathf.Min(.75f, (headway - 1.41f) * .47f);

            float rampMetres = Ramp * (FlightSpeed + strideSpeed) * .5f;
            float trip = path.Length + 1.23f;

            Duration = -Start / FlightSpeed + Ramp + (trip - rampMetres) / strideSpeed;
            First = 0;
            Last = 0;
            First = Near(now - Duration) - 1;
            Last = Near(now) + 1;
        }

        static float Mix(int index)
        {
            uint n = unchecked((uint)index * 0x9e3779b9u);

            n ^= n >> 15;
            n = unchecked(n * 0x846ca68bu);
            n ^= n >> 16;

            return (n & 0xffffff) / 16777216f;
        }

        int Near(float clock)
        {
            float period = group * interval;
            float local = clock - origin;
            int cycle = Mathf.FloorToInt(local / period);
            int rank = Mathf.FloorToInt((local - cycle * period) / headway);

            return cycle * group + Mathf.Clamp(rank, 0, group - 1);
        }

        internal float TimeOf(int index)
        {
            int cycle = Mathf.FloorToInt((float)index / group);
            int rank = index - cycle * group;
            float shift = (2 * Mix(key + index) - 1) * jitter;

            return origin + cycle * (group * interval) + rank * headway + shift;
        }

        internal int Outfit(int index)
        {
            return (int)(Mix(key + 7919 * index) * 32768);
        }

        internal float PositionAt(float age)
        {
            float elapsed = (Outbound ? age : Duration - age) + Start / FlightSpeed;
            float rampTime = Mathf.Clamp(elapsed, 0, Ramp);
            float surplus = (strideSpeed - FlightSpeed) * rampTime / (2 * Ramp);

            return FlightSpeed * elapsed + surplus * rampTime +
                Mathf.Max(0, elapsed - Ramp) * (strideSpeed - FlightSpeed);
        }
    }
}
