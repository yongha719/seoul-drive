using UnityEngine;
using UnityEngine.Rendering;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    public sealed partial class Cockpit
    {
        const float Driver = -.37f;
        const int Inside = DriverView.Inside;
        readonly Surfaces mats;
        readonly Lettering letters;
        readonly Transform cabin;
        readonly Transform wheel;
        readonly Material leather, plastic, grain, bright, dark, seam, chrome, ridge, piano;
        readonly Geometry shell = new Geometry();
        readonly Geometry controls = new Geometry();
        readonly Transform[] needles = new Transform[2];
        readonly MeshRenderer[] arrows = new MeshRenderer[2];
        readonly MeshRenderer[] blind = new MeshRenderer[2];

        internal Cockpit(
            Transform car, Surfaces mats, Lettering text, RearView[] mirrors, ChartDisplay map)
        {
            this.mats = mats;
            navigationMap = map;
            letters = text;
            cabin = new GameObject("운전석").transform;
            cabin.SetParent(car, false);
            leather = mats.Lit(0x242629, .34f);
            plastic = mats.Lit(0x1d2025, .41f);
            grain = mats.Lit(0x383b40, .29f);
            seam = mats.Lit(0x98958c, .22f);
            chrome = mats.Lit(0xa9acaf, .59f, .66f);
            dark = mats.Lit(0x0f1116, .29f);
            piano = mats.Lit(0x16191f, .71f, .18f);
            bright = mats.Glow(0xb6d6e1, .71f);
            ridge = mats.Glow(0x67bcbf, .6f);

            Hood(car);
            Dashboard();
            Windscreen();
            SteeringWheel();
            Instruments();

            foreach (var mirror in mirrors)
            {
                Mirror(mirror);
            }

            shell.Finish("대시보드", cabin, true, layer: Inside);
            wheel = controls.Finish("스티어링 휠", cabin, true, layer: Inside).transform;
            wheel.localPosition = new Vector3(Driver, .857f, .447f);

            foreach (var mesh in car.GetComponentsInChildren<MeshRenderer>())
            {
                mesh.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
            }
        }

        internal ReverseDisplay InstallCamera(Transform body)
        {
            return new ReverseDisplay(body, cabin, mats, letters);
        }

        public void UpdateAt(DriverPose driver, bool visible)
        {
            if (visible != cabin.gameObject.activeSelf)
            {
                cabin.gameObject.SetActive(visible);
            }

            if (!visible)
            {
                return;
            }

            wheel.localRotation = Quaternion.Euler(17, 0, 0) * Quaternion.AngleAxis(-driver.WheelAngle, forward);
            needles[0].localRotation = Quaternion.Euler(0, 0, 126 - driver.Rpm * 252 / 8000);
            needles[1].localRotation = Quaternion.Euler(0, 0, 126 - driver.Kph * 252 / 180);
            arrows[0].enabled = driver.Flash && (driver.Indicator == -1 || driver.Indicator == 2);
            arrows[1].enabled = driver.Flash && driver.Indicator > 0;
            blind[0].enabled = driver.BlindLeft;
            blind[1].enabled = driver.BlindRight;

            UpdateDisplay(driver);
        }

        void Hood(Transform car)
        {
            var builder = new Geometry();
            var paint = mats.Lit(0xb7c0c8, .76f, .41f);

            Vector3 Point(float x, float z)
            {
                float t = Mathf.Abs(x);
                float ridgeHeight = .029f * Mathf.Exp(-Mathf.Pow((t - .662f) * 13, 2));
                float y = .884f - .051f * t * t + ridgeHeight - Mathf.Pow(z - 1, 2) * .103f;

                return new Vector3(x, y, z + t * t * .035f);
            }

            for (int i = 0; i < 48; i++)
            {
                float a = (i - 24) * .038f;
                float b = a + .038f;

                for (int j = 0; j < 10; j++)
                {
                    float z = 1.052f + j * .122f;
                    float end = z + .122f;
                    Vector3 Normal(float x, float depth)
                    {
                        var along = Point(x, depth + .002f) - Point(x, depth - .002f);
                        var across = Point(x + .002f, depth) - Point(x - .002f, depth);

                        return Vector3.Cross(along, across).normalized;
                    }

                    var p = Point(a, z);
                    var q = Point(a, end);
                    var r = Point(b, end);
                    var s = Point(b, z);

                    builder.Curved(
                        paint, p, q, r, s,
                        Normal(a, z), Normal(a, end), Normal(b, end), Normal(b, z)
                    );
                }
            }

            foreach (int sign in new[] { -1, 1 })
            {
                for (int i = 0; i < 20; i++)
                {
                    float z = 1.079f + i * .055f;
                    float x = sign * (.727f - .0037f * i);

                    builder.Beam(plastic, Point(x, z), Point(x - sign * .0037f, z + .055f), .0034f, .003f);
                }
            }

            builder.Finish("보닛", car, true, layer: Inside);
        }

        void Dashboard()
        {
            var stations = new[]
            {
                new Vector2(.524f, .378f), new Vector2(.697f, .493f),
                new Vector2(.725f, .584f), new Vector2(.741f, .644f),
                new Vector2(.745f, .692f), new Vector2(.756f, .719f),
                new Vector2(.762f, .728f), new Vector2(.804f, .735f),
                new Vector2(.834f, .754f), new Vector2(.856f, .792f),
                new Vector2(.874f, .932f), new Vector2(.877f, 1.066f),
                new Vector2(.869f, 1.169f)
            };

            Vector3 Profile(float x, int j)
            {
                var section = stations[j];
                float curve = Mathf.Pow(x, 2) * .045f;

                return new Vector3(x, section.x - curve * .48f, section.y - curve);
            }

            for (int i = -18; i < 18; i++)
            {
                float x = i * .051f;
                float end = x + .051f;

                for (int j = 0; j < stations.Length - 1; j++)
                {
                    Material mat = j switch
                    {
                        1 => grain,
                        2 => piano,
                        3 => plastic,
                        4 => chrome,
                        5 => ridge,
                        6 => dark,
                        _ => leather,
                    };
                    var a = Profile(x, j);
                    var b = Profile(end, j);
                    var d = Profile(x, j + 1);
                    Vector3 normal = Vector3.Cross(d - a, b - a).normalized;

                    shell.Quad(mat, a, b, Profile(end, j + 1), d, normal);
                }

                shell.Beam(seam, Profile(x, 9) + up * .001f, Profile(end, 9) + up * .001f,
                    .0013f, .0014f);
            }

            shell.Box(plastic, new Vector3(0, .398f, .811f), new Vector3(1.76f, .474f, .466f));
            shell.Box(dark, new Vector3(0, .851f, 1.108f), new Vector3(1.78f, .08f, .185f));

            foreach (int side in new[] { -1, 1 })
            {
                Vector3 vent = new Vector3(side * .762f, .779f, .651f);
                Vector3 edge = right * (.844f * side);

                SideVent(vent, side);
                shell.Box(plastic, edge + up * .51f, new Vector3(.141f, .744f, 2.55f));
                shell.Box(leather, edge + up * .874f, new Vector3(.152f, .048f, 2.55f));
                shell.Box(chrome, edge + up * .729f, new Vector3(.154f, .024f, 2.55f));
                shell.Box(ridge, edge + up * .743f, new Vector3(.154f, .003f, 2.55f));
                shell.Box(piano, edge + up * .9f, new Vector3(.105f, .021f, 2.55f));
            }

            for (int i = 0; i < 2; i++)
            {
                float x = -.55f + .722f * i;

                shell.Beam(plastic, new Vector3(x - .112f, .889f, 1.141f), new Vector3(x + .446f, .902f, 1.118f),
                    .014f, .011f);
                shell.Beam(dark, new Vector3(x + .312f, .876f, 1.058f), new Vector3(x + .1f, .893f, 1.132f),
                    .018f, .014f);
            }
        }

        void Windscreen()
        {
            var lining = mats.Lit(0x494c50, .23f);

            shell.Box(leather, new Vector3(0, 1.543f, -.46f), new Vector3(1.469f, .106f, 1.38f));
            shell.Box(plastic, new Vector3(0, 1.492f, .156f), new Vector3(1.412f, .073f, .141f));

            foreach (int side in new[] { -1, 1 })
            {
                var lower = new Vector3(.872f * side, .824f, 1.034f);
                var upper = new Vector3(.72f * side, 1.506f, .051f);
                Vector3 seal = new Vector3(.005f * side, .004f, .01f);

                shell.Beam(dark, lower + seal, upper + seal, .068f, .07f);
                shell.Beam(lining, lower, upper, .061f, .068f);
                shell.Beam(plastic, upper, new Vector3(.646f * side, 1.5f, -1.118f), .108f, .102f);
                shell.Beam(plastic, new Vector3(.845f * side, .84f, -.533f),
                    new Vector3(.676f * side, 1.52f, -.533f), .082f, .183f);
                shell.Beam(dark, lower, new Vector3(.862f * side, .866f, -.161f), .039f, .051f);
                shell.Box(grain, new Vector3(.363f * side, 1.465f, .04f), new Vector3(.533f, .045f, .18f));

                var release = new Vector3(.764f * side, .73f, .285f);

                shell.Box(plastic, release, new Vector3(.038f, .096f, .264f));
                shell.Box(piano, release - right * (.014f * side), new Vector3(.025f, .076f, .232f));
                shell.Beam(chrome, release + forward * .096f - right * (.032f * side),
                    release - forward * .027f - right * (.058f * side), .021f, .025f);
                shell.Beam(grain, release + forward * .13f - up * .033f,
                    release - forward * .166f - up * .195f - right * (.074f * side), .059f, .049f);
                shell.Box(leather, new Vector3(.721f * side, .526f, -.05f), new Vector3(.12f, .069f, .66f));
            }
        }

        void Mirror(RearView view)
        {
            int side = view.Side;
            bool central = side == 0;
            var position = central ? new Vector3(-.022f, 1.427f, .565f) : new Vector3(1.011f * side, 1.027f, .653f);
            float width = central ? .265f : .176f;
            float height = central ? .077f : .106f;
            var rotation = Quaternion.Euler(central ? -12 : 0, central ? 14 : side * 13, 0);
            Vector3 x = rotation * right;
            Vector3 normal = rotation * back;
            Vector3 screen = position + normal * .015f;

            view.Face = mats.WithMap(view.Texture, emissive: true);
            float radius = central ? .017f : .031f;

            Trim(plastic, position - normal * .008f, width + .023f, height + .024f, radius, .04f, rotation);
            Trim(piano, position + normal * .01f, width + .012f, height + .011f, radius, .01f, rotation);

            // Horizontally reversed UVs so a car behind the driver's left shoulder stays on the left.
            Trim(view.Face, screen + normal * .001f, width, height, radius * .8f, 0, rotation, mirror: true);

            if (central)
            {
                shell.Beam(plastic, position - normal * .031f, new Vector3(-.014f, 1.558f, .614f), .033f, .031f);
                shell.Box(dark, position + down * .046f, new Vector3(.062f, .021f, .022f), rotation);
            }
            else
            {
                shell.Beam(dark, new Vector3(.867f * side, .911f, .701f), position - normal * .066f, .059f, .046f);

                var lamp = new Geometry();
                var at = screen + x * (.063f * side) + normal * .004f + up * .032f;

                lamp.Disk(mats.Glow(0xff951c, 2), at, normal, .0073f);
                blind[side < 0 ? 0 : 1] = lamp.Finish("사각지대", cabin, false, layer: Inside);
            }
        }

        void SteeringWheel()
        {
            controls.Ring(leather, zero, forward, .175f, .0188f, 96, 18);
            controls.Ring(grain, forward * .001f, forward, .156f, .0017f, 90, 6);

            for (int j = 0; j < 116; j++)
            {
                float a = 2 * Mathf.PI * j / 116;
                float b = a + .018f;
                var start = new Vector3(Mathf.Cos(a) * .1585f, Mathf.Sin(a) * .1585f, -.0112f);
                var end = new Vector3(Mathf.Cos(b) * .166f, Mathf.Sin(b) * .166f, -.0176f);

                controls.Beam(seam, start, end, .00085f, .00081f);
            }
            controls.Ring(seam, back * .003f, forward, .156f, .00083f, 110, 5);
            controls.Ring(plastic, zero, forward, .173f, .0235f, 19, 14, 151, 52);
            controls.Ring(plastic, zero, forward, .173f, .0235f, 19, 14, -23, 52);

            foreach (int side in new[] { -1, 1 })
            {
                Vector3 edge = right * side;
                var hub = edge * .069f;
                var outer = edge * .161f;
                var low = new Vector3(.044f * side, -.16f, .001f);

                controls.Beam(plastic, hub, outer, .037f, .048f);
                controls.Beam(chrome, hub - up * .022f, outer - up * .022f, .036f, .007f);
                controls.Beam(plastic, edge * .029f - up * .047f, low, .028f, .03f);
                controls.Beam(chrome, edge * .015f - up * .065f + back * .016f, low + back * .015f, .008f, .005f);
                controls.Box(piano, edge * .112f + back * .02f, new Vector3(.067f, .042f, .008f));

                for (int i = 0; i < 3; i++)
                {
                    var key = edge * (.092f + i * .019f) + back * .026f;

                    controls.Box(plastic, key, new Vector3(.016f, .028f, .004f));
                    controls.Box(bright, key + back * .003f, new Vector3(.009f, .0013f, .001f));
                }

                shell.Beam(plastic, new Vector3(Driver, .848f, .552f),
                    new Vector3(Driver + side * .185f, .858f, .526f), .021f, .02f);
                shell.Tube(grain, new Vector3(Driver + side * .133f, .849f, .535f),
                    new Vector3(Driver + side * .2f, .858f, .525f), .016f, 12);
            }

            controls.Tube(plastic, forward * .123f, zero, .048f, 32, .066f);
            controls.Ellipsoid(leather, zero, new Vector3(.096f, .082f, .041f), 40, 20);
            controls.Ellipsoid(grain, back * .018f, new Vector3(.083f, .071f, .026f), 40, 16);
            controls.Ring(chrome, back * .047f, forward, .023f, .002f, 36);
            controls.Disk(piano, back * .047f, back, .022f);
            letters.Write(controls, "S", back * .048f, right, up, .029f, .029f);
        }
    }
}
