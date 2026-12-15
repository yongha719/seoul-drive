using System;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    [Serializable]
    internal struct RoadHump
    {
        internal const int Bytes = 7 * sizeof(float);

        public float x, z;
        public float dx, dz;
        public float length, width;
        public float rise;

        internal Vector2 Center => new Vector2(x, z);
        internal Vector2 Along => new Vector2(dx, dz);
        internal Vector2 Right => new Vector2(dz, -dx);
        internal float Reach => (length + width) * .5f;

        internal bool Valid =>
            length >= 1.9f && length <= 6 && width >= 2.7f && width <= 21 &&
            Mathf.Abs(Along.sqrMagnitude - 1) < .0001f &&
            Mathf.Abs(x) < 100000 && Mathf.Abs(z) < 100000 && (rise == .1f || rise == 0);

        internal bool Covers(Vector2 point)
        {
            var delta = point - Center;

            return Mathf.Abs(Vector2.Dot(delta, Along)) <= length * .5f &&
                Mathf.Abs(Vector2.Dot(delta, Right)) <= width * .5f;
        }

        internal float Height(Vector2 point)
        {
            var delta = point - Center;
            float longitudinal = Vector2.Dot(delta, Along);

            if (rise == 0 || Mathf.Abs(longitudinal) >= length * .5f)
            {
                return 0;
            }

            float transverse = Vector2.Dot(delta, Right);

            return Profile(longitudinal, transverse);
        }

        // Circular segment through both ground contacts and the crown.
        // Rationalise the subtraction to avoid precision loss near the ends.
        internal float Profile(float longitudinal, float transverse)
        {
            float edge = width * .5f - Mathf.Abs(transverse);
            float excess = length * length * .25f - longitudinal * longitudinal;

            if (rise == 0 || edge <= 0 || excess <= 0)
            {
                return 0;
            }

            float below = (length * length * .25f - rise * rise) / (2 * rise);
            float height = excess / (Mathf.Sqrt(below * below + excess) + below);

            return height * Mathf.Clamp01(edge / .22f);
        }
    }

    // Source only. Baked graphics include both classes, but a painted warning
    // adds no physics data to a resident surface page.
    [Serializable]
    internal sealed class HumpMap
    {
        public RoadHump[] humps;

        FacilityIndex<RoadHump> index;

        internal static HumpMap Read()
        {
            const string path = "Assets/Editor/GeometrySource/Humps.json";
            var data = JsonUtility.FromJson<HumpMap>(File.ReadAllText(path));

            data.index = new FacilityIndex<RoadHump>(48);

            foreach (var hump in data.humps)
            {
                if (!hump.Valid)
                {
                    throw new InvalidDataException("방지턱의 방향 또는 크기가 잘못되었습니다.");
                }

                data.index.Add(hump, hump.Center, hump.Center, hump.Reach);
            }

            return data;
        }

        internal float Rise(Vector2 point)
        {
            foreach (var hump in index.At(point))
            {
                float height = hump.Height(point);

                if (height > 0)
                {
                    return height;
                }
            }

            return 0;
        }

        internal bool Near(Vector2 point) => index.At(point).Count > 0;

        internal bool At(Vector2 point, out RoadHump feature)
        {
            foreach (var hump in index.At(point))
            {
                if (hump.Covers(point))
                {
                    feature = hump;

                    return true;
                }
            }

            feature = default;

            return false;
        }
    }
}
