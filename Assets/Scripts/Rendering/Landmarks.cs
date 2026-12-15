using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Skyline
    {
        static readonly Vector3 X = Vector3.right;
        static readonly Vector3 Z = Vector3.forward;

        void Landmark(Building b, BuildingProfile profile)
        {
            Vector2 lower = b.p[0].Position;
            Vector2 upper = lower;

            foreach (var vertex in b.p)
            {
                lower = Vector2.Min(lower, vertex.Position);
                upper = Vector2.Max(upper, vertex.Position);
            }

            Vector2 center = (lower + upper) * .5f;
            Geometry g = towers.At(center);
            Vector3 basePos = ground.At(center);
            float width = upper.x - lower.x;
            float depth = upper.y - lower.y;
            float h = profile.Metres;

            switch (profile.Landmark)
            {
                case TowerStyle.DepartmentStore:
                case TowerStyle.Annexe:
                    DepartmentStore(g, b, profile);
                    break;

                case TowerStyle.Posco:
                    PoscoCenter(g, basePos, width, depth, h);
                    break;

                case TowerStyle.Finance:
                    FinanceCenter(g, basePos, width, depth, h);
                    break;

                case TowerStyle.Centerfield:
                    Centerfield(g, basePos, width, depth, h, profile.Storeys);
                    break;

                case TowerStyle.Dongbu:
                    FinancialCenter(g, basePos, width, depth, h);
                    break;
            }
        }

        void GlassBlock(
            Geometry g, Vector3 foot, float width, float depth, float height,
            int floors, int style, float inset = 0)
        {
            for (int i = 0; i < 4; i++)
            {
                Vector3 n = i switch
                {
                    0 => X,
                    1 => Z,
                    2 => -X,
                    _ => -Z,
                };
                Vector3 side = Vector3.Cross(n, Up);
                float span = i % 2 == 0 ? depth : width;
                float distance = i % 2 == 0 ? width * .5f : depth * .5f;
                Vector3 bottom = foot + n * distance;
                Vector3 top = bottom + Up * height - n * inset;
                Vector3 lo = side * (span * .5f);
                Vector3 hi = side * (span * .5f - inset);
                float u = Mathf.Round(span / 1.63f) / 8;
                float v = floors / 4f;
                Vector3 normal = (n * height + Up * inset).normalized;

                g.QuadUv(
                    panes[style], bottom - lo, bottom + lo, top + hi, top - hi, normal,
                    Vector2.zero, new Vector2(u, 0), new Vector2(u, v), new Vector2(0, v)
                );
            }

            g.Panel(mats.post, foot + Up * height, X * (width - inset * 2), Z * (depth - inset * 2), Up);
        }

        void Mast(Geometry g, Vector3 foot, float length)
        {
            g.Tube(mats.aluminium, foot, foot + Up * length, .32f, 8, .082f);

            for (int i = 1; i <= 3; i++)
            {
                Vector3 ring = foot + Up * (length * .165f * i);

                g.Tube(mats.post, ring, ring + Up * .25f, 1.7f - .3f * i, 12);
            }

            g.Tube(mats.Glow(0xff3934), foot + Up * length, foot + Up * (length + .38f), .16f, 6);
        }

        void PoscoCenter(Geometry g, Vector3 p, float w, float d, float h)
        {
            // The public register stores the height of the tallest volume, and
            // the original aerial outline groups the 30- and 20-storey halls.
            Vector3 east = p + Z * (d * .32f) - X;
            Vector3 west = p - Z * (d * .32f) + X * 6;
            float depth = d * .355f;
            float heightWest = h * .69f;

            GlassBlock(g, p - Up * 4, w - 4, d - 1, 15, 3, 8);
            GlassBlock(g, east, w - 4, depth, h, 30, 14);
            GlassBlock(g, west, w - 13, depth, heightWest, 20, 14);
            GlassBlock(g, p + Up * 7, w - 21, d * .32f, 17, 4, 0);
            g.Box(mats.aluminium, west + Up * heightWest, new Vector3(w - 9, .66f, depth + 3));
            g.Box(mats.charcoal, west + Up * (heightWest + 1), new Vector3(w - 15, 1.5f, depth - 2));
            g.Box(mats.plaster, west + Up * (heightWest + 2), new Vector3(w - 12, .41f, depth - 3));

            Vector3 fin = east - X * (w * .5f - 6.4f) - Z * (depth * .5f - 1);

            GlassBlock(g, fin, 8.45f, 2.44f, h + 10, 33, 14);
            g.Box(mats.aluminium, fin + X * 3.6f + Up * (h * .49f),
                new Vector3(.59f, h + 1, 4.4f));
            Mast(g, fin + X * 7.5f + Up * h, 16.5f);

            var nameplate = east + Up * (h - 5.1f) + Z * (depth * .5f + .08f);

            g.Panel(mats.charcoal, nameplate, X * (w - 5), Up * 10, Z);
            labels.Write(g, "POSCO", nameplate + Z * .06f + X * 26, -X, Up, 21, 5.8f);
            g.Box(mats.post, p - X * 40 + Up * 8, new Vector3(23, .8f, 56));

            for (int i = -3; i <= 3; i++)
            {
                var joint = p + Z * (i * 6.5f) - X * (w * .5f + 1);

                g.Tube(mats.aluminium, joint - Up, joint + Up * 7.9f, .35f, 10);
            }

            var entry = p - X * (w * .5f + 2.6f) + Up * 6.6f;

            labels.Write(g, "포스코센터", entry, Z, Up, 10, 1.5f);
        }

        void FinanceCenter(Geometry g, Vector3 origin, float width, float depth, float height)
        {
            Vector3 p = origin - X * (width * .088f);
            float w = width * .69f;
            float d = depth * .87f;
            float shaft = height - 29;

            GlassBlock(g, p - Up * 3, w + 4, d + 4, 14, 3, 8);
            GlassBlock(g, p + Up * 11, w, d, shaft, 39, 15);
            GlassBlock(g, p + Up * (shaft + 11), w, d, 18, 3, 15, 14.2f);

            for (int sign = -1; sign <= 1; sign += 2)
            {
                Vector3 section = p + Z * (sign * (d * .5f + .09f));

                for (int row = 0; row < 18; row++)
                {
                    var band = section + Up * (16 + row * 9.23f);

                    g.Panel(mats.glass, band, X * 14, Up * 4.18f, Z * sign);
                    g.Panel(mats.aluminium, band - Up * 2.18f, X * 14, Up * .38f, Z * sign);
                }

                for (int end = -1; end <= 1; end += 2)
                {
                    var corner = p + Z * (sign * d * .5f) + X * (end * w * .5f);

                    g.Tube(mats.concrete, corner - Up * 2, corner + Up * 8, 3.1f, 8);
                    g.Tube(mats.aluminium, corner + Up * 8, corner + Up * 11.3f, 3.5f, 8, 2.1f);
                    g.Tube(mats.aluminium, corner + Up * 11, corner + Up * (11 + shaft), .22f, 6);
                }
            }

            for (int band = 0; band < 3; band++)
            {
                float inset = 4.5f * band;
                Vector3 row = p + Up * (height - 18 + band * 5.7f);

                g.Box(mats.aluminium, row, new Vector3(w + .5f - inset * 2, .66f, d + .6f - inset * 2));
            }

            var collar = p + Up * height;

            g.Box(mats.post, collar, new Vector3(w - 27, 1, d - 27));
            Mast(g, collar, 12.3f);
            labels.Write(g, "GFC", p - X * (w * .5f + 2.1f) + Up * 8, Z, Up, 9, 2.48f);
        }

        void Centerfield(Geometry g, Vector3 p, float w, float d, float h, int storeys)
        {
            GlassBlock(g, p - Up * 3, w, d, 18, 4, 9);
            GlassBlock(g, p + Up * 15, w - 2, d - 2, h - 24, storeys - 5, 1);
            GlassBlock(g, p + Up * (h - 9), w - 8, d - 8, 9, 2, 9);

            for (int i = 0; i < 4; i++)
            {
                Vector3 n = Quaternion.AngleAxis(i * 90, Up) * X;
                Vector3 side = Vector3.Cross(n, Up);
                float length = i % 2 == 0 ? d : w;
                float inset = (i % 2 == 0 ? w : d) * .5f;
                Vector3 face = p + n * (inset - .91f);
                int count = Mathf.RoundToInt((length - 4) / 2.25f);

                for (int j = 0; j <= count; j++)
                {
                    float x = (length - 4) * ((float)j / count - .5f);
                    float top = Mathf.Abs(x) < length * .38f ? h : h - 7.6f;
                    Vector3 strut = face + side * x;

                    g.Panel(mats.aluminium, strut + Up * ((15 + top) * .5f),
                        side * (j % 3 == 0 ? .19f : .096f), Up * (top - 15), n);

                    if (j % 3 == 0)
                    {
                        g.Beam(mats.aluminium, strut + Up * top, strut + Up * top - n * 3.3f, .2f, .24f);
                    }
                }

                for (int j = 0; j < 3; j++)
                {
                    var belt = face + Up * (14.8f + j * (h - 24) * .48f) + n * .16f;

                    g.Panel(mats.post, belt, side * (length - 2), Up * .87f, n);
                }
            }

            var fascia = p + X * (w * .5f + .12f) + Up * 10;

            g.Panel(mats.charcoal, fascia, Z * 24, Up * 3.8f, X);
            labels.Write(g, "CENTERFIELD", fascia + X * .05f, -Z, Up, 21, 1.91f);
        }

        void FinancialCenter(Geometry g, Vector3 p, float w, float d, float h)
        {
            GlassBlock(g, p - Up * 3, w, d, h + 3, 35, 9);

            for (int i = -1; i <= 1; i += 2)
            {
                var a = p + X * (i * (w * .5f + .12f)) - Z * (d * .46f);
                var b = a + Z * (d * .92f) + Up * (h * .75f);
                Vector3 c = a + Up * h;
                Vector3 normal = i * X;

                g.Face(panes[15], a, b, c, normal, Vector2.zero, new Vector2(3, 6), new Vector2(0, 8));
                g.Beam(mats.aluminium, a, b, .66f, .95f);
                g.Beam(mats.aluminium, b, c, .64f, .75f);
                g.Beam(mats.post, b - Z * 8, b - Up * (h * .75f), .68f, 1.2f);
            }

            var name = p + Z * (d * .5f + .14f) + Up * (h - 5.6f);

            labels.Write(g, "DB", name, -X, Up, 11, 4.6f);
        }
    }
}
