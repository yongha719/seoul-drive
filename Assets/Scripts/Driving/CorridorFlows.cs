using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    // TOPIS link speeds include stationary time. Convert them to an
    // estimated desired moving speed only in the evening. The car still
    // brakes, queues and reacts to surrounding traffic independently.
    internal sealed class CorridorPace
    {
        readonly float[] positions;
        readonly float[] moving;
        const float Smoothing = 61;

        internal CorridorPace(CorridorDirection data, TrafficDensity density, bool centralBusLane)
        {
            var hourly = data.At(density);

            positions = new float[data.positions.Length];
            moving = new float[hourly.linkKph.Length];

            for (int i = 0; i < positions.Length; i++)
            {
                positions[i] = data.positive ? data.positions[i] : -data.positions[i];
            }

            for (int i = 0; i < moving.Length; i++)
            {
                // The Gangnam-daero median line already introduces stops
                // via the bus signals. Apply a smaller additional reduction.
                float estimate = hourly.linkKph[i] * 2.56f + 3.4f;

                moving[i] = centralBusLane ? Mathf.Lerp(50, estimate, .32f) : estimate;
            }
        }

        internal static void Attach(Ground ground, List<TrafficPath> paths, TrafficDensity density)
        {
            if (density != TrafficDensity.Busy)
            {
                return;
            }

            var median = new HashSet<string>();
            var byDirection = new Dictionary<(string, bool), CorridorPace>();

            foreach (var lane in ground.Guides.pairs)
            {
                if (lane.median)
                {
                    median.Add(lane.road);
                }
            }

            foreach (var row in ground.Flows.directions)
            {
                // Short extensions across Gangnam-daero have a different street
                // name. Retain their counts in the survey, without extending a
                // neighbouring street's speed profile to those approaches.
                if (row.guide == row.road)
                {
                    var key = (row.guide, row.positive);

                    byDirection.Add(key, new CorridorPace(row, density, median.Contains(row.road)));
                }
            }

            foreach (var path in paths)
            {
                if (path.guide == null)
                {
                    continue;
                }

                bool positive = path.guide.alongX ? path.axis.x > 0 : path.axis.y > 0;

                byDirection.TryGetValue((path.guide.road, positive), out path.corridorPace);
            }
        }

        internal float FreeSpeed(float at, float variation)
        {
            if (at < positions[0] - Smoothing || at > positions[positions.Length - 1] + Smoothing)
            {
                return 50;
            }

            for (int i = 0; i < positions.Length; i++)
            {
                float distance = at - positions[i];

                if (distance > Smoothing)
                {
                    continue;
                }

                float before = i == 0 ? 50 : Mathf.Clamp(moving[i - 1] + variation, 26, 50);

                if (distance <= -Smoothing)
                {
                    return before;
                }

                float after = i == moving.Length ? 50 : Mathf.Clamp(moving[i] + variation, 26, 50);
                float t = Mathf.InverseLerp(-Smoothing, Smoothing, distance);

                return Mathf.Lerp(before, after, t * t * (3 - 2 * t));
            }

            return 50;
        }
    }

    [Serializable]
    public sealed class CorridorDirection
    {
        public string road;
        public string guide;
        public bool alongX;
        public bool positive;
        public float[] positions;
        public int[] links;
        public int[] metres;
        public int[] lanes;
        public string detector;
        public float detectorAt;
        public TrafficHour[] hours;

        public bool ContainsDetector(LaneGuide lane)
        {
            if (string.IsNullOrEmpty(detector) || lane.road != guide || lane.median)
            {
                return false;
            }

            float end = positive && !string.IsNullOrEmpty(lane.mergeInto) ? lane.mergeAt : lane.end;
            float first = positive ? lane.start + lane.entryOffset : lane.start;

            return first <= detectorAt && detectorAt < end;
        }

        public TrafficHour At(TrafficDensity density)
        {
            int hour = Commute.Hour(density);

            foreach (var item in hours)
            {
                if (item.hour == hour)
                {
                    return item;
                }
            }

            throw new InvalidOperationException($"Missing traffic for {road}, {hour}");
        }
    }

    [Serializable]
    public sealed class CorridorFlows
    {
        public string period;
        public int weekdays;
        public CorridorDirection[] directions;

        internal static CorridorFlows Read()
        {
            var asset = Resources.Load<TextAsset>("Route/Corridors");

            return JsonUtility.FromJson<CorridorFlows>(asset.text);
        }

        // The data series changes its street name across Gangnam-daero.
        // Pool travel times before estimating an occupancy for a continuous
        // lane. Counts are used only on the streams crossing their detector.
        internal float LoadFactor(LaneGuide lane, bool forward, TrafficDensity density)
        {
            float kilometres = 0;
            float hours = 0;

            foreach (var row in directions)
            {
                if (row.guide != lane.road || row.positive != forward)
                {
                    continue;
                }

                float distance = Mathf.Abs(row.positions[0] - row.positions[row.positions.Length - 1]);

                kilometres += .001f * distance;
                hours += .001f * distance / row.At(density).kph;
            }

            float factor = density switch
            {
                TrafficDensity.Light => .48f,
                TrafficDensity.Busy => 1.23f,
                _ => 1,
            };

            if (kilometres <= 0)
            {
                return factor;
            }

            float relativeTime = hours * 20 / kilometres;

            return factor * Mathf.Clamp(relativeTime, .68f, 1.90f);
        }

        internal int DetectorDemand(
            CorridorDirection row, TrafficDensity density, float length, LaneCatalog catalog)
        {
            var reference = row.At(density);
            int streams = 0;

            foreach (var lane in catalog.pairs)
            {
                if (row.ContainsDetector(lane))
                {
                    streams++;
                }
            }

            // Flow times residence time gives concurrent vehicles. Calibrate
            // the finite return path and side turns against through counts.
            float correction = density switch
            {
                TrafficDensity.Light => row.positive ? 1.15f : 1.347f,
                TrafficDensity.Busy => row.positive ? 1.399f : 1.073f,
                _ => row.positive ? 1.18f : 1.88f,
            };
            float hours = .001f * length / reference.kph;

            return Mathf.RoundToInt(correction * reference.flow * hours / streams);
        }

        public CorridorDirection Find(string road, bool positive)
        {
            foreach (var row in directions)
            {
                if (row.road == road && row.positive == positive)
                {
                    return row;
                }
            }

            return null;
        }
    }
}
