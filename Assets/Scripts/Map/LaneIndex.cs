using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    public sealed class LaneIndex
    {
        public readonly struct Stripe
        {
            public readonly Vector2 a, b, axis;
            public readonly int kind;
            public readonly bool solid;

            public Stripe(PaintLine paint, int i)
                : this(paint.p[i - 1].Position, paint.p[i].Position, paint.k,
                    paint.k == 8 || paint.k == 1 || (paint.k == 6 && paint.sub == 1))
            {
            }

            internal Stripe(Vector2 start, Vector2 end, int code, bool continuous)
            {
                a = start;
                b = end;
                axis = (b - a).normalized;
                kind = code;
                solid = continuous;
            }
        }

        public struct Lane
        {
            public float left, right;
            public bool HasBoth => left < 5.2f && right < 5.2f && left + right > 2.10f;
            public float Deviation => (left - right) * .5f;
            public float Width => left + right;
        }

        // A 256 m square holds 16 x 16 lookup cells. Each cell is one
        // contiguous slice of stripe numbers, in survey order.
        internal const int CellsPerSide = 16;
        internal const int CellsPerPage = CellsPerSide * CellsPerSide;
        const int Size = 16;

        internal sealed class Page
        {
            internal readonly int[] start = new int[CellsPerPage + 1];
            internal int[] indices;

            internal void Allocate()
            {
                for (int i = 1; i < start.Length; i++)
                {
                    start[i] += start[i - 1];
                }

                indices = new int[start[CellsPerPage]];
            }
        }

        internal readonly Dictionary<Vector2Int, Page> Pages = new Dictionary<Vector2Int, Page>();
        internal readonly Stripe[] Stripes;
        internal int Cells { get; private set; }
        internal int References { get; private set; }
        internal int Bytes => Stripes.Length * 32 +
            (References + (CellsPerPage + 1) * Pages.Count) * sizeof(int);

        static Vector2Int Cell(Vector2 p) => Vector2Int.FloorToInt(p / Size);

        // Arithmetic shift and mask also partition the area west and north
        // of the origin. A negative station must round down, not toward zero.
        static Vector2Int Key(int x, int z) => new Vector2Int(x >> 4, z >> 4);

        static int Slot(int x, int z) => (z & 15) * CellsPerSide + (x & 15);

        public LaneIndex(PaintLine[] data)
        {
            var segments = new List<Stripe>();

            foreach (var paint in data)
            {
                if (paint.k == 4 || paint.k == 12 || paint.k == 15)
                {
                    continue;
                }

                for (int i = 1; i < paint.p.Length; i++)
                {
                    segments.Add(new Stripe(paint, i));
                }
            }

            Stripes = segments.ToArray();

            // Count the entries first. Fill from the back so that the same
            // offsets serve as write cursors, then become the start indices.
            for (int i = 0; i < Stripes.Length; i++)
            {
                Add(i, true);
            }

            foreach (var page in Pages.Values)
            {
                page.Allocate();
                References += page.indices.Length;
            }

            for (int i = Stripes.Length - 1; i >= 0; i--)
            {
                Add(i, false);
            }
        }

        void Add(int index, bool count)
        {
            var line = Stripes[index];
            var min = Cell(Vector2.Min(line.a, line.b) - Vector2.one * 6);
            var max = Cell(Vector2.Max(line.a, line.b) + Vector2.one * 6);

            for (int x = min.x; x <= max.x; x++)
            {
                for (int z = min.y; z <= max.y; z++)
                {
                    var key = Key(x, z);
                    int cell = Slot(x, z);

                    if (!Pages.TryGetValue(key, out var page))
                    {
                        page = new Page();
                        Pages.Add(key, page);
                    }

                    if (count)
                    {
                        if (page.start[cell] == 0)
                        {
                            Cells++;
                        }

                        page.start[cell]++;
                    }
                    else
                    {
                        int offset = --page.start[cell];

                        page.indices[offset] = index;
                    }
                }
            }
        }

        internal LaneIndex(BinaryReader file)
        {
            int count = RoadMarkings.Count(file, 1000000);

            Stripes = new Stripe[count];

            for (int i = 0; i < Stripes.Length; i++)
            {
                var a = new Vector2(file.ReadSingle(), file.ReadSingle());
                var b = new Vector2(file.ReadSingle(), file.ReadSingle());

                Stripes[i] = new Stripe(a, b, file.ReadByte(), file.ReadBoolean());
            }

            int blocks = RoadMarkings.Count(file, 65536);

            for (int i = 0; i < blocks; i++)
            {
                var key = new Vector2Int(file.ReadInt32(), file.ReadInt32());
                var page = new Page();

                for (int j = 1; j <= CellsPerPage; j++)
                {
                    int entries = file.ReadUInt16();

                    page.start[j] = page.start[j - 1] + entries;
                    Cells += entries > 0 ? 1 : 0;
                }

                int length = page.start[CellsPerPage];

                if (length == 0 || length > 1000000 || length * 4L > file.BaseStream.Length - file.BaseStream.Position)
                {
                    throw new InvalidDataException("차선 격자 크기가 잘못되었습니다.");
                }

                page.indices = new int[length];

                for (int j = 0; j < length; j++)
                {
                    int number = file.ReadInt32();

                    if ((uint)number >= count)
                    {
                        throw new InvalidDataException("차선 번호가 범위를 벗어났습니다.");
                    }

                    page.indices[j] = number;
                }

                References += length;
                Pages.Add(key, page);
            }
        }

        internal ReadOnlySpan<int> At(Vector2 point)
        {
            var cell = Cell(point);

            if (!Pages.TryGetValue(Key(cell.x, cell.y), out var page))
            {
                return default;
            }

            int id = Slot(cell.x, cell.y);
            int first = page.start[id];

            return page.indices.AsSpan(first, page.start[id + 1] - first);
        }

        public Lane Measure(Vector2 center, Vector2 forward)
        {
            var result = new Lane { left = 99, right = 99 };

            foreach (int index in At(center))
            {
                var line = Stripes[index];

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

            foreach (int index in At(newPosition))
            {
                var line = Stripes[index];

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
