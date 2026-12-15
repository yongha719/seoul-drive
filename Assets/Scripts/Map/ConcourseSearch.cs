using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    internal sealed partial class ConcoursePlan
    {
        const float Cell = .62f;
        const int Half = 70;
        const int Side = 2 * Half + 1;
        const float Radius = Cell * (Half - 3);
        const int Center = Side * Half + Half;
        readonly RouteSearch search = new RouteSearch();
        readonly sbyte[] room = new sbyte[Side * Side];
        readonly Dictionary<int, Lobby> targets = new Dictionary<int, Lobby>();
        readonly List<int> stops = new List<int>();
        readonly List<Vector2> line = new List<Vector2>();
        readonly List<Vector2> bends = new List<Vector2>();
        Vector2 start;

        int Node(Vector2 point)
        {
            var delta = (point - start) / Cell;

            return Center + Mathf.RoundToInt(delta.x) + Side * Mathf.RoundToInt(delta.y);
        }

        Vector2 CenterOf(int index)
        {
            return start + Cell * new Vector2(index % Side - Half, index / Side - Half);
        }

        bool EnoughRoom(int index)
        {
            if (room[index] != 0)
            {
                return room[index] > 0;
            }

            var point = CenterOf(index);
            bool open = layout.Clear(point, 1.11f);

            if (open)
            {
                foreach (var f in fixtures.At(point))
                {
                    if (Plan.DistanceTo(f.a, f.b, point) < f.width)
                    {
                        open = false;

                        break;
                    }
                }
            }

            if (open)
            {
                const float margin = .68f;

                open = Margin(point + Vector2.right * margin) &&
                    Margin(point - Vector2.right * margin) &&
                    Margin(point + Vector2.up * margin) &&
                    Margin(point - Vector2.up * margin);
            }

            room[index] = (sbyte)(open ? 1 : -1);

            return open;
        }

        bool Margin(Vector2 point)
        {
            return !ground.Paved(point) && !layout.InsideBuilding(point);
        }

        bool FindWay(StationStair stair, out Lobby hall, out Vector2[] samples, out float pitch)
        {
            hall = default;
            samples = null;
            pitch = 0;
            start = stair.top + stair.axis * 2.1f;

            System.Array.Clear(room, 0, room.Length);
            targets.Clear();
            search.Clear();

            foreach (var item in destinations.At(stair.top))
            {
                float range = (item.point - start).sqrMagnitude;

                if (range < 5 * 5 || range > Radius * Radius || doors.Contains(item.Key))
                {
                    continue;
                }

                int index = Node(item.point + item.normal * 1.62f);

                if (EnoughRoom(index))
                {
                    targets[index] = item;
                }
            }

            if (targets.Count == 0 || !EnoughRoom(Center))
            {
                return false;
            }

            search.Offer(Center, -1, 0);

            while (search.Take(out int node, out double cost))
            {
                if (cost > Radius + 8)
                {
                    break;
                }

                if (targets.TryGetValue(node, out var target))
                {
                    search.Trace(node, stops);

                    if (BuildRoute(stair, target, out samples, out pitch))
                    {
                        hall = target;

                        return true;
                    }
                }

                if (node < Side || node >= room.Length - Side || node % Side == 0 || node % Side == Side - 1)
                {
                    continue;
                }

                for (int y = -1; y <= 1; y++)
                {
                    for (int x = -1; x <= 1; x++)
                    {
                        int next = node + x + y * Side;

                        if (next == node || !EnoughRoom(next))
                        {
                            continue;
                        }

                        float move = x == 0 || y == 0 ? Cell : 1.414214f * Cell;

                        search.Offer(next, node, cost + move);
                    }
                }
            }

            return false;
        }

        bool BuildRoute(StationStair stair, Lobby door, out Vector2[] samples, out float pitch)
        {
            line.Clear();
            line.Add(stair.top);

            int direction = 0;

            for (int i = 1; i < stops.Count; i++)
            {
                int step = stops[i] - stops[i - 1];

                if (step != direction)
                {
                    line.Add(CenterOf(stops[i - 1]));
                    direction = step;
                }
            }

            line.Add(door.point + door.normal * 1.62f);
            line.Add(door.point);

            RoundBends();
            samples = Sample(out pitch);

            if (pitch < .13f || samples.Length > 512)
            {
                return false;
            }

            var raw = samples;

            foreach (int strength in Smoothing)
            {
                RoundPath(raw, strength);
                samples = Sample(out pitch);

                if (Fits(samples, pitch))
                {
                    return true;
                }
            }

            return false;
        }

        static readonly int[] Smoothing = { 12, 7, 4, 2 };

        // Low-pass the centreline at walking scale. Keep the first and last
        // steps perpendicular to their thresholds and re-measure arclength
        // after each fit, so a bend never sends a person through a wall.
        void RoundPath(Vector2[] points, int rounds)
        {
            var path = (Vector2[])points.Clone();

            for (int pass = 0; pass < rounds; pass++)
            {
                var a = path[0];
                var b = path[1];

                for (int i = 2; i < path.Length - 2; i++)
                {
                    var center = path[i];
                    var smooth = (a + b + center + path[i + 1] + path[i + 2]) / 5;

                    if (i > 2 && i < path.Length - 3)
                    {
                        path[i] = smooth;
                    }

                    a = b;
                    b = center;
                }
            }

            bends.Clear();
            bends.AddRange(path);
        }

        bool Fits(Vector2[] samples, float pitch)
        {
            // Test both files of pedestrians after smoothing. Reject a route
            // if a turn would cut a corner or cross a bus or taxi waiting area.
            var path = new StationRoute(samples, pitch, 0, 0, Vector3.zero, Vector3.zero);

            var before = path.Forward(0);

            for (float distance = 0; distance < path.Length; distance += .10f)
            {
                Vector2 tangent = path.Forward(distance);

                if (Vector2.Dot(tangent, before) < .9865f)
                {
                    return false;
                }

                before = tangent;

                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vector2 p = path.Position(distance, .46f * sign);

                    var tail = path.Position(distance - 1.7f, .46f * sign);

                    if ((tail - p).sqrMagnitude < .82f * .82f ||
                        distance < path.Length - .57f && !layout.Clear(p, .47f))
                    {
                        return false;
                    }
                }
            }

            for (int i = 1; i < samples.Length; i++)
            {
                if ((samples[i] - samples[i - 1]).sqrMagnitude < .63f * pitch * pitch)
                {
                    return false;
                }
            }

            return true;
        }

        void RoundBends()
        {
            bends.Clear();
            bends.Add(line[0]);

            for (int i = 1; i < line.Count - 1; i++)
            {
                var corner = line[i];
                var before = line[i - 1] - corner;
                var after = line[i + 1] - corner;
                float trim = .47f * Mathf.Min(3, Mathf.Min(before.magnitude, after.magnitude));
                var a = corner + before.normalized * trim;
                var b = corner + after.normalized * trim;

                for (int k = 0; k <= 5; k++)
                {
                    float t = k / 5f;
                    Vector2 low = Vector2.Lerp(a, corner, t);
                    Vector2 high = Vector2.Lerp(corner, b, t);

                    bends.Add(Vector2.Lerp(low, high, t));
                }
            }

            bends.Add(line[line.Count - 1]);
        }

        Vector2[] Sample(out float pitch)
        {
            float length = 0;

            for (int i = 1; i < bends.Count; i++)
            {
                length += Vector2.Distance(bends[i - 1], bends[i]);
            }

            int count = Mathf.CeilToInt(length / .245f);
            int upper = 1;
            float origin = 0;
            float span = Vector2.Distance(bends[0], bends[1]);
            var points = new Vector2[count + 1];

            pitch = length / count;
            points[0] = bends[0];

            for (int i = 1; i < count; i++)
            {
                float distance = pitch * i;

                while (origin + span < distance && upper < bends.Count - 1)
                {
                    origin += span;
                    upper++;
                    span = Vector2.Distance(bends[upper - 1], bends[upper]);
                }

                points[i] = Vector2.Lerp(bends[upper - 1], bends[upper], (distance - origin) / span);
            }

            points[count] = bends[bends.Count - 1];

            return points;
        }
    }
}
