using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    [Serializable]
    internal sealed class DistrictNetwork
    {
        // A node retains its global OSM identifier even when its local point was
        // aligned to a surveyed lane. The turn table distinguishes arrival paths.
        [Serializable]
        internal sealed class Way
        {
            public long id;
            public bool major;
            public bool oneWay;
            public string name;
        }

        [Serializable]
        internal sealed class Arc
        {
            public int road, a, b;
            public int[] next;
        }

        public int version;
        public string id;
        public int epsg;
        public double easting, northing, rotation;
        public Way[] roads;
        public MapPoint[] points;
        public long[] nodeIds;
        public Arc[] arcs;

        internal DistrictFrame Frame => new DistrictFrame(easting, northing, rotation);

        public static DistrictNetwork Load()
        {
            string data = File.ReadAllText("Assets/Editor/GeometrySource/District.json");
            var district = JsonUtility.FromJson<DistrictNetwork>(data);

            if (district.version != 1 || district.epsg != 5186 || district.points.Length != district.nodeIds.Length)
            {
                throw new InvalidDataException("경로망의 버전과 기준 좌표를 확인해 주세요.");
            }

            return district;
        }
    }

    // Only pin placement and recalculation run a search. Following a highlighted
    // route uses its own short polyline and does not touch the search buffers.
    internal sealed class StreetGraph : IStreetRouter
    {
        internal readonly struct Piece
        {
            public readonly Vector2 start, end, direction;
            public readonly float length;
            public readonly string name;
            public readonly bool major;

            public Piece(Vector2 a, Vector2 b, string street, bool artery)
            {
                start = a;
                end = b;
                length = Vector2.Distance(a, b);
                direction = (b - a).normalized;
                name = street;
                major = artery;
            }

            public float Along(Vector2 point)
            {
                return Mathf.Clamp(Vector2.Dot(point - start, direction), 0, length);
            }

            public Vector2 Nearest(Vector2 point)
            {
                return start + direction * Along(point);
            }
        }

        readonly struct Candidate
        {
            public readonly int index;
            public readonly float cost;
            public readonly float rank;

            public Candidate(int index, float cost, float rank)
            {
                this.index = index;
                this.cost = cost;
                this.rank = rank;
            }
        }

        const float Grid = 48;
        readonly DistrictNetwork district;
        readonly Dictionary<Vector2Int, List<int>> cells = new Dictionary<Vector2Int, List<int>>();
        readonly List<Candidate> queue = new List<Candidate>(192);
        readonly List<int> route = new List<int>(128);
        readonly Piece[] pieces;
        readonly float[] cost;
        readonly int[] parent;
        readonly int[] visited;
        int generation;

        public StreetGraph(DistrictNetwork district)
        {
            this.district = district;
            int count = district.arcs.Length;

            pieces = new Piece[count];
            cost = new float[count];
            parent = new int[count];
            visited = new int[count];

            for (int i = 0; i < count; i++)
            {
                var arc = district.arcs[i];
                var road = district.roads[arc.road];
                var a = district.points[arc.a].Position;
                var b = district.points[arc.b].Position;

                pieces[i] = new Piece(a, b, road.name, road.major);
                Index(i, pieces[i]);
            }
        }

        void Index(int index, Piece piece)
        {
            int steps = Mathf.CeilToInt(piece.length / (Grid * .45f));
            Vector2Int? previous = null;

            for (int i = 0; i <= steps; i++)
            {
                var point = Vector2.Lerp(piece.start, piece.end, i / (float)steps);
                var key = Vector2Int.FloorToInt(point / Grid);

                if (key == previous)
                {
                    continue;
                }

                if (!cells.TryGetValue(key, out var list))
                {
                    list = new List<int>();
                    cells.Add(key, list);
                }

                list.Add(index);
                previous = key;
            }
        }

        int Snap(Vector2 point, Vector2 heading)
        {
            var cell = Vector2Int.FloorToInt(point / Grid);
            bool driving = heading.sqrMagnitude > .1f;
            float closest = float.MaxValue;
            int match = -1;

            for (int x = -1; x <= 1; x++)
            {
                for (int z = -1; z <= 1; z++)
                {
                    if (!cells.TryGetValue(cell + new Vector2Int(x, z), out var options))
                    {
                        continue;
                    }

                    foreach (int index in options)
                    {
                        Piece piece = pieces[index];
                        float distance = Vector2.Distance(piece.Nearest(point), point);
                        float limit = piece.major ? 24 : 10;

                        if (distance > limit)
                        {
                            continue;
                        }

                        float alignment = Vector2.Dot(heading, piece.direction);
                        float score = distance + (driving ? 13 * (1 - alignment) : 0);

                        if (score < closest)
                        {
                            closest = score;
                            match = index;
                        }
                    }
                }
            }

            return match;
        }

        bool SameRoad(int i, int j, bool directed)
        {
            var left = district.arcs[i];
            var right = district.arcs[j];

            return left.road == right.road &&
                (left.a == right.a && left.b == right.b || !directed && left.a == right.b && left.b == right.a);
        }

        public bool Find(
            Vector2 position,
            Vector2 heading,
            Vector2 target,
            List<Piece> path,
            Vector2 arrivalHeading = default)
        {
            int first = Snap(position, heading);
            int goal = Snap(target, arrivalHeading);
            bool directed = arrivalHeading.sqrMagnitude > .1f;

            if (first < 0 || goal < 0 || directed && Vector2.Dot(pieces[goal].direction, arrivalHeading) < .8f)
            {
                return false;
            }

            Piece road = pieces[first];
            Vector2 start = road.Nearest(position);
            Vector2 finish = pieces[goal].Nearest(target);

            if (Vector2.Distance(start, finish) < 5)
            {
                return false;
            }

            if (SameRoad(first, goal, directed) && road.Along(start) < road.Along(finish))
            {
                path.Clear();
                path.Add(new Piece(start, finish, road.name, road.major));

                return true;
            }

            // Search arriving arcs instead of bare intersections. This preserves
            // one-way roads, turn bans and the approach to a divided crossing.
            generation++;
            queue.Clear();
            EnqueueTurns(first, -1, Vector2.Distance(start, road.end), finish);

            while (queue.Count > 0)
            {
                var next = Pop();
                int index = next.index;

                if (next.cost > cost[index])
                {
                    continue;
                }

                if (SameRoad(index, goal, directed))
                {
                    Trace(first, index, start, finish, path);

                    return path.Count > 0;
                }

                float length = pieces[index].length;
                float timeWeight = pieces[index].major ? 1 : 1.37f;

                EnqueueTurns(index, index, next.cost + length * timeWeight, finish);
            }

            return false;
        }

        void EnqueueTurns(int from, int prior, float travelled, Vector2 goal)
        {
            var origin = pieces[from];

            foreach (int index in district.arcs[from].next)
            {
                Piece next = pieces[index];
                float angle = Vector2.Dot(origin.direction, next.direction);
                float adjustment = 0;

                if (angle < .72f)
                {
                    bool right = Vector2.Dot(Plan.Right(origin.direction), next.direction) > 0;

                    adjustment = right ? 22 : 51;
                }

                float total = travelled + adjustment;

                if (visited[index] == generation && cost[index] <= total)
                {
                    continue;
                }

                visited[index] = generation;
                cost[index] = total;
                parent[index] = prior;

                float estimate = Vector2.Distance(next.start, goal);
                Push(new Candidate(index, total, total + estimate));
            }
        }

        void Trace(int first, int last, Vector2 start, Vector2 end, List<Piece> path)
        {
            route.Clear();

            for (int at = last; at >= 0; at = parent[at])
            {
                route.Add(at);
            }

            route.Add(first);
            path.Clear();

            for (int i = route.Count - 1; i >= 0; i--)
            {
                var piece = pieces[route[i]];
                var a = i == route.Count - 1 ? start : piece.start;
                var b = i == 0 ? end : piece.end;

                if ((a - b).sqrMagnitude > .0001f)
                {
                    path.Add(new Piece(a, b, piece.name, piece.major));
                }
            }
        }

        // Unity's .NET profile does not expose PriorityQueue. Keep heap storage
        // between searches so a missed turn does not allocate a node per arc.
        void Push(Candidate value)
        {
            int i = queue.Count;

            queue.Add(value);

            while (i > 0)
            {
                int p = (i - 1) / 2;

                if (queue[p].rank <= value.rank)
                {
                    break;
                }

                queue[i] = queue[p];
                i = p;
            }

            queue[i] = value;
        }

        Candidate Pop()
        {
            Candidate result = queue[0];
            Candidate tail = queue[^1];

            queue.RemoveAt(queue.Count - 1);

            if (queue.Count == 0)
            {
                return result;
            }

            int i = 0;

            while (i * 2 + 1 < queue.Count)
            {
                int child = i * 2 + 1;

                if (child + 1 < queue.Count && queue[child + 1].rank < queue[child].rank)
                {
                    child++;
                }

                if (tail.rank <= queue[child].rank)
                {
                    break;
                }

                queue[i] = queue[child];
                i = child;
            }

            queue[i] = tail;

            return result;
        }
    }
}
