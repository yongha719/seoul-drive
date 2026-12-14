using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Pedestrians
    {
        [Serializable]
        sealed class Walkways
        {
            public Sidewalk[] paths = null;
        }

        [Serializable]
        sealed class Sidewalk
        {
            public MapPoint[] p = null;
            public float step = 0;

            public float Length => (p.Length - 1) * step;

            public Vector2 At(float distance)
            {
                float index = Mathf.Clamp(distance / step, 0, p.Length - 1);
                int segment = Mathf.Min((int)index, p.Length - 2);

                return Vector2.Lerp(p[segment].Position, p[segment + 1].Position, index - segment);
            }
        }

        readonly Walkways walkways;
        readonly List<(Vector2 center, Vector2 direction)> stops;

        void Pavement(float time, Vector2 eye)
        {
            const float radius = 114;
            const float offset = .46f;
            const float turn = Mathf.PI * offset;

            for (int i = 0; i < walkways.paths.Length; i++)
            {
                var path = walkways.paths[i];
                float length = path.Length;
                var center = path.p[path.p.Length / 2].Position;
                float maximum = length * .5f + radius + 2;

                if ((eye - center).sqrMagnitude > maximum * maximum)
                {
                    continue;
                }

                float lap = 2 * (length + turn);
                float pace = 1.095f + i % 7 * .075f;
                int count = Mathf.Max(1, Mathf.RoundToInt(length / 15.2f));

                for (int j = 0; j < count; j++)
                {
                    int style = i * 173 + j * 19;
                    float distance = time * pace + i * 9.39f + j * lap / count;
                    float loop = Mathf.Repeat(distance, lap);
                    bool returning = loop > length + turn;
                    float progress = returning ? loop - length - turn : loop;
                    float along = Mathf.Clamp(returning ? length - progress : progress, 0, length);
                    Vector2 location = path.At(along);

                    if ((eye - location).sqrMagnitude > radius * radius)
                    {
                        continue;
                    }

                    Vector2 forward = (path.At(along + .75f) - path.At(along - .75f)).normalized;
                    float heading = Plan.Heading(forward) + (returning ? Mathf.PI : 0);
                    float angle = Mathf.Max(0, progress - length) / offset;
                    var direction = Plan.Forward(heading - angle);
                    var spot = location + Plan.Right(direction) * offset;
                    float phase = distance * 4.45f + style % 19;

                    Next(style).Pose(ground.At(spot, .14f), direction, phase, true, radiansPerMetre: 4.45f);
                }
            }
        }

        void BusQueues(float time, Vector2 eye)
        {
            for (int i = 0; i < stops.Count; i++)
            {
                var (center, direction) = stops[i];

                if ((center - eye).sqrMagnitude > 135 * 135)
                {
                    continue;
                }

                var facing = -Plan.Right(direction);
                var seat = ground.At(center, .14f) + Plan.InSpace(direction * .96f - facing * .15f);

                if (i % 3 != 1)
                {
                    Next(i * 7 + 3).Pose(seat, facing, time * 2.22f + i, false, true);
                }

                for (int j = 0; j <= i % 3; j++)
                {
                    Vector2 heading = (facing - direction * (.42f + Mathf.Sin(time * .79f + j * 5 + i) * .22f)).normalized;
                    Vector2 p = center + direction * (j * .92f - 2.28f) + facing * (.42f + j % 2 * .27f);

                    if (!ground.Paved(p))
                    {
                        Next(i * 13 + j * 5).Pose(ground.At(p, .14f), heading, time * 2.37f + j, false);
                    }
                }
            }
        }
    }
}
