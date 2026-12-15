using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    [Serializable]
    public struct LaneSection
    {
        public float at;
        public float positive;
        public float negative;
    }

    // Coordinates are in district metres, independent of list order and of
    // the direction of travel. South is +X and east is +Z in this district.
    [Serializable]
    public sealed class LaneGuide
    {
        public string key;
        public string road;
        public bool alongX;
        public float baseline;
        public float start;
        public float end;
        public float speed;
        public float spacing;
        public float reverseSpacing;
        public int rank;
        public bool bus;
        public bool median;
        public bool fitted;
        public float entryOffset;
        public float mergeAt;
        public string mergeInto;
        public string curbSide;
        public float eastFeed;
        public float westFeed;
        public float northRight;
        public float southRight;
        public bool localFeed;
        public LaneSection[] sections;
        [NonSerialized] internal Avenue avenue;

        public string Name(bool forward)
        {
            string side = alongX
                ? (forward ? ".S" : ".N")
                : (forward ? ".E" : ".W");

            return key + side;
        }

        public Vector2 Origin(float station)
        {
            return alongX ? new Vector2(station, baseline) : new Vector2(baseline, station);
        }

        public float Sample(float station, bool forward)
        {
            int low = 0;
            int high = sections.Length - 1;

            while (low + 1 < high)
            {
                int mid = (low + high) / 2;

                if (sections[mid].at < station)
                {
                    low = mid;
                }
                else
                {
                    high = mid;
                }
            }

            var a = sections[low];
            var b = sections[high];
            float t = Mathf.InverseLerp(a.at, b.at, station);

            return forward
                ? Mathf.Lerp(a.positive, b.positive, t)
                : Mathf.Lerp(a.negative, b.negative, t);
        }

        public float Offset(Vector2 point, bool forward)
        {
            float position = Sample(alongX ? point.x : point.y, forward);

            return forward == alongX ? baseline - position : position - baseline;
        }
    }

    [Serializable]
    public sealed class LaneWidening
    {
        public int site;
        public int side;
        public float at;
        public float width;
    }

    [Serializable]
    public sealed class LaneTurn
    {
        public int site;
        public string incoming;
        public string outgoing;
        public float radius;
        public float exitRadius;
        public bool exclusive;
        public bool terminal;
        public float branchAt;
        public float branchWidth;
    }

    [Serializable]
    public sealed class CrossingRefuge
    {
        public string id;
        public MapPoint a;
        public MapPoint b;
        public int capacity;
        public int[] crowd;
        public int sequence;
        public float shift;
        public float midpoint;

        internal int PeopleAt(int hour)
        {
            int slot = hour == 6 ? 0 : hour == 8 ? 1 : 2;

            return Mathf.Clamp(crowd[slot], 1, capacity);
        }
    }

    [Serializable]
    public sealed class LaneCatalog
    {
        public Avenue[] avenues;
        public LaneGuide[] pairs;
        public LaneTurn[] turns;
        public LaneWidening[] widening;
        public MedianTurn[] reversals;
        public CrossingRefuge[] refuges;
        public AlleyMouth[] entries;
        public ServiceArea[] serviceAreas;
        Dictionary<string, LaneGuide> byName;

        public float MainLength { get; private set; }

        internal static LaneCatalog Read(RoadData road)
        {
            var asset = Resources.Load<TextAsset>("Route/Lanes");
            var data = JsonUtility.FromJson<LaneCatalog>(asset.text);

            data.byName = new Dictionary<string, LaneGuide>();

            foreach (var lane in data.pairs)
            {
                data.byName.Add(lane.key, lane);
                lane.avenue = Array.Find(data.avenues, item => item.guide == lane.road);

                if (lane.rank > 0)
                {
                    data.MainLength = Mathf.Max(data.MainLength, lane.end - lane.start);
                }
            }

            var ends = new Dictionary<string, CrossingRefuge>();

            foreach (var pair in data.refuges)
            {
                ends.Add(pair.id, pair);
            }

            foreach (var walk in road.walks)
            {
                ends.TryGetValue(walk.id, out walk.waiting);
            }

            return data;
        }

        // Keep the passenger path free of railings, trees and cabinets.
        // Only used during scenery baking, independent of live reservations.
        public bool PassengerAccess(Vector2 point)
        {
            foreach (var area in serviceAreas)
            {
                if (!area.pickup)
                {
                    continue;
                }

                var offset = point - area.Access;

                if (offset.sqrMagnitude < 7 * 7)
                {
                    return true;
                }
            }

            return false;
        }

        internal bool Median(string name)
        {
            return byName[name.Substring(0, name.Length - 2)].median;
        }

        internal Vector2 Position(string name, Vector2 point)
        {
            string key = name.Substring(0, name.Length - 2);
            var lane = byName[key];
            bool forward = name == lane.Name(true);
            float station = lane.alongX ? point.x : point.y;
            float offset = lane.Sample(station, forward);

            return lane.alongX ? new Vector2(station, offset) : new Vector2(offset, station);
        }

        public float Center(string key, float station)
        {
            var lane = byName[key];

            return .5f * (lane.Sample(station, true) + lane.Sample(station, false));
        }
    }

    public sealed partial class Traffic
    {
        readonly Dictionary<string, TrafficPath> byName = new Dictionary<string, TrafficPath>();
        readonly TrafficPath[] mainLanes = new TrafficPath[8];

        public TrafficPath Lane(string name)
        {
            return byName[name];
        }

        static void CheckCoverage(LaneGuide pair)
        {
            float length = pair.end - pair.start;
            float spacing = Mathf.Min(pair.spacing, pair.reverseSpacing);

            if (!(length > 0 && length < float.PositiveInfinity))
            {
                throw new ArgumentException($"Invalid extent for {pair.key}");
            }

            if (pair.rank > 0 || pair.median)
            {
                return;
            }

            if (float.IsNaN(pair.spacing) || float.IsNaN(pair.reverseSpacing) || spacing < 4 ||
                float.IsInfinity(pair.spacing) || float.IsInfinity(pair.reverseSpacing))
            {
                throw new ArgumentException($"Invalid stream spacing for {pair.key}");
            }
        }

        void CreateCorridors()
        {
            foreach (var pair in ground.Guides.pairs)
            {
                CheckCoverage(pair);
            }

            foreach (var pair in ground.Guides.pairs)
            {
                CreateLane(pair, true);
                CreateLane(pair, false);
            }

            foreach (var pair in ground.Guides.pairs)
            {
                if (!string.IsNullOrEmpty(pair.curbSide))
                {
                    var other = Array.Find(ground.Guides.pairs, lane => lane.key == pair.curbSide);

                    if (other == null || other.median)
                    {
                        throw new InvalidOperationException($"Invalid adjacent lane for {pair.key}");
                    }

                    ConnectNeighbours(Lane(pair.Name(true)), Lane(other.Name(true)));
                    ConnectNeighbours(Lane(pair.Name(false)), Lane(other.Name(false)));
                }

                if (string.IsNullOrEmpty(pair.mergeInto))
                {
                    continue;
                }

                var closed = Lane(pair.Name(true));
                var receiving = Lane(pair.mergeInto);

                if (receiving.origin != closed.origin || receiving.axis != closed.axis)
                {
                    throw new InvalidOperationException($"Shared lateral stations required for {closed.name}");
                }

                closed.mergeInto = receiving;
            }

            for (int i = 2; i < mainLanes.Length; i++)
            {
                ConnectNeighbours(mainLanes[i - 2], mainLanes[i]);
            }
        }

        static void ConnectNeighbours(TrafficPath left, TrafficPath right)
        {
            if (left.origin != right.origin || left.axis != right.axis ||
                left.length != right.length || left.towardCurb != null || right.towardMedian != null)
            {
                throw new InvalidOperationException($"Incompatible parallel lanes {left.name}, {right.name}");
            }

            left.towardCurb = right;
            right.towardMedian = left;
        }

        void CreateLane(LaneGuide pair, bool forward)
        {
            string name = pair.Name(forward);
            Vector2 start = pair.Origin(forward ? pair.start : pair.end);
            float endAt = string.IsNullOrEmpty(pair.mergeInto) ? pair.end : pair.mergeAt;
            Vector2 end = pair.Origin(forward ? endAt : pair.start);
            var path = new TrafficPath(
                ground, network, start, end, pair.speed,
                p => pair.Offset(p, forward), pair.rank > 0, pair.bus,
                forward ? pair.entryOffset : 0, pair.fitted, name
            );

            path.guide = pair;
            path.name = name;

            if (path.main)
            {
                int index = (pair.rank - 1) * 2 + (forward ? 0 : 1);

                path.mainIndex = index;
                mainLanes[index] = path;
            }

            Paths.Add(path);
            byName.Add(name, path);

            int count = path.main
                ? Reference.LanePopulation(Density, path, pair.rank - 1)
                : StreetPopulation(path, pair, forward);

            // Cap the reservoir by a physical bound before allocating any
            // vehicles. Malformed input must not grow an unbounded queue.
            float routeLength = path.length;

            if (pair.eastFeed > 0 || pair.westFeed > 0 || pair.northRight > 0 || pair.southRight > 0 || pair.localFeed)
            {
                // Feeders carry their reservoir onward along the main corridor.
                routeLength += ground.Guides.MainLength;
            }

            if (count < 1 || count > 2 + routeLength / 4)
            {
                throw new ArgumentException($"Invalid vehicle count for {name} ({count})");
            }

            Populate(path, count);
        }

        int StreetPopulation(TrafficPath path, LaneGuide pair, bool forward)
        {
            if (pair.median)
            {
                return ground.Transit.CoachCount(path, Density);
            }

            var counts = ground.Flows.Find(pair.road, forward);
            float local = Density == TrafficDensity.Normal ? .083f : .052f;
            float right = pair.localFeed ? local : pair.southRight;
            int through;

            if (counts != null && counts.ContainsDetector(pair))
            {
                through = ground.Flows.DetectorDemand(counts, Density, path.CorridorLength, ground.Guides);
            }
            else
            {
                float spacing = forward ? pair.spacing : pair.reverseSpacing;
                float load = ground.Flows.LoadFactor(pair, forward, Density);

                through = Mathf.Max(2, Mathf.RoundToInt(path.CorridorLength * load / spacing));
            }

            int east = Reference.FeederDemand(Density, true, forward ? pair.eastFeed : right);
            int west = Reference.FeederDemand(Density, false, forward ? pair.northRight : pair.westFeed);

            return through + east + west;
        }
    }
}
