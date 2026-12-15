using UnityEngine;

namespace SeoulDrive
{
    // A level roof and a continuous first-floor slab sit above a foundation
    // that follows the whole lot. A centre sample misses uphill entrances
    // on large lots and leaves walls floating on long downhill edges.
    internal readonly struct BuildingLevels
    {
        internal const float Paving = .136f;

        internal readonly Vector2 Center;
        internal readonly float Bottom;
        internal readonly float Highest;
        internal readonly float Soffit;
        internal readonly float Eave;
        internal readonly float Winding;

        internal BuildingLevels(Ground ground, Building site, BuildingProfile profile)
        {
            var sum = Vector2.zero;
            float low = float.MaxValue;
            float high = float.MinValue;
            float signedArea = 0;
            var origin = site.p[0].Position;

            for (int i = 0; i < site.p.Length; i++)
            {
                var a = site.p[i].Position;
                var b = site.p[(i + 1) % site.p.Length].Position;
                int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 1.62f));

                sum += a;
                signedArea += Plan.Cross(a - origin, b - origin);

                for (int j = 0; j < steps; j++)
                {
                    var p = Vector2.Lerp(a, b, (float)j / steps);
                    float y = ground.Height(p) + Paving;

                    low = Mathf.Min(low, y);
                    high = Mathf.Max(high, y);
                }
            }

            Center = sum / site.p.Length;
            Bottom = low - .62f;
            Highest = high;
            Winding = Mathf.Sign(signedArea);

            float street = ground.Height(Center) + Paving;
            float clearance = profile.Homes ? 2.62f : profile.Office ? 4.46f : 3.62f;

            Soffit = profile.Plinth > 0
                ? Mathf.Max(street + profile.Plinth, high + clearance)
                : Bottom;
            Eave = Mathf.Max(street + profile.Metres, Soffit + 2.48f, high + 2.75f);
        }
    }
}
