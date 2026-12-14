using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace SeoulDrive
{
    [Serializable]
    public struct MapPoint
    {
        public float x, z;
        public Vector2 Position => new Vector2(x, z);
    }

    [Serializable]
    public sealed class PaintLine
    {
        public string id;
        public int k, sub;
        public bool active;
        public MapPoint[] p;
    }

    [Serializable]
    public sealed class StreetObject
    {
        public string layer, id, name;
        public float angle, length;
        public int k, count, back, reverse;
        public MapPoint[] p;
        public Vector2 Position => p[0].Position;
    }

    [Serializable]
    public sealed class Walk
    {
        public MapPoint a, b;
        public string id;
    }

    [Serializable]
    public sealed class RoadData
    {
        public PaintLine[] paint;
        public StreetObject[] markers;
        public Walk[] walks;
        public PaintLine[] islands;
    }

    [Serializable]
    public sealed class Building
    {
        public long id;
        public string name, use;
        public float levels, height, near, area;
        public MapPoint[] p;
    }

    [Serializable]
    public sealed class StreetPoint
    {
        public string kind, name;
        public float x, z;
    }

    [Serializable]
    public sealed class City
    {
        public Building[] buildings;
        public StreetPoint[] points;
    }

    public static class Plan
    {
        public static Vector2 Forward(float radians)
        {
            return new Vector2(Mathf.Sin(radians), Mathf.Cos(radians));
        }

        public static Vector2 Right(Vector2 forward)
        {
            return new Vector2(forward.y, -forward.x);
        }

        public static float Heading(Vector2 forward)
        {
            return Mathf.Atan2(forward.x, forward.y);
        }

        public static float Cross(Vector2 a, Vector2 b)
        {
            return a.x * b.y - a.y * b.x;
        }

        public static Vector3 InSpace(Vector2 flat, float height = 0)
        {
            return new Vector3(flat.x, height, flat.y);
        }

        public static Vector2 Xz(this Vector3 location)
        {
            return new Vector2(location.x, location.z);
        }

        public static float Side(Vector2 a, Vector2 b, Vector2 point)
        {
            return Cross(b - a, point - a);
        }

        public static bool Crosses(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            return Side(a, b, c) * Side(a, b, d) < 0 &&
                Side(c, d, a) * Side(c, d, b) <= 0;
        }

        public static float DistanceTo(Vector2 a, Vector2 b, Vector2 point)
        {
            var edge = b - a;
            float t = Vector2.Dot(point - a, edge) / Mathf.Max(.00001f, edge.sqrMagnitude);

            return (point - (a + edge * Mathf.Clamp01(t))).magnitude;
        }
    }

    public sealed class Ground
    {
        readonly int xOrigin, zOrigin, step, width, length;
        readonly float[] heights;
        readonly int minZ;
        readonly float rowSize;
        readonly float[][] strips;
        public Vector2[][] Surfaces { get; private set; }
        public Vector2[][] Edges { get; private set; }
        public RoadData Road { get; }
        public LaneIndex Lines { get; }

        public Ground()
        {
            Road = JsonUtility.FromJson<RoadData>(Resources.Load<TextAsset>("Route/Road").text);
            Lines = new LaneIndex(Road.paint);

            using var stream = new MemoryStream(Resources.Load<TextAsset>("Route/Ground").bytes, false);
            using var file = new BinaryReader(stream);

            if (Encoding.ASCII.GetString(file.ReadBytes(4)) != "SD02")
            {
                throw new InvalidDataException("맵과 플레이어 버전이 다릅니다.");
            }

            xOrigin = file.ReadInt32();
            zOrigin = file.ReadInt32();
            step = file.ReadInt32();
            width = file.ReadInt32();
            length = file.ReadInt32();
            heights = ReadFloats(file, width * length);
            minZ = file.ReadInt32();
            rowSize = file.ReadSingle();
            strips = new float[file.ReadInt32()][];

            for (int i = 0; i < strips.Length; i++)
            {
                strips[i] = ReadFloats(file, file.ReadInt32());
            }

            Surfaces = ReadGeometry(file);
            Edges = ReadGeometry(file);

            if (stream.Position != stream.Length)
            {
                throw new InvalidDataException("도로 데이터 크기가 일치하지 않습니다.");
            }
        }

        static float[] ReadFloats(BinaryReader file, int count)
        {
            var output = new float[count];
            int size = count * sizeof(float);

            Buffer.BlockCopy(file.ReadBytes(size), 0, output, 0, size);

            return output;
        }

        static Vector2[][] ReadGeometry(BinaryReader file)
        {
            var arrays = new Vector2[file.ReadInt32()][];

            for (int i = 0; i < arrays.Length; i++)
            {
                arrays[i] = new Vector2[file.ReadInt32()];

                for (int j = 0; j < arrays[i].Length; j++)
                {
                    arrays[i][j] = new Vector2(file.ReadSingle(), file.ReadSingle());
                }
            }

            return arrays;
        }

        public void ReleaseMeshData()
        {
            Surfaces = null;
            Edges = null;
        }

        public float Height(Vector2 pos)
        {
            float x = Mathf.Clamp((pos.x - xOrigin) / step, 0, width - 1.01f);
            float z = Mathf.Clamp((pos.y - zOrigin) / step, 0, length - 1.01f);
            int i = (int)z * width + (int)x;
            float tx = x - (int)x;
            float lower = Mathf.LerpUnclamped(heights[i], heights[i + 1], tx);
            float upper = Mathf.LerpUnclamped(heights[i + width], heights[i + width + 1], tx);

            return Mathf.LerpUnclamped(lower, upper, z - (int)z);
        }

        public float Grade(Vector2 pos, Vector2 direction)
        {
            return (Height(pos + direction * 2) - Height(pos - direction * 2)) * .25f;
        }

        public Vector3 At(Vector2 pos, float lift = 0)
        {
            return Plan.InSpace(pos, Height(pos) + lift);
        }

        public Vector3 Up(Vector2 pos)
        {
            return new Vector3(-Grade(pos, Vector2.right), 1, -Grade(pos, Vector2.up)).normalized;
        }

        public Quaternion Orientation(Vector2 pos, Vector2 forward)
        {
            var direction = Plan.InSpace(forward, Grade(pos, forward));

            return Quaternion.LookRotation(direction, Up(pos));
        }

        public bool Paved(Vector2 pos)
        {
            int row = Mathf.RoundToInt((pos.y - minZ) / rowSize);

            if (row < 0 || row >= strips.Length)
            {
                return false;
            }

            float[] xs = strips[row];

            for (int i = 1; i < xs.Length; i += 2)
            {
                if (pos.x >= xs[i - 1] && pos.x <= xs[i])
                {
                    return true;
                }
            }

            return false;
        }

        public bool Fits(Vector2 center, Vector2 forward)
        {
            Vector2 side = Plan.Right(forward) * .86f;
            Vector2 front = center + forward * 1.96f;
            Vector2 rear = center - forward * 1.96f;

            return Paved(front - side) && Paved(front + side)
                && Paved(rear - side) && Paved(rear + side);
        }
    }

    public sealed class LaneIndex
    {
        public readonly struct Stripe
        {
            public readonly Vector2 a, b, axis;
            public readonly int kind;
            public readonly bool solid;

            public Stripe(PaintLine paint, int i)
            {
                a = paint.p[i - 1].Position;
                b = paint.p[i].Position;
                axis = (b - a).normalized;
                kind = paint.k;
                solid = kind == 8 || kind == 1 || (kind == 6 && paint.sub == 1);
            }
        }

        public struct Lane
        {
            public float left, right;
            public bool HasBoth => left < 5.2f && right < 5.2f && left + right > 2.10f;
            public float Deviation => (left - right) * .5f;
            public float Width => left + right;
        }

        const int Size = 16;
        readonly Dictionary<Vector2Int, List<Stripe>> sections = new Dictionary<Vector2Int, List<Stripe>>();

        static Vector2Int Cell(Vector2 p)
        {
            return Vector2Int.FloorToInt(p / Size);
        }

        public LaneIndex(PaintLine[] data)
        {
            foreach (var paint in data)
            {
                if (paint.k == 4 || paint.k == 12 || paint.k == 15)
                {
                    continue;
                }

                for (int i = 1; i < paint.p.Length; i++)
                {
                    var line = new Stripe(paint, i);
                    var min = Cell(Vector2.Min(line.a, line.b) - Vector2.one * 6);
                    var max = Cell(Vector2.Max(line.a, line.b) + Vector2.one * 6);

                    for (int x = min.x; x <= max.x; x++)
                    {
                        for (int z = min.y; z <= max.y; z++)
                        {
                            var key = new Vector2Int(x, z);

                            if (!sections.TryGetValue(key, out var list))
                            {
                                list = new List<Stripe>();
                                sections.Add(key, list);
                            }

                            list.Add(line);
                        }
                    }
                }
            }
        }

        public Lane Measure(Vector2 center, Vector2 forward)
        {
            var result = new Lane { left = 99, right = 99 };

            if (!sections.TryGetValue(Cell(center), out var items))
            {
                return result;
            }

            foreach (var line in items)
            {
                if (Mathf.Abs(Vector2.Dot(line.axis, forward)) < .85f)
                {
                    continue;
                }

                var a = line.a - center;
                var b = line.b - center;
                float before = Vector2.Dot(forward, a);
                float after = Vector2.Dot(forward, b);

                if (before * after > 0 || Mathf.Abs(after - before) < .0001f)
                {
                    continue;
                }

                var hit = Vector2.Lerp(a, b, -before / (after - before));
                float offset = Vector2.Dot(Plan.Right(forward), hit);

                if (offset < 0)
                {
                    result.left = Mathf.Min(result.left, -offset);
                }
                else
                {
                    result.right = Mathf.Min(result.right, offset);
                }
            }

            return result;
        }

        public bool Crossed(Vector2 oldPosition, Vector2 newPosition, out Stripe crossing)
        {
            crossing = default;

            if (!sections.TryGetValue(Cell(newPosition), out var items))
            {
                return false;
            }

            foreach (var line in items)
            {
                if (Plan.Crosses(oldPosition, newPosition, line.a, line.b))
                {
                    crossing = line;

                    return true;
                }
            }

            return false;
        }
    }
}
