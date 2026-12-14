using UnityEngine;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    public sealed partial class Coachwork
    {
        static readonly int[] Colors =
        {
            0xe4e5e4, 0x272a30, 0xc4c7cd, 0xe7e9e7, 0x595d63, 0x25405c, 0x383b42,
            0xe2e3df, 0x8c3037, 0xa1a8ad, 0x252729, 0x485555, 0xedeae3, 0x92867d,
        };

        readonly Surfaces mats;
        readonly Lettering labels;
        readonly Geometry body = new Geometry();
        readonly Geometry brakes = new Geometry();
        readonly Geometry leftBlinker = new Geometry();
        readonly Geometry rightBlinker = new Geometry();
        readonly BodyKind kind;
        readonly int variant;
        readonly bool detail;
        readonly Material finish, windows, tail, stop, amber, strip, black, metal;
        readonly bool suv, taxi, bus;
        readonly float half, belt, axle, wheelRadius, roof;
        readonly Transform root;

        public Coachwork(Surfaces surfaces, Lettering lettering, BodyKind model, int color, bool detailed)
        {
            mats = surfaces;
            labels = lettering;
            kind = model;
            variant = color;
            detail = detailed;
            bus = kind == BodyKind.Bus;
            taxi = kind == BodyKind.Taxi;
            suv = kind == BodyKind.Suv;
            half = bus ? 5.33f : suv ? 2.38f : 2.34f;
            axle = bus ? 2.94f : suv ? 1.445f : 1.41f;
            wheelRadius = bus ? .496f : suv ? .365f : .335f;
            belt = suv ? 1.04f : .91f;
            roof = suv ? 1.68f : 1.452f;

            int paint = bus ? 0x2262b4 : taxi ? 0xf57b2b : Colors[color % Colors.Length];

            finish = mats.Lit(paint, .79f, .29f);
            windows = mats.Lit(0x26323e, .915f, .66f);
            black = mats.Lit(0x101417, .39f);
            metal = mats.aluminium;
            tail = mats.Lit(0x8d0717, .67f, .27f);
            amber = mats.Glow(0xff960c, 4.1f);
            stop = mats.Glow(0xff0b03, 4.2f);
            strip = mats.Glow(0xe1f3ff, 1.58f);
            root = new GameObject($"{kind} {color}").transform;
            root.gameObject.SetActive(false);
        }

        public GameObject Make(Transform library)
        {
            root.SetParent(library, false);

            if (kind == BodyKind.Scooter)
            {
                Scooter();
            }
            else if (bus)
            {
                CityBus();
            }
            else
            {
                Hull();
                Cabin();
                Fascias();
            }

            if (kind != BodyKind.Scooter)
            {
                Wheels();
            }

            body.Finish("Shell", root);
            brakes.Finish("Stop", root, false);
            leftBlinker.Finish("Left", root, false);
            rightBlinker.Finish("Right", root, false);

            return root.gameObject;
        }

        // Horizontal sections use a superellipse. Its broad sides and radiused corners
        // produce continuous reflections over the wings and bumpers.
        readonly struct Section
        {
            public readonly float y, width, front, back, corner, slope;

            public Section(float y, float width, float front, float back, float corner, float slope = 0)
            {
                this.y = y;
                this.width = width;
                this.front = front;
                this.back = back;
                this.corner = corner;
                this.slope = slope;
            }

            public Vector3 Point(Vector2 axis)
            {
                float x = Shaped(axis.x) * width;
                float z = Shaped(axis.y) * (axis.y >= 0 ? front : back);
                float rise = Mathf.Max(0, z - 1) * slope;

                return new Vector3(x, y - rise, z);
            }

            float Shaped(float value)
            {
                if (Mathf.Abs(value) < .00001f)
                {
                    return 0;
                }

                return Mathf.Sign(value) * Mathf.Pow(Mathf.Abs(value), corner);
            }

            public Vector3 Normal(Vector2 axis)
            {
                float x = Mathf.Sign(axis.x) * Mathf.Pow(Mathf.Abs(axis.x), 2 - corner);
                float z = Mathf.Sign(axis.y) * Mathf.Pow(Mathf.Abs(axis.y), 2 - corner);
                var normal = new Vector3(x / width, 0, z / (axis.y > 0 ? front : back));

                return normal.normalized;
            }
        }

        void Wrap(Material mat, Section bottom, Section top, bool cap = false)
        {
            int segments = detail ? 40 : 16;
            Vector2 previous = Vector2.up;
            Vector3 center = new Vector3(0, top.y, 0);
            Vector3 a = bottom.Point(previous);
            Vector3 d = top.Point(previous);
            Vector3 normal = SurfaceNormal(previous, bottom, top, a, d);

            for (int i = 1; i <= segments; i++)
            {
                Vector2 axis = Plan.Forward(Mathf.PI * 2 * i / segments);
                Vector3 b = bottom.Point(axis);
                Vector3 c = top.Point(axis);
                Vector3 next = SurfaceNormal(axis, bottom, top, b, c);

                body.Curved(mat, a, b, c, d, normal, next, next, normal);

                if (cap)
                {
                    body.Face(mat, center, d, c, up);
                }

                a = b;
                d = c;
                normal = next;
            }
        }

        static Vector3 SurfaceNormal(Vector2 axis, Section bottom, Section top, Vector3 a, Vector3 d)
        {
            Vector3 n = (bottom.Normal(axis) + top.Normal(axis)).normalized;
            float rise = Vector3.Dot(n, a - d) / Mathf.Max(.01f, top.y - bottom.y);

            return (n + up * rise).normalized;
        }

        void Hull()
        {
            float min = suv ? .206f : .15f;
            var floor = new Section(min, .805f, half - .16f, half - .16f, .205f);
            var lower = new Section(min + .074f, .888f, half - .056f, half - .05f, .168f);
            var bumper = new Section(.405f, .917f, half, half, .172f);
            var flank = new Section(belt - .116f, .93f, half - .037f, half - .044f, .21f, .054f);
            var shoulder = new Section(belt - .05f, .912f, half - .092f, half - .069f, .23f, .085f);
            var hood = new Section(belt + .028f, .825f, half - .2f, half - .143f, .25f, .115f);

            Wrap(black, floor, lower);
            Wrap(finish, lower, bumper);
            Wrap(finish, bumper, flank);
            Wrap(finish, flank, shoulder);
            Wrap(finish, shoulder, hood, true);

            if (!detail)
            {
                return;
            }

            body.Box(black, new Vector3(0, min, 0), new Vector3(1.54f, .036f, half * 2 - .45f));

            foreach (int side in new[] { -1, 1 })
            {
                var outward = right * side;

                body.Beam(suv ? black : metal, outward * .907f + up * .268f - forward,
                    outward * .907f + up * .268f + forward, .022f, suv ? .098f : .019f);

                for (int i = -1; i <= 1; i++)
                {
                    float z = -.19f + i * 1.115f;
                    var seam = new Vector3(.929f * side, belt - .112f, z);

                    body.Beam(mats.charcoal, seam, new Vector3(.918f * side, .406f, z + .031f),
                        .006f, .007f);

                    if (i < 1)
                    {
                        body.Box(metal, seam + forward * .23f - up * .032f,
                            new Vector3(.027f, .028f, .161f));
                    }
                }

                Vector3 mirror = new Vector3(1.018f * side, belt + .122f, .852f);

                body.Beam(black, new Vector3(.836f * side, belt + .045f, .85f), mirror, .068f, .056f);
                body.Tube(finish, mirror - outward * .102f, mirror + outward * .092f, .075f, 9, .055f);
                body.Box(windows, mirror - forward * .055f, new Vector3(.165f, .094f, .02f));
                body.Box(black, mirror - up * .044f, new Vector3(.207f, .033f, .094f));

                var flash = side == 1 ? rightBlinker : leftBlinker;

                flash.Box(amber, mirror + forward * .076f, new Vector3(.143f, .019f, .016f));
            }
        }

        void Cabin()
        {
            float rear = suv ? 2.16f : 1.782f;
            float roofEnd = suv ? 1.817f : .995f;
            float roofFront = suv ? .491f : .363f;
            float topWidth = suv ? .754f : .706f;
            var seal = new Section(belt - .015f, .862f, 1.254f, rear, .212f);
            var baseGlass = new Section(belt + .052f, .851f, 1.191f, rear - .075f, .235f);
            var cap = new Section(roof - .093f, topWidth, roofFront, roofEnd, .295f);
            var flange = new Section(roof - .032f, topWidth - .049f, roofFront - .104f, roofEnd - .09f, .36f);
            var crown = new Section(roof, topWidth - .21f, roofFront - .21f, roofEnd - .24f, .62f);

            Wrap(finish, seal, baseGlass);
            Wrap(windows, baseGlass, cap);
            Wrap(finish, cap, flange);
            Wrap(finish, flange, crown, true);

            foreach (int side in new[] { -1, 1 })
            {
                Vector3 footA = baseGlass.Point(new Vector2(.79f * side, .62f));
                Vector3 roofA = cap.Point(new Vector2(.79f * side, .62f));
                Vector3 footC = baseGlass.Point(new Vector2(.786f * side, -.62f));
                Vector3 roofC = cap.Point(new Vector2(.786f * side, -.62f));

                body.Beam(finish, footA, roofA, .063f, .069f);
                body.Beam(finish, footC, roofC, .104f, suv ? .155f : .20f);

                if (!detail)
                {
                    continue;
                }

                var sideEdge = right * side * .006f;

                body.Beam(metal, footA, footC, .021f, .017f);
                body.Beam(black, new Vector3(.857f * side, belt + .045f, -.18f),
                    new Vector3((topWidth + .008f) * side, roof - .076f, -.253f), .096f, .062f);
                body.Beam(metal, roofA + sideEdge, roofC + sideEdge, .021f, .021f);

                if (suv)
                {
                    body.Beam(black, new Vector3(.848f * side, belt + .043f, -1.26f),
                        new Vector3(.736f * side, roof - .08f, -1.37f), .07f, .046f);
                    body.Beam(metal, new Vector3(.589f * side, roof + .035f, .28f),
                        new Vector3(.589f * side, roof + .035f, -1.642f), .052f, .057f);
                }
            }

            if (suv)
            {
                body.Box(finish, new Vector3(0, roof - .047f, -1.95f), new Vector3(1.41f, .053f, .36f));
                brakes.Box(stop, new Vector3(0, roof - .069f, -2.135f), new Vector3(.49f, .041f, .026f));

                if (detail)
                {
                    Vector3 spindle = new Vector3(.109f, belt + .076f, -2.114f);
                    Vector3 pivot = spindle + left * .239f + up * .03f;

                    body.Tube(black, spindle + forward * .053f, spindle, .026f, 10);
                    body.Beam(black, spindle, pivot, .025f, .022f);
                    body.Beam(black, pivot + right * .128f, pivot + left * .402f, .031f, .017f);
                }
            }
            else
            {
                brakes.Box(stop, new Vector3(0, belt + .092f, -1.664f), new Vector3(.43f, .042f, .045f));
            }

            if (taxi)
            {
                Vector3 top = up * (roof + .093f);

                body.Box(black, top - up * .065f, new Vector3(.493f, .043f, .222f));
                body.Box(mats.white, top, new Vector3(.417f, .135f, .164f));

                foreach (int sign in new[] { -1, 1 })
                {
                    labels.Write(body, "TAXI", top + forward * (.084f * sign), left * sign, up,
                        .35f, .133f, 0x0a4b6e);
                }
            }
        }

        void Fascias()
        {
            float tailHeight = belt - .194f;
            float frontHeight = belt - .266f;
            Vector3 boot = back * (half - .032f) + up * tailHeight;
            Vector3 nose = forward * (half - .032f) + up * frontHeight;
            bool bar = variant % 3 == 1 || suv;

            body.Box(black, nose - up * .134f, new Vector3(1.15f, .266f, .093f));
            body.Box(black, new Vector3(0, .322f, half - .044f), new Vector3(1.54f, .118f, .081f));
            body.Box(black, new Vector3(0, .266f, -half + .046f), new Vector3(1.635f, .097f, .052f));

            if (bar)
            {
                body.Box(tail, boot + up * .032f, new Vector3(1.453f, .058f, .044f));
            }

            foreach (int side in new[] { -1, 1 })
            {
                Vector3 outward = side * right;
                Vector3 lamp = boot + outward * .503f;
                Vector3 wrap = boot + outward * .802f + forward * .081f;
                Vector3 outside = boot + outward * .902f + forward * .315f;
                Geometry signal = side < 0 ? leftBlinker : rightBlinker;

                body.Beam(tail, lamp - outward * .113f, wrap, .115f, .124f);
                body.Beam(tail, wrap, outside, .086f, .108f);
                brakes.Beam(stop, lamp - outward * .103f + back * .064f, wrap + back * .067f, .036f, .063f);
                brakes.Beam(stop, wrap + back * .057f, outside + outward * .036f, .039f, .057f);
                signal.Beam(amber, lamp + back * .06f - up * .053f, wrap + back * .063f - up * .052f, .03f, .04f);

                Vector3 head = nose + outward * .476f;
                Vector3 tip = nose + outward * .823f + back * .091f + up * .039f;

                body.Beam(black, head, tip, .104f, .126f);
                body.Beam(strip, head + forward * .058f, tip + forward * .068f, .026f, .037f);
                body.Beam(strip, tip + forward * .061f, tip + outward * .081f + back * .151f, .028f, .041f);
                signal.Beam(amber, head + forward * .069f - up * .047f,
                    tip + forward * .074f - up * .05f, .03f, .035f);

                if (detail)
                {
                    body.Box(tail, new Vector3(.66f * side, .324f, -half + .019f), new Vector3(.211f, .032f, .04f));
                    body.Box(black, new Vector3(.59f * side, .22f, -half + .021f), new Vector3(.192f, .068f, .042f));
                    body.Beam(metal, boot + up * .096f, wrap + up * .091f, .017f, .014f);
                }
            }

            if (detail)
            {
                PanelDetails(boot);

                for (int i = 0; i < 4; i++)
                {
                    var center = nose + forward * .05f - up * (.051f + i * .059f);

                    body.Box(mats.post, center, new Vector3(1.12f, .009f, .014f));
                }

                body.Disk(metal, boot + back * .044f + up * .098f, back, .041f);
                body.Disk(black, boot + back * .046f + up * .098f, back, .029f);
                Plate(.471f);
            }
        }

        void PanelDetails(Vector3 boot)
        {
            var seam = mats.Lit(0x363a3e, .49f, .12f);
            Vector3 baseLine = back * (half + .004f) + up * .409f;
            Vector3 middle = back * (half - .011f) + up * .578f;
            Vector3 recess = boot + down * .117f + back * .021f;
            float spread = suv ? .695f : .574f;

            body.Beam(seam, baseLine + left * spread, baseLine + right * spread, .008f, .008f);
            body.Box(black, recess, new Vector3(.525f, .028f, .033f));
            body.Box(metal, recess + up * .023f, new Vector3(.631f, .018f, .038f));
            body.Box(black, recess + back * .018f - up * .013f, new Vector3(.054f, .026f, .012f));
            body.Beam(suv ? metal : black, new Vector3(-.49f, .246f, -half + .008f),
                new Vector3(.49f, .246f, -half + .008f), .043f, .046f);

            foreach (int side in new[] { -1, 1 })
            {
                Vector3 lateral = right * side;
                Vector3 a = baseLine + lateral * spread + forward * .007f;
                Vector3 b = middle + lateral * (spread + .032f) + forward * .012f;
                Vector3 c = boot + lateral * (spread + .027f) + forward * .037f;
                Vector3 pipe = new Vector3(.604f * side, .24f, -half - .006f);
                Vector3 vent = new Vector3(.7f * side, .371f, half - .047f);

                body.Beam(seam, a, b, .009f, .01f);
                body.Beam(seam, b, c, .009f, .009f);
                body.Box(mats.charcoal, pipe, new Vector3(.218f, .091f, .039f));
                body.Box(black, pipe + back * .025f, new Vector3(.193f, .058f, .026f));
                body.Beam(metal, pipe + left * .105f + up * .04f + back * .019f,
                    pipe + right * .105f + up * .04f + back * .019f, .018f, .012f);
                body.Box(mats.charcoal, vent, new Vector3(.174f, .165f, .113f));
                body.Box(black, vent + forward * .06f, new Vector3(.151f, .137f, .013f));
                body.Box(metal, vent + forward * .071f + up * .044f, new Vector3(.139f, .013f, .01f));

                for (int i = 0; i < 2; i++)
                {
                    float offset = .369f + .412f * i;
                    Vector3 sensor = baseLine + lateral * offset - up * .037f;

                    body.Disk(seam, sensor + forward * (.005f + .028f * i), back, .013f, 10);
                }

                if (suv || variant % 3 == 0)
                {
                    var edge = boot + lateral * .798f + forward * .018f;
                    var end = edge + down * .105f - lateral * .024f;

                    body.Beam(tail, edge, end, .036f, .05f);
                    brakes.Beam(stop, edge + back * .021f, end + back * .021f, .016f, .025f);
                }
            }
        }

        void Plate(float y)
        {
            int serviceClass = bus ? 70 + variant % 10 : 31 + variant;
            string number = taxi || bus
                ? $"서울 {serviceClass}아 {3215 + 141 * variant}"
                : $"{120 + variant * 3}가 {3215 + 141 * variant}";
            var material = taxi || bus ? mats.yellow : mats.white;

            foreach (int sign in new[] { -1, 1 })
            {
                Vector3 outwards = forward * sign;
                Vector3 p = outwards * (half + .026f) + up * y;

                body.Box(black, p, new Vector3(.556f, .144f, .028f));
                body.Box(material, p + outwards * .015f, new Vector3(.529f, .118f, .012f));
                labels.Write(body, number, p + outwards * .023f, -right * sign, up, .456f, .102f, 0x14252c, true);
            }
        }
    }
}
