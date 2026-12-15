using System;
using UnityEngine;

namespace SeoulDrive
{
    // The two observed quantities have different spatial coverage. Count vehicles at
    // D-42, but estimate time on the corridor from five direction-specific links.
    [Serializable]
    public sealed class TrafficHour
    {
        public int hour;
        public int flow;
        public int low;
        public int high;
        public int seconds;
        public float kph;
        public float[] linkKph;
    }

    [Serializable]
    public sealed class RoadDirection
    {
        public int[] links;
        public int[] metres;
        public TrafficHour[] hours;
    }

    [Serializable]
    public sealed class Commute
    {
        public string period;
        public int weekdaySamples;
        public string site;
        public RoadDirection east;
        public RoadDirection west;

        public static Commute Read()
        {
            var data = Resources.Load<TextAsset>("Route/Commute");

            return JsonUtility.FromJson<Commute>(data.text);
        }

        public static int Hour(TrafficDensity density)
        {
            return density switch
            {
                TrafficDensity.Light => 6,
                TrafficDensity.Busy => 18,
                _ => 8,
            };
        }

        public static string Label(TrafficDensity density)
        {
            return density switch
            {
                TrafficDensity.Light => "이른 아침",
                TrafficDensity.Busy => "퇴근길",
                _ => "출근길",
            };
        }

        public TrafficHour At(TrafficDensity density, bool eastbound)
        {
            RoadDirection direction = eastbound ? east : west;

            return direction.hours[Hour(density)];
        }

        // D-42 observes total flow downstream. The turning share itself is
        // estimated. A driver on a short feeder can spend most of the journey
        // on the arterial, so its fleet cannot be sized by feeder length alone.
        public int FeederDemand(TrafficDensity density, bool eastbound, float fraction)
        {
            TrafficHour reference = At(density, eastbound);
            float trips = reference.flow * fraction;

            return Mathf.RoundToInt(trips * reference.seconds / 3600f);
        }

        // C-ITS identifies legal movements. Where the curb lane is shared,
        // estimate which of its drivers are local and which join the arterial.
        internal static float TurnShare(TrafficDensity density, TurnLink movement)
        {
            // Several local trips from Yeoksam-ro and Saimdang-ro join
            // Gangnam-daero before the southern detector. The turning
            // fractions here and below are model parameters.
            int site = movement.stop.node.Site;

            if (site == 2968 && !movement.from.guide.alongX)
            {
                bool towardBangbang = movement.to.axis.x > 0;

                if (!towardBangbang)
                {
                    return .31f;
                }

                return density == TrafficDensity.Busy ? .72f : .44f;
            }

            if (density == TrafficDensity.Busy && site == 2968 &&
                movement.from.guide.alongX && movement.from.axis.x > 0)
            {
                return movement.left ? .06f : .103f;
            }

            if (movement.left)
            {
                if (site == 2978 && movement.from.main)
                {
                    return .36f;
                }

                if (site == 1424 || site == 2968)
                {
                    return density == TrafficDensity.Light ? .13f : .095f;
                }

                return .17f;
            }

            if (!movement.to.main)
            {
                return movement.from.main ? .16f : .21f;
            }

            if (movement.stop.node.Site == 2214 && movement.to.axis.y < 0)
            {
                return density == TrafficDensity.Normal ? .46f : .26f;
            }

            if (movement.to.axis.y > 0 && density == TrafficDensity.Normal)
            {
                return .43f;
            }

            return .21f;
        }

        public int LanePopulation(TrafficDensity density, TrafficPath path, int lane)
        {
            bool eastbound = path.axis.y > 0;
            TrafficHour hour = At(density, eastbound);
            float onRoad = hour.flow * hour.seconds / 3600f;
            float extent = path.CorridorLength / (eastbound ? 2745 : 2747);
            float share = lane switch
            {
                0 => .14f,
                1 => .30f,
                2 => .31f,
                _ => .25f,
            };

            // The control volume also includes the approaches beyond the measured
            // section. Correction accounts for recirculation and side-street turns.
            float correction = density switch
            {
                TrafficDensity.Light => eastbound ? 1.048f : 1.192f,
                TrafficDensity.Busy => eastbound ? 1.35f : 1.031f,
                _ => eastbound ? 0.753f : 0.905f,
            };

            return Mathf.RoundToInt(onRoad * extent * share * correction);
        }
    }
}
