using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    // The circuits are disjoint from the arterial approaches and from one
    // another. Their shapes, speeds and lane instructions share one lifetime.
    internal sealed class BlockAtlas : IDisposable
    {
        internal const string FileName = "Seoul/Teheran.sdc";
        internal const uint Signature = 0x03434453;
        internal const float Approach = 485;
        internal const float Release = 610;
        internal const int EntryBytes = 36;

        internal readonly struct Page
        {
            internal readonly Vector2 min, max;
            internal readonly float metres;
            internal readonly long offset;
            internal readonly int bytes;
            internal readonly uint hash;

            internal Page(BlockLine road, long offset, int bytes, uint hash)
            {
                min = road.p[0].Position;
                max = min;
                metres = road.metres;
                this.offset = offset;
                this.bytes = bytes;
                this.hash = hash;

                foreach (var point in road.p)
                {
                    min = Vector2.Min(min, point.Position);
                    max = Vector2.Max(max, point.Position);
                }
            }

            internal Page(BinaryReader file)
            {
                min = new Vector2(file.ReadSingle(), file.ReadSingle());
                max = new Vector2(file.ReadSingle(), file.ReadSingle());
                metres = file.ReadSingle();
                offset = file.ReadInt64();
                bytes = file.ReadInt32();
                hash = file.ReadUInt32();
            }
        }

        readonly BinaryReader file;
        readonly BlockLine[] source;
        readonly Page[] pages;
        readonly FacilityIndex<int> cells = new FacilityIndex<int>(256);
        readonly int[] population = new int[3];

        internal int Count => pages.Length;
        internal int Loads { get; private set; }

        internal static BlockAtlas Open(string path)
        {
            var reader = new BinaryReader(File.OpenRead(path));

            try
            {
                return new BlockAtlas(reader);
            }
            catch
            {
                reader.Dispose();

                throw;
            }
        }

        internal BlockAtlas(BlockNetwork network)
        {
            source = network.routes;
            pages = new Page[source.Length];

            for (int i = 0; i < source.Length; i++)
            {
                Index(i, new Page(source[i], 0, 0, 0));
            }
        }

        BlockAtlas(BinaryReader reader)
        {
            file = reader;

            if (file.ReadUInt32() != Signature)
            {
                throw new InvalidDataException("동네 교통 파일의 버전이 다릅니다.");
            }

            int count = file.ReadInt32();
            uint hash = file.ReadUInt32();
            long offset = file.BaseStream.Position + count * (long)EntryBytes;

            if (count < 1 || count > 200000 || offset >= file.BaseStream.Length)
            {
                throw new InvalidDataException("동네 교통 목차 크기가 잘못되었습니다.");
            }

            pages = new Page[count];

            using var entries = Check(count * EntryBytes, hash);

            for (int i = 0; i < count; i++)
            {
                var entry = new Page(entries);

                if (entry.offset != offset || entry.bytes < 32 || entry.bytes > 524288 ||
                    entry.bytes > file.BaseStream.Length - offset)
                {
                    throw new InvalidDataException("동네 도로 위치가 잘못되었습니다.");
                }

                Index(i, entry);
                offset += entry.bytes;
            }

            if (offset != file.BaseStream.Length)
            {
                throw new InvalidDataException("동네 교통 파일 길이가 맞지 않습니다.");
            }
        }

        BinaryReader Check(int size, uint expected)
        {
            byte[] data = file.ReadBytes(size);

            if (data.Length != size || SurfaceTiles.Checksum(data, size) != expected)
            {
                throw new InvalidDataException("동네 교통 정보가 손상되었습니다.");
            }

            return new BinaryReader(new MemoryStream(data, false));
        }

        void Index(int id, Page page)
        {
            Vector2 extent = page.max - page.min;

            if (!(page.metres > 40 && page.metres <= 3000 &&
                extent.x >= 0 && extent.y >= 0 && extent.x <= page.metres && extent.y <= page.metres &&
                page.min.sqrMagnitude < 1e11f))
            {
                throw new InvalidDataException("동네 도로의 길이와 경계를 확인하세요.");
            }

            pages[id] = page;
            cells.Add(id, page.min, page.max, Approach);

            for (int i = 0; i < population.Length; i++)
            {
                population[i] += BlockLine.Demand((TrafficDensity)i, page.metres);
            }
        }

        internal int Population(TrafficDensity density) => population[(int)density];

        internal List<int> Near(Vector2 point) => cells.At(point);

        internal bool InRange(int id, Vector2 eye, float radius)
        {
            Page page = pages[id];
            Vector2 closest = Vector2.Max(page.min, Vector2.Min(eye, page.max));

            return (eye - closest).sqrMagnitude <= radius * radius;
        }

        internal BlockLine Read(int id)
        {
            Loads++;

            if (source != null)
            {
                return source[id];
            }

            Page page = pages[id];

            file.BaseStream.Position = page.offset;

            using var data = Check(page.bytes, page.hash);
            int points = data.ReadInt32();
            int junctions = data.ReadInt32();

            var stop = new LoadingBay
            {
                station = data.ReadSingle(),
                inset = data.ReadSingle(),
                weight = data.ReadSingle(),
            };
            var humps = ApproachPace.Read(data);

            if (points < 32 || junctions < 0 ||
                points * 8L + junctions * 4L + data.BaseStream.Position != page.bytes)
            {
                throw new InvalidDataException("동네 도로의 위치 표본 수가 맞지 않습니다.");
            }

            var line = new BlockLine
            {
                humps = humps,
                stop = stop,
                metres = page.metres,
                p = new MapPoint[points],
                junctions = new float[junctions],
            };

            for (int i = 0; i < points; i++)
            {
                line.p[i] = new MapPoint { x = data.ReadSingle(), z = data.ReadSingle() };
            }

            for (int i = 0; i < junctions; i++)
            {
                line.junctions[i] = data.ReadSingle();
            }

            line.Prepare();

            return line;
        }

        public void Dispose()
        {
            file?.Dispose();
        }
    }
}
