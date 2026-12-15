using System;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    // A local driving line can carry one optional place to pull in. A
    // zero record is an ordinary street. The raw survey stays offline.
    [Serializable]
    public struct LoadingBay
    {
        public float station;
        public float inset;
        public float weight;

        internal bool Present => weight > 0;

        internal void Validate(float length)
        {
            if (station == 0 && inset == 0 && weight == 0)
            {
                return;
            }

            if (!(length > 80 && station > 0 && station < length &&
                inset > .15f && inset < 2 && weight > 0 && weight <= 1))
            {
                throw new InvalidDataException("이면도로 정차 지점의 거리와 폭이 잘못되었습니다.");
            }
        }

        // A signed station lets an approach span the seam of a circuit.
        internal float Relative(float travel, float length)
        {
            float delta = travel - station;
            float half = length * .5f;

            if (delta < -half)
            {
                delta += length;
            }
            else if (delta > half)
            {
                delta -= length;
            }

            return delta;
        }

        // Keep the car alongside for six metres on both sides of the
        // stopped vehicle. Use the same quintic as Tools/curb_activity.py.
        internal float Shift(float relative, bool passing)
        {
            if (!passing && relative > 1)
            {
                relative += 5;
            }

            float amount = passing ? inset - 2.8f : inset;
            float u = Mathf.Clamp01((19 - Mathf.Abs(relative)) / 13);

            return amount * u * u * u * (10 - 15 * u + 6 * u * u);
        }

        internal Vector2 Point(BlockLine line, float relative, bool passing)
        {
            float at = relative + station;
            Vector2 forward = line.Direction(at);

            return line.At(at) + Plan.Right(forward) * Shift(relative, passing);
        }

        internal void Sample(
            BlockLine line, float relative, bool passing, out Vector2 position, out Vector2 forward)
        {
            var before = Point(line, relative - .5f, passing);
            var after = Point(line, relative + .5f, passing);

            position = Point(line, relative, passing);
            forward = (after - before).normalized;
        }
    }
}
