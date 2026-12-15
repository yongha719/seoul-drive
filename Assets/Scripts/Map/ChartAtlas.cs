using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace SeoulDrive
{
    // SDA1. Four fixed-size level records locate the tables on disk. Read
    // only the 16-byte locator and compressed pixels for a missing tile.
    internal sealed class ChartAtlas : IDisposable
    {
        internal const string FileName = "Seoul/Teheran.sda";
        internal const string Source = "Assets/Editor/GeometrySource/Chart.bytes";
        internal const int Tile = 256;
        const int Raw = Tile * Tile * 4;
        const int Record = 16;
        const int Signature = 0x31414453;

        struct Band
        {
            internal RectInt cells;
            internal long table;
            internal float scale;
        }

        static readonly uint[] Crc = MakeTable();
        readonly BinaryReader file;
        readonly Band[] bands;
        readonly byte[] source = new byte[Raw + 4096];
        readonly long start;
        bool blank;

        internal byte[] Bytes { get; } = new byte[Raw];
        internal int BufferBytes => source.Length + Bytes.Length;
        internal Rect Limits { get; }
        internal byte[] Fingerprint { get; }
        internal int Count { get; }
        internal int Levels => bands.Length;
        internal int Reads { get; private set; }

        internal static ChartAtlas Open(string path)
        {
            var file = new BinaryReader(File.OpenRead(path));

            try
            {
                return new ChartAtlas(file);
            }
            catch
            {
                file.Dispose();

                throw;
            }
        }

        ChartAtlas(BinaryReader file)
        {
            this.file = file;

            if (file.ReadUInt32() != Signature || file.ReadInt32() != Tile)
            {
                throw new InvalidDataException("안내 지도 버전이 다릅니다.");
            }

            int levels = file.ReadInt32();

            Limits = Rect.MinMaxRect(
                file.ReadSingle(), file.ReadSingle(), file.ReadSingle(), file.ReadSingle()
            );
            Fingerprint = file.ReadBytes(32);

            if (levels < 2 || levels > 24 || !(Limits.width > 0 && Limits.height > 0))
            {
                throw new InvalidDataException("안내 지도 범위가 올바르지 않습니다.");
            }

            bands = new Band[levels];
            long offset = file.BaseStream.Position + 28 * levels;

            for (int i = 0; i < levels; i++)
            {
                float scale = file.ReadSingle();
                var area = new RectInt(
                    file.ReadInt32(), file.ReadInt32(), file.ReadInt32(), file.ReadInt32()
                );
                long position = file.ReadInt64();

                if (position != offset || !(scale > 0 && scale <= 5000) ||
                    area.width < 1 || area.height < 1 ||
                    (long)area.x + area.width > int.MaxValue ||
                    (long)area.y + area.height > int.MaxValue)
                {
                    throw new InvalidDataException($"안내 지도 목차 오류 {i}");
                }

                int count = checked(area.width * area.height);

                bands[i] = new Band { cells = area, table = position, scale = scale };
                Count = checked(Count + count);
                offset += (long)count * Record;
            }

            if (offset >= file.BaseStream.Length)
            {
                throw new InvalidDataException("안내 지도 파일이 잘렸습니다.");
            }

            start = offset;
        }

        internal int Level(int zoom) => Mathf.Clamp(zoom, 0, bands.Length - 1);

        internal float Scale(int level) => bands[level].scale;

        internal RectInt Cells(int level) => bands[level].cells;

        void Clear()
        {
            if (blank)
            {
                return;
            }

            for (int i = 0; i < Bytes.Length; i += 4)
            {
                Bytes[i] = 16;
                Bytes[i + 1] = 30;
                Bytes[i + 2] = 43;
                Bytes[i + 3] = 255;
            }

            blank = true;
        }

        internal bool Read(int x, int y, int level)
        {
            var band = bands[level];
            var cells = band.cells;

            if (!cells.Contains(new Vector2Int(x, y)))
            {
                Clear();

                return false;
            }

            long slot = (long)(y - cells.y) * cells.width + (x - cells.x);

            file.BaseStream.Position = band.table + slot * Record;

            long offset = file.ReadInt64();
            int length = file.ReadInt32();
            uint expected = file.ReadUInt32();

            if (length < 1 || length > source.Length || offset < start ||
                offset > file.BaseStream.Length - length)
            {
                throw new InvalidDataException($"안내 지도 위치 오류 {level}/{x}/{y}");
            }

            file.BaseStream.Position = offset;
            Fill(file.BaseStream, source, length);

            if (Checksum(source, length) != expected)
            {
                throw new InvalidDataException($"안내 지도 검증값 불일치 {level}/{x}/{y}");
            }

            using var view = new MemoryStream(source, 0, length, false);
            using var decoder = new DeflateStream(view, CompressionMode.Decompress);

            Fill(decoder, Bytes, Raw);

            if (decoder.ReadByte() != -1)
            {
                throw new InvalidDataException("안내 지도 조각 크기를 초과했습니다.");
            }

            blank = false;
            Reads++;

            return true;
        }

        static void Fill(Stream stream, byte[] bytes, int length)
        {
            int used = 0;

            while (used < length)
            {
                int got = stream.Read(bytes, used, length - used);

                if (got <= 0)
                {
                    throw new EndOfStreamException("안내 지도 조각이 잘렸습니다.");
                }

                used += got;
            }
        }

        static uint[] MakeTable()
        {
            var table = new uint[256];

            for (uint i = 0; i < table.Length; i++)
            {
                uint crc = i;

                for (int bit = 0; bit < 8; bit++)
                {
                    crc = (crc & 1) == 0 ? crc >> 1 : (crc >> 1) ^ 0xedb88320;
                }

                table[i] = crc;
            }

            return table;
        }

        static uint Checksum(byte[] bytes, int size)
        {
            uint crc = uint.MaxValue;

            for (int i = 0; i < size; i++)
            {
                crc = (crc >> 8) ^ Crc[(crc ^ bytes[i]) & 255];
            }

            return ~crc;
        }

        public void Dispose() => file.Dispose();
    }
}
