using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    // Subtract rectangular stairwells from the existing sloping triangulation.
    // Each cut interpolates the original height on the edge. Independent height
    // samples along a new edge could leave cracks along the neighbouring face.
    internal sealed class StairCut
    {
        internal readonly struct Face
        {
            internal readonly Vector3 a;
            internal readonly Vector3 b;
            internal readonly Vector3 c;

            internal Face(Vector3 a, Vector3 b, Vector3 c)
            {
                this.a = a;
                this.b = b;
                this.c = c;
            }
        }

        const float Radius = 18;
        readonly FacilityIndex<StationStair> nearby = new FacilityIndex<StationStair>(24);
        readonly List<StationStair> all;
        readonly Vector3[] first = new Vector3[10];
        readonly Vector3[] second = new Vector3[10];
        readonly Vector3[] beyond = new Vector3[10];
        List<Face> source = new List<Face>(12);
        internal List<Face> Output { get; private set; } = new List<Face>(12);

        internal StairCut(List<StationStair> stairs)
        {
            all = stairs;

            foreach (var stair in all)
            {
                nearby.Add(stair, stair.top, stair.Bottom, Radius + StationStair.HalfWidth);
            }
        }

        internal bool Clip(Vector3 a, Vector3 b, Vector3 c)
        {
            Vector2 from = a.Xz();
            var options = nearby.At(from);

            if ((b - a).sqrMagnitude > Radius * Radius || (c - a).sqrMagnitude > Radius * Radius)
            {
                options = all;
            }

            if (options.Count == 0)
            {
                return false;
            }

            Vector2 margin = Vector2.one * StationStair.HalfWidth;
            Vector2 low = Vector2.Min(from, Vector2.Min(b.Xz(), c.Xz())) - margin;
            Vector2 high = Vector2.Max(from, Vector2.Max(b.Xz(), c.Xz())) + margin;
            bool active = false;

            foreach (var stair in options)
            {
                var minimum = Vector2.Min(stair.top, stair.Bottom);
                var maximum = Vector2.Max(stair.top, stair.Bottom);

                if (minimum.x > high.x || minimum.y > high.y || maximum.x < low.x || maximum.y < low.y)
                {
                    continue;
                }

                if (!active)
                {
                    Output.Clear();
                    Output.Add(new Face(a, b, c));
                    active = true;
                }

                (Output, source) = (source, Output);

                Output.Clear();

                foreach (var triangle in source)
                {
                    Subtract(stair, triangle);
                }
            }

            return active;
        }

        void Subtract(StationStair stair, Face face)
        {
            var side = Plan.Right(stair.axis);
            Vector2 edge = side * StationStair.HalfWidth;
            int count = 3;

            first[0] = face.a;
            first[1] = face.b;
            first[2] = face.c;
            count = Trim(first, count, stair.top, stair.axis, second);
            count = Trim(second, count, stair.Bottom, -stair.axis, first);
            count = Trim(first, count, stair.top + edge, side, second);
            Trim(second, count, stair.top - edge, -side, first);
        }

        // Emit the convex piece outside each plane and retain the interior for
        // the next test. The polygon inside all four planes is the opening.
        int Trim(Vector3[] input, int count, Vector2 origin, Vector2 normal, Vector3[] inside)
        {
            if (count < 3)
            {
                return 0;
            }

            int keep = 0;
            int left = 0;
            Vector3 a = input[count - 1];
            float start = Vector2.Dot(a.Xz() - origin, normal);

            for (int i = 0; i < count; i++)
            {
                Vector3 b = input[i];
                float end = Vector2.Dot(b.Xz() - origin, normal);

                if ((start > 0) != (end > 0))
                {
                    Vector3 crossing = Vector3.Lerp(a, b, start / (start - end));

                    inside[keep++] = crossing;
                    beyond[left++] = crossing;
                }

                if (end > 0)
                {
                    beyond[left++] = b;
                }
                else
                {
                    inside[keep++] = b;
                }

                a = b;
                start = end;
            }

            for (int i = 2; i < left; i++)
            {
                var ab = (beyond[i - 1] - beyond[0]).Xz();
                var ac = (beyond[i] - beyond[0]).Xz();

                if (Mathf.Abs(Plan.Cross(ab, ac)) > .0000005f)
                {
                    Output.Add(new Face(beyond[0], beyond[i - 1], beyond[i]));
                }
            }

            return keep;
        }
    }
}
