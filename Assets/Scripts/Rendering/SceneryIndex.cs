using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using UnityEngine;

namespace SeoulDrive
{
    public enum SceneryKind : byte
    {
        Land, Street, Marking, Building, Roadside, Detail, Trees, Lamps, Station, Emitters,
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TreeStamp
    {
        public Vector3 position;
        public float yaw;
        public float size;
        public int variant;
    }

    public interface IScenerySink
    {
        void Write(Geometry item, SceneryKind kind, string label, bool shadows, bool tangents, int layer);
        void Plant(TreeStamp tree);
    }

    // The archive directory contains no vertex buffers or tree instances.
    // A page is one independently compressed geometry batch or a small grove.
    internal sealed class SceneryPage
    {
        internal string source;
        internal uint checksum;
        internal string name;
        internal SceneryKind kind;
        internal Bounds bounds;
        internal bool shadows;
        internal bool tangents;
        internal int layer;
        internal int count;
        internal int[] indices;
        internal string[] keys;
        internal long offset;
        internal int compressed;
        internal SurfaceWear wear;
        internal int bytes;

        internal float Range => kind switch
        {
            SceneryKind.Building => 1312,
            SceneryKind.Land => 960,
            SceneryKind.Street => 765,
            SceneryKind.Roadside => 525,
            SceneryKind.Lamps => 510,
            SceneryKind.Station => SceneryStream.MinimumRange,
            SceneryKind.Emitters => SceneryStream.MinimumRange,
            SceneryKind.Marking => 490,
            _ => 378,
        };

        internal float DistanceSquared(Vector2 eye)
        {
            Vector3 delta = bounds.center - new Vector3(eye.x, 0, eye.y);
            Vector3 half = bounds.extents;
            float dx = Mathf.Max(0, Mathf.Abs(delta.x) - half.x);
            float dz = Mathf.Max(0, Mathf.Abs(delta.z) - half.z);

            return dx * dx + dz * dz;
        }

        // The same page can be looked up again while a previous read or
        // eviction is still pending. Offsets are unique within one archive.
        public override bool Equals(object obj)
        {
            return obj is SceneryPage other && offset == other.offset && source == other.source;
        }

        public override int GetHashCode()
        {
            return unchecked((source?.GetHashCode() ?? 0) * 397 ^ offset.GetHashCode());
        }

        internal int Size()
        {
            if (kind == SceneryKind.Trees)
            {
                return checked(Marshal.SizeOf<TreeStamp>() * count);
            }

            if (kind == SceneryKind.Emitters)
            {
                return checked(Marshal.SizeOf<StreetEmitter>() * count);
            }

            if (kind == SceneryKind.Lamps)
            {
                return checked(Marshal.SizeOf<LampStamp>() * count);
            }

            if (kind == SceneryKind.Station)
            {
                return count;
            }

            int size = checked((tangents ? 48 : 32) * count);

            foreach (var length in indices)
            {
                size = checked(size + 4 * length);
            }

            return checked(size + wear.Bytes);
        }

        // This worker never calls Unity rendering APIs.
        internal byte[] Read(SceneryFiles files)
        {
            byte[] payload = ArrayPool<byte>.Shared.Rent(compressed);
            byte[] data = null;

            try
            {
                files.Read(this, payload);
                data = ArrayPool<byte>.Shared.Rent(bytes);

                using var segment = new MemoryStream(payload, 0, compressed, false);
                using var block = new DeflateStream(segment, CompressionMode.Decompress);
                int total = 0;

                while (total < bytes)
                {
                    int read = block.Read(data, total, bytes - total);

                    if (read <= 0)
                    {
                        throw new EndOfStreamException(name);
                    }

                    total += read;
                }

                if (block.ReadByte() >= 0)
                {
                    throw new InvalidDataException($"지도 데이터 길이 초과 {name}");
                }

                return data;
            }
            catch
            {
                if (data != null)
                {
                    ArrayPool<byte>.Shared.Return(data);
                }

                throw;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(payload);
            }
        }
    }

    // Each region has one compact entry per sector and visibility band.
    // It deliberately contains no meshes, submesh tables or Unity objects.
    internal sealed class ScenerySector
    {
        internal Bounds bounds;
        internal float range;
        internal int count;
        internal long bytes;
        internal long offset;
        internal int length;
        internal uint checksum;
        internal SceneryPage[] pages;

        internal bool InRange(Vector2 eye, float margin = 0)
        {
            Vector2 delta = bounds.center.Xz() - eye;
            Vector2 half = bounds.extents.Xz();
            float dx = Mathf.Max(0, Mathf.Abs(delta.x) - half.x);
            float dz = Mathf.Max(0, Mathf.Abs(delta.y) - half.y);
            float distance = range + margin;

            return dx * dx + dz * dz <= distance * distance;
        }
    }

    internal sealed class SceneryIndex : IDisposable
    {
        internal const uint Signature = 0x01474453;
        internal const int Header = 20;
        internal const int Cell = 384;
        const int Retention = 184;
        readonly List<ScenerySector> sectors = new List<ScenerySector>();
        readonly FileStream file;
        readonly string path;
        long geometryEnd;
        string[] materials;

        internal readonly List<ShelterStamp> Stops = new List<ShelterStamp>();
        internal int CachedPages { get; private set; }
        internal int LoadedSectors { get; private set; }
        internal int LastVisited { get; private set; }
        internal long DirectoryBytes { get; private set; }

        SceneryIndex(string path)
        {
            this.path = path;
            file = File.OpenRead(path);
        }

        internal IEnumerable<SceneryPage> Pages
        {
            get
            {
                foreach (var sector in sectors)
                {
                    foreach (var page in ReadSector(sector))
                    {
                        yield return page;
                    }
                }
            }
        }

        internal void Append(Vector2 eye, List<SceneryPage> pages, List<ShelterStamp> stops)
        {
            if (stops != null)
            {
                foreach (var stop in Stops)
                {
                    if (stop.Near(eye))
                    {
                        stops.Add(stop);
                    }
                }
            }

            LastVisited = 0;

            // At most four 384 m cells per region, each with its own set
            // of visibility bands. No lookup depends on the city's extent.
            foreach (var sector in sectors)
            {
                if (!sector.InRange(eye))
                {
                    if (sector.pages != null && !sector.InRange(eye, Retention))
                    {
                        sector.pages = null;
                        CachedPages -= sector.count;
                        LoadedSectors--;
                        DirectoryBytes -= sector.length;
                    }

                    continue;
                }

                if (sector.pages == null)
                {
                    sector.pages = ReadSector(sector);
                    CachedPages += sector.count;
                    LoadedSectors++;
                    DirectoryBytes += sector.length;
                }

                LastVisited += sector.count;

                foreach (var page in sector.pages)
                {
                    if (page.DistanceSquared(eye) <= page.Range * page.Range)
                    {
                        pages.Add(page);
                    }
                }
            }
        }

        static int BoundedCount(BinaryReader source, int maximum)
        {
            int count = source.ReadInt32();

            if (count < 0 || count > maximum)
            {
                throw new InvalidDataException("잘못된 지도 항목 수");
            }

            return count;
        }

        internal static SceneryIndex Open(string path, SceneryRegion region)
        {
            var index = new SceneryIndex(path);

            try
            {
                index.ReadDirectory(region);

                return index;
            }
            catch
            {
                index.Dispose();

                throw;
            }
        }

        void ReadDirectory(SceneryRegion region)
        {
            using var header = new BinaryReader(file, System.Text.Encoding.UTF8, true);

            if (file.Length != region.length || header.ReadUInt32() != Signature ||
                header.ReadInt32() != region.key.x || header.ReadInt32() != region.key.y)
            {
                throw new InvalidDataException($"지도 파일과 지역이 다릅니다. {region.key}");
            }

            long directory = header.ReadInt64();

            if (directory < Header || directory > file.Length - 20 || file.Length - directory > 8 * 1024 * 1024)
            {
                throw new InvalidDataException("지역 목차 위치가 올바르지 않습니다.");
            }

            file.Position = directory;

            var payload = header.ReadBytes((int)(file.Length - directory));

            if (SurfaceTiles.Checksum(payload, payload.Length) != region.checksum)
            {
                throw new InvalidDataException($"지역 목차 검사값 오류 {region.key}");
            }

            using var stream = new BinaryReader(new MemoryStream(payload));

            DirectoryBytes = Header + payload.Length;
            geometryEnd = stream.ReadInt64();

            if (geometryEnd < Header || geometryEnd >= directory)
            {
                throw new InvalidDataException("지도 도형 범위가 잘못됐습니다.");
            }

            materials = new string[BoundedCount(stream, ushort.MaxValue)];

            for (int i = 0; i < materials.Length; i++)
            {
                materials[i] = stream.ReadString();
            }

            int stops = BoundedCount(stream, 4096);

            for (int i = 0; i < stops; i++)
            {
                int id = BoundedCount(stream, int.MaxValue);
                var center = new Vector2(stream.ReadSingle(), stream.ReadSingle());
                var direction = new Vector2(stream.ReadSingle(), stream.ReadSingle());

                if (!region.Contains(center) || !(Mathf.Abs(direction.sqrMagnitude - 1) < .01f))
                {
                    throw new InvalidDataException($"정류장 위치 또는 방향 오류 {id}");
                }

                Stops.Add(new ShelterStamp(id, center, direction));
            }

            int total = BoundedCount(stream, 64);
            long next = geometryEnd;
            int count = 0;
            long bytes = 0;

            for (int i = 0; i < total; i++)
            {
                var sector = new ScenerySector
                {
                    bounds = new Bounds(ReadVector(stream), ReadVector(stream)),
                    range = stream.ReadSingle(),
                    count = BoundedCount(stream, 8192),
                    bytes = stream.ReadInt64(),
                    offset = stream.ReadInt64(),
                    length = stream.ReadInt32(),
                    checksum = stream.ReadUInt32(),
                };

                if (sector.count == 0 || sector.bytes < 1 || sector.length <= 0 ||
                    sector.length > 8 * 1024 * 1024 ||
                    sector.offset != next || sector.offset > directory - sector.length ||
                    !(sector.range > 0 && sector.range < 5000) || !(sector.bounds.size.magnitude < 10000))
                {
                    throw new InvalidDataException("지도 구역 목차가 손상됐습니다.");
                }

                next += sector.length;
                bytes += sector.bytes;
                count += sector.count;
                sectors.Add(sector);
            }

            if (next != directory || stream.BaseStream.Position != payload.Length ||
                count != region.count || bytes != region.bytes || total != region.sectors)
            {
                throw new InvalidDataException($"지역 목차 크기가 맞지 않습니다. {region.key}");
            }
        }

        SceneryPage[] ReadSector(ScenerySector sector)
        {
            byte[] buffer = ArrayPool<byte>.Shared.Rent(sector.length);

            try
            {
                file.Position = sector.offset;
                SceneryFiles.ReadFully(file, buffer, sector.length);

                if (SurfaceTiles.Checksum(buffer, sector.length) != sector.checksum)
                {
                    throw new InvalidDataException("지도 구역 검사값 오류");
                }

                using var reader = new BinaryReader(new MemoryStream(buffer, 0, sector.length, false));

                return DecodePages(sector, reader);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        SceneryPage[] DecodePages(ScenerySector sector, BinaryReader reader)
        {
            var pages = new SceneryPage[sector.count];
            long size = 0;

            for (int i = 0; i < pages.Length; i++)
            {
                var page = new SceneryPage
                {
                    source = path,
                    name = reader.ReadString(),
                    kind = (SceneryKind)reader.ReadByte(),
                    bounds = new Bounds(ReadVector(reader), ReadVector(reader)),
                    shadows = reader.ReadBoolean(),
                    tangents = reader.ReadBoolean(),
                    layer = reader.ReadByte(),
                    count = reader.ReadInt32(),
                    offset = reader.ReadInt64(),
                    compressed = reader.ReadInt32(),
                    checksum = reader.ReadUInt32(),
                };
                int groups = reader.ReadUInt16();

                page.indices = new int[groups];
                page.keys = new string[groups];

                for (int j = 0; j < groups; j++)
                {
                    int indices = reader.ReadInt32();
                    int material = reader.ReadUInt16();

                    if (indices <= 0 || indices % 3 != 0 || material >= materials.Length)
                    {
                        throw new InvalidDataException($"지도 재질이나 삼각형 수가 올바르지 않습니다. {page.name}");
                    }

                    page.indices[j] = indices;
                    page.keys[j] = materials[material];
                }

                if (page.kind == SceneryKind.Street)
                {
                    page.wear = SurfaceWear.Read(reader);

                    if (page.wear.Bytes != 0 && (!page.tangents || Array.IndexOf(page.keys, "Road") < 0))
                    {
                        throw new InvalidDataException($"잘못된 노면 재질 {page.name}");
                    }
                }

                page.bytes = page.Size();

                if (page.count <= 0 || page.bytes <= 0 || page.bytes > 64 * 1024 * 1024 ||
                    page.offset < Header || page.compressed <= 0 || page.compressed > 68 * 1024 * 1024 ||
                    page.offset > geometryEnd - page.compressed ||
                    (page.kind >= SceneryKind.Trees) != (groups == 0) ||
                    page.kind > SceneryKind.Emitters ||
                    page.kind == SceneryKind.Station && page.bytes > 4136 ||
                    page.Range > sector.range)
                {
                    throw new InvalidDataException($"잘못된 지도 블록 {page.name}");
                }

                pages[i] = page;
                size += page.bytes;
            }

            if (size != sector.bytes || reader.BaseStream.Position != sector.length)
            {
                throw new InvalidDataException("지도 구역의 크기가 맞지 않습니다.");
            }

            return pages;
        }

        static Vector3 ReadVector(BinaryReader reader)
        {
            return new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }

        public void Dispose()
        {
            file.Dispose();
        }
    }
}
