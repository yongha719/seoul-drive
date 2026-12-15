using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static class SurfaceBake
    {
        internal const string Output = "Artifacts/Teheran.sdb";

        sealed class HumpPages
        {
            readonly List<RoadHump>[] pages;

            internal int Peak { get; private set; }

            internal HumpPages(SurfaceGrid source, int columns, int rows)
            {
                pages = new List<RoadHump>[columns * rows];

                foreach (var hump in source.Humps.humps)
                {
                    if (hump.rise == 0)
                    {
                        continue;
                    }

                    // Assign to every page touched by the footprint. Each
                    // wheel can query its own page without a neighbour fetch.
                    var along = hump.Along * (.5f * hump.length);
                    var across = hump.Right * (.5f * hump.width);
                    var center = hump.Center - new Vector2(source.X, source.Z);
                    var reach = new Vector2(
                        Mathf.Abs(along.x) + Mathf.Abs(across.x) + .001f,
                        Mathf.Abs(along.y) + Mathf.Abs(across.y) + .001f
                    );
                    var lo = Vector2Int.FloorToInt((center - reach) / SurfaceTiles.Side);
                    var hi = Vector2Int.FloorToInt((center + reach) / SurfaceTiles.Side);

                    if (lo.x < 0 || lo.y < 0 || hi.x >= columns || hi.y >= rows)
                    {
                        throw new InvalidDataException("방지턱이 노면 범위를 벗어납니다.");
                    }

                    for (int z = lo.y; z <= hi.y; z++)
                    {
                        for (int x = lo.x; x <= hi.x; x++)
                        {
                            var local = pages[z * columns + x] ??= new List<RoadHump>();

                            local.Add(hump);
                            Peak = Math.Max(Peak, local.Count);
                        }
                    }
                }
            }

            internal void Append(int tile, BinaryWriter writer)
            {
                var local = pages[tile];

                writer.Write(local?.Count ?? 0);

                if (local == null)
                {
                    return;
                }

                foreach (var hump in local)
                {
                    writer.Write(hump.x);
                    writer.Write(hump.z);
                    writer.Write(hump.dx);
                    writer.Write(hump.dz);
                    writer.Write(hump.length);
                    writer.Write(hump.width);
                    writer.Write(hump.rise);
                }
            }
        }

        internal static void Write(SurfaceGrid source, WalkingSource paths)
        {
            using var stream = File.Create(Output);
            using var writer = new BinaryWriter(stream);

            writer.Write(SurfaceTiles.Signature);
            writer.Write(SurfaceTiles.Side);
            writer.Write(source.X);
            writer.Write(source.Z);
            writer.Write(source.Step);
            writer.Write(source.Width);
            writer.Write(source.Length);
            writer.Write(source.MinZ);
            writer.Write(source.RowSize);
            writer.Write(source.Strips.Length);

            long limit = stream.Position;
            int cells = SurfaceTiles.Side / source.Step;
            int columns = (source.Width - 2) / cells + 1;
            int rows = (source.Length - 2) / cells + 1;
            var walking = new SidewalkBake(source, paths, columns, rows);
            var humps = new HumpPages(source, columns, rows);
            int largest = 0;

            CheckCoverage(source, columns);
            writer.Write(0);
            writer.Write(walking.Peak);
            writer.Write(humps.Peak);

            long directory = stream.Position;
            long offset = directory + (long)rows * columns * SurfaceTiles.RecordBytes;

            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    int index = row * columns + column;
                    var bytes = Encode(source, column, row, cells, walking, humps, index);
                    uint checksum = SurfaceTiles.Checksum(bytes, bytes.Length);

                    stream.Position = offset;
                    writer.Write(bytes);

                    stream.Position = directory + (long)index * SurfaceTiles.RecordBytes;
                    writer.Write(offset);
                    writer.Write(bytes.Length);
                    writer.Write(checksum);

                    offset += bytes.Length;
                    largest = Math.Max(largest, bytes.Length);
                }
            }

            stream.Position = limit;
            writer.Write(largest);
        }

        static void CheckCoverage(SurfaceGrid source, int columns)
        {
            int east = source.X + columns * SurfaceTiles.Side;

            foreach (var strip in source.Strips)
            {
                if (strip.Length == 0)
                {
                    continue;
                }

                if (strip.Length % 2 != 0 || strip[0] < source.X || strip[^1] >= east)
                {
                    throw new InvalidDataException("Road interval outside the terrain extent");
                }

                for (int i = 1; i < strip.Length; i++)
                {
                    if (strip[i] < strip[i - 1])
                    {
                        throw new InvalidDataException("Unordered street intervals");
                    }
                }
            }
        }

        static byte[] Encode(
            SurfaceGrid source, int column, int row, int cells,
            SidewalkBake walking, HumpPages humps, int tile)
        {
            int left = source.X + column * SurfaceTiles.Side;
            int right = left + SurfaceTiles.Side;
            int rows = Mathf.RoundToInt(SurfaceTiles.Side / source.RowSize);
            int start = row * rows + Mathf.RoundToInt((source.Z - source.MinZ) / source.RowSize);
            int rowBytes = (rows + 1) * 4;

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);

            stream.Position = rowBytes;

            // A one-sample overlap allows interpolation without loading a neighbour.
            for (int z = 0; z <= cells; z++)
            {
                int iz = Mathf.Min(row * cells + z, source.Length - 1);

                for (int x = 0; x <= cells; x++)
                {
                    int ix = Mathf.Min(column * cells + x, source.Width - 1);

                    writer.Write(source.Heights[iz * source.Width + ix]);
                }
            }

            int[] index = new int[rows + 1];

            for (int i = 0; i < rows; i++)
            {
                int at = start + i;

                index[i] = (int)(stream.Position - rowBytes) / 4;

                if (at < 0 || at >= source.Strips.Length)
                {
                    continue;
                }

                var strip = source.Strips[at];

                // Include complete intervals on both sides of a seam. Never
                // round the endpoints of a cross-section to the page border.
                for (int k = 0; k < strip.Length; k += 2)
                {
                    if (strip[k + 1] >= left && strip[k] <= right)
                    {
                        writer.Write(strip[k]);
                        writer.Write(strip[k + 1]);
                    }
                }
            }

            index[rows] = (int)(stream.Position - rowBytes) / 4;
            walking.Append(tile, writer);
            humps.Append(tile, writer);
            stream.Position = 0;

            foreach (int at in index)
            {
                writer.Write(at);
            }

            return stream.ToArray();
        }
    }
}
