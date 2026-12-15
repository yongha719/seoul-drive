using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Roadside
    {
        void Parks(ParkPlan plan, Transform root, IScenerySink output)
        {
            var walls = new Tiles(88);
            var tile = mats.Lit(0x3f4145, .27f);
            var ridge = mats.Lit(0x505254, .24f);

            foreach (var tree in plan.trees)
            {
                planting.Add(new Vector2(tree.x, tree.z), tree.scale, tree.type);
            }

            foreach (var line in plan.walls)
            {
                var first = line.p[0].Position;
                var next = line.p[1].Position;
                Vector2 previous = (next - first).normalized;
                float distance = 0;

                for (int i = 1; i < line.p.Length; i++)
                {
                    Vector2 start = line.p[i - 1].Position;
                    Vector2 end = line.p[i].Position;
                    float length = Vector2.Distance(start, end);
                    Vector2 direction = (end - start).normalized;
                    Vector2 after = i + 1 < line.p.Length
                        ? (line.p[i + 1].Position - end).normalized
                        : direction;
                    Vector3 left = WallCorner(previous, direction);
                    Vector3 right = WallCorner(direction, after);
                    Vector2 center = (start + end) * .5f;

                    if (length > .005f)
                    {
                        var g = walls.At(center);
                        var a = ground.At(start, .136f);
                        var b = ground.At(end, .136f);

                        StoneCourse(g, a, b, left, right, distance, distance + length);
                        TiledRidge(g, details.At(center), a, b, left, right, tile, ridge);
                    }

                    previous = direction;
                    distance += length;
                }
            }

            walls.Finish("선정릉 돌담", root, true, true, output: output, kind: SceneryKind.Roadside);
        }

        static Vector3 WallCorner(Vector2 before, Vector2 after)
        {
            var bisector = (before + after).normalized;
            float join = Mathf.Max(.63f, Vector2.Dot(before, bisector));

            return Plan.InSpace(Plan.Right(bisector) / join);
        }

        void StoneCourse(
            Geometry g, Vector3 a, Vector3 b, Vector3 left, Vector3 right,
            float from, float to)
        {
            const float repeat = 3.37f;
            const float top = 1.76f;
            const float baseLine = -.39f;

            for (int sign = -1; sign <= 1; sign += 2)
            {
                var first = a + left * (.235f * sign);
                var last = b + right * (.235f * sign);
                var outward = (left + right).normalized * sign;

                g.QuadUv(
                    mats.stone,
                    first + Up * baseLine, last + Up * baseLine, last + Up * top, first + Up * top,
                    outward, new Vector2(from, baseLine) / repeat, new Vector2(to, baseLine) / repeat,
                    new Vector2(to, top) / repeat, new Vector2(from, top) / repeat
                );
                g.Quad(
                    mats.kerb,
                    first + Up * top, last + Up * top,
                    last + Up * 1.89f, first + Up * 1.89f, outward
                );
            }
        }

        static void TiledRidge(
            Geometry g, Geometry ribs, Vector3 a, Vector3 b, Vector3 left,
            Vector3 right, Material tile, Material ridge)
        {
            var first = a + Up * 2.16f;
            var last = b + Up * 2.16f;
            int count = Mathf.Max(1, Mathf.RoundToInt((b - a).magnitude / .265f));

            for (int sign = -1; sign <= 1; sign += 2)
            {
                var eaveA = a + left * (.415f * sign) + Up * 1.85f;
                var eaveB = b + right * (.415f * sign) + Up * 1.85f;
                var outward = (left + right).normalized * sign;

                g.Quad(tile, eaveA, eaveB, last, first, (Up + outward * .72f).normalized);
                g.Quad(tile, eaveA, eaveB, eaveB - Up * .064f, eaveA - Up * .064f, outward);
                g.Quad(tile, eaveA - Up * .064f, eaveB - Up * .064f,
                    eaveB - outward * .25f, eaveA - outward * .25f, -Up);

                for (int j = 0; j < count; j++)
                {
                    float t = (j + .5f) / count;
                    var edge = Vector3.Lerp(eaveA, eaveB, t);
                    var crown = Vector3.Lerp(first, last, t);

                    ribs.Tube(ridge, edge - Up * .016f + outward * .04f, crown, .047f, 5);
                }
            }

            g.Tube(ridge, first, last, .089f, 6, .089f, false);
        }
    }
}
