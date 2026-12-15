using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SeoulDrive
{
    public sealed partial class Cockpit
    {
        readonly List<Vector3> trailVertices = new List<Vector3>(128);
        readonly List<Vector3> trailNormals = new List<Vector3>(128);
        readonly List<int> trailIndices = new List<int>(192);
        IReadOnlyList<Vector2> lastTrail;
        Mesh trailMesh;
        MeshRenderer trailInk;

        void BuildTrail(Vector3 map)
        {
            var display = new GameObject("목적지 안내선");

            display.layer = Inside;
            display.transform.SetParent(cabin, false);
            display.transform.localPosition = map + Vector3.back * .0014f;
            trailMesh = new Mesh { name = "안내선" };
            trailMesh.MarkDynamic();
            display.AddComponent<MeshFilter>().sharedMesh = trailMesh;
            trailInk = display.AddComponent<MeshRenderer>();
            trailInk.shadowCastingMode = ShadowCastingMode.Off;
            trailInk.sharedMaterial = mats.Glow(0x35b5ff, 1.45f);
        }

        void DrawTrail(DriverPose driver, Vector2 center, float scale)
        {
            lastTrail = driver.Trail;
            trailInk.enabled = false;

            if (lastTrail == null)
            {
                return;
            }

            Vector2 Project(Vector2 point)
            {
                Vector2 offset = (point - center) / scale;
                float x = Vector2.Dot(offset, driver.Right) * (.117f / 298);
                float y = Vector2.Dot(offset, driver.Forward) * (.085f / 217);

                return new Vector2(x, y);
            }

            trailVertices.Clear();
            trailNormals.Clear();
            trailIndices.Clear();

            Vector2 start = Project(driver.Position);
            float budget = 1300 * scale;

            for (int i = driver.Segment + 1; i < lastTrail.Count && budget > 0; i++)
            {
                Vector2 next = Project(lastTrail[i]);

                Stroke(start, next - start);
                budget -= (lastTrail[i] - lastTrail[i - 1]).magnitude;
                start = next;
            }

            if (trailIndices.Count == 0)
            {
                return;
            }

            trailMesh.Clear();
            trailMesh.SetVertices(trailVertices);
            trailMesh.SetNormals(trailNormals);
            trailMesh.SetTriangles(trailIndices, 0);
            trailInk.enabled = true;
        }

        // Clip the centerline in display coordinates before widening it. This
        // keeps the ends inside the bezel at every heading and zoom level.
        static bool ClipAxis(float from, float delta, float range, ref float low, ref float high)
        {
            if (Mathf.Abs(delta) < .000001f)
            {
                return Mathf.Abs(from) <= range;
            }

            float first = (-range - from) / delta;
            float last = (range - from) / delta;

            low = Mathf.Max(low, Mathf.Min(first, last));
            high = Mathf.Min(high, Mathf.Max(first, last));

            return low < high;
        }

        void Stroke(Vector2 origin, Vector2 offset)
        {
            float low = 0;
            float high = 1;

            if (offset.sqrMagnitude < .00000001f ||
                !ClipAxis(origin.x, offset.x, .112f, ref low, ref high) ||
                !ClipAxis(origin.y, offset.y, .080f, ref low, ref high))
            {
                return;
            }

            Vector2 dir = offset.normalized;
            Vector2 side = Plan.Right(dir) * .0031f;
            Vector2 a = origin + offset * low - dir * .0018f;
            Vector2 b = origin + offset * high + dir * .0018f;
            int start = trailVertices.Count;

            trailVertices.Add(a - side);
            trailVertices.Add(b - side);
            trailVertices.Add(b + side);
            trailVertices.Add(a + side);

            for (int i = 0; i < 4; i++)
            {
                trailNormals.Add(Vector3.back);
            }

            trailIndices.Add(start);
            trailIndices.Add(start + 1);
            trailIndices.Add(start + 2);
            trailIndices.Add(start);
            trailIndices.Add(start + 2);
            trailIndices.Add(start + 3);
        }
    }
}
