using System;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class StreetSurface
    {
        internal ConcoursePlan Concourse { get; set; }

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

        public void Build(Transform root, IScenerySink output = null)
        {
            ground.LoadTopology();
            GroundPanels(root, output);
            StreetWorks(root, output);
            PoscoJunction();
            DrawHumps();
            ParkingMarkings(root, output);

            var sheet = SymbolSheet.Read();
            int cursor = 0;

            for (int i = 0; i < ground.Road.paint.Length; i++)
            {
                DrawLine(i, sheet.cuts, ref cursor);
            }

            foreach (var zone in ground.Road.islands)
            {
                DrawIsland(zone.p);
            }

            DrawSymbols(sheet.symbols);

            paint.Finish("노면 표시", root, false, output: output, kind: SceneryKind.Marking);
            ground.ReleaseMeshData();
        }

        void GroundPanels(Transform root, IScenerySink output)
        {
            var stairs = Concourse == null ? null : new StairCut(Concourse.stairs);
            var tiles = new Tiles(SurfaceWear.Cell);
            var backdrop = new Tiles(180);
            var materials = new[] { mats.asphalt, mats.paving, mats.lawn, mats.kerb, mats.white, mats.gravel };
            float[] offsets = { 0, .136f, .136f, .137f, .017f, .136f };
            float[] repeat = { SurfaceWear.RoadRepeat, 3f, 4.6f, 3f, 2f, 4.5f };

            if (ground.Surfaces.Length != materials.Length)
            {
                throw new InvalidOperationException("지면 도형을 새 지도로 다시 구워 주세요.");
            }

            for (int layer = 0; layer < ground.Surfaces.Length; layer++)
            {
                Vector2[] surface = ground.Surfaces[layer];
                float h = offsets[layer];
                float tile = repeat[layer];
                Tiles surfaceTiles = layer == materials.Length - 1 ? backdrop : tiles;

                for (int i = 0; i < surface.Length; i += 3)
                {
                    Vector2 a = surface[i];
                    Vector2 b = surface[i + 1];
                    Vector2 c = surface[i + 2];
                    Vector3 normal = ground.Up((a + b + c) / 3);

                    var v0 = ground.At(a, h);
                    var v1 = ground.At(b, h);
                    var v2 = ground.At(c, h);
                    var group = surfaceTiles.At(a);

                    if (stairs != null && layer != 0 && stairs.Clip(v0, v1, v2))
                    {
                        foreach (var piece in stairs.Output)
                        {
                            group.Face(
                                materials[layer], piece.a, piece.b, piece.c, normal,
                                piece.a.Xz() / tile, piece.b.Xz() / tile, piece.c.Xz() / tile
                            );
                        }
                    }
                    else
                    {
                        group.Face(materials[layer], v0, v1, v2, normal, a / tile, b / tile, c / tile);
                    }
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

            tiles.Finish("보도와 차도", root, false, true, output: output, kind: SceneryKind.Street);
            backdrop.Finish("대지", root, false, output: output, kind: SceneryKind.Land);
        }

        void DrawLine(int index, PaintCut[] cuts, ref int cursor)
        {
            var line = ground.Road.paint[index];

            // Skip the older pair of guides through the marked POSCO box.
            // The measured records stay in the lane index.
            if (line.id == "11-0000303680" || line.id == "11-0000303681")
            {
                return;
            }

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
                    float edge = PaintCut.VisibleEnd(cuts, index, ref cursor, travelled, ref t, length);

                    if (t >= length)
                    {
                        break;
                    }

                    float phase = Mathf.Repeat(travelled + t, cycle);
                    bool ink = !dashed || phase < painted;
                    float until = !dashed ? 3.8f : phase < painted ? painted - phase : cycle - phase;
                    float end = Mathf.Min(edge, t + Mathf.Max(.003f, until));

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

    }
}
