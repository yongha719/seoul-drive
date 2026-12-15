using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace SeoulDrive
{
    internal sealed class RouteRibbon : MaskableGraphic
    {
        readonly List<Vector2> screen = new List<Vector2>(128);

        public void Draw(Navigation nav, Vector2 driver, Vector2 center, float scale)
        {
            var path = nav.Trail;

            screen.Clear();

            if (path != null)
            {
                Vector2 origin = rectTransform.rect.center;

                Vector2 Project(Vector2 point)
                {
                    Vector2 d = (point - center) * scale;

                    return origin + new Vector2(d.y, -d.x);
                }

                screen.Add(Project(driver));

                for (int i = nav.TrailSegment + 1; i < path.Count; i++)
                {
                    Vector2 next = Project(path[i]);

                    if ((next - screen[^1]).sqrMagnitude > .25f)
                    {
                        screen.Add(next);
                    }
                }
            }

            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();

            if (screen.Count < 2)
            {
                return;
            }

            Stroke(mesh, 5.2f, new Color32(4, 32, 54, 252));
            Stroke(mesh, 3.2f, new Color32(59, 181, 255, 255));
            Stroke(mesh, 1.05f, new Color32(167, 233, 255, 255));
        }

        void Stroke(VertexHelper mesh, float width, Color32 ink)
        {
            for (int i = 1; i < screen.Count; i++)
            {
                var dir = (screen[i] - screen[i - 1]).normalized;
                var side = Plan.Right(dir) * width;
                var a = screen[i - 1] - dir * width * .63f;
                var b = screen[i] + dir * width * .63f;
                int index = mesh.currentVertCount;

                mesh.AddVert(a - side, ink, Vector2.zero);
                mesh.AddVert(b - side, ink, Vector2.zero);
                mesh.AddVert(b + side, ink, Vector2.zero);
                mesh.AddVert(a + side, ink, Vector2.zero);
                mesh.AddTriangle(index, index + 1, index + 2);
                mesh.AddTriangle(index, index + 2, index + 3);
            }
        }
    }
}
