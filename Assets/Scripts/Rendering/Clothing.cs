using UnityEngine;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    public sealed partial class Pedestrians
    {
        sealed partial class Figure
        {
            // An elliptical section of the garment, expressed in local metres.
            readonly struct Section
            {
                public readonly float y;
                readonly float width;
                readonly float depth;
                readonly float z;

                public Section(float height, float halfWidth, float halfDepth, float center = 0)
                {
                    y = height;
                    width = halfWidth;
                    depth = halfDepth;
                    z = center;
                }

                public Vector3 Center => new Vector3(0, y, z);

                public Vector3 At(float cos, float sin)
                {
                    return new Vector3(width * cos, y, depth * sin + z);
                }

                public Vector3 Normal(float cos, float sin, Vector3 vertical)
                {
                    var tangent = new Vector3(-width * sin, 0, depth * cos);

                    return Cross(vertical, tangent).normalized;
                }
            }

            static void Tailor(Geometry mesh, Material surface, int sides, params Section[] sections)
            {
                for (int side = 0; side < sides; side++)
                {
                    float angle = (2 * Mathf.PI * side) / sides;
                    float next = (2 * Mathf.PI * (side + 1)) / sides;
                    float c = Mathf.Cos(angle);
                    float s = Mathf.Sin(angle);
                    float u = Mathf.Cos(next);
                    float v = Mathf.Sin(next);
                    var bottom = sections[0];
                    var top = sections[^1];

                    mesh.Face(surface, bottom.Center, bottom.At(c, s), bottom.At(u, v), down);
                    mesh.Face(surface, top.Center, top.At(c, s), top.At(u, v), up);

                    for (int i = 1; i < sections.Length; i++)
                    {
                        var lower = sections[i - 1];
                        var upper = sections[i];
                        Vector3 a = lower.At(c, s);
                        Vector3 b = lower.At(u, v);
                        Vector3 d = upper.At(c, s);
                        Vector3 e = upper.At(u, v);

                        mesh.Curved(surface, a, b, e, d,
                            lower.Normal(c, s, d - a), lower.Normal(u, v, e - b),
                            upper.Normal(u, v, e - b), upper.Normal(c, s, d - a));
                    }
                }
            }

            static void Jacket(Geometry body, Surfaces mats, Material cloth, Material pants, int style)
            {
                bool coat = style == 1 || style == 4 || style == 8;
                float hem = coat ? .682f : .886f;
                float waist = style % 3 == 1 ? .15f : .17f;

                Tailor(body, pants, 12,
                    new Section(.851f, .157f, .096f, -.025f),
                    new Section(.963f, .17f, .111f, -.022f));
                Tailor(body, cloth, 14,
                    new Section(hem, .18f, .137f, -.024f),
                    new Section(1.03f, waist, .127f, -.005f),
                    new Section(1.23f, .181f, .132f),
                    new Section(1.354f, .204f, .13f, -.006f),
                    new Section(1.412f, .193f, .108f, -.014f),
                    new Section(1.461f, .084f, .084f));

                var edging = style % 3 == 1 ? mats.white : pants;
                var chest = new Vector3(0, 1.272f, .133f);
                var zipped = new Vector3(0, hem + .018f, .121f);

                body.Beam(edging, zipped, chest, .011f, .01f);

                for (int sign = -1; sign <= 1; sign += 2)
                {
                    var collar = new Vector3(.079f * sign, 1.446f, .066f);

                    body.Beam(edging, chest, collar, coat ? .038f : .016f, .012f);

                    if (coat)
                    {
                        var pocket = new Vector3(.116f * sign, .92f, .079f);

                        body.Beam(pants, pocket, pocket + new Vector3(-.064f * sign, -.026f, .032f), .013f, .012f);
                    }

                    if (style % 3 != 0)
                    {
                        Vector3 strap = new Vector3(.12f * sign, 1.435f, -.024f);
                        Vector3 front = new Vector3(.124f * sign, 1.312f, .107f);

                        body.Beam(mats.rubber, strap + back * .165f + down * .061f, strap, .032f, .014f);
                        body.Beam(mats.rubber, strap, front, .032f, .014f);
                        body.Beam(mats.rubber, front, new Vector3(.173f * sign, 1.091f, -.041f), .032f, .013f);
                    }
                }

                if (style % 3 != 0)
                {
                    Tailor(body, mats.charcoal, 12,
                        new Section(1.015f, .117f, .056f, -.194f),
                        new Section(1.078f, .153f, .096f, -.19f),
                        new Section(1.311f, .145f, .087f, -.182f),
                        new Section(1.39f, .103f, .062f, -.156f));

                    body.Box(mats.rubber, new Vector3(0, 1.144f, -.256f), new Vector3(.2f, .148f, .06f));
                }
            }

            static void Head(Geometry body, Surfaces mats, Material skin, Material hair, int style)
            {
                body.Tube(skin, up * 1.436f, up * 1.548f, .063f, 10, .057f);
                Tailor(body, skin, 14,
                    new Section(1.495f, .051f, .052f, .041f),
                    new Section(1.533f, .076f, .09f, .018f),
                    new Section(1.58f, .094f, .107f, .007f),
                    new Section(1.633f, .096f, .11f),
                    new Section(1.71f, .076f, .088f, -.009f));
                Tailor(body, hair, 14,
                    new Section(1.617f, .102f, .119f, -.017f),
                    new Section(1.669f, .107f, .125f, -.008f),
                    new Section(1.723f, .082f, .098f, -.014f),
                    new Section(1.747f, .043f, .052f, -.014f));

                float hairLength = style % 3 == 2 ? 1.35f : 1.54f;

                body.Tube(hair, up * hairLength + back * .081f,
                    up * 1.65f + back * .043f, .065f, 10, .094f);
                body.Tube(skin, up * 1.588f + forward * .103f, up * 1.563f + forward * .128f, .014f, 7, .01f);

                for (int side = -1; side <= 1; side += 2)
                {
                    var eye = new Vector3(.034f * side, 1.598f, .106f);

                    body.Disk(hair, eye, forward, .006f, 7);
                    body.Beam(hair, eye + up * .013f, eye + new Vector3(.018f * side, .011f, -.01f), .005f, .005f);
                    body.Disk(skin, up * 1.584f + right * (.094f * side), right * side, .023f, 8);
                }

                body.Box(mats.Lit(0x895548), up * 1.536f + forward * .107f, new Vector3(.036f, .004f, .006f));

                if (style == 7 || style == 9)
                {
                    body.Tube(mats.charcoal, up * 1.666f, up * 1.775f, .121f, 14, .077f);
                    body.Disk(mats.charcoal, up * 1.669f + forward * .077f, up, .112f, 14);
                }
            }

            static void Trainer(Geometry shoe, Material upper, Material sole)
            {
                Tailor(shoe, sole, 12,
                    new Section(-.078f, .055f, .128f, .054f),
                    new Section(-.057f, .057f, .135f, .056f));
                Tailor(shoe, upper, 12,
                    new Section(-.057f, .057f, .132f, .055f),
                    new Section(-.032f, .054f, .119f, .046f),
                    new Section(.017f, .049f, .064f, .003f));
            }
        }
    }
}
