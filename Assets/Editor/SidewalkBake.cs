using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal sealed class SidewalkBake
    {
        readonly struct Slice
        {
            internal readonly int id, start, end;

            internal Slice(int id, int start, int end)
            {
                this.id = id;
                this.start = start;
                this.end = end;
            }
        }

        readonly WalkingSource paths;
        readonly List<Slice>[] slices;
        internal int Peak { get; private set; }

        internal SidewalkBake(SurfaceGrid ground, WalkingSource paths, int columns, int levels)
        {
            this.paths = paths;
            slices = new List<Slice>[columns * levels];

            int Cell(MapPoint point)
            {
                int x = Mathf.FloorToInt((point.x - ground.X) / SurfaceTiles.Side);
                int z = Mathf.FloorToInt((point.z - ground.Z) / SurfaceTiles.Side);

                if (x < 0 || x >= columns || z < 0 || z >= levels)
                {
                    throw new InvalidDataException("Pedestrian route outside roadbed");
                }

                return z * columns + x;
            }

            for (int id = 0; id < paths.paths.Length; id++)
            {
                var path = paths.paths[id];
                int part = 0;
                int last = path.p.Length - 1;

                if (path.step < .8f || path.step > 1.5f || last < 1)
                {
                    throw new InvalidDataException($"Unexpected sampling for footpath {id}");
                }

                while (part < last)
                {
                    int at = Cell(path.p[part]);
                    int start = part;

                    do
                    {
                        if ((path.p[part + 1].Position - path.p[part].Position).sqrMagnitude > 1.6f * 1.6f)
                        {
                            throw new InvalidDataException($"Gap in footpath {id} near sample {part}");
                        }

                        part++;
                    }
                    while (part < last && Cell(path.p[part]) == at);

                    var list = slices[at] ??= new List<Slice>();

                    list.Add(new Slice(id, start, part));
                    Peak = Math.Max(Peak, list.Count);
                }
            }
        }

        internal void Append(int tile, BinaryWriter writer)
        {
            var spans = slices[tile];

            writer.Write(spans?.Count ?? 0);

            if (spans == null)
            {
                return;
            }

            foreach (var span in spans)
            {
                var path = paths.paths[span.id];
                int start = Math.Max(span.start - 1, 0);
                int last = Math.Min(span.end + 1, path.p.Length - 1);

                writer.Write(span.id);
                writer.Write(span.start);
                writer.Write(span.end);
                writer.Write(path.p.Length - 1);
                writer.Write(path.step);

                for (int i = start; i <= last; i++)
                {
                    writer.Write(path.p[i].x);
                    writer.Write(path.p[i].z);
                }
            }
        }
    }
}
