using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    internal sealed class AlleyLighting
    {
        internal readonly struct Site
        {
            internal readonly Vector2 foot;
            internal readonly Vector2 facing;

            internal Site(Vector2 position, Vector2 facing)
            {
                foot = position;
                this.facing = facing;
            }
        }

        readonly List<Site> sites = new List<Site>();
        readonly FacilityIndex<Vector2> placed = new FacilityIndex<Vector2>(16);
        readonly Ground ground;
        readonly KerbPlan kerbs;

        internal AlleyLighting(Ground ground, KerbPlan kerbs)
        {
            this.ground = ground;
            this.kerbs = kerbs;
        }

        // Distances here are a distribution, not an inventory. Gangnam uses
        // short fixtures for roads under 12 m. Neighbouring Songpa's survey
        // gives ~19 m and ~26 m to the nearest two lamps respectively.
        internal List<Site> Place()
        {
            if (sites.Count != 0)
            {
                return sites;
            }

            foreach (var way in ground.Area.roads)
            {
                if (way.width < 12)
                {
                    Along(way);
                }
            }

            return sites;
        }

        void Along(LocalWay way)
        {
            var random = new System.Random(unchecked((int)way.id));
            float station = random.Next(63, 198) * .1f;
            int side = random.Next(2) == 1 ? 1 : -1;

            for (int i = 1; i < way.p.Length; i++)
            {
                Vector2 start = way.p[i - 1].Position;
                Vector2 delta = way.p[i].Position - start;
                Vector2 axis = delta.normalized;
                float length = delta.magnitude;

                while (station < length)
                {
                    bool found = false;

                    if (station > .15f && ground.Paved(start + axis * station))
                    {
                        var right = Plan.Right(axis) * side;

                        // Try to follow the same side of a narrow street.
                        // The opposite curb may be the only unobstructed one.
                        found = TrySide(start, axis, right, length, station, way.width) ||
                            TrySide(start, axis, -right, length, station, way.width);
                    }

                    station += found ? random.Next(165, 377) * .1f : 10.5f;

                    if (random.Next(6) == 0)
                    {
                        side = -side;
                    }
                }

                station -= length;
            }
        }

        bool TrySide(
            Vector2 start, Vector2 axis, Vector2 outwards, float length,
            float station, float width)
        {
            for (int step = 0; step <= 6; step++)
            {
                int offset = (step + 1) / 2 * (step % 2 == 0 ? 1 : -1);
                float along = station + offset * 1.43f;

                if (along < .08f || along >= length)
                {
                    continue;
                }

                Vector2 center = start + axis * along;

                if (kerbs.Edge(center, out _, out _, 6.75f) || !ground.Paved(center))
                {
                    continue;
                }

                // At a bend or lay-by the two sides of the actual pavement
                // need not lie half the tagged width from the centreline.
                for (float gap = width * .5f - .85f; gap < width * .5f + 3; gap += .33f)
                {
                    Vector2 foot = center + outwards * gap;

                    if (ground.Paved(foot - outwards * .4f) || ground.Paved(foot))
                    {
                        continue;
                    }

                    if (!ground.Paved(foot - outwards * 1.84f) || kerbs.InsideBuilding(foot))
                    {
                        break;
                    }

                    if (Clear(foot, axis, outwards))
                    {
                        sites.Add(new Site(foot, -outwards));
                        placed.Add(foot, foot, foot, 11);

                        return true;
                    }
                }
            }

            return false;
        }

        bool Clear(Vector2 p, Vector2 axis, Vector2 outwards)
        {
            foreach (var other in placed.At(p))
            {
                if ((p - other).sqrMagnitude < 11 * 11)
                {
                    return false;
                }
            }

            return kerbs.Clear(p, 1.66f) && !kerbs.BlocksFootpath(p) &&
                !ground.NearCrosswalk(p, 2.35f) && !ground.Paved(p + axis * .19f) &&
                !ground.Paved(p - axis * .19f) && !ground.Paved(p - outwards * .19f) &&
                !kerbs.InsideBuilding(p - outwards * .9f);
        }
    }
}
