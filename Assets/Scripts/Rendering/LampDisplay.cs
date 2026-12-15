using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace SeoulDrive
{
    // One record for a whole housing. No scene object per physical bulb.
    [StructLayout(LayoutKind.Sequential)]
    internal struct LampStamp
    {
        internal Vector3 center;
        internal Vector2 normal;
        internal int site;
        internal int approach;
        internal int lenses;

        internal LampStamp(Junction node, int arm, Vector3 at, Vector3 face, int count)
        {
            center = at;
            normal = face.Xz();
            site = node.Site;
            approach = arm;
            lenses = count;
        }

        internal void Validate(Junction node)
        {
            if (node == null || node.Site != site || (uint)approach > 3 ||
                lenses < 2 || lenses > 4 || !(Mathf.Abs(normal.sqrMagnitude - 1) < .001f) ||
                !(Mathf.Abs(center.y) < 5000) || !((center.Xz() - node.center).sqrMagnitude < 120 * 120))
            {
                throw new InvalidDataException($"잘못된 신호기 위치 또는 교차로 번호 {site}");
            }

            if (lenses == 3 && node.HasTurnLens(approach))
            {
                throw new InvalidDataException($"좌회전 표시등 누락 {site}/{approach}");
            }
        }
    }

    internal sealed class LampDisplay
    {
        // Reuse the same six meshes for every junction and all driver cameras.
        static InstancedShape Lens(string label, Material color, Geometry shape)
        {
            return new InstancedShape(label, shape, 0, false, color);
        }

        internal readonly struct Head
        {
            readonly Junction node;
            readonly LampStamp stamp;
            readonly Quaternion rotation;
            readonly Vector3 right;

            internal Head(Junction node, LampStamp stamp)
            {
                stamp.Validate(node);
                this.node = node;
                this.stamp = stamp;

                Vector3 normal = Plan.InSpace(stamp.normal);

                rotation = Quaternion.LookRotation(normal);
                right = Vector3.Cross(normal, Vector3.up);
            }

            internal void Activate(LampDisplay display, float time)
            {
                var center = stamp.center;

                if (stamp.lenses == 2)
                {
                    var pedestrian = LampPhase.Pedestrian(node, stamp.approach, time);

                    if (pedestrian.Stop)
                    {
                        display.standing.Place(center + Vector3.up * .188f, rotation);
                    }
                    else if (pedestrian.Go)
                    {
                        display.walking.Place(center - Vector3.up * .188f, rotation);
                    }

                    return;
                }

                var phase = LampPhase.Vehicle(node, stamp.approach, time);
                var first = center - right * ((stamp.lenses - 1) * .205f);

                if (phase.Stop)
                {
                    display.red.Place(first, rotation);
                }

                if (phase.Amber)
                {
                    display.amber.Place(first + right * .41f, rotation);
                }

                if (phase.Arrow)
                {
                    display.arrow.Place(first + right * .82f, rotation);
                }

                if (phase.Go)
                {
                    display.green.Place(center + (center - first), rotation);
                }
            }
        }

        readonly Dictionary<int, Junction> controllers = new Dictionary<int, Junction>();
        readonly List<Head[]> pages = new List<Head[]>();
        readonly InstancedShape red, amber, green, arrow, standing, walking;
        readonly InstancedShape[] prototypes;
        int tick = -1;
        int hour = -1;
        int frame = -1;
        bool changed;

        internal int Resident { get; private set; }
        internal int Loaded { get; private set; }
        internal int Released { get; private set; }
        internal int Peak { get; private set; }
        internal int Bright { get; private set; }
        internal int PeakBatches { get; private set; }

        internal LampDisplay(Junctions network, Surfaces mats)
        {
            foreach (var node in network.All)
            {
                controllers.Add(node.Site, node);
            }

            var stop = mats.Glow(0xff0902, 2.55f);
            var caution = mats.Glow(0xff9000, 2.25f);
            var go = mats.Glow(0x00e555, 2.15f);
            var normal = Vector3.forward;
            var right = Vector3.left;
            var center = Vector3.zero;
            var circle = new Geometry();
            var turn = new Geometry();

            circle.Disk(stop, center, normal, .159f, 24);
            turn.Panel(go, center, right * .26f, Vector3.up * .062f, normal);
            turn.Face(go, -right * .165f, Vector3.up * .124f, Vector3.down * .124f, normal);

            red = Lens("정지", stop, circle);
            amber = Lens("황색", caution, circle);
            green = Lens("직진", go, circle);
            arrow = Lens("좌회전", go, turn);
            standing = Lens("보행 정지", stop, Walker(stop, false));
            walking = Lens("보행 진행", go, Walker(go, true));
            prototypes = new[] { red, amber, green, arrow, standing, walking };
        }

        static Geometry Walker(Material color, bool moving)
        {
            var body = new Geometry();
            var normal = Vector3.forward;

            body.Disk(color, Vector3.up * .098f, normal, .033f, 12);
            body.Panel(color, Vector3.zero, Vector3.right * .061f, Vector3.up * .111f, normal);

            for (int side = -1; side <= 1; side += 2)
            {
                var knee = new Vector3(side * (moving ? .04f : .018f), -.08f, 0);
                var foot = new Vector3(side * (moving ? .067f : .018f), -.138f, 0);
                var arm = new Vector3(side * .032f, .045f, 0);
                var wrist = new Vector3(side * (moving ? .089f : .046f), -.031f, 0);

                body.Beam(color, Vector3.down * .037f, knee, .024f, .021f);
                body.Beam(color, knee, foot, .024f, .021f);
                body.Beam(color, arm, wrist, .019f, .019f);
            }

            return body;
        }

        internal Head[] Attach(ReadOnlySpan<LampStamp> stamps)
        {
            var result = new Head[stamps.Length];

            for (int i = 0; i < result.Length; i++)
            {
                LampStamp stamp = stamps[i];

                controllers.TryGetValue(stamp.site, out var controller);
                result[i] = new Head(controller, stamp);
            }

            pages.Add(result);
            Loaded += result.Length;
            Resident += result.Length;
            Peak = Math.Max(Peak, Resident);
            changed = true;

            return result;
        }

        internal void Retire(Head[] page)
        {
            if (!pages.Remove(page))
            {
                throw new InvalidOperationException("이미 회수된 신호기 구역입니다.");
            }

            Released += page.Length;
            Resident -= page.Length;
            changed = true;
        }

        internal void UpdateAt(float time, TrafficDensity density)
        {
            int second = LampPhase.Tick(time);
            int current = Commute.Hour(density);

            if (changed || second != tick || current != hour)
            {
                changed = false;
                hour = current;
                tick = second;
                Bright = 0;

                foreach (var batch in prototypes)
                {
                    batch.Reset();
                }

                foreach (var page in pages)
                {
                    foreach (var head in page)
                    {
                        head.Activate(this, time);
                    }
                }

                foreach (var batch in prototypes)
                {
                    Bright += batch.Count;
                }
            }

            Draw();
        }

        // Submit before the first mirror or driver camera. A check may render
        // the same snapshot several times without advancing simulation time.
        internal void Draw()
        {
            if (frame == Time.frameCount)
            {
                return;
            }

            frame = Time.frameCount;
            int calls = 0;

            foreach (var batch in prototypes)
            {
                calls += batch.Draw();
            }

            PeakBatches = Math.Max(PeakBatches, calls);
        }

        internal void Release()
        {
            foreach (var batch in prototypes)
            {
                batch.Release();
            }
        }
    }
}
