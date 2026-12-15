using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    // A grove owns a slice of matrices, never a set of scene objects.
    // Planting is the shared geometry recipe used in the unbaked editor too.
    internal sealed class GroveDisplay : IDisposable
    {
        const int Varieties = Planting.Varieties;
        readonly InstancedShape[] forms = new InstancedShape[Varieties * 2];
        readonly Bounds[] crowns = new Bounds[Varieties];
        readonly List<Page> pages = new List<Page>();
        readonly Plane[] visible = new Plane[6];
        readonly float[] reach = new float[6];
        int frame = -1;

        internal int Loaded { get; private set; }
        internal int Released { get; private set; }
        internal int Resident { get; private set; }
        internal int Peak { get; private set; }
        internal int Submitted { get; private set; }
        internal int Detailed { get; private set; }
        internal int PeakSubmitted { get; private set; }
        internal int Calls { get; private set; }
        internal int PeakCalls { get; private set; }
        internal bool SawBothLevels { get; private set; }
        internal int MeshCount => forms.Length;

        internal readonly struct Tree
        {
            internal readonly Matrix4x4 pose;
            internal readonly Vector3 center;
            internal readonly float size;
            internal readonly int variant;

            internal Tree(TreeStamp stamp, Bounds bounds)
            {
                pose = Matrix4x4.TRS(
                    stamp.position, Quaternion.Euler(0, stamp.yaw, 0), Vector3.one * stamp.size
                );
                variant = stamp.variant;
                center = pose.MultiplyPoint3x4(bounds.center);

                Vector3 extent = bounds.size;

                size = Mathf.Max(extent.x, Mathf.Max(extent.y, extent.z)) * stamp.size;
            }
        }

        internal sealed class Page
        {
            internal readonly Tree[] trees;
            internal readonly int count;

            internal Page(int count)
            {
                this.count = count;
                trees = ArrayPool<Tree>.Shared.Rent(count);
            }

            internal void Release() => ArrayPool<Tree>.Shared.Return(trees);
        }

        internal GroveDisplay(Planting recipe)
        {
            for (int i = 0; i < Varieties; i++)
            {
                var near = new InstancedShape($"가지 {i}", recipe.Tree(i, true), 9, true);
                var far = new InstancedShape($"수관 {i}", recipe.Tree(i, false), 9, true);

                forms[i] = near;
                forms[Varieties + i] = far;
                crowns[i] = near.Bounds;
                crowns[i].Encapsulate(far.Bounds);
            }
        }

        internal Page Attach(ReadOnlySpan<TreeStamp> stamps)
        {
            var page = new Page(stamps.Length);

            for (int i = 0; i < page.count; i++)
            {
                var stamp = stamps[i];

                if ((uint)stamp.variant >= Varieties || !(stamp.size > 0 && stamp.size < 10))
                {
                    page.Release();

                    throw new InvalidDataException($"잘못된 수목 종류 또는 높이 {stamp.variant}");
                }

                page.trees[i] = new Tree(stamp, crowns[stamp.variant]);
            }

            pages.Add(page);
            Loaded += page.count;
            Resident += page.count;
            Peak = Math.Max(Resident, Peak);

            return page;
        }

        internal void Retire(Page page)
        {
            if (!pages.Remove(page))
            {
                throw new InvalidOperationException("이미 회수된 수목 구역입니다.");
            }

            page.Release();
            Resident -= page.count;
            Released += page.count;
        }

        bool OutsideView(in Tree tree, bool casts)
        {
            // Use a sphere containing all rotations of the local bounding box.
            float limit = -.87f * tree.size;

            for (int i = 0; i < visible.Length; i++)
            {
                // A tree behind the camera can still cast into the frame.
                // Extend each half-space by the projected shadow segment.
                float shadow = casts ? reach[i] * tree.size : 0;

                if (visible[i].GetDistanceToPoint(tree.center) < limit - shadow)
                {
                    return true;
                }
            }

            return false;
        }

        internal void Draw(Daylight light, DriverView view)
        {
            if (frame == Time.frameCount)
            {
                return;
            }

            frame = Time.frameCount;
            view.SubmitMirrorTrees(this);
            Submit(light.Eye, light.ShadowDistance, light.GroundShadow, true);
        }

        internal void DrawMirror(Camera camera)
        {
            Submit(camera, 0, Vector3.zero, false);
        }

        void Submit(Camera eye, float shadowDistance, Vector3 projection, bool main)
        {
            foreach (var form in forms)
            {
                form.Reset();
            }

            // HDRP's district asset uses a LOD bias of 1 at all quality levels.
            // Mirrors have their own FOV, clip distance and no shadow pass.
            Vector3 position = eye.transform.position;
            float scale = 2 * Mathf.Tan(eye.fieldOfView * Mathf.Deg2Rad * .5f);
            float fine = Planting.Detailed * scale;
            float far = Planting.Distant * scale;

            GeometryUtility.CalculateFrustumPlanes(eye, visible);
            float clip = eye.farClipPlane;
            float shadowReach = projection.magnitude + 1;
            int fineCount = 0;
            int placed = 0;

            for (int i = 0; i < visible.Length; i++)
            {
                reach[i] = Mathf.Max(0, Vector3.Dot(visible[i].normal, projection));
            }

            foreach (var page in pages)
            {
                for (int i = 0; i < page.count; i++)
                {
                    ref readonly Tree tree = ref page.trees[i];
                    float distance = (tree.center - position).sqrMagnitude;
                    float size = tree.size * tree.size;

                    float limit = clip + tree.size;

                    if (distance * far * far > size || distance > limit * limit)
                    {
                        continue;
                    }

                    float radius = shadowDistance + shadowReach * tree.size;
                    bool casts = main && distance <= radius * radius;

                    if (OutsideView(tree, casts))
                    {
                        continue;
                    }

                    bool detailed = distance * fine * fine < size;
                    int group = detailed ? tree.variant : tree.variant + Varieties;

                    forms[group].Place(tree.pose, casts);
                    fineCount += detailed ? 1 : 0;
                    placed++;
                }
            }

            int calls = 0;

            foreach (var form in forms)
            {
                calls += form.Draw(eye);
            }

            if (!main)
            {
                return;
            }

            Calls = calls;
            Detailed = fineCount;
            Submitted = placed;
            SawBothLevels |= Detailed > 0 && Submitted > Detailed;
            PeakSubmitted = Math.Max(PeakSubmitted, Submitted);
            PeakCalls = Math.Max(PeakCalls, Calls);
        }

        public void Dispose()
        {
            foreach (var page in pages)
            {
                page.Release();
            }

            pages.Clear();

            foreach (var form in forms)
            {
                form.Release();
            }
        }
    }
}
