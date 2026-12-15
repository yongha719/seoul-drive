using UnityEngine;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    public sealed partial class Cockpit
    {
        readonly MeshRenderer[,] digits = new MeshRenderer[3, 10];
        readonly Geometry sign = new Geometry();
        Mesh signMesh;
        Vector3 signPosition;
        string priorStreet;
        readonly MeshRenderer[] gears = new MeshRenderer[7];
        readonly MeshRenderer[] turns = new MeshRenderer[3];
        readonly MeshRenderer[] speedLimit = new MeshRenderer[2];
        readonly ChartDisplay navigationMap;
        readonly Vector2[] chartUV = new Vector2[4];
        Mesh chart;
        float lastMapUpdate = -1;
        int oldSpeed = -1;

        void Instruments()
        {
            var center = new Vector3(Driver, .849f, .704f);

            Visor(center);

            for (int i = 0; i < gears.Length; i++)
            {
                string label = i == 0 ? "R" : $"D{i}";

                gears[i] = Emblem(label, center + down * .044f + back * .008f,
                    .046f, .024f, i == 0 ? 0xff9c5e : 0x8ee1ee);
            }

            for (int i = 0; i < 2; i++)
            {
                int side = i == 0 ? -1 : 1;
                var gauge = center + right * (.139f * side) + back * .004f;
                var tip = center + right * (.045f * side) + down * .027f + back * .009f;

                Gauge(i, gauge);
                arrows[i] = Arrow(tip, side, .014f, mats.Glow(0x48fb83, 1.26f));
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

            Trim(grain, center + forward * .019f, .419f, .211f, .026f, .061f);
            Trim(chrome, center + forward * .004f, .412f, .206f, .021f, .033f);
            Trim(piano, center + back * .002f, .408f, .202f, .019f, .025f);
            Trim(mats.Glow(0x0a1823), center + back * .016f, .388f, .174f, .009f, .002f);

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
            var navigation = display.AddComponent<MeshRenderer>();

            navigation.sharedMaterial = mats.WithMap(navigationMap.Image, emissive: true);
            navigation.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            BuildTrail(map);

            var marker = map + back * .003f + down * .038f;

            shell.Disk(mats.Glow(0x1485e9), marker, back, .016f, 24);
            shell.Ring(bright, marker, back, .016f, .0014f, 24);
            shell.Face(mats.Glow(0xe9faff), marker + up * .011f + back * .002f,
                marker + down * .008f + left * .008f + back * .002f,
                marker + down * .008f + right * .008f + back * .002f, back);

            signPosition = info + up * .009f;
            signMesh = new Mesh { name = "안내 도로명" };
            signMesh.MarkDynamic();
            Geometry.Display(signMesh, new[] { letters.Ink(0xe8f7ff, true) }, cabin, Inside, false);

            var turn = info + up * .051f;
            var limit = info + down * .044f;

            turns[0] = Arrow(turn, 0, .022f, mats.Glow(0x51e0cd));
            turns[1] = Arrow(turn, 1, .022f, mats.Glow(0x51e0cd));
            turns[2] = Arrow(turn, -1, .022f, mats.Glow(0x51e0cd));
            shell.Disk(mats.Glow(0xe62625), limit, back, .027f, 32);
            shell.Disk(mats.Glow(0xffffff), limit + back * .001f, back, .021f, 32);
            speedLimit[0] = Emblem("50", limit + back * .002f, .039f, .031f, 0x142030);
            speedLimit[1] = Emblem("30", limit + back * .002f, .039f, .031f, 0x142030);

            Console(center);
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

            if (driver.Street != priorStreet)
            {
                priorStreet = driver.Street;
                sign.ClearVertices();
                letters.Write(sign, priorStreet, signPosition, right, up,
                    .131f, .033f, 0xe8f7ff, illuminated: true);
                sign.WriteMesh(signMesh, false);
            }

            int turn = driver.NextTurn;

            turns[0].enabled = turn == 0;
            turns[1].enabled = turn > 0;
            turns[2].enabled = turn < 0;

            int gear = driver.Reverse ? 0 : driver.Gear;

            for (int i = 0; i < gears.Length; i++)
            {
                gears[i].enabled = i == gear;
            }

            for (int i = 0; i < 2; i++)
            {
                speedLimit[i].enabled = (driver.Limit == 30) == (i == 1);
            }

            if (driver.Trail == lastTrail && Mathf.Abs(driver.Duration - lastMapUpdate) < .075f)
            {
                return;
            }

            float scale = driver.Route == Route.Free && driver.Limit == 30 ? .43f : 1;
            Vector2 c = driver.Position + driver.Forward * (97 * scale);
            Vector2 dx = driver.Right * (298 * scale);
            Vector2 dy = driver.Forward * (217 * scale);

            // Half the diagonal is 369 m at the widest zoom.
            navigationMap.Focus(ChartFrame.Radius(c, 370 * scale), 1);
            chartUV[0] = navigationMap.UV(c - dx - dy);
            chartUV[1] = navigationMap.UV(c + dx - dy);
            chartUV[2] = navigationMap.UV(c + dx + dy);
            chartUV[3] = navigationMap.UV(c - dx + dy);
            chart.SetUVs(0, chartUV);
            DrawTrail(driver, c, scale);
            lastMapUpdate = driver.Duration;
        }
    }
}
