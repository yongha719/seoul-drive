using System;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Random = System.Random;

namespace SeoulDrive
{
    public sealed class Skyline
    {
        readonly Ground ground;
        readonly Surfaces mats;
        readonly Lettering labels;
        readonly Material[] panes = new Material[12];
        readonly Material[] interiors = new Material[8];
        readonly Material[] awnings;
        readonly Tiles towers = new Tiles(135);
        readonly Tiles shops = new Tiles(90);
        static readonly Vector3 Up = Vector3.up;
        static readonly string[][] StoreNames =
        {
            new[] { "그린 커피", "카페 서울", "COFFEE", "매봉 커피" },
            new[] { "우리내과", "월드 부동산", "미소치과", "늘봄안경", "해든 의원" },
            new[] { "소담 한식", "BAKERY", "강남 식당", "중앙 국수" },
            new[] { "서울은행", "BANK", "중앙은행" },
            new[] { "서울약국", "늘봄약국", "그린약국" },
            new[] { "서울 책방", "중앙 서점", "BOOKS" },
            new[] { "편의점", "24 STORE", "늘봄 편의점" },
            new[] { "CENTRAL", "BUSINESS CENTER", "LOUNGE" },
        };
        static readonly string[] Perpendicular = { "커피", "의원", "식당", "은행", "약국", "서점", "24", "주차" };

        public Skyline(Ground ground, Surfaces mats, Lettering text)
        {
            this.ground = ground;
            this.mats = mats;
            labels = text;
            awnings = new[]
            {
                mats.Lit(0x50332a), mats.Lit(0x245271), mats.Lit(0x7f332b),
                mats.Lit(0x1c5290), mats.Lit(0x116850), mats.Lit(0x313848),
                mats.Lit(0x493c63), mats.charcoal,
            };

            for (int i = 0; i < interiors.Length; i++)
            {
                var lobby = Resources.Load<Texture2D>($"Facades/Lobby{i}");

                lobby.anisoLevel = 8;
                interiors[i] = mats.WithMap(lobby, smooth: .58f);
                interiors[i].SetFloat("_Metallic", .16f);
            }

            for (int i = 0; i < panes.Length; i++)
            {
                Material window = new Material(Resources.Load<Material>("Window"));
                Texture2D facade = Resources.Load<Texture2D>($"Facades/Pane{i}");
                Texture2D mask = Resources.Load<Texture2D>($"Facades/Mask{i}");

                window.name = $"건물 외장 {i}";
                window.SetTexture("_BaseColorMap", facade);
                window.SetTexture("_MaskMap", mask);
                window.SetFloat("_SmoothnessRemapMax", .95f);
                window.SetFloat("_MetallicRemapMax", .94f);
                HDMaterial.ValidateMaterial(window);
                panes[i] = window;
            }
        }

        public void Build(Transform root, City city)
        {
            foreach (var b in city.buildings)
            {
                if (b.p.Length < 3 || b.near > 160 && b.area < 100 && b.height < 30)
                {
                    continue;
                }

                BuildingMesh(b);
            }

            towers.Finish("서울 건물", root);
            shops.Finish("저층 상가", root, true, false, 9);
        }

        void BuildingMesh(Building b)
        {
            var random = new Random(unchecked((int)b.id));
            bool detail = b.near < 35;
            bool commercial = b.use == "office" || b.use == "commercial" || b.area > 710;
            int levels = b.levels > 0 ? Mathf.RoundToInt(b.levels) : EstimateLevels(b, random);
            float height = b.height > 1 ? b.height : levels * (commercial ? 3.87f : 3.24f) + .8f;
            int floors = b.levels > 0 ? levels : Mathf.Max(1, Mathf.RoundToInt(height / 3.7f));
            int style = PickFacade(b, height, random);
            float bottom = float.MaxValue;
            float top = float.MinValue;
            Vector2 center = Vector2.zero;
            float signedArea = 0;

            for (int i = 0; i < b.p.Length; i++)
            {
                var p = b.p[i].Position;
                var q = b.p[(i + 1) % b.p.Length].Position;
                float y = ground.Height(p);

                bottom = Mathf.Min(bottom, y);
                top = Mathf.Max(top, y);
                signedArea += Plan.Cross(p, q);
                center += p;
            }

            center /= b.p.Length;

            float street = ground.Height(center);
            float eave = street + Mathf.Clamp(height, 3.2f, 275);
            float lobby = detail && floors >= 3 ? 4.55f : 0;
            float start = lobby > 0 ? street + lobby : bottom - .6f;
            var body = towers.At(center);
            Vector3 roofCenter = Plan.InSpace(center, eave);
            Vector3 right = Vector3.right;

            for (int i = 0; i < b.p.Length; i++)
            {
                var p = b.p[i].Position;
                var q = b.p[(i + 1) % b.p.Length].Position;
                Vector3 a = Plan.InSpace(p, start);
                Vector3 edge = Plan.InSpace(q - p);
                float wide = edge.magnitude;

                if (wide < .08f)
                {
                    continue;
                }

                Vector3 wall = Up * (eave - start);
                Vector3 normal = Plan.InSpace(Plan.Right(q - p).normalized * Mathf.Sign(signedArea));
                float u = Mathf.Max(1, Mathf.Round(wide / (style == 3 || style == 4 ? 2.65f : 1.73f))) / 8f;
                float v = Mathf.Max(1, floors - (lobby > 0 ? 1 : 0)) / 4f;

                body.QuadUv(
                    panes[style], a, a + edge, a + edge + wall, a + wall, normal,
                    Vector2.zero, new Vector2(u, 0), new Vector2(u, v), new Vector2(0, v)
                );
                body.Face(mats.kerb, roofCenter, a + wall, a + wall + edge, Up);

                if (lobby > 0)
                {
                    var streetBase = Plan.InSpace(p, bottom - .75f);

                    body.Quad(mats.glass, streetBase, streetBase + edge, a + edge, a, normal);
                }

                if (wide < 5 || !detail)
                {
                    continue;
                }

                var middle = a + edge * .5f;
                var side = Vector3.Cross(normal, Up);
                bool facingStreet = StreetFront(middle, normal);

                if (wide > 12)
                {
                    right = side;
                }

                if (facingStreet && lobby > 0)
                {
                    Frontage(b, normal, middle, side, wide, eave, random, style);
                }

                if (commercial && wide > 9 && height > 28)
                {
                    var topBand = middle + wall + normal * .08f;
                    var ledge = Mathf.Min(1.4f, height * .014f);

                    body.Panel(mats.aluminium, topBand - .5f * ledge * Up, edge, ledge * Up, normal);

                    if (style == 2 || style == 6 || style == 3)
                    {
                        float pitch = style == 3 ? 5.5f : 3.7f;

                        for (float span = pitch; span < wide - 1; span += pitch)
                        {
                            var strip = a + edge.normalized * span + normal * .1f;

                            body.Panel(mats.kerb, strip + wall * .5f, edge.normalized * .27f, wall, normal);
                        }
                    }
                }
            }

            if (b.area > 165 && b.near < 115 && floors >= 4)
            {
                var rotation = Quaternion.LookRotation(Vector3.Cross(right, Up));
                float extent = Mathf.Clamp(Mathf.Sqrt(b.area) * .41f, 3, 30);
                float tower = Mathf.Clamp(height * .08f, 2.5f, 9);

                body.Box(mats.post, roofCenter + Up * (tower * .49f),
                    new Vector3(extent, tower, extent * .72f), rotation);

                if (floors >= 16)
                {
                    body.Tube(mats.aluminium, roofCenter + Up * tower,
                        roofCenter + Up * (tower + 6.4f), .09f, 6, .035f, false);
                }
            }
        }

        bool StreetFront(Vector3 mid, Vector3 normal)
        {
            for (int distance = 4; distance < 45; distance += 4)
            {
                if (ground.Paved((mid + normal * distance).Xz()))
                {
                    return true;
                }
            }

            return false;
        }

        static int EstimateLevels(Building b, Random random)
        {
            if (b.area < 80)
            {
                return random.Next(1, 4);
            }

            if (b.near < 24 && b.area > 700)
            {
                return random.Next(9, 22);
            }

            if (b.area > 520 || b.use == "apartments")
            {
                return random.Next(6, 14);
            }

            return random.Next(3, 7);
        }

        static int PickFacade(Building b, float height, Random random)
        {
            if (b.name.Contains("강남파이낸스") || b.name.Contains("GS타워"))
            {
                return 8;
            }

            if (b.name.Contains("웨스트타워") || b.name.Contains("이스트타워"))
            {
                return 1;
            }

            if (height > 70)
            {
                int[] offices = { 0, 1, 2, 5, 6, 8, 9, 11 };

                return offices[random.Next(offices.Length)];
            }

            if (b.use == "apartments")
            {
                return 10;
            }

            return random.Next(3, 12);
        }

        void Frontage(
            Building b, Vector3 n, Vector3 mid, Vector3 side, float span,
            float top, Random random, int style)
        {
            var g = shops.At(mid.Xz());
            float y = mid.y - 4.55f;
            var basePos = mid - Up * 4.55f;
            var rotation = Quaternion.LookRotation(n);
            var cornice = style <= 3 ? mats.aluminium : mats.charcoal;
            int bays = Mathf.Clamp(Mathf.RoundToInt(span / 6.5f), 1, 12);
            float size = span / bays;
            int previous = -1;

            g.Box(cornice, mid + n * .42f, new Vector3(span, .22f, .92f), rotation);

            for (int bay = 0; bay < bays; bay++)
            {
                var section = basePos + side * ((bay + .5f) * size - span * .5f);
                float foundation = Mathf.Min(ground.Height(section.Xz()) - y, 1.4f);
                var topBoard = section + n * .105f + Up * 3.75f;
                float width = size - .32f;
                bool lobby = (bay == bays / 2 && b.area > 670);
                int shop = lobby ? 7 : random.Next(7);

                if (shop == previous && !lobby)
                {
                    shop = (shop + 3) % 7;
                }

                previous = shop;

                float glassHeight = 3.24f - foundation;
                var window = section + n * .063f + Up * (foundation + .5f * glassHeight);
                var canopy = awnings[shop];
                var choices = StoreNames[shop];
                string title = lobby && !string.IsNullOrWhiteSpace(b.name) ?
                    b.name : choices[random.Next(choices.Length)];

                g.Box(cornice, section - side * (size * .5f) + n * .15f + Up * 2,
                    new Vector3(.33f, 5.6f, .43f), rotation);
                g.Panel(interiors[shop], window, side * width, Up * glassHeight, n);

                for (int j = -1; j <= 1; j++)
                {
                    var beam = window + side * (width * .25f * j);

                    g.Panel(mats.charcoal, beam + n * .04f, side * .064f, Up * glassHeight, n);
                }

                for (int j = -1; j <= 1; j += 2)
                {
                    var handle = window + side * (width * .028f * j) + n * .115f - Up * .34f;

                    g.Box(mats.aluminium, handle, new Vector3(.032f, .68f, .036f), rotation);
                }

                g.Panel(canopy, topBoard, side * width, Up * 1.04f, n);
                labels.Write(g, title, topBoard + n * .021f, side, Up, width * .85f, .67f);

                if (lobby)
                {
                    g.Box(mats.aluminium, section + n * 1.42f + Up * 3.14f,
                        new Vector3(size, .18f, 2.92f), rotation);
                    g.Box(mats.Glow(0xffecd0), section + n * 2.45f + Up * 3.04f,
                        new Vector3(size * .82f, .026f, .096f), rotation);
                }
                else if (bay % 3 == 0 && b.near > 2)
                {
                    var sign = topBoard - side * (width * .46f) + n * .85f + Up * 1.83f;
                    var label = shop == 1 || shop == 2 ? title : Perpendicular[shop];

                    ProjectingSign(g, sign, n, side, canopy, label);
                }
            }

            if (!string.IsNullOrWhiteSpace(b.name) && top - y > 27 && span > 11)
            {
                Vector3 nameplate = mid + n * .31f + Up * (top - mid.y - 3.75f);

                labels.Write(g, b.name, nameplate, side, Up, span * .8f, 2.35f);
            }
        }

        void ProjectingSign(Geometry g, Vector3 sign, Vector3 n, Vector3 side, Material color, string title)
        {
            var axis = Quaternion.LookRotation(n);
            var letters = title.Replace(" ", "");
            float pitch = Mathf.Min(.85f, 2.52f / letters.Length);
            float height = pitch * letters.Length + .44f;

            g.Box(mats.charcoal, sign, new Vector3(.23f, height + .05f, 1.055f), axis);
            g.Box(color, sign, new Vector3(.255f, height, 1.01f), axis);
            g.Box(mats.post, sign - n * .68f, new Vector3(.096f, height * .72f, .44f), axis);

            for (int i = 0; i < letters.Length; i++)
            {
                Vector3 row = sign + Up * ((letters.Length * .5f - .5f - i) * pitch);
                string letter = letters[i].ToString();

                labels.Write(g, letter, row + side * .14f, -n, Up, .86f, pitch, illuminated: true);
                labels.Write(g, letter, row - side * .14f, n, Up, .86f, pitch, illuminated: true);
            }
        }
    }
}
