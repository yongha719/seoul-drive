using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SeoulDrive
{
    // The default instancing buffer fits 511 matrix pairs. Keep the CPU
    // transform list across frames and submit only the populated prefix.
    internal sealed class InstancedShape
    {
        const int PerDraw = 480;
        readonly List<Matrix4x4> poses = new List<Matrix4x4>(128);
        readonly List<Matrix4x4> distant = new List<Matrix4x4>(128);
        readonly RenderParams[] parts;
        readonly Mesh mesh;

        internal int Count => poses.Count;
        internal Bounds Bounds => mesh.bounds;

        internal InstancedShape(
            string label, Geometry shape, int layer, bool shadows, Material overrideColor = null)
        {
            mesh = shape.MakeMesh(label, false);
            parts = new RenderParams[mesh.subMeshCount];

            int i = 0;

            foreach (var original in shape.Materials)
            {
                var material = overrideColor ?? original;

                material.enableInstancing = true;
                parts[i++] = new RenderParams(material)
                {
                    layer = layer,
                    shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off,
                    receiveShadows = shadows,
                    lightProbeUsage = LightProbeUsage.Off,
                    motionVectorMode = MotionVectorGenerationMode.Camera,
                };
            }

            mesh.UploadMeshData(true);
        }

        internal void Place(Vector3 center, Quaternion orientation)
        {
            poses.Add(Matrix4x4.TRS(center, orientation, Vector3.one));
        }

        internal void Place(in Matrix4x4 transform, bool casts)
        {
            var group = casts ? poses : distant;

            group.Add(transform);
        }

        internal void Reset()
        {
            poses.Clear();
            distant.Clear();
        }

        internal int Draw(Camera camera = null)
        {
            return Submit(camera, poses, true) + Submit(camera, distant, false);
        }

        int Submit(Camera camera, List<Matrix4x4> group, bool casts)
        {
            int batches = 0;

            for (int first = 0; first < group.Count; first += PerDraw)
            {
                int count = Math.Min(PerDraw, group.Count - first);

                for (int part = 0; part < parts.Length; part++)
                {
                    var settings = parts[part];

                    settings.camera = camera;

                    if (!casts)
                    {
                        settings.shadowCastingMode = ShadowCastingMode.Off;
                    }

                    Graphics.RenderMeshInstanced(settings, mesh, part, group, count, first);
                    batches++;
                }
            }

            return batches;
        }

        internal void Release()
        {
            UnityEngine.Object.Destroy(mesh);
        }
    }
}
