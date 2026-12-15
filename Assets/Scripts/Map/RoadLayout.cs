using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    // Geometry shared by independent traffic populations. Never store a
    // mutable driver, signal phase, reservation or random state here.
    internal sealed class RoadLayout
    {
        internal readonly struct Platform
        {
            internal readonly Vector2 curb;
            internal readonly float width;
            internal readonly float queue;
            internal readonly float reach;

            internal Platform(BinaryReader file)
            {
                curb = new Vector2(Value(file), Value(file));
                width = Value(file, 0, 5);
                queue = Value(file, 0, 23);
                reach = Value(file, 0, 5);
            }
        }

        readonly Dictionary<string, float[]> lanes = new Dictionary<string, float[]>();
        readonly Dictionary<string, float> alleys = new Dictionary<string, float>();
        readonly Dictionary<int, Platform> stops = new Dictionary<int, Platform>();
        readonly float[] kerbs;

        internal float[] Track(string name, int size)
        {
            if (!lanes.TryGetValue(name, out var offsets) || offsets.Length != size)
            {
                throw new InvalidDataException($"차로 길이가 지도와 다릅니다. {name}");
            }

            return offsets;
        }

        internal float WaitingLine(string key) => alleys[key];
        internal Platform Stop(int id) => stops[id];
        internal float WidthAt(int index) => kerbs[index];

        // A byte-for-byte match is required for surveyed paths and the gate
        // catalog. This checksum catches mixing two local build versions.
        internal static ulong SourceVersion()
        {
            ulong hash = 14695981039346656037;

            foreach (string key in new[] { "Lanes", "Neighborhood", "Transit", "Signals" })
            {
                var asset = Resources.Load<TextAsset>("Route/" + key);

                foreach (char character in asset.text)
                {
                    hash = unchecked((hash ^ character) * 1099511628211UL);
                }
            }

            return hash;
        }

        static float Value(BinaryReader file, float minimum = -100000, float maximum = 100000)
        {
            float value = file.ReadSingle();

            if (!(value >= minimum && value <= maximum))
            {
                throw new InvalidDataException("차로 형상에 잘못된 수치가 있습니다.");
            }

            return value;
        }

        internal static RoadLayout Read(BinaryReader file)
        {
            int length = RoadMarkings.Count(file, 8 * 1024 * 1024);
            uint expected = file.ReadUInt32();
            byte[] bytes = file.ReadBytes(length);

            if (bytes.Length != length || SurfaceTiles.Checksum(bytes, length) != expected)
            {
                throw new InvalidDataException("차로 형상 검사값이 맞지 않습니다.");
            }

            using var buffer = new BinaryReader(new MemoryStream(bytes, false));

            return new RoadLayout(buffer);
        }

        RoadLayout(BinaryReader file)
        {
            if (file.ReadUInt64() != SourceVersion())
            {
                throw new InvalidDataException("차로와 운행 자료의 판본이 다릅니다.");
            }

            int count = RoadMarkings.Count(file, 10000);

            for (int i = 0; i < count; i++)
            {
                string key = file.ReadString();
                var offsets = new float[RoadMarkings.Count(file, 100000)];

                for (int j = 0; j < offsets.Length; j++)
                {
                    offsets[j] = Value(file);
                }

                lanes.Add(key, offsets);

                if (file.ReadBoolean())
                {
                    alleys.Add(key, Value(file, -4, 24));
                }
            }

            kerbs = new float[ReadOptionalCount(file)];

            for (int i = 0; i < kerbs.Length; i++)
            {
                kerbs[i] = Value(file, 0, 24);
            }

            int stations = ReadOptionalCount(file);

            for (int i = 0; i < stations; i++)
            {
                int id = file.ReadInt32();

                stops.Add(id, new Platform(file));
            }

            if (file.BaseStream.Position != file.BaseStream.Length)
            {
                throw new InvalidDataException("차로 형상 자료가 남아 있습니다.");
            }
        }

        static int ReadOptionalCount(BinaryReader file)
        {
            int count = file.ReadInt32();

            if (count < 0 || count > 20000)
            {
                throw new InvalidDataException("정류장이나 승하차 구역 수가 잘못되었습니다.");
            }

            return count;
        }
    }
}
