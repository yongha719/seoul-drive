using UnityEngine;
using Random = System.Random;

namespace SeoulDrive
{
    public sealed class Planting
    {
        internal const int Varieties = 5;
        internal const float Detailed = .078f;
        internal const float Distant = .012f;

        readonly Surfaces mats;
        readonly Ground ground;
        readonly GameObject[] prototypes = new GameObject[Varieties];
        internal static readonly int[] Tints = { 0x92ad70, 0xb4c681, 0xa8bf69, 0x8cb57d };

        readonly Random random = new Random(5204);
        readonly Transform root;

        readonly IScenerySink output;

        public Planting(Ground ground, Surfaces mats, Transform root, IScenerySink output = null)
        {
            this.ground = ground;
            this.mats = mats;
            this.root = root;
            this.output = output;
        }

        // Only the unbaked editor preview needs a hierarchy of LODGroups.
        void BuildPreview()
        {
            for (int i = 0; i < prototypes.Length; i++)
            {
                GameObject tree = new GameObject("가로수");
                var high = Tree(i, true).Finish("가지", tree.transform, true, false, 9);
                var low = Tree(i, false).Finish("수관", tree.transform, true, false, 9);
                var levels = tree.AddComponent<LODGroup>();

                levels.SetLODs(new[]
                {
                    new LOD(Detailed, new Renderer[] { high }),
                    new LOD(Distant, new Renderer[] { low }),
                });
                levels.RecalculateBounds();
                tree.transform.SetParent(root, false);
                tree.SetActive(false);
                prototypes[i] = tree;
            }
        }

        public void Add(Vector2 p, float scale, int crown)
        {
            var tree = new TreeStamp
            {
                variant = crown,
                position = ground.At(p, .11f),
                yaw = random.Next(360),
                size = scale * (.87f + (float)random.NextDouble() * .29f),
            };

            if (output != null)
            {
                output.Plant(tree);

                return;
            }

            if (prototypes[0] == null)
            {
                BuildPreview();
            }

            var preview = Object.Instantiate(prototypes[tree.variant], root);

            preview.transform.SetPositionAndRotation(tree.position, Quaternion.Euler(0, tree.yaw, 0));
            preview.transform.localScale = Vector3.one * tree.size;
            preview.SetActive(true);
        }

        internal Geometry Tree(int index, bool high)
        {
            var rng = new Random(875 + index * 782);
            var g = new Geometry();
            var up = Vector3.up;
            // Broad plane, tapering ginkgo, spreading zelkova, conifer,
            // and compact crowns. All share the same five crown shapes.
            var baseBranch = up * (index == 4 ? 2.8f : 3.38f);
            var top = baseBranch + new Vector3(.33f, index == 3 ? 6.3f : 3.98f, -.34f);

            g.Tube(mats.bark, Vector3.zero, baseBranch, .245f, high ? 9 : 5, .17f, false);
            g.Tube(mats.bark, baseBranch, top, .17f, 6, .05f, false);

            int branches = high ? 22 : 17;

            for (int b = 0; b < branches; b++)
            {
                float level = b / (float)branches;
                float angle = 2.399f * b + index * .7f;
                Vector3 outwards = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                float reach = index switch
                {
                    1 => Mathf.Lerp(2.22f, .7f, level),
                    2 => Mathf.Lerp(2.06f, 3.18f, Mathf.Sin(level * Mathf.PI)),
                    3 => Mathf.Lerp(1.57f, .34f, level),
                    4 => Mathf.Lerp(2.25f, 1.54f, level * level),
                    _ => Mathf.Lerp(2.91f, 1.13f, level * level),
                };
                float width = reach * (.82f + .36f * (float)rng.NextDouble());
                var start = Vector3.Lerp(baseBranch, top, level);
                var elbow = start + outwards * width * .42f + up * .92f;
                var end = start + outwards * width + up * (1.58f + (float)rng.NextDouble());
                var bark = mats.bark;

                if (high)
                {
                    g.Tube(bark, start, elbow, .096f - level * .042f, 5, .05f, false);
                    g.Tube(bark, elbow, end, .052f, 4, .018f, false);
                }
                else
                {
                    g.Tube(bark, start, end, .07f, 4, .02f, false);
                }

                int sprays = high ? 12 : 5;

                for (int j = 0; j < sprays; j++)
                {
                    float yaw = (float)rng.NextDouble() * Mathf.PI * 2;
                    var radial = new Vector3(Mathf.Cos(yaw), 0, Mathf.Sin(yaw));
                    var across = Vector3.Cross(up, radial);
                    var stem = Vector3.Lerp(elbow, end, (float)rng.NextDouble());
                    var shoot = (radial + (.1f + (float)rng.NextDouble()) * up).normalized;
                    float scale = (high ? 1.85f : 2.5f) + .49f * (float)rng.NextDouble();
                    var tilt = Quaternion.AngleAxis(rng.Next(-74, 74), shoot);
                    var facing = (outwards + up * (.3f + level)).normalized;
                    int tint = (b + index + j % 2) % Tints.Length;

                    BranchCard(g, tint, stem, tilt * across * scale * .48f, shoot * scale, facing);
                }
            }

            return g;
        }

        void BranchCard(
            Geometry g, int tint, Vector3 stem, Vector3 across, Vector3 shoot, Vector3 normal)
        {
            Vector3 half = across * .5f;
            float left = (tint + .01f) / Tints.Length;
            float right = (tint + .84f) / Tints.Length;

            g.QuadUv(
                mats.leaf, stem - half, stem + half, stem + shoot + half, stem + shoot - half,
                normal, new Vector2(left, .008f), new Vector2(right, .008f),
                new Vector2(right, .99f), new Vector2(left, .99f)
            );
        }

        public void Shrubs(Geometry g, Vector2 pos, float width)
        {
            var rootPos = ground.At(pos, .126f);
            int tint = random.Next(Tints.Length);

            for (int i = 0; i < 21; i++)
            {
                float spread = (float)random.NextDouble();
                float size = width * (.67f + .39f * (float)random.NextDouble());
                float angle = 2.4f * i + spread;
                Vector3 radial = Plan.InSpace(Plan.Forward(angle));
                Vector3 outward = (Vector3.up + radial * (.43f + spread * .39f)).normalized;
                Vector3 normal = (radial * .64f + Vector3.up).normalized;
                var tilt = Quaternion.AngleAxis(random.Next(-78, 78), outward);
                var across = tilt * Vector3.Cross(Vector3.up, radial) * (.86f * size);
                var p = rootPos + Vector3.forward * ((spread - .5f) * 1.56f) + radial * .086f;
                int shade = (tint + i % 2) % Tints.Length;

                BranchCard(g, shade, p, across, outward * size, normal);
            }
        }
    }
}
