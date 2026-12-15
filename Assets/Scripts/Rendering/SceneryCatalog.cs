using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    internal readonly struct ShelterStamp
    {
        // Include the distance between stream refreshes, even after a U-turn.
        internal const float Radius = 160;
        internal readonly int id;
        internal readonly Vector2 center;
        internal readonly Vector2 direction;

        internal ShelterStamp(int id, Vector2 center, Vector2 direction)
        {
            this.id = id;
            this.center = center;
            this.direction = direction;
        }

        internal bool Near(Vector2 eye) => (center - eye).sqrMagnitude <= Radius * Radius;
    }

    // min and max already include the visibility distance of every page.
    // A tower can be visible several region boundaries away from its centre.
    internal sealed class SceneryRegion
    {
        internal const int Width = 768;
        internal const int RecordBytes = 52;
        internal Vector2Int key;
        internal Vector2 min;
        internal Vector2 max;
        internal int count;
        internal int sectors;
        internal long bytes;
        internal long length;
        internal uint checksum;
        internal SceneryIndex index;

        internal bool Contains(Vector2 eye, float margin = 0)
        {
            return eye.x >= min.x - margin && eye.y >= min.y - margin &&
                eye.x <= max.x + margin && eye.y <= max.y + margin;
        }

        internal static string Name(Vector2Int key) => FormattableString.Invariant($"{key.x}_{key.y}.sdg");
    }

    // One small root record per occupied 6.144 km square. The table for
    // a square and the directories of its regions are fetched independently.
    internal sealed class SceneryCatalog : IDisposable
    {
        internal const string FileName = "Seoul/Teheran.sdr";
        internal const string Folder = "Regions";
        internal const uint Signature = 0x06524453;
        internal const int Side = 8;
        internal const int Width = Side * SceneryRegion.Width;
        const int Retention = 184;

        sealed class Group
        {
            internal Vector2Int key;
            internal long offset;
            internal int records;
            internal uint checksum;
            internal SceneryRegion[] regions;
            internal int Length => records * SceneryRegion.RecordBytes;

            internal void Release()
            {
                foreach (var item in regions)
                {
                    item.index?.Dispose();
                }

                regions = null;
            }
        }

        readonly Dictionary<Vector2Int, Group> groups = new Dictionary<Vector2Int, Group>();
        readonly List<Group> active = new List<Group>(4);
        readonly byte[] buffer = new byte[Side * Side * SceneryRegion.RecordBytes];
        readonly string directory;
        readonly FileStream file;

        internal DistrictFrame Frame { get; private set; }
        internal int Reach { get; private set; }
        internal int Count { get; private set; }
        internal int SectorCount { get; private set; }
        internal int RegionCount { get; private set; }
        internal int HeaderBytes { get; private set; }
        internal int GroupCount => groups.Count;
        internal int LoadedGroups => active.Count;
        internal int OpenCount { get; private set; }
        internal int CachedPages { get; private set; }
        internal int LastVisited { get; private set; }
        internal int LoadedSectors { get; private set; }
        internal long LocalBytes { get; private set; }
        internal int PeakRegions { get; private set; }

        SceneryCatalog(string path)
        {
            directory = Path.Combine(Path.GetDirectoryName(path), Folder);
            file = File.OpenRead(path);
        }

        internal static SceneryCatalog Open(string path)
        {
            var catalog = new SceneryCatalog(path);

            try
            {
                catalog.ReadHeader();

                return catalog;
            }
            catch
            {
                catalog.Dispose();

                throw;
            }
        }

        internal string Source(SceneryRegion region) => Path.Combine(directory, SceneryRegion.Name(region.key));

        internal static Vector2Int GroupKey(Vector2Int cell)
        {
            return new Vector2Int((int)Math.Floor((double)cell.x / Side), (int)Math.Floor((double)cell.y / Side));
        }

        void ReadHeader()
        {
            using var source = new BinaryReader(file, System.Text.Encoding.UTF8, true);

            if (source.ReadUInt32() != Signature)
            {
                throw new InvalidDataException("지역 지도 버전을 확인해 주세요.");
            }

            int length = source.ReadInt32();
            uint checksum = source.ReadUInt32();

            if (length < 52 || length > 16 * 1024 * 1024 || file.Length < 12L + length)
            {
                throw new InvalidDataException("잘못된 지도 목차 길이");
            }

            var bytes = source.ReadBytes(length);

            if (SurfaceTiles.Checksum(bytes, length) != checksum)
            {
                throw new InvalidDataException("지도 목차 검사값 오류");
            }

            using var data = new BinaryReader(new MemoryStream(bytes));
            int epsg = data.ReadInt32();
            double east = data.ReadDouble();
            double north = data.ReadDouble();
            double angle = data.ReadDouble();

            HeaderBytes = 12 + length;
            Frame = new DistrictFrame(east, north, angle);
            Reach = data.ReadInt32();
            Count = data.ReadInt32();
            SectorCount = data.ReadInt32();
            RegionCount = data.ReadInt32();

            int total = data.ReadInt32();
            long next = HeaderBytes;
            int sum = 0;

            if (epsg != 5186 || !(Math.Abs(east) + Math.Abs(north) + Math.Abs(angle) < 1e8) ||
                Reach < ShelterStamp.Radius || Reach > Width ||
                Count < SectorCount || SectorCount < RegionCount || RegionCount < 1 ||
                total < 1 || total > RegionCount || length != 48L + 16L * total)
            {
                throw new InvalidDataException("지도 좌표계 또는 영역 수 오류");
            }

            for (int i = 0; i < total; i++)
            {
                var group = new Group
                {
                    key = new Vector2Int(data.ReadInt32(), data.ReadInt32()),
                    records = data.ReadInt32(),
                    checksum = data.ReadUInt32(),
                    offset = next,
                };

                if (group.records <= 0 || group.records > Side * Side || groups.ContainsKey(group.key))
                {
                    throw new InvalidDataException("지도 권역 중복 또는 범위 오류");
                }

                groups.Add(group.key, group);
                sum += group.records;
                next += group.Length;
            }

            if (next != file.Length || sum != RegionCount)
            {
                throw new InvalidDataException("지도 권역 길이 오류");
            }
        }

        SceneryRegion[] ReadGroup(Group group)
        {
            file.Position = group.offset;
            SceneryFiles.ReadFully(file, buffer, group.Length);

            if (SurfaceTiles.Checksum(buffer, group.Length) != group.checksum)
            {
                throw new InvalidDataException($"권역별 지도 검사값 오류 {group.key}");
            }

            using var data = new BinaryReader(new MemoryStream(buffer, 0, group.Length, false));
            var regions = new SceneryRegion[group.records];
            ulong used = 0;

            for (int i = 0; i < regions.Length; i++)
            {
                var item = new SceneryRegion
                {
                    key = new Vector2Int(data.ReadInt32(), data.ReadInt32()),
                    min = new Vector2(data.ReadSingle(), data.ReadSingle()),
                    max = new Vector2(data.ReadSingle(), data.ReadSingle()),
                    count = data.ReadInt32(),
                    sectors = data.ReadInt32(),
                    bytes = data.ReadInt64(),
                    length = data.ReadInt64(),
                    checksum = data.ReadUInt32(),
                };

                Vector2Int slot = item.key - group.key * Side;
                ulong bit = 1UL << (slot.y * Side + slot.x);

                if (GroupKey(item.key) != group.key || (used & bit) != 0 ||
                    !(item.min.x <= item.max.x && item.min.y <= item.max.y) ||
                    !((item.max - item.min).sqrMagnitude < 1e9f) ||
                    item.sectors < 1 || item.count < item.sectors || item.bytes <= 0 || item.length < 20)
                {
                    throw new InvalidDataException($"지역 경계나 크기가 올바르지 않습니다. {item.key}");
                }

                used |= bit;
                regions[i] = item;
            }

            return regions;
        }

        // Bake-time enumeration never populates the live working set.
        internal IEnumerable<SceneryRegion> Regions
        {
            get
            {
                foreach (var group in groups.Values)
                {
                    foreach (var region in ReadGroup(group))
                    {
                        yield return region;
                    }
                }
            }
        }

        static Vector2Int Corner(ProjectedPoint point, int margin)
        {
            return new ProjectedPoint(point.East + margin, point.North + margin).Cell(Width);
        }

        void MoveWindow(ProjectedPoint point)
        {
            var start = Corner(point, -Reach - Retention);
            var end = Corner(point, Reach + Retention);

            for (int i = active.Count - 1; i >= 0; i--)
            {
                var group = active[i];
                var key = group.key;

                if (key.x < start.x || key.x > end.x || key.y < start.y || key.y > end.y)
                {
                    group.Release();
                    active.RemoveAt(i);
                }
            }

            start = Corner(point, -Reach);
            end = Corner(point, Reach);

            for (int y = start.y; y <= end.y; y++)
            {
                for (int x = start.x; x <= end.x; x++)
                {
                    if (groups.TryGetValue(new Vector2Int(x, y), out var group) && group.regions == null)
                    {
                        group.regions = ReadGroup(group);
                        active.Add(group);
                    }
                }
            }
        }

        internal void Query(Vector2 eye, List<SceneryPage> pages, List<ShelterStamp> stops = null)
        {
            MoveWindow(Frame.Project(eye));
            pages.Clear();
            stops?.Clear();
            OpenCount = 0;
            CachedPages = 0;
            LastVisited = 0;
            LoadedSectors = 0;
            LocalBytes = 0;

            foreach (var group in active)
            {
                LocalBytes += group.Length;

                foreach (var item in group.regions)
                {
                    if (item.index == null)
                    {
                        if (!item.Contains(eye))
                        {
                            continue;
                        }

                        item.index = SceneryIndex.Open(Source(item), item);
                    }
                    else if (!item.Contains(eye, Retention))
                    {
                        item.index.Dispose();
                        item.index = null;

                        continue;
                    }

                    var index = item.index;

                    index.Append(eye, pages, stops);
                    OpenCount++;
                    CachedPages += index.CachedPages;
                    LastVisited += index.LastVisited;
                    LoadedSectors += index.LoadedSectors;
                    LocalBytes += index.DirectoryBytes;
                }
            }

            PeakRegions = Math.Max(PeakRegions, OpenCount);
            stops?.Sort(CompareShelters);
        }

        static int CompareShelters(ShelterStamp a, ShelterStamp b) => a.id.CompareTo(b.id);

        public void Dispose()
        {
            foreach (var group in active)
            {
                group.Release();
            }

            active.Clear();
            file.Dispose();
        }
    }
}
