using UnityEngine;
using Random = System.Random;

namespace SeoulDrive
{
    public sealed class Planting
    {
        readonly Surfaces mats;
        readonly Ground ground;
        readonly GameObject[] prototypes = new GameObject[5];
        readonly Material[] foliage = new Material[4];
        readonly Random random = new Random(5204);
        readonly Transform root;

        public Planting(Ground ground, Surfaces mats, Transform root)
        {
            this.ground = ground;
            this.mats = mats;
            this.root = root;
            int[] tints = { 0x819379, 0x9ead85, 0x9fa779, 0x83a089 };

            for (int i = 0; i < foliage.Length; i++)
            {
                var material = new Material(mats.leaf);

                material.SetColor("_BaseColor", Surfaces.H(tints[i]));
                material.SetFloat("_AlphaCutoff", .63f);
                material.SetFloat("_DoubleSidedNormalMode", 2);
                foliage[i] = material;
            }

            for (int i = 0; i < prototypes.Length; i++)
            {
                GameObject tree = new GameObject("가로수");
                var high = Tree(i, true).Finish("가지", tree.transform, true, false, 9);
                var low = Tree(i, false).Finish("수관", tree.transform, true, false, 9);
                var levels = tree.AddComponent<LODGroup>();

                levels.SetLODs(new[]
                {
                    new LOD(.078f, new Renderer[] { high }),
                    new LOD(.012f, new Renderer[] { low }),
                });
                levels.RecalculateBounds();
                tree.transform.SetParent(root, false);
                tree.SetActive(false);
                prototypes[i] = tree;
            }
        }

        public void Add(Vector2 p, float scale = 1)
        {
            int variant = random.Next(prototypes.Length);
            var tree = Object.Instantiate(prototypes[variant], root);

            tree.transform.SetPositionAndRotation(
                ground.At(p, .11f), Quaternion.Euler(0, random.Next(360), 0)
            );
            tree.transform.localScale = Vector3.one * (scale * (.87f + (float)random.NextDouble() * .29f));
            tree.SetActive(true);
        }

        Geometry Tree(int index, bool high)
        {
            var rng = new Random(875 + index * 782);
            var g = new Geometry();
            var up = Vector3.up;
            var baseBranch = up * (2.65f + .16f * index);
            var top = baseBranch + new Vector3(.33f, 3.9f, -.34f);

            g.Tube(mats.bark, Vector3.zero, baseBranch, .245f, high ? 9 : 5, .17f, false);
            g.Tube(mats.bark, baseBranch, top, .17f, 6, .05f, false);

            int branches = high ? 22 : 17;

            for (int b = 0; b < branches; b++)
            {
                float level = b / (float)branches;
                float angle = 2.399f * b + index * .7f;
                Vector3 outwards = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                float width = Mathf.Lerp(2.5f, .9f, level * level) * (.82f + .36f * (float)rng.NextDouble());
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

                int sprays = high ? 10 : 4;

                for (int j = 0; j < sprays; j++)
                {
                    float yaw = (float)rng.NextDouble() * Mathf.PI * 2;
                    var radial = new Vector3(Mathf.Cos(yaw), 0, Mathf.Sin(yaw));
                    var across = Vector3.Cross(up, radial);
                    var stem = Vector3.Lerp(elbow, end, (float)rng.NextDouble());
                    var shoot = (radial + (.1f + (float)rng.NextDouble()) * up).normalized;
                    float scale = (high ? 1.56f : 2.27f) + .49f * (float)rng.NextDouble();
                    var tilt = Quaternion.AngleAxis(rng.Next(-74, 74), shoot);
                    var facing = (outwards + up * (.3f + level)).normalized;
                    var leaf = foliage[(b + index + j % 2) % foliage.Length];

                    BranchCard(g, leaf, stem, tilt * across * scale * .48f, shoot * scale, facing);
                }
            }

            return g;
        }

        static void BranchCard(
            Geometry g, Material leaf, Vector3 stem, Vector3 across, Vector3 shoot, Vector3 normal)
        {
            Vector3 half = across * .5f;

            g.QuadUv(leaf, stem - half, stem + half, stem + shoot + half, stem + shoot - half,
                normal, new Vector2(.005f, .008f), new Vector2(.42f, .008f),
                new Vector2(.42f, .99f), new Vector2(.005f, .99f));
        }

        public void Shrubs(Geometry g, Vector2 pos, float width)
        {
            var rootPos = ground.At(pos, .126f);
            int tint = random.Next(foliage.Length);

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
                var leaf = foliage[(tint + i % 2) % foliage.Length];

                BranchCard(g, leaf, p, across, outward * size, normal);
            }
        }
    }
}
