using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    [Serializable]
    internal sealed class WalkingSource
    {
        [Serializable]
        internal sealed class Path
        {
            public MapPoint[] p;
            public float step;

            internal Vector2 At(float distance)
            {
                float index = Mathf.Clamp(distance / step, 0, p.Length - 1);
                int i = Mathf.Min((int)index, p.Length - 2);

                return Vector2.Lerp(p[i].Position, p[i + 1].Position, index - i);
            }
        }

        public Path[] paths;

        internal static WalkingSource Read(ConcoursePlan station = null)
        {
            string data = File.ReadAllText("Assets/Editor/GeometrySource/Walkways.json");
            var source = JsonUtility.FromJson<WalkingSource>(data);

            if (station != null)
            {
                source.Separate(station);
            }

            return source;
        }

        // Keep the original paths until the entrances and their routes are
        // fixed. Each remaining stretch gets a real turnaround. Hiding people
        // near a stairwell at render time would make them pop in and out.
        void Separate(ConcoursePlan plan)
        {
            var reserved = new FacilityIndex<(Vector2 point, float radius)>(16);
            var output = new List<Path>(paths.Length);

            foreach (var stair in plan.stairs)
            {
                for (float t = 0; t <= StationStair.Length + .1f; t += .2f)
                {
                    var p = stair.top - stair.axis * t;

                    reserved.Add((p, StationStair.HalfWidth + .86f), p, p, 4);
                }
            }

            foreach (var link in plan.routes)
            {
                var route = link.walk;

                for (float t = 0; t <= route.Length + .15f; t += .2f)
                {
                    var p = route.Position(Mathf.Min(route.Length, t), 0);

                    // Outbound station track 0.46 + sidewalk track 0.46,
                    // with room between shoulders, including on a U-turn.
                    reserved.Add((p, 1.62f), p, p, 4);
                }
            }

            foreach (var path in paths)
            {
                int start = 0;

                for (int i = 0; i < path.p.Length - 1; i++)
                {
                    var a = path.p[i].Position;
                    var b = path.p[i + 1].Position;

                    foreach (var zone in reserved.At(a))
                    {
                        if (Plan.DistanceTo(a, b, zone.point) < zone.radius)
                        {
                            AddStretch(output, path, start, i);
                            start = i + 1;

                            break;
                        }
                    }
                }

                AddStretch(output, path, start, path.p.Length - 1);
            }

            paths = output.ToArray();
        }

        static void AddStretch(List<Path> output, Path path, int start, int last)
        {
            if (start == 0 && last == path.p.Length - 1)
            {
                output.Add(path);

                return;
            }

            if ((last - start) * path.step < 12)
            {
                return;
            }

            var points = new MapPoint[last - start + 1];

            Array.Copy(path.p, start, points, 0, points.Length);
            output.Add(new Path { p = points, step = path.step });
        }
    }

    // Every cell owns the segments that start in it. Its extra samples on
    // either end preserve the tangent used by a person looking ahead.
    internal readonly struct WalkingStrip
    {
        internal const float Radius = 114;
        internal readonly int Id;
        readonly int first;
        readonly int limit;
        readonly int segments;
        readonly float step;
        readonly int offset;
        readonly float[] coordinates;
        readonly Vector2 minimum;
        readonly Vector2 maximum;

        internal float Length => step * segments;

        internal WalkingStrip(
            int id, int first, int limit, int segments, float step,
            float[] points, int start)
        {
            Id = id;
            this.first = first;
            this.limit = limit;
            this.segments = segments;
            this.step = step;
            coordinates = points;
            offset = start - 2 * Math.Max(first - 1, 0);
            int origin = offset + first * 2;

            minimum = maximum = new Vector2(points[origin], points[origin + 1]);

            for (int i = first + 1; i <= limit; i++)
            {
                var point = Sample(i);

                minimum = Vector2.Min(minimum, point);
                maximum = Vector2.Max(maximum, point);
            }
        }

        internal bool Near(Vector2 eye)
        {
            return eye.x >= minimum.x - Radius && eye.x <= maximum.x + Radius &&
                eye.y >= minimum.y - Radius && eye.y <= maximum.y + Radius;
        }

        internal bool Owns(float distance)
        {
            int index = Mathf.Clamp((int)(distance / step), 0, segments - 1);

            return index >= first && index < limit;
        }

        Vector2 Sample(int index)
        {
            int i = offset + index * 2;

            return new Vector2(coordinates[i], coordinates[i + 1]);
        }

        internal Vector2 At(float distance)
        {
            float index = Mathf.Clamp(distance / step, 0, segments);
            int i = Mathf.Min((int)index, segments - 1);

            return Vector2.Lerp(Sample(i), Sample(i + 1), index - i);
        }
    }

    // Editor play mode can use the source paths before any tile bake.
    internal sealed class EditorSidewalks
    {
        readonly FacilityIndex<WalkingStrip> index = new FacilityIndex<WalkingStrip>(96);

        internal EditorSidewalks(WalkingSource source)
        {
            for (int id = 0; id < source.paths.Length; id++)
            {
                var path = source.paths[id];
                var samples = new float[path.p.Length * 2];
                var low = path.p[0].Position;
                var high = low;

                for (int i = 0; i < path.p.Length; i++)
                {
                    var point = path.p[i].Position;

                    samples[i * 2] = point.x;
                    samples[i * 2 + 1] = point.y;
                    low = Vector2.Min(low, point);
                    high = Vector2.Max(high, point);
                }

                int length = path.p.Length - 1;
                var strip = new WalkingStrip(id, 0, length, length, path.step, samples, 0);

                index.Add(strip, low, high, WalkingStrip.Radius + 1);
            }
        }

        internal void Sidewalks(Vector2 eye, List<WalkingStrip> local)
        {
            local.Clear();

            foreach (var path in index.At(eye))
            {
                if (path.Near(eye))
                {
                    local.Add(path);
                }
            }
        }
    }
}
