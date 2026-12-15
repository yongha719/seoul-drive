using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Pedestrians
    {
        readonly List<WalkingStrip> footpaths = new List<WalkingStrip>(64);
        readonly List<ShelterStamp> stops;
        const float StopRadius = 135;

        void Pavement(float time, TrafficDensity density, Vector2 eye)
        {
            float spacing = density switch
            {
                TrafficDensity.Light => 28.5f,
                TrafficDensity.Busy => 10.95f,
                _ => 12.6f,
            };
            const float radius = WalkingStrip.Radius;
            const float offset = .46f;
            const float turn = Mathf.PI * offset;

            ground.Sidewalks(eye, footpaths);

            foreach (var path in footpaths)
            {
                int i = path.Id;
                float length = path.Length;
                float lap = 2 * (length + turn);
                float pace = 1.095f + i % 7 * .075f;
                int count = Mathf.Max(1, Mathf.RoundToInt(length / spacing));

                for (int j = 0; j < count; j++)
                {
                    int style = i * 173 + j * 19;
                    float distance = time * pace + i * 9.39f + j * lap / count;
                    float loop = Mathf.Repeat(distance, lap);
                    bool returning = loop > length + turn;
                    float progress = returning ? loop - length - turn : loop;
                    float along = Mathf.Clamp(returning ? length - progress : progress, 0, length);
                    // Keep the original distance and walking rhythm across
                    // cell boundaries. Only the owner emits this person.
                    if (!path.Owns(along))
                    {
                        continue;
                    }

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

                    Next(style, spot).Pose(ground.At(spot, .14f), direction, phase, true, radiansPerMetre: 4.45f);
                }
            }
        }

        void BusQueues(ScenePose frame, Vector2 eye)
        {
            float time = frame.Driver.Clock;

            foreach (var stop in stops)
            {
                int i = stop.id;
                Vector2 center = stop.center;
                Vector2 direction = stop.direction;

                if ((center - eye).sqrMagnitude > StopRadius * StopRadius)
                {
                    continue;
                }

                var facing = -Plan.Right(direction);
                var seat = ground.At(center, .14f) + Plan.InSpace(direction * .49f - facing * .3f);

                if (i % 3 != 1)
                {
                    Next(i * 7 + 3, center).Pose(seat, facing, time * 2.22f + i, false, true);
                }

                if (Exchange(frame, center))
                {
                    continue;
                }

                for (int j = 0; j <= i % 3; j++)
                {
                    float glance = .42f + Mathf.Sin(time * .79f + j * 5 + i) * .22f;
                    Vector2 heading = (facing - direction * glance).normalized;
                    Vector2 p = center + direction * (j * .92f - 2.28f) + facing * (.42f + j % 2 * .27f);

                    if (!ground.Paved(p))
                    {
                        Next(i * 13 + j * 5, p).Pose(ground.At(p, .14f), heading, time * 2.37f + j, false);
                    }
                }
            }
        }

        bool Exchange(ScenePose frame, Vector2 center)
        {
            BusVisit first = default;
            float closest = float.PositiveInfinity;

            foreach (var visit in frame.Buses)
            {
                if ((visit.station.Shelter - center).sqrMagnitude > .01f)
                {
                    continue;
                }

                if (visit.elapsed > 0)
                {
                    for (int i = 0; i < visit.alight; i++)
                    {
                        if (visit.Alighting(i, out RiderStep step))
                        {
                            ShowRider(step, visit.style + 5 * i + 3);
                        }
                    }
                }

                if (visit.distance > -1.7f && visit.distance < closest)
                {
                    first = visit;
                    closest = visit.distance;
                }
            }

            if (first.station == null || first.board == 0)
            {
                return false;
            }

            for (int i = 0; i < first.board; i++)
            {
                if (first.Boarding(i, out RiderStep step))
                {
                    ShowRider(step, first.style + i * 7);
                }
            }

            return true;
        }

        void ShowRider(RiderStep step, int style)
        {
            var location = ground.At(step.position, step.height);

            Next(style, step.position).Pose(
                location, step.facing, step.stride, step.walking,
                radiansPerMetre: step.cadence, step: step
            );
        }
    }
}
