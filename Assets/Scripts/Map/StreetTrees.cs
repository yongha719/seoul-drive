using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    internal sealed partial class KerbPlan
    {
        internal readonly struct PlantingSite
        {
            internal readonly Vector2 position;
            internal readonly int crown;
            internal readonly float shift;

            internal PlantingSite(Streetscape.Tree tree, Vector2 location)
            {
                position = location;
                crown = tree.type;
                shift = (position - new Vector2(tree.x, tree.z)).magnitude;
            }
        }

        internal readonly List<PlantingSite> trees = new List<PlantingSite>();

        readonly FacilityIndex<(Vector2 a, Vector2 b)> paths =
            new FacilityIndex<(Vector2, Vector2)>(7);

        void IndexFootways()
        {
            foreach (var strip in WalkingSource.Read().paths)
            {
                for (int i = 1; i < strip.p.Length; i++)
                {
                    var a = strip.p[i - 1].Position;
                    var b = strip.p[i].Position;

                    paths.Add((a, b), a, b, 1.36f);
                }
            }
        }

        void LoadTrees(Streetscape.Tree[] inventory)
        {
            // Keep the surveyed positions first. Only then spend space on
            // corrections, preferring the side facing the carriageway.
            var displaced = new List<Streetscape.Tree>();

            foreach (var tree in inventory)
            {
                var p = new Vector2(tree.x, tree.z);

                if (ClearForTree(p))
                {
                    trees.Add(new PlantingSite(tree, p));
                    Reserve(p);
                }
                else
                {
                    displaced.Add(tree);
                }
            }

            foreach (var tree in displaced)
            {
                var p = new Vector2(tree.x, tree.z);

                if (Edge(p, out _, out var direction))
                {
                    Adjust(tree, p, direction);
                }
            }
        }

        void Adjust(Streetscape.Tree tree, Vector2 p, Vector2 direction)
        {
            var across = Plan.Right(direction);
            float best = 2.12f;
            var result = p;

            for (int row = -4; row <= 4; row++)
            {
                for (int column = -4; column <= 4; column++)
                {
                    var candidate = p + .46f * (direction * row + across * column);
                    float cost = (candidate - p).magnitude + .045f * Mathf.Abs(row);

                    if (cost < best && ClearForTree(candidate))
                    {
                        best = cost;
                        result = candidate;
                    }
                }
            }

            if (result != p)
            {
                trees.Add(new PlantingSite(tree, result));
                Reserve(result);
            }
        }

        internal bool BlocksFootpath(Vector2 p)
        {
            foreach (var segment in paths.At(p))
            {
                if (Plan.DistanceTo(segment.a, segment.b, p) < 1.11f)
                {
                    return true;
                }
            }

            return false;
        }

        bool ClearForTree(Vector2 p)
        {
            return Clear(p, 2.26f) && !BlocksFootpath(p) && !ground.NearCrosswalk(p, 3.23f) &&
                !ground.Paved(p + Vector2.right * .49f) && !ground.Paved(p - Vector2.right * .49f) &&
                !ground.Paved(p + Vector2.up * .49f) && !ground.Paved(p - Vector2.up * .49f);
        }
    }
}
