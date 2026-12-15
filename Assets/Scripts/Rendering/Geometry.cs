using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace SeoulDrive
{
    // One renderer per spatial group. Material changes create submeshes, not GameObjects.
    public sealed class Geometry
    {
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<Vector3> normals = new List<Vector3>();
        readonly List<Vector2> coords = new List<Vector2>();
        readonly Dictionary<Material, List<int>> triangles = new Dictionary<Material, List<int>>();
        static readonly Vector2 TL = new Vector2(0, 1);
        static readonly Vector2 BR = new Vector2(1, 0);
        internal Vector2Int Cell { get; set; }
        public int Count => vertices.Count;

        List<int> Indices(Material material)
        {
            if (!triangles.TryGetValue(material, out var list))
            {
                list = new List<int>();
                triangles.Add(material, list);
            }

            return list;
        }

        void Vertex(Vector3 pos, Vector3 normal, Vector2 uv)
        {
            vertices.Add(pos);
            normals.Add(normal);
            coords.Add(uv);
        }

        public void Face(
            Material mat, Vector3 a, Vector3 b, Vector3 c, Vector3 normal,
            Vector2 uvA = default, Vector2 uvB = default, Vector2 uvC = default)
        {
            int i = vertices.Count;
            var list = Indices(mat);
            Vector3 direction = Vector3.Cross(b - a, c - a);
            bool flip = Vector3.Dot(normal, direction) < 0;

            if (normal.sqrMagnitude < .0001f)
            {
                normal = direction.normalized;
            }

            Vertex(a, normal, uvA);
            Vertex(b, normal, uvB);
            Vertex(c, normal, uvC);
            list.Add(i);
            list.Add(flip ? i + 2 : i + 1);
            list.Add(flip ? i + 1 : i + 2);
        }

        public void Quad(
            Material mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
        {
            QuadUv(mat, a, b, c, d, normal, Vector2.zero, BR, Vector2.one, TL);
        }

        public void QuadUv(
            Material mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal,
            Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD)
        {
            int i = vertices.Count;
            var list = Indices(mat);
            var face = Vector3.Cross(b - a, d - a);

            if (normal.sqrMagnitude < .0001f)
            {
                normal = face.normalized;
            }

            bool reverse = Vector3.Dot(face, normal) < 0;

            Vertex(a, normal, uvA);
            Vertex(b, normal, uvB);
            Vertex(c, normal, uvC);
            Vertex(d, normal, uvD);

            list.Add(i);
            list.Add(i + (reverse ? 2 : 1));
            list.Add(i + (reverse ? 1 : 2));
            list.Add(i);
            list.Add(i + (reverse ? 3 : 2));
            list.Add(i + (reverse ? 2 : 3));
        }

        public void Panel(Material mat, Vector3 center, Vector3 across, Vector3 up, Vector3 normal)
        {
            var a = across * .5f;
            var b = up * .5f;

            Quad(mat, center - a - b, center + a - b, center + a + b, center - a + b, normal);
        }

        public void Curved(
            Material mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
            Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd)
        {
            int first = vertices.Count;

            Quad(mat, a, b, c, d, (na + nb + nc + nd).normalized);
            normals[first] = na;
            normals[first + 1] = nb;
            normals[first + 2] = nc;
            normals[first + 3] = nd;
        }

        public void Box(Material mat, Vector3 center, Vector3 size, Quaternion rotation = default)
        {
            if (rotation.x == 0 && rotation.y == 0 && rotation.z == 0 && rotation.w == 0)
            {
                rotation = Quaternion.identity;
            }

            Vector3 right = rotation * Vector3.right;
            Vector3 up = rotation * Vector3.up;
            Vector3 front = rotation * Vector3.forward;
            Vector3 x = right * size.x;
            Vector3 y = up * size.y;
            Vector3 z = front * size.z;

            Panel(mat, center - z * .5f, x, y, -front);
            Panel(mat, center + z * .5f, -x, y, front);
            Panel(mat, center - x * .5f, -z, y, -right);
            Panel(mat, center + x * .5f, z, y, right);
            Panel(mat, center + y * .5f, x, z, up);
            Panel(mat, center - y * .5f, -x, z, -up);
        }

        public void Beam(Material mat, Vector3 a, Vector3 b, float width, float thickness)
        {
            Vector3 line = b - a;

            if (line.sqrMagnitude < .000001f)
            {
                return;
            }

            Vector3 up = Mathf.Abs(line.normalized.y) > .999f ? Vector3.forward : Vector3.up;

            Box(mat, (a + b) * .5f, new Vector3(width, thickness, line.magnitude),
                Quaternion.LookRotation(line, up));
        }

        public void Ellipsoid(
            Material surface, Vector3 center, Vector3 radius, int edges = 16, int rings = 9)
        {
            var reciprocal = new Vector3(1 / radius.x, 1 / radius.y, 1 / radius.z);

            Vector3 Radial(float angle, float level)
            {
                float parallel = Mathf.Cos(level);

                return new Vector3(Mathf.Sin(angle) * parallel, Mathf.Sin(level), Mathf.Cos(angle) * parallel);
            }

            Vector3 Point(Vector3 ray) => center + Vector3.Scale(radius, ray);
            Vector3 Normal(Vector3 ray) => Vector3.Scale(reciprocal, ray).normalized;

            for (int i = 0; i < rings; i++)
            {
                float lower = Mathf.PI * (i / (float)rings - .5f);
                float upper = lower + Mathf.PI / rings;
                var a = Radial(0, lower);
                var d = Radial(0, upper);

                for (int j = 1; j <= edges; j++)
                {
                    float angle = 2 * Mathf.PI * j / edges;
                    var b = Radial(angle, lower);
                    var c = Radial(angle, upper);

                    Curved(surface, Point(a), Point(b), Point(c), Point(d), Normal(a), Normal(b), Normal(c), Normal(d));
                    a = b;
                    d = c;
                }
            }
        }

        public void Tube(
            Material mat, Vector3 a, Vector3 b, float radius,
            int sides = 8, float endRadius = -1, bool caps = true)
        {
            Vector3 axis = (b - a).normalized;

            if (axis.sqrMagnitude < .1f)
            {
                return;
            }

            Vector3 reference = Mathf.Abs(axis.y) > .91f ? Vector3.forward : Vector3.up;
            Vector3 right = Vector3.Cross(axis, reference).normalized;
            Vector3 up = Vector3.Cross(axis, right);
            Vector3 p = right;
            float tip = endRadius < 0 ? radius : endRadius;

            for (int i = 1; i <= sides; i++)
            {
                float t = i * 2 * Mathf.PI / sides;
                Vector3 q = right * Mathf.Cos(t) + up * Mathf.Sin(t);
                float u = (i - 1f) / sides;
                float v = i / (float)sides;

                int first = vertices.Count;

                QuadUv(mat, a + p * radius, a + q * radius, b + q * tip, b + p * tip,
                    (p + q).normalized, new Vector2(u, 0), new Vector2(v, 0),
                    new Vector2(v, 1), new Vector2(u, 1));

                if (sides >= 8)
                {
                    float slope = (radius - tip) / (b - a).magnitude;

                    normals[first] = normals[first + 3] = (p + axis * slope).normalized;
                    normals[first + 1] = normals[first + 2] = (q + axis * slope).normalized;
                }

                if (caps)
                {
                    Face(mat, a, a + q * radius, a + p * radius, -axis);
                    Face(mat, b, b + p * tip, b + q * tip, axis);
                }

                p = q;
            }
        }

        public void Disk(Material mat, Vector3 center, Vector3 normal, float radius, int steps = 20)
        {
            Vector3 reference = Mathf.Abs(normal.y) > .91f ? Vector3.forward : Vector3.up;
            Vector3 right = Vector3.Cross(normal, reference).normalized * radius;
            Vector3 up = Vector3.Cross(normal, right);
            Vector3 p = right;

            for (int i = 1; i <= steps; i++)
            {
                float t = i * 2 * Mathf.PI / steps;
                Vector3 q = right * Mathf.Cos(t) + up * Mathf.Sin(t);

                Face(mat, center, center + p, center + q, normal);
                p = q;
            }
        }

        public void Ring(
            Material mat, Vector3 center, Vector3 normal, float radius, float thickness,
            int steps = 32, int facets = 6, float start = 0, float sweep = 360)
        {
            Vector3 reference = Mathf.Abs(normal.y) > .91f ? Vector3.forward : Vector3.up;
            Vector3 right = Vector3.Cross(normal, reference).normalized;
            Vector3 up = Vector3.Cross(normal, right);

            for (int i = 0; i < steps; i++)
            {
                float a = (start + i * sweep / steps) * Mathf.Deg2Rad;
                float b = (start + (i + 1) * sweep / steps) * Mathf.Deg2Rad;
                var first = right * Mathf.Cos(a) + up * Mathf.Sin(a);
                var next = right * Mathf.Cos(b) + up * Mathf.Sin(b);

                for (int j = 0; j < facets; j++)
                {
                    float t = j * 2 * Mathf.PI / facets;
                    float u = (j + 1) * 2 * Mathf.PI / facets;
                    var p = first * Mathf.Cos(t) + normal * Mathf.Sin(t);
                    var q = next * Mathf.Cos(t) + normal * Mathf.Sin(t);
                    var r = next * Mathf.Cos(u) + normal * Mathf.Sin(u);
                    var s = first * Mathf.Cos(u) + normal * Mathf.Sin(u);

                    Curved(mat, center + first * radius + p * thickness,
                        center + next * radius + q * thickness,
                        center + next * radius + r * thickness,
                        center + first * radius + s * thickness, p, q, r, s);
                }
            }
        }

        public MeshRenderer Finish(
            string name, Transform parent, bool shadows = true,
            bool tangents = false, int layer = 0)
        {
            if (vertices.Count == 0)
            {
                return null;
            }

            var mesh = MakeMesh(name, tangents);

            mesh.UploadMeshData(true);

            return Display(mesh, triangles.Keys.ToArray(), parent, layer, shadows);
        }

        internal IEnumerable<Material> Materials => triangles.Keys;

        internal Mesh MakeMesh(string name, bool tangents)
        {
            var mesh = new Mesh { name = name };

            WriteMesh(mesh, tangents);

            return mesh;
        }

        // Keep the same submesh/material positions across text changes.
        internal void ClearVertices()
        {
            vertices.Clear();
            normals.Clear();
            coords.Clear();

            foreach (var indices in triangles.Values)
            {
                indices.Clear();
            }
        }

        internal void WriteMesh(Mesh mesh, bool tangents)
        {
            mesh.Clear();

            if (vertices.Count > 65534)
            {
                mesh.indexFormat = IndexFormat.UInt32;
            }

            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, coords);
            mesh.subMeshCount = triangles.Count;

            int index = 0;

            foreach (var list in triangles.Values)
            {
                mesh.SetTriangles(list, index++, false);
            }

            mesh.RecalculateBounds();

            if (tangents)
            {
                mesh.RecalculateTangents();
            }
        }

        internal static MeshRenderer Display(
            Mesh mesh, Material[] materials, Transform parent, int layer, bool shadows)
        {
            var go = new GameObject(mesh.name) { layer = layer };
            var renderer = go.AddComponent<MeshRenderer>();

            go.transform.SetParent(parent, false);

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;

            return renderer;
        }
    }

    public sealed class Tiles
    {
        readonly Dictionary<Vector2Int, Geometry> cells = new Dictionary<Vector2Int, Geometry>();
        readonly int size;

        public Tiles(int size = 120)
        {
            this.size = size;
        }

        public Geometry At(Vector2 point)
        {
            var key = Vector2Int.FloorToInt(point / size);

            if (!cells.TryGetValue(key, out var geometry))
            {
                geometry = new Geometry { Cell = key };
                cells.Add(key, geometry);
            }

            return geometry;
        }

        public void Finish(
            string name, Transform parent, bool shadows = true, bool tangents = false, int layer = 0,
            IScenerySink output = null, SceneryKind kind = SceneryKind.Detail)
        {
            foreach (var pair in cells)
            {
                string label = $"{name} {pair.Key}";
                Geometry geometry = pair.Value;

                if (output == null)
                {
                    geometry.Finish(label, parent, shadows, tangents, layer);
                }
                else if (geometry.Count != 0)
                {
                    output.Write(geometry, kind, label, shadows, tangents, layer);
                }
            }

            cells.Clear();
        }
    }
}
