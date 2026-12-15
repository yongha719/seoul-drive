using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal sealed class RoadWearBake : IDisposable
    {
        internal const string Path = "Assets/Editor/GeometrySource/RoadWear.bytes";
        const uint Signature = 0x31574453;
        readonly Dictionary<Vector2Int, Entry> patches = new Dictionary<Vector2Int, Entry>();
        readonly BinaryReader source;

        struct Entry
        {
            internal SurfaceWear wear;
            internal long offset;
            internal int length;
        }

        internal RoadWearBake()
        {
            source = new BinaryReader(File.OpenRead(Path));

            try
            {
                ReadTable();
            }
            catch
            {
                source.Dispose();

                throw;
            }
        }

        static byte[] Expected()
        {
            using var sha = SHA256.Create();

            foreach (string name in new[] { "Lanes", "Signals" })
            {
                string text = File.ReadAllText($"Assets/Resources/Route/{name}.json").Replace("\r\n", "\n");
                var data = Encoding.UTF8.GetBytes(text + "\0");

                sha.TransformBlock(data, 0, data.Length, null, 0);
            }

            using var file = File.OpenRead("Assets/Editor/GeometrySource/Topology.bytes");
            byte[] buffer = new byte[65536];
            int read;

            while ((read = file.Read(buffer, 0, buffer.Length)) > 0)
            {
                sha.TransformBlock(buffer, 0, read, null, 0);
            }

            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);

            return sha.Hash;
        }

        void ReadTable()
        {
            var file = source.BaseStream;
            uint signature = source.ReadUInt32();
            int count = source.ReadInt32();

            if (signature != Signature || count < 1 || count > 200000 ||
                source.ReadInt32() != SurfaceWear.Cell || !source.ReadBytes(32).SequenceEqual(Expected()))
            {
                throw new InvalidDataException("차로와 노면 자료가 다릅니다. Tools/road_wear.py를 실행하세요.");
            }

            for (int i = 0; i < count; i++)
            {
                var key = new Vector2Int(source.ReadInt32(), source.ReadInt32());
                float x = source.ReadSingle();
                float z = source.ReadSingle();
                var wear = new SurfaceWear(source.ReadUInt16(), source.ReadUInt16(), x, z);
                int expected = source.ReadInt32();
                int length = source.ReadInt32();

                if (expected != wear.Bytes || length <= 0 || length > 1024 * 1024 ||
                    file.Position > file.Length - length)
                {
                    throw new InvalidDataException($"잘못된 압축 노면 자료 {key}");
                }

                patches.Add(key, new Entry { wear = wear, offset = file.Position, length = length });
                file.Position += length;
            }

            if (file.Position != file.Length)
            {
                throw new InvalidDataException("노면 자료 크기 불일치");
            }
        }

        internal void Append(Vector2Int cell, SceneryPage page, Stream output)
        {
            if (!patches.TryGetValue(cell, out var entry))
            {
                return;
            }

            if (!page.keys.Contains("Road"))
            {
                throw new InvalidDataException($"차도가 없는 노면 자료 {cell}");
            }

            source.BaseStream.Position = entry.offset;

            using var bytes = new MemoryStream(source.ReadBytes(entry.length), false);
            using var stream = new DeflateStream(bytes, CompressionMode.Decompress);
            var buffer = new byte[16384];
            int remaining = entry.wear.Bytes;

            while (remaining > 0)
            {
                int read = stream.Read(buffer, 0, Math.Min(remaining, buffer.Length));

                if (read == 0)
                {
                    throw new EndOfStreamException($"노면 자료 누락 {cell}");
                }

                output.Write(buffer, 0, read);
                remaining -= read;
            }

            if (stream.ReadByte() != -1)
            {
                throw new InvalidDataException($"노면 자료 길이 초과 {cell}");
            }

            page.wear = entry.wear;
            patches.Remove(cell);
        }

        public void Dispose()
        {
            source.Dispose();
        }
    }
}
