using System;
using System.IO;
using System.Collections.Generic;

namespace SeoulDrive
{
    // One active traffic district needs all of its lane-change rules, even
    // when a driver is too far away to appear in a mirror or in the replay.
    internal sealed class RoadMarkings
    {
        internal const string FileName = "Seoul/Teheran.sdm";
        internal const uint Signature = 0x034d4453;
        internal readonly RoadData Road;
        internal readonly RoadLayout Layout;
        internal readonly LaneIndex Lines;
        internal readonly Dictionary<string, ApproachPace[]> Approaches = new Dictionary<string, ApproachPace[]>();

        internal static RoadMarkings Read(string path)
        {
            using var file = new BinaryReader(File.OpenRead(path));

            return new RoadMarkings(file);
        }

        internal static int Count(BinaryReader file, int max)
        {
            int value = file.ReadInt32();

            if (value < 1 || value > max || value > file.BaseStream.Length - file.BaseStream.Position)
            {
                throw new InvalidDataException("구역의 노면 표시 개수가 맞지 않습니다.");
            }

            return value;
        }

        static MapPoint Point(BinaryReader file)
        {
            return new MapPoint { x = file.ReadSingle(), z = file.ReadSingle() };
        }

        RoadMarkings(BinaryReader file)
        {
            if (file.ReadUInt32() != Signature)
            {
                throw new InvalidDataException("차선 파일 버전이 다릅니다.");
            }

            Road = new RoadData
            {
                markers = Array.Empty<StreetObject>(),
                islands = Array.Empty<PaintLine>(),
                paint = new PaintLine[Count(file, 100000)],
                walks = new Walk[Count(file, 100000)],
            };

            for (int i = 0; i < Road.paint.Length; i++)
            {
                Road.paint[i] = new PaintLine
                {
                    id = file.ReadString(),
                    k = 4,
                    p = new[] { Point(file), Point(file) },
                };
            }

            for (int i = 0; i < Road.walks.Length; i++)
            {
                Road.walks[i] = new Walk
                {
                    id = file.ReadString(),
                    a = Point(file),
                    b = Point(file),
                };
            }

            Lines = new LaneIndex(file);

            int lanes = file.ReadInt32();

            if (lanes < 0 || lanes > 20000)
            {
                throw new InvalidDataException("감속 차로 수가 잘못되었습니다.");
            }

            for (int i = 0; i < lanes; i++)
            {
                string key = file.ReadString();

                Approaches.Add(key, ApproachPace.Read(file));
            }

            Layout = RoadLayout.Read(file);

            if (file.BaseStream.Position != file.BaseStream.Length)
            {
                throw new InvalidDataException("차선 파일의 길이가 잘못되었습니다.");
            }
        }
    }
}
