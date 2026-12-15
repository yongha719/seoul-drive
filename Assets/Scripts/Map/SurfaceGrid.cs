using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace SeoulDrive
{
    internal interface IRoadSurface
    {
        float Height(Vector2 pos);
        float Rise(Vector2 pos);
        bool Paved(Vector2 pos);
    }

    // The editor, the offline checks and the bake share the same source.
    // The Windows player receives SurfaceTiles instead of this full grid.
    internal sealed class SurfaceGrid : IRoadSurface
    {
        internal const string Source = "Assets/Editor/GeometrySource/Ground.bytes";
        internal readonly int X, Z, Step, Width, Length;
        internal readonly float[] Heights;
        internal readonly int MinZ;
        internal readonly float RowSize;
        internal readonly float[][] Strips;

        internal readonly HumpMap Humps = HumpMap.Read();

        public float Rise(Vector2 pos) => Humps.Rise(pos);

        internal static SurfaceGrid Read()
        {
            using var stream = File.OpenRead(Source);
            using var file = new BinaryReader(stream);

            return new SurfaceGrid(file);
        }

        SurfaceGrid(BinaryReader file)
        {
            if (Encoding.ASCII.GetString(file.ReadBytes(4)) != "SD03")
            {
                throw new InvalidDataException("맵과 플레이어 버전이 다릅니다.");
            }

            X = file.ReadInt32();
            Z = file.ReadInt32();
            Step = file.ReadInt32();
            Width = file.ReadInt32();
            Length = file.ReadInt32();
            Heights = ReadFloats(file, Width * Length);
            MinZ = file.ReadInt32();
            RowSize = file.ReadSingle();
            Strips = new float[file.ReadInt32()][];

            for (int i = 0; i < Strips.Length; i++)
            {
                Strips[i] = ReadFloats(file, file.ReadInt32());
            }

            if (file.BaseStream.Position != file.BaseStream.Length)
            {
                throw new InvalidDataException("지형 데이터 크기가 일치하지 않습니다.");
            }
        }

        static float[] ReadFloats(BinaryReader file, int count)
        {
            var output = new float[count];
            int size = count * sizeof(float);

            Buffer.BlockCopy(file.ReadBytes(size), 0, output, 0, size);

            return output;
        }

        public float Height(Vector2 pos)
        {
            float x = Mathf.Clamp((pos.x - X) / Step, 0, Width - 1.01f);
            float z = Mathf.Clamp((pos.y - Z) / Step, 0, Length - 1.01f);
            int i = (int)z * Width + (int)x;
            float tx = x - (int)x;
            float lower = Mathf.LerpUnclamped(Heights[i], Heights[i + 1], tx);
            float upper = Mathf.LerpUnclamped(Heights[i + Width], Heights[i + Width + 1], tx);

            return Mathf.LerpUnclamped(lower, upper, z - (int)z);
        }

        public bool Paved(Vector2 pos)
        {
            int row = Mathf.RoundToInt((pos.y - MinZ) / RowSize);

            if (row < 0 || row >= Strips.Length)
            {
                return false;
            }

            float[] xs = Strips[row];

            for (int i = 1; i < xs.Length; i += 2)
            {
                if (pos.x >= xs[i - 1] && pos.x <= xs[i])
                {
                    return true;
                }
            }

            return false;
        }
    }
}
