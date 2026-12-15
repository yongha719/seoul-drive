using UnityEngine;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    public sealed partial class Cockpit
    {
        // Rounded front face, a rolled edge and recessed housing. The same
        // outline also maps a mirror texture so its corners follow the bezel.
        void Trim(
            Material mat, Vector3 center, float width, float height,
            float corner, float depth, Quaternion rotation = default, bool mirror = false)
        {
            if (rotation.w == 0 && rotation.x == 0 && rotation.y == 0 && rotation.z == 0)
            {
                rotation = Quaternion.identity;
            }

            var normal = rotation * back;
            var face = center + normal * (depth * .5f);
            float bevel = Mathf.Min(.0038f, depth * .26f, corner * .23f);
            Vector3 last = default;
            Vector2 previous = default;
            Vector3 lastNormal = default;

            for (int i = 0; i <= 28; i++)
            {
                int quadrant = i / 7 % 4;
                float angle = (quadrant + i % 7 / 6f) * Mathf.PI * .5f;
                float x = (quadrant == 0 || quadrant == 3 ? 1 : -1) * (width * .5f - corner);
                float y = (quadrant <= 1 ? 1 : -1) * (height * .5f - corner);
                Vector3 radial = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                Vector3 local = new Vector3(x, y, 0) + (corner - bevel) * radial;
                Vector2 uv = new Vector2(.5f + (mirror ? -1 : 1) * local.x / width, .5f + local.y / height);
                Vector3 point = face + rotation * local;
                Vector3 rim = rotation * radial;

                if (i > 0)
                {
                    shell.Face(mat, face, last, point, normal, new Vector2(.5f, .5f), previous, uv);

                    if (depth > 0)
                    {
                        var a = last + (lastNormal - normal) * bevel;
                        var b = point + (rim - normal) * bevel;
                        var z = normal * (depth - bevel);

                        shell.Curved(mat, last, point, b, a, normal, normal, rim, lastNormal);
                        shell.Curved(mat, a, b, b - z, a - z, lastNormal, rim, rim, lastNormal);
                        shell.Face(mat, face - normal * depth, a - z, b - z, -normal);
                    }
                }

                last = point;
                previous = uv;
                lastNormal = rim;
            }
        }

        void Visor(Vector3 center)
        {
            Trim(plastic, center + forward * .037f, .524f, .218f, .071f, .071f);
            Trim(piano, center + forward * .003f, .509f, .207f, .066f, .009f);
            Trim(mats.Glow(0x07111a), center + back * .002f, .492f, .187f, .056f, .0008f);

            Vector3 Edge(float ratio, float depth)
            {
                float side = Mathf.Abs(ratio);
                float slope = Mathf.Pow(side, 4);
                float x = ratio * (.277f - depth * .018f);
                float home = .127f - .014f * ratio * ratio - .068f * Mathf.Pow(side, 10);
                float y = Mathf.Lerp(home, .02f - .01f * slope, depth * depth);
                float z = Mathf.Lerp(-.038f + .042f * slope, .258f, depth);

                return center + new Vector3(x, y, z);
            }

            for (int i = 0; i < 44; i++)
            {
                float a = i / 22f - 1;
                float b = (i + 1) / 22f - 1;
                var start = Edge(a, 0);
                var end = Edge(b, 0);

                shell.Quad(plastic, start, end, end - up * .013f, start - up * .013f, back);
                shell.Beam(grain, start, end, .005f, .004f);
                shell.Beam(seam, Edge(a, .078f) + up * .0013f, Edge(b, .078f) + up * .0013f, .0015f, .0013f);

                for (int j = 0; j < 7; j++)
                {
                    float f = j / 7f;
                    float t = (j + 1) / 7f;
                    var p = Edge(a, f);
                    var q = Edge(a, t);
                    var s = Edge(b, f);
                    var r = Edge(b, t);
                    Vector3 n = Vector3.Cross(q - p, s - p).normalized;

                    shell.Quad(leather, p, q, r, s, n);
                    shell.Quad(dark, p - up * .013f, q - up * .013f, r - up * .013f, s - up * .013f, -n);
                }
            }
        }

        void SideVent(Vector3 center, int side)
        {
            Quaternion rotation = Quaternion.Euler(-11, side * 8, 0);
            Vector3 normal = rotation * back;
            Vector3 x = rotation * right;
            Vector3 y = rotation * up;

            Trim(grain, center + forward * .036f, .178f, .122f, .029f, .101f, rotation);
            Trim(chrome, center + normal * .017f, .164f, .098f, .022f, .009f, rotation);
            Trim(dark, center + normal * .021f, .156f, .089f, .019f, .008f, rotation);

            for (int i = -3; i <= 3; i++)
            {
                Vector3 blade = center + y * (i * .0106f) + normal * .032f;
                float span = .147f - .0015f * i * i;

                shell.Box(grain, blade, new Vector3(span, .0037f, .015f), rotation);
                shell.Box(plastic, blade + normal * .007f, new Vector3(span, .0017f, .002f), rotation);
            }

            Trim(piano, center + normal * .043f, .046f, .016f, .006f, .014f, rotation);
            Trim(chrome, center + normal * .051f, .037f, .007f, .003f, .005f, rotation);

            var grill = center + forward * .197f + up * .081f;

            shell.Disk(dark, grill, up, .046f, 36);
            shell.Ring(grain, grill + up * .001f, up, .046f, .002f);

            for (int i = -7; i <= 7; i++)
            {
                float span = .041f - i * i * .0004f;
                Vector3 track = grill + up * .001f + forward * (.005f * i);

                shell.Beam(plastic, track - x * span, track + x * span, .002f, .001f);
            }
        }

        void Console(Vector3 center)
        {
            var vent = center + down * .137f + back * .061f;

            Trim(piano, vent, .394f, .062f, .017f, .035f);
            Trim(dark, vent + back * .018f, .377f, .052f, .012f, .006f);

            for (int sign = -1; sign <= 1; sign += 2)
            {
                Vector3 half = vent + right * (sign * .102f);

                for (int i = -2; i <= 2; i++)
                {
                    var fin = half + back * .026f + up * (i * .0083f);

                    shell.Box(grain, fin, new Vector3(.159f, .0029f, .016f));
                }

                Trim(chrome, half + back * .036f, .041f, .009f, .004f, .008f);
            }

            Trim(plastic, vent + back * .035f, .038f, .037f, .009f, .015f);

            var led = mats.Glow(0xe44c43, .95f);
            var p = vent + back * .045f;
            var a = p + up * .011f;
            var b = p - up * .008f - right * .011f;
            var c = b + right * .022f;

            shell.Beam(led, a, b, .0021f, .0021f);
            shell.Beam(led, b, c, .0021f, .0021f);
            shell.Beam(led, c, a, .0021f, .0021f);
        }
    }
}
