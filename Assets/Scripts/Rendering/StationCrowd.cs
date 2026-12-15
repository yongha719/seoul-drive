using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Pedestrians
    {
        internal List<StationRoute> Stations { get; set; }

        void StationCommuters(float time, TrafficDensity density, Vector2 eye)
        {
            if (Stations == null)
            {
                return;
            }

            foreach (var path in Stations)
            {
                float distance = 113 + path.Length;

                if ((path.Top - eye).sqrMagnitude > distance * distance)
                {
                    continue;
                }

                StationLane(path, new StationWave(path, density, true, time), time, eye);
                StationLane(path, new StationWave(path, density, false, time), time, eye);
            }
        }

        void StationLane(StationRoute path, StationWave wave, float time, Vector2 eye)
        {
            const float steps = Mathf.PI / StationStair.Tread;
            const float pavement = 4.46f;
            const float landing = .38f;
            const float transition = 1.12f;
            int sign = wave.Outbound ? 1 : -1;

            for (int i = wave.First; i <= wave.Last; i++)
            {
                float age = time - wave.TimeOf(i);

                if (age < 0 || age > wave.Duration)
                {
                    continue;
                }

                float along = wave.PositionAt(age);
                int style = wave.Outfit(i);
                float side = sign * (.375f + style % 11 * .008f);
                var p = path.Position(along, side);

                if ((p - eye).sqrMagnitude > 113 * 113)
                {
                    continue;
                }

                var forward = path.Forward(along) * sign;
                float ramp = Mathf.Clamp(along - landing, 0, transition);
                float pace = Mathf.Lerp(steps, pavement, ramp / transition);

                // Integrate cadence rather than changing animation phase when
                // the next foot lands on the pavement.
                float beyond = Mathf.Max(0, along - landing - transition);
                float phase = steps * along + (pavement - steps) * (beyond + ramp * ramp / (2 * transition));
                var stair = along < landing ? new RiderStep(along, sign) : default;
                float height = path.level + stair.height;

                if (along > 0)
                {
                    float street = ground.Height(p) + BuildingLevels.Paving;
                    float threshold = ground.Height(path.Door) + BuildingLevels.Paving + .03f;
                    float enter = Mathf.InverseLerp(path.Length - .61f, path.Length, along);

                    street = Mathf.Lerp(street, threshold, enter);
                    height += Mathf.Lerp(0, street - path.level, Mathf.Clamp01(along * 1.4f));
                }

                Next(style, p).Pose(Plan.InSpace(p, height), forward, sign * phase, true,
                    radiansPerMetre: pace, step: stair);
            }
        }
    }
}
