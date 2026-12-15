using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    [Serializable]
    public sealed class LocalWay
    {
        public long id;
        public string name;
        public bool oneWay;
        public float width;
        public MapPoint[] p;
    }

    [Serializable]
    public sealed class Neighborhood
    {
        public LocalWay[] roads;
        public LocalWay[] ramps;
        public int sourceMetres;
    }

    [Serializable]
    public struct RoadBand
    {
        public float at;
        public float low;
        public float high;
        public float median;

        internal Vector2 Position(bool alongX)
        {
            return alongX ? new Vector2(at, median) : new Vector2(median, at);
        }

        internal float HalfWidth => Mathf.Max(median - low, high - median);
    }

    [Serializable]
    public struct RoadRule
    {
        public float start;
        public string name;
        public int limit;
    }

    [Serializable]
    public sealed class Avenue
    {
        public string guide;
        public bool alongX;
        public bool local;
        public RoadBand[] sections;
        public RoadRule[] rules;

        internal RoadRule At(float station)
        {
            for (int i = rules.Length - 1; i > 0; i--)
            {
                if (station >= rules[i].start)
                {
                    return rules[i];
                }
            }

            return rules[0];
        }

        internal int Limit(Vector2 point)
        {
            return At(alongX ? point.x : point.y).limit;
        }
    }

    public readonly struct StreetMatch
    {
        public readonly string name;
        public readonly Vector2 forward;
        public readonly bool wrongWay;
        public readonly bool local;
        public readonly bool oneWay;
        public readonly int limit;

        public StreetMatch(string name, Vector2 axis, bool wrong, int limit, bool local, bool oneWay = false)
        {
            this.name = name;
            forward = axis;
            wrongWay = wrong;
            this.limit = limit;
            this.local = local;
            this.oneWay = oneWay;
        }
    }

    // This lookup describes roads, not destinations. A missed turn in free drive
    // changes the street name and speed reference without invalidating the run.
    public sealed class StreetIndex
    {
        readonly struct Segment
        {
            public readonly string name;
            public readonly Vector2 a;
            public readonly Vector2 direction;
            public readonly float length;
            public readonly float radius;
            public readonly bool oneWay;
            public readonly bool local;
            public readonly bool divided;
            public readonly bool ramp;
            public readonly int limit;

            public Segment(
                string name, Vector2 a, Vector2 b, float radius,
                bool oneWay, bool local, bool divided, int limit, bool ramp = false)
            {
                this.name = name;
                this.a = a;
                direction = (b - a).normalized;
                length = Vector2.Distance(a, b);
                this.radius = radius;
                this.oneWay = oneWay;
                this.local = local;
                this.divided = divided;
                this.ramp = ramp;
                this.limit = limit;
            }
        }

        readonly Dictionary<Vector2Int, List<Segment>> cells = new Dictionary<Vector2Int, List<Segment>>();
        const float Size = 48;

        public StreetIndex(Neighborhood area, Avenue[] avenues)
        {
            AddLocal(area.roads);
            AddLocal(area.ramps, true);

            foreach (var road in avenues)
            {
                for (int i = 1; i < road.sections.Length; i++)
                {
                    var a = road.sections[i - 1];
                    var b = road.sections[i];
                    var rule = road.At(a.at);
                    float width = Mathf.Max(a.HalfWidth, b.HalfWidth) + .8f;

                    Add(new Segment(
                        rule.name, a.Position(road.alongX), b.Position(road.alongX), width,
                        false, road.local, !road.local, rule.limit
                    ));
                }
            }
        }

        void AddLocal(LocalWay[] ways, bool ramp = false)
        {
            foreach (var road in ways)
            {
                for (int i = 1; i < road.p.Length; i++)
                {
                    Add(new Segment(
                        road.name, road.p[i - 1].Position, road.p[i].Position,
                        road.width / 2 + 3, road.oneWay, true, false, 30, ramp
                    ));
                }
            }
        }

        void Add(Segment part)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt(part.length / (Size * .5f)));
            Vector2Int? prior = null;

            for (int i = 0; i <= steps; i++)
            {
                Vector2 p = part.a + part.direction * (part.length * i / steps);
                var key = Vector2Int.FloorToInt(p / Size);

                if (prior == key)
                {
                    continue;
                }

                prior = key;

                for (int dz = -1; dz <= 1; dz++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var coordinate = key + new Vector2Int(dx, dz);

                        if (!cells.TryGetValue(coordinate, out var list))
                        {
                            list = new List<Segment>();
                            cells.Add(coordinate, list);
                        }

                        if (list.Count == 0 || list[list.Count - 1].a != part.a ||
                            list[list.Count - 1].direction != part.direction)
                        {
                            list.Add(part);
                        }
                    }
                }
            }
        }

        internal bool LocalEdge(Vector2 point, out Vector2 curb, out Vector2 forward)
        {
            curb = default;
            forward = default;
            float nearest = 12;

            if (!cells.TryGetValue(Vector2Int.FloorToInt(point / Size), out var segments))
            {
                return false;
            }

            foreach (var segment in segments)
            {
                if (!segment.local || segment.ramp || segment.length < 1)
                {
                    continue;
                }

                float along = Vector2.Dot(point - segment.a, segment.direction);
                var projection = segment.a + segment.direction * Mathf.Clamp(along, 0, segment.length);
                var axis = segment.direction;
                var right = Plan.Right(axis);

                if (Vector2.Dot(point - projection, right) < 0)
                {
                    axis = -axis;
                    right = -right;
                }

                // Local lookup includes a three-metre tolerance outside the
                // carriageway for naming the road at junctions and driveways.
                var edge = projection + right * (segment.radius - 3);
                float distance = (point - edge).magnitude;

                if (distance < nearest)
                {
                    nearest = distance;
                    curb = edge;
                    forward = axis;
                }
            }

            return nearest < 12;
        }

        public StreetMatch Find(Vector2 point, Vector2 heading)
        {
            var cell = Vector2Int.FloorToInt(point / Size);
            var result = new StreetMatch("이면도로", heading, false, 30, true);
            float best = float.PositiveInfinity;

            if (!cells.TryGetValue(cell, out var segments))
            {
                return result;
            }

            foreach (var segment in segments)
            {
                var delta = point - segment.a;
                float along = Vector2.Dot(delta, segment.direction);
                float t = Mathf.Clamp(along, 0, segment.length);
                float distance = (delta - segment.direction * t).magnitude;

                if (distance > segment.radius)
                {
                    continue;
                }

                float alignment = Vector2.Dot(segment.direction, heading);
                float score = distance / segment.radius + 2.45f * (1 - Mathf.Abs(alignment));

                // At the start of a turn slip its mapped centreline can
                // coincide with a straight lane. Require a heading change
                // or a separate strip of road before reporting a ramp.
                if (segment.ramp)
                {
                    score += .88f;
                }

                // Some digitised centrelines in the local network also
                // have lane surveys. Use the survey on overlapping roads.
                bool sameRoad = !segment.local && result.local && !result.oneWay &&
                    result.name == segment.name && Mathf.Abs(alignment) > .88f;

                if (score >= best && !sameRoad)
                {
                    continue;
                }

                best = Mathf.Min(best, score);

                float offset = Plan.Cross(delta, segment.direction);
                bool wrong = segment.oneWay && alignment < -.62f ||
                    segment.divided && Mathf.Abs(alignment) > .85f && offset * alignment < -1.14f;
                var axis = alignment < 0 && !segment.oneWay ? -segment.direction : segment.direction;
                result = new StreetMatch(
                    segment.name, axis, wrong, segment.limit, segment.local, segment.oneWay
                );
            }

            return result;
        }
    }
}
