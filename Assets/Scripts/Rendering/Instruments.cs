using UnityEngine;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    public sealed partial class Cockpit
    {
        readonly MeshRenderer[,] digits = new MeshRenderer[3, 10];
        readonly MeshRenderer[] roadSigns = new MeshRenderer[4];
        readonly MeshRenderer[] gears = new MeshRenderer[2];
        readonly MeshRenderer[] turns = new MeshRenderer[2];
        readonly MeshRenderer[] speedLimit = new MeshRenderer[2];
        readonly Material[] mapSkin = new Material[2];
        readonly Vector2[] chartUV = new Vector2[4];
        Mesh chart;
        MeshRenderer navigation;
        float lastMapUpdate = -1;
        int oldSpeed = -1;
        int lastRoute = -1;

        void Instruments()
        {
            var center = new Vector3(Driver, .834f, .704f);
            var panel = mats.Glow(0x07111a);

            shell.Box(dark, center + forward * .026f, new Vector3(.507f, .2f, .051f));
            shell.Box(panel, center, new Vector3(.487f, .184f, .004f));
            shell.Box(leather, center + up * .104f + forward * .057f, new Vector3(.521f, .016f, .208f));
            shell.Box(plastic, center + up * .099f + back * .043f, new Vector3(.517f, .016f, .022f));

            for (int i = 0; i < 2; i++)
            {
                int side = i == 0 ? -1 : 1;
                var gauge = center + right * (.139f * side) + back * .004f;
                var tip = center + right * (.045f * side) + down * .027f + back * .009f;

                Gauge(i, gauge);
                arrows[i] = Arrow(tip, side, .014f, mats.Glow(0x48fb83, 1.26f));
                gears[i] = Emblem(i == 0 ? "D" : "R", center + down * .044f + back * .008f,
                    .023f, .024f, i == 0 ? 0x8ee1ee : 0xff9c5e);
            }

            for (int digit = 0; digit < 3; digit++)
            {
                for (int n = 0; n < 10; n++)
                {
                    Vector3 position = center + right * ((digit - 1) * .031f) + back * .006f + up * .007f;

                    digits[digit, n] = Emblem(n.ToString(), position, .034f, .064f, 0xecfaff);
                }
            }

            letters.Write(shell, "km/h", center + down * .022f + back * .006f,
                right, up, .061f, .02f, 0x92c4d7, illuminated: true);
            shell.Box(ridge, center + down * .059f + back * .006f, new Vector3(.098f, .002f, .002f));

            MapScreen();
        }

        void Gauge(int index, Vector3 origin)
        {
            const float radius = .079f;
            var white = mats.Glow(0xe0eff6, .91f);
            var red = mats.Glow(0xef594d, 1);
            var needle = new Geometry();
            int scale = index == 0 ? 8 : 9;

            shell.Ring(mats.post, origin, forward, radius + .006f, .0021f, 50, 5);
            shell.Ring(ridge, origin, forward, radius, .0012f, 56, 4, 324, 252);

            for (int j = 0; j <= scale * 5; j++)
            {
                float fraction = j / (scale * 5f);
                float angle = (fraction * 252 - 126) * Mathf.Deg2Rad;
                var radial = new Vector3(Mathf.Sin(angle), Mathf.Cos(angle), 0);
                bool major = j % 5 == 0;
                Material ink = index == 0 && fraction > .778f ? red : major ? white : ridge;
                float width = major ? .0024f : .0011f;

                shell.Beam(ink, origin + radial * (major ? .067f : .074f),
                    origin + radial * radius, width, width);

                if (major)
                {
                    string number = (j / 5 * (index == 0 ? 1 : 20)).ToString();

                    letters.Write(shell, number, origin + radial * .055f, right, up,
                        .026f, .014f, 0xe1f0fa, illuminated: true);
                }
            }

            string label = index == 0 ? "x1000 rpm" : "km/h";

            letters.Write(shell, label, origin + down * .039f, right, up, .069f, .011f,
                0xb2c0cf, illuminated: true);

            needle.Face(red, left * .003f, right * .003f, up * .071f, back);
            needle.Disk(chrome, back * .002f, back, .01f);
            needle.Disk(dark, back * .003f, back, .008f);
            needles[index] = needle.Finish("계기판 바늘", cabin, false, layer: Inside).transform;
            needles[index].localPosition = origin + back * .005f;
        }

        MeshRenderer Emblem(string label, Vector3 position, float width, float height, int color)
        {
            var display = new Geometry();

            letters.Write(display, label, position, right, up, width, height, color, illuminated: true);

            return display.Finish(label, cabin, false, layer: Inside);
        }

        MeshRenderer Arrow(Vector3 position, int side, float size, Material ink)
        {
            var shape = new Geometry();
            Vector3 axis = side == 0 ? up : right * side;
            Vector3 cross = side == 0 ? right : up;

            shape.Face(ink, position + axis * size, position + cross * size * .7f,
                position - cross * size * .7f, back);
            shape.Panel(ink, position - axis * size * .39f, cross * .54f * size, axis * .8f * size, back);

            return shape.Finish("방향", cabin, false, layer: Inside);
        }

        void MapScreen()
        {
            var center = new Vector3(.125f, .844f, .661f);
            Vector3 map = center + right * .074f + back * .018f;
            Vector3 info = center + left * .116f + back * .023f;

            shell.Box(chrome, center + forward * .018f, new Vector3(.41f, .201f, .061f));
            shell.Box(piano, center + forward * .011f, new Vector3(.405f, .197f, .051f));
            shell.Box(mats.Glow(0x0a1823), center + back * .016f, new Vector3(.383f, .172f, .003f));

            mapSkin[0] = mats.WithMap(Resources.Load<Texture2D>("Route/Main"), emissive: true);
            mapSkin[1] = mats.WithMap(Resources.Load<Texture2D>("Route/Circuit"), emissive: true);

            var display = new GameObject("경로 안내");
            Vector3 dx = right * .117f;
            Vector3 dy = up * .085f;

            display.layer = Inside;
            display.transform.SetParent(cabin, false);
            chart = new Mesh { name = "주행 지도" };
            chart.MarkDynamic();
            chart.vertices = new[] { map - dx - dy, map + dx - dy, map + dx + dy, map - dx + dy };
            chart.normals = new[] { back, back, back, back };
            chart.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            chart.RecalculateBounds();
            display.AddComponent<MeshFilter>().sharedMesh = chart;
            navigation = display.AddComponent<MeshRenderer>();
            navigation.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var marker = map + back * .003f + down * .038f;

            shell.Disk(mats.Glow(0x1485e9), marker, back, .016f, 24);
            shell.Ring(bright, marker, back, .016f, .0014f, 24);
            shell.Face(mats.Glow(0xe9faff), marker + up * .011f + back * .002f,
                marker + down * .008f + left * .008f + back * .002f,
                marker + down * .008f + right * .008f + back * .002f, back);

            string[] roads = { "테헤란로", "선릉로", "역삼로", "언주로" };

            for (int i = 0; i < roads.Length; i++)
            {
                roadSigns[i] = Emblem(roads[i], info + up * .009f, .131f, .033f, 0xe8f7ff);
            }

            var turn = info + up * .051f;
            var limit = info + down * .044f;

            turns[0] = Arrow(turn, 0, .022f, mats.Glow(0x51e0cd));
            turns[1] = Arrow(turn, 1, .022f, mats.Glow(0x51e0cd));
            shell.Disk(mats.Glow(0xe62625), limit, back, .027f, 32);
            shell.Disk(mats.Glow(0xffffff), limit + back * .001f, back, .021f, 32);
            speedLimit[0] = Emblem("50", limit + back * .002f, .039f, .031f, 0x142030);
            speedLimit[1] = Emblem("30", limit + back * .002f, .039f, .031f, 0x142030);

            for (int i = 0; i < 12; i++)
            {
                var vent = center + down * .144f + right * (.029f * i - .1595f) + back * .082f;

                shell.Box(dark, vent, new Vector3(.029f, .05f, .051f));
                shell.Box(grain, vent + back * .027f, new Vector3(.004f, .044f, .009f));
            }
        }

        void UpdateDisplay(DriverPose driver)
        {
            int speed = Mathf.RoundToInt(driver.Kph);

            if (speed != oldSpeed)
            {
                oldSpeed = speed;
                float shift = speed < 10 ? -.031f : speed < 100 ? -.0155f : 0;

                for (int digit = 0; digit < 3; digit++)
                {
                    int value = digit == 0 ? speed / 100 : digit == 1 ? speed / 10 : speed;
                    bool show = digit == 2 || value > 0;

                    for (int n = 0; n < 10; n++)
                    {
                        var glyph = digits[digit, n];

                        glyph.enabled = show && value % 10 == n;

                        if (glyph.enabled)
                        {
                            glyph.transform.localPosition = right * shift;
                        }
                    }
                }
            }

            int leg = driver.Leg % 4;
            bool rightTurn = driver.UntilTurn < 180;

            for (int i = 0; i < roadSigns.Length; i++)
            {
                roadSigns[i].enabled = i == leg;
            }

            for (int i = 0; i < 2; i++)
            {
                gears[i].enabled = driver.Reverse == (i == 1);
                turns[i].enabled = rightTurn == (i == 1);
                speedLimit[i].enabled = (driver.Limit == 30) == (i == 1);
            }

            int selected = driver.Route == Route.Loop ? 1 : 0;

            if (lastRoute != selected)
            {
                navigation.sharedMaterial = mapSkin[selected];
                lastRoute = selected;
                lastMapUpdate = -1;
            }

            if (Mathf.Abs(driver.Duration - lastMapUpdate) < .075f)
            {
                return;
            }

            Vector2 c = driver.Position + driver.Forward * 97;
            Vector2 dx = driver.Right * 298;
            Vector2 dy = driver.Forward * 217;

            chartUV[0] = UV(c - dx - dy);
            chartUV[1] = UV(c + dx - dy);
            chartUV[2] = UV(c + dx + dy);
            chartUV[3] = UV(c - dx + dy);
            chart.uv = chartUV;
            lastMapUpdate = driver.Duration;
        }

        static Vector2 UV(Vector2 p)
        {
            return new Vector2((p.x + 768) / 2048, (p.y + 576) / 4096);
        }
    }
}
