using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    // Bake fixed hardware into scenery. Only the editor reads the raw arm survey.
    internal sealed class Signals
    {
        readonly Ground ground;
        readonly Surfaces mats;
        readonly Junctions network;
        readonly Action<LampStamp> emit;
        readonly Tiles hardware = new Tiles(90);
        readonly FacilityIndex<Vector2> bases = new FacilityIndex<Vector2>(8);
        readonly Material casing, inactive;
        readonly HashSet<StopGate> visible = new HashSet<StopGate>();

        internal Signals(Ground ground, Junctions network, Surfaces mats, Action<LampStamp> emit)
        {
            this.ground = ground;
            this.network = network;
            this.mats = mats;
            casing = mats.Lit(0x171b1b, .35f);
            inactive = mats.Lit(0x242927, .21f, .15f);
            this.emit = emit;
        }

        internal void Build(Transform root, Streetscape survey, KerbPlan kerbs, IScenerySink output = null)
        {
            foreach (var item in ground.Road.markers)
            {
                if (item.layer != "arm" || item.k == 7)
                {
                    continue;
                }

                var node = network.Closest(item.Position, 61);

                if (node == null)
                {
                    continue;
                }

                var start = item.Position;
                var end = item.p[item.p.Length - 1].Position;
                float length = Vector2.Distance(start, end);

                if (length < 2.5f || length > 23)
                {
                    continue;
                }

                Arm(node, start, end, kerbs.Support(item), item.k, item.count, item.back, item.reverse);
            }

            // Keep a head in view for a driver waiting at the line when the survey
            // only contains a pole directly overhead or on the side street.
            int added = 0;

            foreach (var gate in network.Gates)
            {
                if (visible.Contains(gate))
                {
                    continue;
                }

                float crossing = Vector2.Dot(gate.node.center - gate.point, gate.forward);
                float beyond = Mathf.Clamp(crossing + (gate.node.full ? 18 : 8), 14, 59);
                var center = gate.point + gate.forward * beyond;
                var basePoint = center + gate.right * (gate.halfWidth + 1.3f);

                for (int step = 0; step < 17 && ground.Paved(basePoint); step++)
                {
                    basePoint += gate.right * .68f;

                    if (step % 2 == 0)
                    {
                        basePoint += gate.forward * 1.1f;
                    }
                }

                var end = basePoint - gate.right * Mathf.Min(20, gate.Offset(basePoint) + gate.halfWidth * .5f);

                var footing = kerbs.FitSupport(basePoint, gate.right, .75f);

                Arm(gate.node, basePoint, end, footing, gate.HasArrow ? 3 : 2,
                    gate.halfWidth > 5 ? 2 : 1, 0, 0);
                added++;
            }

            Debug.Log($"Seoul Drive forward signals {visible.Count}/{network.Gates.Count}, " +
                $"including {added} additional arms");

            foreach (var item in ground.Road.markers)
            {
                if (item.layer == "arm" && item.k == 7)
                {
                    PedestrianHead(item.Position, kerbs.Support(item));
                }
            }

            int extras = 0;

            for (int i = 0; i < survey.walkSignals.Length; i++)
            {
                if (PedestrianHead(survey.walkSignals[i].Position, kerbs.walkSupports[i]))
                {
                    extras++;
                }
            }

            Debug.Log($"Seoul Drive walk signals from the supplementary survey {extras}");

            if (visible.Count != network.Gates.Count)
            {
                throw new InvalidOperationException("교차로 정지선 앞에 보이는 신호기가 없습니다.");
            }

            hardware.Finish("교통 신호기", root, output: output, kind: SceneryKind.Roadside);
        }

        Vector2 Pole(Vector2 point, float height, float radius)
        {
            foreach (var existing in bases.At(point))
            {
                if ((point - existing).sqrMagnitude < .48f)
                {
                    return existing;
                }
            }

            bases.Add(point, point, point, .7f);
            var g = hardware.At(point);
            Vector3 foot = ground.At(point);
            Vector3 up = Vector3.up;

            g.Tube(mats.post, foot, foot + up * height, radius, 9, radius * .75f);
            g.Tube(mats.charcoal, foot, foot + up * .63f, radius * 1.53f, 8, radius * 1.24f);
            g.Tube(mats.yellow, foot + up * .72f, foot + up * .82f, radius * 1.05f, 8);

            return point;
        }

        void Arm(
            Junction node, Vector2 start, Vector2 end, Vector2 footing,
            int kind, int number, int back, int reverse)
        {
            var g = hardware.At(start);
            Vector2 span = end - start;
            Vector2 direction = span.normalized;
            Vector2 facing = -Plan.Right(direction);
            float baseY = Mathf.Max(ground.Height(start), ground.Height(end)) + 5.94f;
            Vector3 p = Plan.InSpace(start, baseY);
            Vector3 q = Plan.InSpace(end, baseY);
            Vector3 up = Vector3.up;
            int index = SignalProgram.Approach(-facing);
            bool alongX = index >= 2;
            bool hasRear = reverse > 0 && (back == 2 || back == 3);
            bool arrow = node.HasTurnLens(index);
            bool rearArrow = hasRear && node.HasTurnLens(index ^ 1);
            bool four = kind == 3 || arrow || rearArrow || back == 3;

            int heads = Mathf.Clamp(number, 1, span.magnitude >= 8 ? 3 : 2);
            float first = heads == 1 ? .84f : .32f;
            float last = heads == 1 ? .84f : .934f;
            Vector2 support = Pole(footing, 6.67f, .114f);
            float y = ground.Height(support) + 5.94f;
            Vector3 top = Plan.InSpace(support, y);
            bool reversed = Vector2.Dot(support - start, direction) > span.magnitude * .5f;
            Vector3 joint = Vector3.Lerp(p, q, reversed ? last : first);
            Vector3 endOfBar = reversed
                ? Vector3.Lerp(p, q, first) - Plan.InSpace(direction) * .64f
                : q;

            // Moving the footing must not move the signal above the lane.
            // Join the cantilever to the nearest hanger, then run the main
            // beam through every hanger on the surveyed axis.
            float reach = Vector3.Distance(top, joint);
            float bar = Vector3.Distance(joint, endOfBar);

            if (reach > .04f)
            {
                g.Tube(mats.post, top, joint, .098f, 9, .079f);
            }

            if (bar > .04f)
            {
                g.Tube(mats.post, joint, endOfBar, .08f, 8, .055f);
            }

            var brace = reach > bar ? Vector3.Lerp(top, joint, .58f) : Vector3.Lerp(joint, endOfBar, .35f);

            g.Tube(mats.post, top + up * .56f, brace, .033f, 6, .024f);

            if (reach + bar > 8)
            {
                g.Tube(mats.charcoal, top + up * .66f, Vector3.Lerp(joint, endOfBar, .88f), .014f, 5, .012f);
            }

            for (int i = 0; i < heads; i++)
            {
                float distance = heads == 1 ? .84f : Mathf.Lerp(.32f, .934f, i / (heads - 1f));
                Vector3 center = Vector3.Lerp(p, q, distance) - up * .39f;

                g.Box(mats.post, center + up * .26f, new Vector3(.085f, .34f, .085f));
                Head(g, node, index, center, facing, four, true);

                if (hasRear && i < reverse)
                {
                    Head(g, node, index ^ 1, center, -facing, four, false);
                }
            }

            foreach (var gate in node.Gates)
            {
                if (gate.node != node || gate.alongX != alongX)
                {
                    continue;
                }

                bool front = Vector2.Dot(gate.forward, facing) < -.78f;

                bool rear = reverse > 0 && (back == 2 || back == 3);
                Vector2 target = Vector2.Lerp(start, end, .82f);
                bool onApproach = Mathf.Abs(gate.Offset(target)) < gate.halfWidth + 3.4f;

                if ((front || rear) && gate.Distance(target) < -11.5f && onApproach)
                {
                    visible.Add(gate);
                }
            }
        }

        void Head(
            Geometry g, Junction node, int approach, Vector3 center,
            Vector2 face, bool four, bool shell)
        {
            var normal = Plan.InSpace(face);
            var rotation = Quaternion.LookRotation(normal);
            var right = Vector3.Cross(normal, Vector3.up);
            int lamps = four ? 4 : 3;
            float span = lamps * .41f + .09f;

            if (shell)
            {
                g.Box(casing, center, new Vector3(span, .49f, .24f), rotation);
            }

            for (int i = 0; i < lamps; i++)
            {
                Vector3 p = center + right * ((i - (lamps - 1) * .5f) * .41f) + normal * .122f;

                g.Disk(inactive, p, normal, .16f, 16);
                g.Box(casing, p + Vector3.up * .18f + normal * .092f, new Vector3(.36f, .032f, .205f), rotation);
            }

            emit(new LampStamp(node, approach, center + normal * .134f, normal, lamps));
        }

        bool PedestrianHead(Vector2 point, Vector2 footing)
        {
            if ((footing - point).sqrMagnitude > 6.5f * 6.5f)
            {
                return false;
            }

            float nearest = 9;
            Vector2 face = Vector2.zero;
            Walk zebra = null;

            foreach (Walk crossing in network.Crossings.At(point))
            {
                var a = crossing.a.Position;
                var b = crossing.b.Position;
                float first = Vector2.Distance(a, point);
                float second = Vector2.Distance(b, point);
                float distance = Mathf.Min(first, second);

                if (distance < nearest)
                {
                    nearest = distance;
                    zebra = crossing;
                    face = (first < second ? b - a : a - b).normalized;
                }
            }

            if (zebra == null || face == Vector2.zero)
            {
                return false;
            }

            var aEnd = zebra.a.Position;
            var bEnd = zebra.b.Position;
            var node = network.Closest((aEnd + bEnd) * .5f, 42);

            if (node == null)
            {
                return false;
            }

            int index = node.Crossing(aEnd, bEnd);

            if (node.Approach(index).walk.Length == 0)
            {
                return false;
            }

            point = Pole(footing, 3.25f, .063f);

            var g = hardware.At(point);
            var normal = Plan.InSpace(face);
            var p = ground.At(point, 2.65f) + normal * .185f;
            var rotation = Quaternion.LookRotation(normal);

            g.Box(casing, p, new Vector3(.39f, .8f, .187f), rotation);

            emit(new LampStamp(node, index, p + normal * .103f, normal, 2));

            return true;
        }
    }
}
