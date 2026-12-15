using UnityEngine;
using Random = System.Random;

namespace SeoulDrive
{
    public sealed partial class StreetSurface
    {
        // The four corners are visual estimates bounded by the surveyed
        // stop bars, traffic islands and crossing ends at Samseong-ro.
        void PoscoJunction()
        {
            Vector2[] corners =
            {
                new Vector2(-18.6f, 2726.2f),
                new Vector2(19.7f, 2726.3f),
                new Vector2(19.9f, 2758.7f),
                new Vector2(-18.9f, 2758.2f),
            };

            for (int i = 0; i < corners.Length; i++)
            {
                var a = corners[i];
                var b = corners[(i + 1) % corners.Length];
                var tangent = (b - a).normalized;
                var inward = -Plan.Right(tangent);
                float length = Vector2.Distance(a, b);
                int count = Mathf.RoundToInt(length / 1.54f);

                for (int dash = 0; dash < count; dash++)
                {
                    Vector2 p = Vector2.Lerp(a, b, (float)dash / count);
                    Vector2 q = Vector2.Lerp(a, b, (dash + 1f) / count);
                    Vector2 joint = p + tangent * .24f;
                    Vector2 tip = joint + (inward + tangent) * .92f;

                    Strip(mats.yellow, p, q, .15f, .022f);
                    Strip(mats.yellow, joint, Vector2.Lerp(joint, tip, .6f), .142f, .023f);
                    Strip(mats.white, Vector2.Lerp(joint, tip, .6f), tip, .142f, .023f);
                }
            }

            // The other two turning guides are already present in the
            // municipal layer. Follow their endpoints and dash cadence.
            TurnGuide(new Vector2(-18.2f, 2741.8f), new Vector2(-4.5f, 2739), new Vector2(.7f, 2726.6f));
            TurnGuide(new Vector2(19.2f, 2742.5f), new Vector2(5.8f, 2745.1f), new Vector2(.5f, 2758.4f));
        }

        void TurnGuide(Vector2 a, Vector2 b, Vector2 c)
        {
            const int count = 12;

            Vector2 Along(float t)
            {
                return Vector2.Lerp(Vector2.Lerp(a, b, t), Vector2.Lerp(b, c, t), t);
            }

            for (int i = 0; i < count; i++)
            {
                var start = Along(i / (float)count);
                var end = Along((i + .47f) / count);

                Strip(mats.white, start, end, .108f);
            }
        }

        void StreetWorks(Transform root, IScenerySink output)
        {
            var repairs = new Tiles(94);
            var iron = mats.Lit(0x3f3e3e, .41f, .34f);
            var edge = mats.Lit(0x6a6864, .35f, .32f);
            var random = new Random(9312);

            // Visual variation only. Do not create physics bumps, fake turns
            // or navigation features from the location of a repair.
            foreach (var line in ground.Road.paint)
            {
                if (line.k != 6 && line.k != 8)
                {
                    continue;
                }

                Vector2 start = line.p[0].Position;
                Vector2 end = line.p[line.p.Length - 1].Position;
                float length = Vector2.Distance(start, end);
                Vector2 forward = (end - start).normalized;
                Vector2 right = Plan.Right(forward);

                for (float d = random.Next(9, 54); d < length - 4; d += random.Next(42, 98))
                {
                    float side = random.Next(2) == 0 ? 1 : -1;
                    float offset = 1.2f + .55f * (float)random.NextDouble();
                    var p = start + forward * d + right * (side * offset);

                    if (!ground.Paved(p) || !ground.Paved(p - right) || !ground.Paved(p + right))
                    {
                        continue;
                    }

                    Geometry batch = repairs.At(p);
                    int pick = random.Next(7);

                    if (pick <= 2)
                    {
                        float wide = .6f + (float)random.NextDouble() * 1.84f;
                        float span = pick == 0 ? 1.64f : random.Next(2, 7);

                        AsphaltPatch(batch, p, forward, right, span, wide, random);
                    }

                    if (pick == 0 || pick == 3)
                    {
                        var up = ground.Up(p);
                        var center = ground.At(p, .007f);
                        var rotation = ground.Orientation(p, forward);

                        batch.Tube(edge, center, center + up * .004f, .345f, 16);
                        batch.Tube(iron, center + up * .004f, center + up * .007f, .312f, 16);

                        for (int k = -3; k <= 3; k++)
                        {
                            float width = .52f - k * k * .021f;
                            Vector3 linePosition = center + rotation * new Vector3(0, .009f, .067f * k);

                            batch.Panel(edge, linePosition, rotation * Vector3.right * width,
                                rotation * Vector3.forward * .016f, up);
                        }
                    }
                }
            }

            repairs.Finish("노면 보수와 맨홀", root, false, true, 9, output);
        }

        void AsphaltPatch(
            Geometry g, Vector2 p, Vector2 forward, Vector2 right,
            float length, float width, Random random)
        {
            Vector2 start = p - forward * (length * .5f);

            if (!ground.Paved(start) || !ground.Paved(p + forward * (length * .5f)))
            {
                return;
            }

            int count = Mathf.CeilToInt(length / 1.45f);
            Vector2 l = start - right * (width * .5f);
            Vector2 r = start + right * (width * .5f);

            for (int i = 1; i <= count; i++)
            {
                var row = start + forward * (length * i / count);
                var a = row - right * (width * .5f + .11f * (float)random.NextDouble());
                var b = row + right * (width * .5f + .09f * (float)random.NextDouble());

                if (!ground.Paved(a) || !ground.Paved(b))
                {
                    break;
                }

                g.QuadUv(
                    mats.patch, ground.At(l, .005f), ground.At(r, .005f),
                    ground.At(b, .005f), ground.At(a, .005f), ground.Up(p),
                    l / 2.15f, r / 2.15f, b / 2.15f, a / 2.15f
                );

                l = a;
                r = b;
            }
        }
    }
}
