using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    // SDB3 stores the exact survey rows and a shared height sample on
    // each border. The directory stays on disk and has fixed-size records.
    // Each tile also carries the footpaths that start a segment inside it.
    // Physics may run before any visual data has arrived at the new location.
    internal sealed class SurfaceTiles : IRoadSurface, IDisposable
    {
        internal const string FileName = "Seoul/Teheran.sdb";
        internal const uint Signature = 0x03424453;
        internal const int Side = 384;
        internal const int Capacity = 20;
        internal const int RecordBytes = 16;

        sealed class Tile
        {
            internal readonly int[] rows;
            internal readonly float[] points;
            internal readonly WalkingStrip[] walks;
            internal readonly RoadHump[] humps;
            internal int walkCount, humpCount;
            internal long recent;
            internal int index;

            internal Tile(int rowCount, int pointCount, int walkLimit, int humpLimit)
            {
                rows = new int[rowCount + 1];
                points = new float[pointCount];
                walks = new WalkingStrip[walkLimit];
                humps = new RoadHump[humpLimit];
            }
        }

        readonly BinaryReader reader;
        readonly Dictionary<int, Tile> cache = new Dictionary<int, Tile>(Capacity);
        readonly Tile[] slots = new Tile[Capacity];
        readonly int xOrigin, zOrigin, step, width, length;
        readonly int minZ, strips, firstRow;
        readonly float rowSize;
        readonly int rows, stride, columns, levels, walkLimit, humpLimit;
        readonly long directory, dataStart;
        readonly byte[] scratch;
        Tile last;
        long revision;

        internal int Loads { get; private set; }
        internal int Count { get; }
        internal int Resident => cache.Count;
        internal int BufferBytes => (Resident + 1) * scratch.Length +
            Resident * (walkLimit * (40 + IntPtr.Size) + humpLimit * RoadHump.Bytes);

        internal static SurfaceTiles Open(string path)
        {
            var file = new BinaryReader(File.OpenRead(path));

            try
            {
                return new SurfaceTiles(file);
            }
            catch
            {
                file.Dispose();

                throw;
            }
        }

        SurfaceTiles(BinaryReader file)
        {
            reader = file;

            if (file.ReadUInt32() != Signature || file.ReadInt32() != Side)
            {
                throw new InvalidDataException("노면 파일 버전이 다릅니다.");
            }

            xOrigin = file.ReadInt32();
            zOrigin = file.ReadInt32();
            step = file.ReadInt32();
            width = file.ReadInt32();
            length = file.ReadInt32();
            minZ = file.ReadInt32();
            rowSize = file.ReadSingle();
            strips = file.ReadInt32();

            int largest = file.ReadInt32();

            walkLimit = file.ReadInt32();
            humpLimit = file.ReadInt32();

            if (step <= 0 || Side % step != 0 || width < 2 || length < 2 ||
                !(rowSize >= .01f && rowSize <= step) || strips <= 0 ||
                walkLimit < 0 || walkLimit > 65536 || humpLimit < 0 || humpLimit > 8192 ||
                largest < 4 || largest > 4 * 1024 * 1024 || largest % 4 != 0)
            {
                throw new InvalidDataException("노면 타일 규격이 잘못되었습니다.");
            }

            firstRow = Mathf.RoundToInt((minZ - zOrigin) / rowSize);
            rows = Mathf.RoundToInt(Side / rowSize);
            stride = Side / step + 1;
            columns = (width - 2) / (stride - 1) + 1;

            levels = (length - 2) / (stride - 1) + 1;

            Count = checked(columns * levels);
            directory = file.BaseStream.Position;
            dataStart = directory + (long)Count * RecordBytes;

            if (dataStart >= file.BaseStream.Length || largest < 4 * (rows + 1 + stride * stride) ||
                firstRow < 0 || firstRow + (long)strips > (long)rows * levels ||
                rows * rowSize != Side || firstRow * rowSize != minZ - zOrigin)
            {
                throw new InvalidDataException("노면 구역의 높이와 단면 범위가 다릅니다.");
            }

            scratch = new byte[largest];
        }

        internal static uint Checksum(byte[] bytes, int length)
        {
            uint hash = 2166136261;

            for (int i = 0; i < length; i++)
            {
                hash = unchecked((hash ^ bytes[i]) * 16777619);
            }

            return hash;
        }

        Tile Find(int index)
        {
            revision++;

            if (last == null || last.index != index)
            {
                if (!cache.TryGetValue(index, out last))
                {
                    last = Load(index);
                }
            }

            last.recent = revision;

            return last;
        }

        Tile Reserve()
        {
            if (cache.Count < Capacity)
            {
                var tile = new Tile(rows, scratch.Length / 4 - rows - 1, walkLimit, humpLimit);

                slots[cache.Count] = tile;

                return tile;
            }

            var oldest = slots[0];

            for (int i = 1; i < slots.Length; i++)
            {
                if (slots[i].recent < oldest.recent)
                {
                    oldest = slots[i];
                }
            }

            cache.Remove(oldest.index);

            return oldest;
        }

        Tile Load(int index)
        {
            var stream = reader.BaseStream;

            stream.Position = directory + (long)index * RecordBytes;

            long offset = reader.ReadInt64();
            int bytes = reader.ReadInt32();
            uint expected = reader.ReadUInt32();
            int rowBytes = (rows + 1) * 4;

            if (offset < dataStart || offset > stream.Length - bytes ||
                bytes < rowBytes + 4 * stride * stride || bytes > scratch.Length || bytes % 4 != 0)
            {
                throw new InvalidDataException("노면 타일 위치나 크기가 잘못되었습니다.");
            }

            stream.Position = offset;

            int complete = 0;

            while (complete < bytes)
            {
                int read = stream.Read(scratch, complete, bytes - complete);

                if (read == 0)
                {
                    throw new EndOfStreamException();
                }

                complete += read;
            }

            if (Checksum(scratch, bytes) != expected)
            {
                throw new InvalidDataException($"노면 타일 {index}이 손상되었습니다.");
            }

            var tile = Reserve();

            Buffer.BlockCopy(scratch, 0, tile.rows, 0, rowBytes);
            Buffer.BlockCopy(scratch, rowBytes, tile.points, 0, bytes - rowBytes);

            if (tile.rows[0] != stride * stride || tile.rows[rows] < tile.rows[0] ||
                tile.rows[rows] >= (bytes - rowBytes) / 4)
            {
                throw new InvalidDataException("노면 단면 수가 맞지 않습니다.");
            }

            ReadWalks(tile, bytes, rowBytes);
            tile.index = index;
            cache.Add(index, tile);
            Loads++;

            return tile;
        }

        void ReadWalks(Tile tile, int bytes, int rowBytes)
        {
            int offset = rowBytes + tile.rows[rows] * 4;
            int count = BitConverter.ToInt32(scratch, offset);

            if (count < 0 || count > walkLimit)
            {
                throw new InvalidDataException("보행 경로 개수가 잘못되었습니다.");
            }

            offset += 4;
            tile.walkCount = count;

            for (int i = 0; i < count; i++)
            {
                if (offset + 20 > bytes)
                {
                    throw new InvalidDataException("보행 경로가 누락되었습니다.");
                }

                int id = BitConverter.ToInt32(scratch, offset);
                int first = BitConverter.ToInt32(scratch, offset + 4);
                int limit = BitConverter.ToInt32(scratch, offset + 8);
                int total = BitConverter.ToInt32(scratch, offset + 12);
                float step = BitConverter.ToSingle(scratch, offset + 16);

                offset += 20;

                if (first < 0 || limit <= first || total < limit || total == int.MaxValue ||
                    !(step >= .8f && step <= 1.5f))
                {
                    throw new InvalidDataException("보행 경로의 범위가 올바르지 않습니다.");
                }

                int points = Math.Min(limit + 1, total) - Math.Max(first - 1, 0) + 1;

                if (points > (bytes - offset) / 8)
                {
                    throw new InvalidDataException("보행 경로 좌표가 누락되었습니다.");
                }

                tile.walks[i] = new WalkingStrip(
                    id, first, limit, total, step, tile.points, (offset - rowBytes) / 4
                );

                offset += points * 8;
            }

            ReadHumps(tile, offset, bytes);
        }

        void ReadHumps(Tile tile, int offset, int bytes)
        {
            if (offset > bytes - 4)
            {
                throw new InvalidDataException("방지턱 정보가 누락되었습니다.");
            }

            int count = BitConverter.ToInt32(scratch, offset);

            offset += 4;

            if (count < 0 || count > humpLimit || bytes - offset != count * RoadHump.Bytes)
            {
                throw new InvalidDataException("방지턱 정보의 크기가 일치하지 않습니다.");
            }

            tile.humpCount = count;

            for (int i = 0; i < count; i++)
            {
                var feature = new RoadHump
                {
                    x = BitConverter.ToSingle(scratch, offset),
                    z = BitConverter.ToSingle(scratch, offset + 4),
                    dx = BitConverter.ToSingle(scratch, offset + 8),
                    dz = BitConverter.ToSingle(scratch, offset + 12),
                    length = BitConverter.ToSingle(scratch, offset + 16),
                    width = BitConverter.ToSingle(scratch, offset + 20),
                    rise = BitConverter.ToSingle(scratch, offset + 24),
                };

                if (!feature.Valid || feature.rise <= 0)
                {
                    throw new InvalidDataException("노면 타일의 방지턱이 올바르지 않습니다.");
                }

                tile.humps[i] = feature;
                offset += RoadHump.Bytes;
            }
        }

        public float Rise(Vector2 pos)
        {
            int x = Mathf.FloorToInt((pos.x - xOrigin) / Side);
            int z = Mathf.FloorToInt((pos.y - zOrigin) / Side);

            if (x < 0 || x >= columns || z < 0 || z >= levels)
            {
                return 0;
            }

            var tile = Find(z * columns + x);

            for (int i = 0; i < tile.humpCount; i++)
            {
                float height = tile.humps[i].Height(pos);

                if (height > 0)
                {
                    return height;
                }
            }

            return 0;
        }

        // Views reference cached samples and are consumed in this display
        // update. The extra two metres cover the longest owning segment.
        internal void Sidewalks(Vector2 eye, List<WalkingStrip> local)
        {
            const float radius = WalkingStrip.Radius + 2;
            int x0 = Math.Max(0, Mathf.FloorToInt((eye.x - radius - xOrigin) / Side));
            int x1 = Math.Min(columns - 1, Mathf.FloorToInt((eye.x + radius - xOrigin) / Side));
            int z0 = Math.Max(0, Mathf.FloorToInt((eye.y - radius - zOrigin) / Side));
            int z1 = Math.Min(levels - 1, Mathf.FloorToInt((eye.y + radius - zOrigin) / Side));

            local.Clear();

            for (int z = z0; z <= z1; z++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    var tile = Find(z * columns + x);

                    for (int i = 0; i < tile.walkCount; i++)
                    {
                        var walk = tile.walks[i];

                        if (walk.Near(eye))
                        {
                            local.Add(walk);
                        }
                    }
                }
            }
        }

        public float Height(Vector2 pos)
        {
            float x = Mathf.Clamp((pos.x - xOrigin) / step, 0, width - 1.01f);
            float z = Mathf.Clamp((pos.y - zOrigin) / step, 0, length - 1.01f);
            int column = (int)x / (stride - 1);
            int row = (int)z / (stride - 1);
            float[] points = Find(row * columns + column).points;
            int ix = (int)x - column * (stride - 1);
            int iz = (int)z - row * (stride - 1);
            int i = iz * stride + ix;
            float tx = x - (int)x;
            float lower = Mathf.LerpUnclamped(points[i], points[i + 1], tx);
            float upper = Mathf.LerpUnclamped(points[i + stride], points[i + stride + 1], tx);

            return Mathf.LerpUnclamped(lower, upper, z - (int)z);
        }

        public bool Paved(Vector2 pos)
        {
            int row = Mathf.RoundToInt((pos.y - minZ) / rowSize);
            int column = Mathf.FloorToInt((pos.x - xOrigin) / Side);

            if (row < 0 || row >= strips || column < 0 || column >= columns)
            {
                return false;
            }

            int global = row + firstRow;
            var tile = Find(global / rows * columns + column);
            int local = global % rows;
            int end = tile.rows[local + 1];

            for (int i = tile.rows[local]; i < end; i += 2)
            {
                if (pos.x >= tile.points[i] && pos.x <= tile.points[i + 1])
                {
                    return true;
                }
            }

            return false;
        }

        public void Dispose()
        {
            reader.Dispose();
        }
    }
}
