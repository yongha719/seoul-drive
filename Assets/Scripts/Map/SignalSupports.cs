using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    internal sealed partial class KerbPlan
    {
        readonly Dictionary<StreetObject, Vector2> supports = new Dictionary<StreetObject, Vector2>();

        internal Vector2 Support(StreetObject post) => supports[post];

        internal readonly List<Vector2> walkSupports = new List<Vector2>();

        void ReserveSignals(Streetscape survey)
        {
            foreach (var arm in ground.Road.markers)
            {
                if (arm.layer != "arm")
                {
                    continue;
                }

                var head = arm.p[arm.p.Length - 1].Position;
                var away = (arm.Position - head).normalized;
                var position = FitSupport(arm.Position, away);

                supports.Add(arm, position);
            }

            foreach (var signal in survey.walkSignals)
            {
                var p = signal.Position;

                walkSupports.Add(FitSupport(p, Vector2.zero));
            }
        }

        bool CanMount(Vector2 point)
        {
            // The scanline surface has 25 cm row spacing. Include the base
            // plate and one row of clearance, not only the centre of a post.
            const float clearance = .45f;

            if (ground.Paved(point) ||
                ground.Paved(point + Vector2.right * clearance) ||
                ground.Paved(point - Vector2.right * clearance) ||
                ground.Paved(point + Vector2.up * clearance) ||
                ground.Paved(point - Vector2.up * clearance))
            {
                return false;
            }

            return !BoardingZone(point) && !InsideBuilding(point) &&
                !BlocksFootpath(point) && !ground.NearCrosswalk(point, 1.65f);
        }

        // Surveyed lamp heads and control channels stay in place. Only the
        // footing can move when a measured arm conflicts with our kerb model.
        internal Vector2 FitSupport(Vector2 origin, Vector2 away, float separation = 0)
        {
            bool Available(Vector2 p)
            {
                return CanMount(p) && (separation <= 0 || Clear(p, separation));
            }

            if (Available(origin))
            {
                Reserve(origin);

                return origin;
            }

            Vector2 axis = away.sqrMagnitude < .5f ? Vector2.right : away.normalized;
            Vector2 along = Plan.Right(axis);

            for (int row = 1; row <= 127; row++)
            {
                float radius = row * .24f;
                int angles = Mathf.Clamp(row * 4, 12, 128);

                for (int i = 0; i < angles; i++)
                {
                    int step = i % 2 == 0 ? i / 2 : -(i + 1) / 2;
                    float yaw = 2 * Mathf.PI * step / angles;
                    var p = origin + radius * (axis * Mathf.Cos(yaw) + along * Mathf.Sin(yaw));

                    if (!Available(p))
                    {
                        continue;
                    }

                    Reserve(p);

                    return p;
                }
            }

            throw new InvalidOperationException($"신호기 지주를 둘 보도 없음 {origin}");
        }
    }
}
