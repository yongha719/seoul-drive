using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    // SDN2. Keep entry points and transit costs in memory. Detailed geometry
    // is paged only for snapping an endpoint and expanding the selected trip.
    internal sealed partial class RouteAtlas : IStreetRouter, IDisposable
    {
        internal const string FileName = "Seoul/Teheran.sdn";
        internal const uint Signature = 0x024e4453;
        internal const int Width = 512;
        internal const float SnapDistance = 24;
        const int Capacity = 8;

        sealed class Page
        {
            internal Vector2Int cell;
            internal long offset;
            internal int size;
            internal uint hash;
            internal RouteSector detail;
            internal int first, count;
            internal ProjectedPoint lower, upper;

            internal bool Covers(ProjectedPoint point)
            {
                return lower.East <= point.East && point.East <= upper.East &&
                    lower.North <= point.North && point.North <= upper.North;
            }
        }

        sealed class Portal
        {
            internal int arc;
            internal long searched;
            internal double cheapest;
            internal float estimate;
            internal Page page;
            internal Vector2 start;
            internal RouteLink[] exits;
        }

        readonly BinaryReader file;
        readonly Dictionary<Vector2Int, List<Page>> coverage = new Dictionary<Vector2Int, List<Page>>();
        readonly Dictionary<int, int> byArc;
        readonly List<Portal> portals;
        readonly Dictionary<Vector2Int, Page> owners;
        readonly List<Page> resident = new List<Page>(Capacity);
        readonly DistrictFrame frame;
        readonly string[] labels;
        readonly Dictionary<int, (string name, bool major)> roads = new Dictionary<int, (string, bool)>();
        byte[] bytes = Array.Empty<byte>();
        BinaryReader buffer;
        long clock;

        internal int LastShortcuts { get; private set; }
        internal int Count { get; }
        internal int Portals => portals.Count;
        internal int Loads { get; private set; }
        internal int Resident => resident.Count;
        internal DistrictFrame Frame => frame;

        internal static RouteAtlas Open(string path)
        {
            var reader = new BinaryReader(File.OpenRead(path));

            try
            {
                return new RouteAtlas(reader);
            }
            catch
            {
                reader.Dispose();

                throw;
            }
        }

        RouteAtlas(BinaryReader reader)
        {
            file = reader;

            if (file.ReadUInt32() != Signature || file.ReadInt32() != Width)
            {
                throw new InvalidDataException("경로망 파일의 버전이 다릅니다.");
            }

            long directory = file.ReadInt64();
            int bytes = file.ReadInt32();
            uint hash = file.ReadUInt32();
            long offset = file.BaseStream.Position;

            if (directory < offset || bytes < 32 || bytes > 512 * 1024 * 1024 ||
                directory != file.BaseStream.Length - bytes)
            {
                throw new InvalidDataException("경로망의 목차 위치가 올바르지 않습니다.");
            }

            using var data = Read(directory, bytes, hash);

            frame = new DistrictFrame(data.ReadDouble(), data.ReadDouble(), data.ReadDouble());
            int names = data.ReadInt32();

            if (names < 1 || names > bytes)
            {
                throw new InvalidDataException("경로망 도로명 개수가 올바르지 않습니다.");
            }

            labels = new string[names];

            for (int i = 0; i < names; i++)
            {
                labels[i] = data.ReadString();
            }

            int entries = data.ReadInt32();
            int count = data.ReadInt32();

            if (count < 1 || count > bytes / 52 || entries < 0 || entries > bytes / 16)
            {
                throw new InvalidDataException("경로망 검색 범위가 올바르지 않습니다.");
            }

            Count = count;

            portals = new List<Portal>(entries);
            byArc = new Dictionary<int, int>(entries);
            owners = new Dictionary<Vector2Int, Page>(count);

            for (int i = 0; i < count; i++)
            {
                var page = new Page
                {
                    cell = new Vector2Int(data.ReadInt32(), data.ReadInt32()),
                    size = data.ReadInt32(),
                    hash = data.ReadUInt32(),
                    offset = offset,
                    lower = new ProjectedPoint(data.ReadDouble(), data.ReadDouble()),
                    upper = new ProjectedPoint(data.ReadDouble(), data.ReadDouble()),
                };

                if (page.size < 4 || page.size > 16 * 1024 * 1024 || page.size > directory - offset ||
                    !owners.TryAdd(page.cell, page))
                {
                    throw new InvalidDataException("세부 도로망 범위가 잘못되었습니다.");
                }

                ReadPortals(data, page);
                Index(page);
                offset += page.size;
            }

            ReadCosts(data);

            if (offset != directory || data.BaseStream.Position != bytes || portals.Count != entries)
            {
                throw new InvalidDataException("경로망의 전체 크기가 일치하지 않습니다.");
            }
        }

        // A road is stored exactly once, but either end of a long link
        // may be picked from a different cell. Only those cells reference
        // its page, regardless of the longest motorway in the region.
        void Index(Page page)
        {
            var start = page.lower.Cell(Width);
            var end = page.upper.Cell(Width);

            if (start.x > page.cell.x || start.y > page.cell.y || end.x < page.cell.x || end.y < page.cell.y ||
                (long)end.x - start.x > 64 || (long)end.y - start.y > 64)
            {
                throw new InvalidDataException("경로망의 도로 선택 영역이 잘못되었습니다.");
            }

            for (int y = start.y; y <= end.y; y++)
            {
                for (int x = start.x; x <= end.x; x++)
                {
                    var key = new Vector2Int(x, y);

                    if (!coverage.TryGetValue(key, out var pages))
                    {
                        pages = new List<Page>(4);
                        coverage.Add(key, pages);
                    }

                    pages.Add(page);
                }
            }
        }

        BinaryReader Read(long offset, int bytes, uint hash)
        {
            file.BaseStream.Position = offset;
            byte[] data = file.ReadBytes(bytes);

            if (data.Length != bytes || SurfaceTiles.Checksum(data, bytes) != hash)
            {
                throw new InvalidDataException("경로망 데이터가 손상되었습니다.");
            }

            return new BinaryReader(new MemoryStream(data, false));
        }

        void ReadPortals(BinaryReader data, Page page)
        {
            int count = data.ReadInt32();

            page.first = portals.Count;
            page.count = count;

            if (count < 0 || count > portals.Capacity - portals.Count)
            {
                throw new InvalidDataException("구역 경계 도로 수를 확인하세요.");
            }

            for (int i = 0; i < count; i++)
            {
                int key = data.ReadInt32();
                var start = new Vector2(data.ReadSingle(), data.ReadSingle());
                int size = data.ReadInt32();

                if (size < 0 || size > 65536)
                {
                    throw new InvalidDataException("구역 간 연결 개수가 올바르지 않습니다.");
                }

                var exits = new RouteLink[size];

                for (int j = 0; j < size; j++)
                {
                    int to = data.ReadInt32();
                    float cost = data.ReadSingle();

                    if (!(cost > 0) || float.IsInfinity(cost) || (uint)to >= portals.Capacity)
                    {
                        throw new InvalidDataException("구역 간 통과 비용이 올바르지 않습니다.");
                    }

                    exits[j] = new RouteLink(to, cost);
                }

                byArc.Add(key, portals.Count);
                portals.Add(new Portal { arc = key, page = page, start = start, exits = exits });
            }
        }

        BinaryReader LoadBytes(Page page)
        {
            if (bytes.Length < page.size)
            {
                buffer?.Dispose();
                bytes = new byte[Mathf.NextPowerOfTwo(page.size)];
                buffer = new BinaryReader(new MemoryStream(bytes, false));
            }

            file.BaseStream.Position = page.offset;
            int total = 0;

            while (total < page.size)
            {
                int read = file.Read(bytes, total, page.size - total);

                if (read == 0)
                {
                    throw new EndOfStreamException("경로망 조각을 다 읽지 못했습니다.");
                }

                total += read;
            }

            if (SurfaceTiles.Checksum(bytes, total) != page.hash)
            {
                throw new InvalidDataException("세부 도로망 데이터가 손상되었습니다.");
            }

            buffer.BaseStream.Position = 0;

            return buffer;
        }

        RouteSector ReadSector(Page page, RouteSector slot)
        {
            var data = LoadBytes(page);
            int count = data.ReadInt32();

            if (count <= 0 || count > page.size / 26)
            {
                throw new InvalidDataException("구역의 도로 개수가 올바르지 않습니다.");
            }

            var sector = slot ?? new RouteSector(page.cell, count);

            roads.Clear();
            sector.cell = page.cell;
            sector.arcs.Clear();

            for (int i = 0; i < count; i++)
            {
                int id = data.ReadInt32();
                int way = data.ReadInt32();

                if (!roads.TryGetValue(way, out var road))
                {
                    int code = data.ReadInt32();

                    if ((uint)code >= labels.Length)
                    {
                        throw new InvalidDataException("경로망 도로명이 올바르지 않습니다.");
                    }

                    road = (labels[code], data.ReadBoolean());
                    roads.Add(way, road);
                }

                var a = new Vector2(data.ReadSingle(), data.ReadSingle());
                var b = new Vector2(data.ReadSingle(), data.ReadSingle());
                int exits = data.ReadUInt16();

                if (exits == 0 || data.BaseStream.Position + 5 * exits > page.size)
                {
                    throw new InvalidDataException("도로의 연결 길이를 확인하세요.");
                }

                var arc = sector.Rent(id, exits);

                arc.way = way;
                arc.piece = new StreetGraph.Piece(a, b, road.name, road.major);

                for (int j = 0; j < exits; j++)
                {
                    arc.turns[j] = new RouteLink(data.ReadInt32(), data.ReadByte());
                }
            }

            if (data.BaseStream.Position != page.size)
            {
                throw new InvalidDataException("도로망 구역의 길이가 일치하지 않습니다.");
            }

            Loads++;

            return sector;
        }

        RouteSector Load(Page page)
        {
            if (page.detail == null)
            {
                RouteSector slot = null;

                if (resident.Count == Capacity)
                {
                    Page oldest = null;

                    foreach (var item in resident)
                    {
                        if (item.detail == departure || item.detail == arrival)
                        {
                            continue;
                        }

                        if (oldest == null || item.detail.touched < oldest.detail.touched)
                        {
                            oldest = item;
                        }
                    }

                    slot = oldest.detail;
                    oldest.detail = null;
                    resident.Remove(oldest);
                }

                page.detail = ReadSector(page, slot);
                resident.Add(page);
            }

            page.detail.touched = ++clock;

            return page.detail;
        }

        public void Dispose()
        {
            buffer?.Dispose();
            file.Dispose();
        }
    }
}
