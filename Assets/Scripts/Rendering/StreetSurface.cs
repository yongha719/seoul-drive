using System;
using UnityEngine;

namespace SeoulDrive
{
    public sealed class StreetSurface
    {
        readonly Ground ground;
        readonly Surfaces mats;
        readonly Lettering text;
        readonly Tiles paint = new Tiles(100);
        const float Lift = .014f;

        public StreetSurface(Ground ground, Surfaces mats, Lettering text)
        {
            this.ground = ground;
            this.mats = mats;
            this.text = text;
        }

        public void Build(Transform root)
        {
            GroundPanels(root);

            foreach (var line in ground.Road.paint)
            {
                DrawLine(line);
            }

            foreach (var zone in ground.Road.islands)
            {
                DrawIsland(zone.p);
            }

            foreach (var item in ground.Road.markers)
            {
                if (item.layer == "arrow" || item.layer == "diamond" || item.layer == "text")
                {
                    DrawMark(item);
                }
            }

            paint.Finish("노면 표시", root, false);
            ground.ReleaseMeshData();
        }

        void GroundPanels(Transform root)
        {
            var tiles = new Tiles(125);
            var materials = new[] { mats.asphalt, mats.paving, mats.lawn, mats.kerb, mats.white };
            float[] offsets = { 0, .136f, .145f, .137f, .017f };
            float[] repeat = { 2.45f, 3f, 2.4f, 3f, 2f };

            for (int layer = 0; layer < ground.Surfaces.Length; layer++)
            {
                Vector2[] surface = ground.Surfaces[layer];
                float h = offsets[layer];
                float tile = repeat[layer];

                for (int i = 0; i < surface.Length; i += 3)
                {
                    Vector2 a = surface[i];
                    Vector2 b = surface[i + 1];
                    Vector2 c = surface[i + 2];
                    Vector3 normal = ground.Up((a + b + c) / 3);

                    tiles.At(a).Face(
                        materials[layer], ground.At(a, h), ground.At(b, h), ground.At(c, h),
                        normal, a / tile, b / tile, c / tile
                    );
                }
            }

            foreach (Vector2[] perimeter in ground.Edges)
            {
                for (int i = 1; i < perimeter.Length; i++)
                {
                    Vector2 a = perimeter[i - 1];
                    Vector2 b = perimeter[i];
                    int pieces = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 3.4f));

                    for (int j = 0; j < pieces; j++)
                    {
                        Vector2 first = Vector2.Lerp(a, b, j / (float)pieces);
                        Vector2 last = Vector2.Lerp(a, b, (j + 1f) / pieces);
                        Vector2 side = Plan.Right(last - first).normalized;
                        Vector2 mid = (first + last) * .5f;
                        Vector3 facing = Plan.InSpace(ground.Paved(mid + side * .3f) ? side : -side);

                        tiles.At(first).Quad(mats.kerb,
                            ground.At(first, -.05f), ground.At(last, -.05f),
                            ground.At(last, .139f), ground.At(first, .139f), facing);
                    }
                }
            }

            tiles.Finish("보도와 차도", root, false, true);

            var backdrop = new Tiles(180);

            for (int x = -400; x < 850; x += 12)
            {
                for (int z = -480; z < 3600; z += 12)
                {
                    var point = new Vector2(x, z);
                    var p0 = ground.At(point, -.19f);
                    var p1 = ground.At(point + Vector2.right * 12, -.19f);
                    var p2 = ground.At(point + Vector2.one * 12, -.19f);
                    var p3 = ground.At(point + Vector2.up * 12, -.19f);

                    backdrop.At(point).Quad(mats.concrete, p0, p1, p2, p3, Vector3.up);
                }
            }

            backdrop.Finish("대지", root, false);
        }

        void DrawLine(PaintLine line)
        {
            int kind = line.k;
            bool yellow = kind == 1 || kind == 9 || kind == 10;
            bool bus = kind == 5 || kind == 17;
            bool dashed = kind == 3 || kind == 9 || kind == 12 ||
                (kind == 1 || kind == 6 || bus) && line.sub == 2;
            bool doubled = kind == 1 && line.sub >= 3 || bus && line.sub > 2;
            float width = kind == 4 ? .46f : kind == 12 ? .11f : .155f;
            var material = yellow ? mats.yellow : bus ? mats.blue : mats.white;
            float cycle = kind == 12 ? 2.1f : kind == 3 ? 1.5f : 8;
            float painted = kind == 12 ? .92f : kind == 3 ? .55f : 3f;
            float travelled = 0;

            for (int i = 1; i < line.p.Length; i++)
            {
                Vector2 a = line.p[i - 1].Position;
                Vector2 b = line.p[i].Position;
                float length = Vector2.Distance(a, b);

                if (length < .004f)
                {
                    continue;
                }

                Vector2 axis = (b - a) / length;
                Vector2 offset = Plan.Right(axis) * .151f;
                float t = 0;

                while (t < length - .0005f)
                {
                    float phase = Mathf.Repeat(travelled + t, cycle);
                    bool ink = !dashed || phase < painted;
                    float until = !dashed ? 3.8f : phase < painted ? painted - phase : cycle - phase;
                    float end = Mathf.Min(length, t + Mathf.Max(.003f, until));

                    if (ink && end > t + .008f)
                    {
                        var p = a + t * axis;
                        var q = a + end * axis;

                        if (doubled)
                        {
                            Strip(material, p - offset, q - offset, width);
                            Strip(material, p + offset, q + offset, width);
                        }
                        else
                        {
                            Strip(material, p, q, width);
                        }
                    }

                    t = end;
                }

                travelled += length;
            }
        }

        void Strip(Material mat, Vector2 a, Vector2 b, float width, float height = Lift)
        {
            Vector2 across = Plan.Right(b - a).normalized * (width * .5f);

            paint.At(a).Quad(mat,
                ground.At(a - across, height), ground.At(a + across, height),
                ground.At(b + across, height), ground.At(b - across, height), Vector3.up);
        }

        void DrawIsland(MapPoint[] p)
        {
            var between = new System.Collections.Generic.List<Vector2>();
            float lo = float.MaxValue;
            float hi = float.MinValue;
            var axis = new Vector2(.66f, .75f).normalized;

            for (int i = 1; i < p.Length; i++)
            {
                Vector2 a = p[i - 1].Position;
                Vector2 b = p[i].Position;
                float t = Vector2.Dot(axis, a);

                lo = Mathf.Min(lo, t);
                hi = Mathf.Max(hi, t);
                Strip(mats.yellow, a, b, .14f, .018f);
            }

            for (float t = lo + .9f; t < hi; t += 1.25f)
            {
                between.Clear();

                for (int i = 1; i < p.Length; i++)
                {
                    Vector2 a = p[i - 1].Position;
                    Vector2 b = p[i].Position;
                    float sa = Vector2.Dot(axis, a);
                    float sb = Vector2.Dot(axis, b);

                    if ((sa > t) != (sb > t))
                    {
                        between.Add(Vector2.Lerp(a, b, (t - sa) / (sb - sa)));
                    }
                }

                if (between.Count == 2)
                {
                    Strip(mats.yellow, between[0], between[1], .18f, .018f);
                }
            }
        }

        void DrawMark(StreetObject mark)
        {
            var p = mark.Position;
            Vector2 f = Plan.Forward(mark.angle * Mathf.Deg2Rad);
            Vector2 r = Plan.Right(f);

            if (mark.layer == "diamond")
            {
                for (int i = -1; i <= 1; i += 2)
                {
                    Strip(mats.white, p + i * f * 2, p + r * .66f, .135f);
                    Strip(mats.white, p + i * f * 2, p - r * .66f, .135f);
                }

                return;
            }

            if (mark.layer == "text")
            {
                if (mark.name.Contains("금지") || mark.name.Length > 5)
                {
                    return;
                }

                Vector3 dr = Plan.InSpace(r, ground.Grade(p, r)).normalized;
                Vector3 df = Plan.InSpace(f, ground.Grade(p, f)).normalized;
                float size = mark.name.Length <= 2 ? 3.8f : 2.85f;

                text.Write(paint.At(p), mark.name, ground.At(p, .025f), dr, df,
                    1.95f, size, 0xecebe2, stretch: true);

                return;
            }

            if (mark.k == 21)
            {
                Strip(mats.white, p - f, p + f + r * .66f, .16f);
                Strip(mats.white, p - f, p + f - r * .66f, .16f);
                Strip(mats.white, p + f + r * .66f, p + f - r * .66f, .16f);

                return;
            }

            if (mark.k == 10 || mark.k == 11 || mark.k == 15)
            {
                Vector2 previous = p + f * .68f + r * .44f;

                Strip(mats.white, previous, p - f * 1.65f + r * .44f, .22f);

                for (int j = 1; j <= 10; j++)
                {
                    float a = j * Mathf.PI / 10f;
                    Vector2 q = p + f * (.68f + .9f * Mathf.Sin(a)) + r * (.44f * Mathf.Cos(a));

                    Strip(mats.white, previous, q, .22f);
                    previous = q;
                }

                ArrowTip(previous - f * 1.45f, -f, .43f, 1.55f);

                return;
            }

            bool straight = mark.k == 7 || mark.k == 8 || mark.k == 9 || mark.k == 14;
            bool left = mark.k == 5 || mark.k == 8 || mark.k == 13 || mark.k == 14;
            bool right = mark.k == 6 || mark.k == 9 || mark.k == 13 || mark.k == 14;

            if (!straight && !left && !right)
            {
                return;
            }

            Strip(mats.white, p - f * 1.95f, p + f * (straight ? .73f : .24f), .24f);

            if (straight)
            {
                ArrowTip(p + f * 2.15f, f, .46f, 1.6f);
            }

            if (left)
            {
                BendArrow(p, f, -r);
            }

            if (right)
            {
                BendArrow(p, f, r);
            }
        }

        void BendArrow(Vector2 p, Vector2 f, Vector2 side)
        {
            var elbow = p + f * .47f + side * .28f;
            var head = elbow + side * .82f;

            Strip(mats.white, p + .13f * f, elbow, .23f);
            Strip(mats.white, elbow, elbow + side * .24f, .23f);
            ArrowTip(head, side, .59f, .77f);
        }

        void ArrowTip(Vector2 tip, Vector2 axis, float width, float length)
        {
            Vector2 p = tip - axis * length;
            Vector2 r = Plan.Right(axis) * width;

            paint.At(tip).Face(mats.white,
                ground.At(p - r, .016f), ground.At(p + r, .016f),
                ground.At(tip, .016f), Vector3.up);
        }
    }
}
