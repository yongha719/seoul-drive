using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class TrafficCar
    {
        // Local z coordinates from the OSM bus_stop points exported in City.json.
        // Dwell times are practice values, with no connection to dispatch information.
        static readonly float[] EastStops = { 127, 187.1f, 2150.6f, 2559.9f, 2835.9f };
        static readonly float[] WestStops = { 2637, 2240.3f, 2144.7f, 1561.1f, 1046.1f, 692.2f, 187.9f };

        int stopIndex;
        float depart;
        public bool Boarding => depart > 0;

        public void ResetStops()
        {
            stopIndex = 0;
            depart = 0;
        }

        public void ServeStop(float time, ref float gap, ref float leader)
        {
            float[] stops = lane.axis.y > 0 ? EastStops : WestStops;

            if (depart > 0 && time >= depart)
            {
                depart = 0;
                stopIndex++;
                indicator = 0;
            }

            while (stopIndex < stops.Length)
            {
                float distance = (stops[stopIndex] - pos.y) * lane.axis.y;

                if (distance < -2)
                {
                    stopIndex++;

                    continue;
                }

                if (distance < 2 && speed < .25f && depart == 0)
                {
                    depart = time + 5.7f + color % 5;
                }

                if (distance < 30)
                {
                    indicator = depart > 0 && time > depart - 1.45f ? -1 : 1;
                }

                if (distance + 2 < gap)
                {
                    gap = Mathf.Max(0, distance + 2);
                    leader = 0;
                }

                return;
            }
        }
    }
}
