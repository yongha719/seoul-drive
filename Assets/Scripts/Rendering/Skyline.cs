using System;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Random = System.Random;

namespace SeoulDrive
{
    public sealed partial class Skyline
    {
        internal ConcoursePlan Concourse { get; set; }

        readonly Ground ground;
        readonly Surfaces mats;
        readonly Lettering labels;
        readonly Material[] panes = new Material[16];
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

        internal System.Action<StreetEmitter> Emit { get; set; }

        public Skyline(Ground ground, Surfaces mats, Lettering text)
        {
            this.ground = ground;
            this.mats = mats;
            labels = text;
            awnings = new[]
            {
                mats.Panel(0x50332a), mats.Panel(0x245271), mats.Panel(0x7f332b),
                mats.Panel(0x1c5290), mats.Panel(0x116850), mats.Panel(0x313848),
                mats.Panel(0x493c63, 32, .87f), mats.Panel(0x252833),
            };

            for (int i = 0; i < interiors.Length; i++)
            {
                var lobby = Resources.Load<Texture2D>($"Facades/Lobby{i}");

                lobby.anisoLevel = 8;
                interiors[i] = mats.WithMap(lobby, smooth: .58f);
                interiors[i].SetFloat("_Metallic", .16f);
                float morning = i == 6 ? .9f : i == 0 || i == 7 ? .28f : .055f;

                mats.Night.Register(interiors[i], Color.white, 43, morning, lobby);
                mats.Register(interiors[i]);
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
                var rooms = Resources.Load<Texture2D>($"Facades/Rooms{i}");
                float early = i == 4 || i == 7 || i == 10 || i == 12 || i == 13 ? .35f : .093f;

                window.SetTextureScale("_EmissiveColorMap", Vector2.one * .25f);
                mats.Night.Register(window, Color.white, 64, early, rooms);
                panes[i] = window;
                mats.Register(window);
            }
        }

        public void Build(Transform root, City city, IScenerySink output = null)
        {
            foreach (var b in city.buildings)
            {
                if (b.p.Length < 3 || b.near > 160 && b.area < 100 && b.height < 30)
                {
                    continue;
                }

                BuildingMesh(b);
            }

            Debug.Log($"Seoul Drive trade facades {fittedBuildings} buildings, {groundSigns} ground and {upperSigns} upper signs");

            towers.Finish("서울 건물", root, output: output, kind: SceneryKind.Building);
            shops.Finish("저층 상가", root, true, false, 9, output);
        }

        void BuildingMesh(Building b)
        {
            var random = new Random(unchecked((int)b.id));
            var profile = new BuildingProfile(b);

            if (profile.Landmark != TowerStyle.None && profile.Landmark != TowerStyle.Gs)
            {
                Landmark(b, profile);

                return;
            }

            bool detail = b.near <= 40;
            bool commercial = profile.Office || profile.Shops;
            float height = profile.Metres;
            int floors = profile.Storeys;
            int style = PickFacade(b, profile, random);
            var levels = new BuildingLevels(ground, b, profile);
            Vector2 center = levels.Center;
            float eave = levels.Eave;
            float lobby = profile.Plinth;
            float start = levels.Soffit;
            var body = towers.At(center);
            Vector3 roofCenter = Plan.InSpace(center, eave);
            Vector3 right = Vector3.right;
            int trading = detail && lobby > 0 ? TradingFace(b, levels) : -1;

            if (trading >= 0)
            {
                fittedBuildings++;
            }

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
                Vector3 normal = Plan.InSpace(Plan.Right(q - p).normalized * levels.Winding);
                float bayWidth = profile.Homes ? 2.49f : style == 3 || style == 4 ? 2.65f : 1.73f;
                float u = Mathf.Max(1, Mathf.Round(wide / bayWidth)) / 8f;
                float v = Mathf.Max(1, floors - (lobby > 0 ? 1 : 0)) / 4f;

                // Offset by entire curtain-wall repeats. Window frames are
                // unchanged, but adjacent towers have different tenants.
                int pattern = unchecked((int)b.id + i * 31);
                var origin = new Vector2(pattern & 3, (pattern >> 2) & 3);

                body.QuadUv(
                    panes[style], a, a + edge, a + edge + wall, a + wall, normal,
                    origin, origin + new Vector2(u, 0), origin + new Vector2(u, v), origin + new Vector2(0, v)
                );
                body.Face(mats.kerb, roofCenter, a + wall, a + wall + edge, Up);

                if (Concourse != null && Concourse.doors.Contains((b.id, i)))
                {
                    OpenLobby(b, body, a + .5f * edge, normal, wide, levels.Bottom);

                    continue;
                }

                if (lobby > 0)
                {
                    // A shopfront or entrance overlays this face on the street.
                    // Uphill return walls and side alleys keep windows, too.
                    var foot = Plan.InSpace(p, levels.Bottom);
                    float shift = Mathf.Max(1, Mathf.Round((start - levels.Bottom) / 3.4f)) / 4;

                    body.QuadUv(
                        panes[style], foot, foot + edge, a + edge, a, normal,
                        Vector2.zero, new Vector2(u, 0), new Vector2(u, shift), new Vector2(0, shift)
                    );
                }

                if (wide < 5 || !detail)
                {
                    continue;
                }

                var middle = a + edge * .5f;
                var side = Vector3.Cross(normal, Up);
                float setback = StreetFront(middle, normal);

                if (wide > 12)
                {
                    right = side;
                }

                if (setback > 0 && lobby > 0)
                {
                    bool surveyed = b.trades != null && b.trades.Length != 0;
                    bool groundTrade = trading == i && b.trades[0].floor == 1;

                    if (trading == i)
                    {
                        UpperShops(b, profile, middle, normal, side, wide, wall.y, setback);
                    }

                    if (groundTrade || !surveyed && profile.Shops)
                    {
                        Frontage(b, normal, middle, side, wide, eave, random, style, lobby, setback);
                    }
                    else if (!profile.Homes)
                    {
                        BusinessEntrance(b, normal, middle, side, wide, setback);
                    }
                    else
                    {
                        Residential(b, normal, middle, side, wide, wall.y, floors, setback);
                    }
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

        float StreetFront(Vector3 mid, Vector3 normal)
        {
            for (int distance = 1; distance <= 31; distance += 2)
            {
                if (ground.Paved((mid + normal * distance).Xz()))
                {
                    return distance;
                }
            }

            return 0;
        }

        static int PickFacade(Building b, BuildingProfile profile, Random random)
        {
            if (profile.Landmark == TowerStyle.Gs)
            {
                return 8;
            }

            if (profile.Homes)
            {
                if (profile.Storeys >= 8)
                {
                    return 10;
                }

                bool brick = b.built > 0 ? b.built <= 2001 : b.id % 3 == 0;

                return brick ? 12 : 13;
            }

            if (profile.Office && (profile.Metres > 52 || b.built >= 2010))
            {
                int[] offices = { 0, 1, 2, 5, 6, 8, 9, 11, 14, 15 };

                return offices[random.Next(offices.Length)];
            }

            if (b.built is > 0 and < 1990 || b.use == "school")
            {
                return random.Next(2) == 0 ? 7 : 4;
            }

            int[] masonry = { 3, 4, 6, 7, 10, 11, 13 };

            return masonry[random.Next(masonry.Length)];
        }

        void Frontage(
            Building b, Vector3 n, Vector3 mid, Vector3 side, float span,
            float top, Random random, int style, float plinth, float setback)
        {
            var g = shops.At(mid.Xz());
            var rotation = Quaternion.LookRotation(n);
            var cornice = style <= 3 ? mats.aluminium : mats.charcoal;
            int bays = Mathf.Clamp(Mathf.RoundToInt(span / 6.5f), 1, 12);
            float size = span / bays;
            int previous = -1;
            var plan = new TradePlan(b, bays);

            g.Box(cornice, mid + n * .42f, new Vector3(span, .22f, .92f), rotation);

            for (int bay = 0; bay < bays; bay++)
            {
                var section = mid + side * ((bay + .5f) * size - span * .5f);
                float foundation = Threshold(section);
                float shopTop = Mathf.Min(0, foundation + plinth + .32f);
                float lintel = shopTop - .64f;
                float windowTop = lintel - .52f;
                var topBoard = section + n * .105f + Up * lintel;
                float width = size - .32f;
                bool lobby = bay == plan.Lobby;
                var tenant = plan.ForBay(bay, out bool first);
                int shop = tenant?.style ?? (lobby ? 7 : random.Next(7));

                if (tenant == null && shop == previous && !lobby)
                {
                    shop = (shop + 3) % 7;
                }

                previous = shop;

                float glassHeight = windowTop - foundation;
                var window = section + n * .063f + Up * (foundation + .5f * glassHeight);
                var canopy = awnings[shop];
                var choices = StoreNames[shop];
                string title = tenant?.sign ?? (lobby && !string.IsNullOrWhiteSpace(b.name) ?
                    b.name : choices[random.Next(choices.Length)]);
                bool pale = tenant != null && tenant.style != 6 && (b.id + shop) % 3 == 0;

                if (shopTop < -.18f)
                {
                    g.Panel(cornice, section + n * .042f + Up * (shopTop * .5f), side * size, Up * -shopTop, n);
                }

                float baseOfPost = Threshold(section - side * (size * .5f)) - .15f;

                g.Box(cornice, section - side * (size * .5f) + n * .15f + Up * (baseOfPost * .5f),
                    new Vector3(.33f, .16f - baseOfPost, .43f), rotation);
                g.Panel(interiors[shop], window, side * width, Up * glassHeight, n);

                if (setback > 1.5f && glassHeight > 1.45f)
                {
                    var light = window + n * .76f + Up * (.27f * glassHeight);

                    Emit?.Invoke(StreetEmitter.Shop(light, n, shop));
                }

                ThresholdStep(g, section, side, n, width, foundation, rotation);

                for (int j = -1; j <= 1; j++)
                {
                    var beam = window + side * (width * .25f * j);

                    g.Panel(mats.charcoal, beam + n * .04f, side * .064f, Up * glassHeight, n);
                }

                for (int j = -1; j <= 1; j += 2)
                {
                    var handle = section + side * (width * .028f * j) + n * .15f + Up * (foundation + 1.04f);

                    g.Box(mats.aluminium, handle, new Vector3(.032f, .68f, .036f), rotation);
                }

                ShopBoard(g, tenant, first, canopy, topBoard, n, side, width, pale, title);

                if (tenant != null && first)
                {
                    ShopWindow(g, tenant, window, side, n, width, canopy);
                }

                if (lobby && setback > 3)
                {
                    g.Box(mats.aluminium, section + n * 1.42f + Up * (windowTop - .1f),
                        new Vector3(size, .18f, 2.92f), rotation);
                    g.Box(mats.Glow(0xffecd0), section + n * 2.45f + Up * (windowTop - .2f),
                        new Vector3(size * .82f, .026f, .096f), rotation);
                }
                else if ((tenant == null || first) && bay % 3 == 0 && setback > 2 && b.id % 4 != 1)
                {
                    var sign = topBoard - side * (width * .46f) + n * .85f + Up * 1.83f;
                    var label = tenant != null || shop == 1 || shop == 2 ? title : Perpendicular[shop];

                    ProjectingSign(g, sign, n, side, canopy, label);
                }
            }

            if (!string.IsNullOrWhiteSpace(b.name) && top - mid.y > 23 && span > 11)
            {
                Vector3 nameplate = mid + n * .31f + Up * (top - mid.y - 3.75f);

                labels.Write(g, b.name, nameplate, side, Up, span * .8f, 2.35f, illuminated: true);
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
