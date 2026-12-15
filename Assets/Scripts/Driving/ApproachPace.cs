using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    // Camera and wheels sample local roadbed pages. Remote drivers use only
    // their own arclength intervals, even while the street is out of view.
    internal readonly struct ApproachPace
    {
        internal readonly float start, end, pace;

        ApproachPace(float start, float end, float pace)
        {
            this.start = start;
            this.end = end;
            this.pace = pace;
        }

        internal static ApproachPace[] Scan(HumpMap map, float length, Func<float, Vector2> sample)
        {
            List<ApproachPace> sections = null;
            float last = -10;

            for (float s = 0; s < length; s += .75f)
            {
                var point = sample(s);

                if (!map.Near(point))
                {
                    continue;
                }

                var forward = (sample(s + 1) - sample(s - 1)).normalized;
                var offset = Plan.Right(forward) * .79f;

                if (!map.At(point + offset, out var hump) && !map.At(point - offset, out hump))
                {
                    continue;
                }

                // A painted warning prompts a lift. A raised one also needs
                // a slower approach and a pause before accelerating again.
                float pace = hump.rise == 0 ? 5.65f : Mathf.Clamp(hump.length, 3.15f, 4.22f);
                float first = s - 3.8f;
                float tail = s + 2.25f;

                sections ??= new List<ApproachPace>();

                if (s - last < 1.51f && pace == sections[^1].pace)
                {
                    first = sections[^1].start;
                    sections.RemoveAt(sections.Count - 1);
                }

                sections.Add(new ApproachPace(first, tail, pace));
                last = s;
            }

            return sections?.ToArray() ?? Array.Empty<ApproachPace>();
        }

        internal static void Write(BinaryWriter file, ApproachPace[] sections)
        {
            file.Write(sections.Length);

            foreach (var section in sections)
            {
                file.Write(section.start);
                file.Write(section.end);
                file.Write(section.pace);
            }
        }

        internal static ApproachPace[] Read(BinaryReader file)
        {
            int count = file.ReadInt32();

            if (count < 0 || count > 4096 || count * 12 > file.BaseStream.Length - file.BaseStream.Position)
            {
                throw new InvalidDataException("감속 구간 수가 잘못되었습니다.");
            }

            if (count == 0)
            {
                return Array.Empty<ApproachPace>();
            }

            var sections = new ApproachPace[count];

            for (int i = 0; i < count; i++)
            {
                float first = file.ReadSingle();
                float last = file.ReadSingle();
                float speed = file.ReadSingle();

                if (!(first >= -4 && last > first && last < 100000 && speed >= 2 && speed < 8))
                {
                    throw new InvalidDataException("감속 거리나 속도가 잘못되었습니다.");
                }

                sections[i] = new ApproachPace(first, last, speed);
            }

            return sections;
        }
    }

    public sealed partial class TrafficPath
    {
        internal ApproachPace[] humps = Array.Empty<ApproachPace>();
        internal string alleyKey;

        internal float PaceAt(float travel, float limit, float patience)
        {
            foreach (var section in humps)
            {
                float distance = section.start - travel;

                if (travel > section.end || distance > 72)
                {
                    continue;
                }

                float pace = section.pace * Mathf.Lerp(1.05f, .88f, patience);
                float braking = Mathf.Lerp(1.85f, 1.38f, patience);
                float cap = pace * pace + 2 * braking * Mathf.Max(0, distance);

                if (limit * limit > cap)
                {
                    limit = Mathf.Sqrt(cap);
                }
            }

            return limit;
        }
    }
}
