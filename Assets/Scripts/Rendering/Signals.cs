using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed class Signals
    {
        sealed class LightGroup
        {
            public readonly Geometry[] faces = { new Geometry(), new Geometry(), new Geometry(), new Geometry() };
            public readonly MeshRenderer[] lamps = new MeshRenderer[4];
            public readonly Junction node;
            public readonly bool alongX;
            public readonly bool pedestrian;
            int shown = -1;

            public LightGroup(Junction node, bool alongX, bool pedestrian)
            {
                this.node = node;
                this.alongX = alongX;
                this.pedestrian = pedestrian;
            }

            public void Install(Transform root)
            {
                for (int i = 0; i < faces.Length; i++)
                {
                    lamps[i] = faces[i].Finish($"{node.name} {(LightState)i}", root, false);
                    faces[i] = null;
                }
            }

            public void UpdateAt(float time)
            {
                var state = node.State(alongX, time);

                if (pedestrian)
                {
                    float fraction = node.WalkFraction(alongX, time);

                    state = fraction >= 0 && fraction <= 1 ? LightState.Green : LightState.Red;
                }

                if (shown == (int)state)
                {
                    return;
                }

                shown = (int)state;

                for (int i = 0; i < lamps.Length; i++)
                {
                    if (lamps[i])
                    {
                        lamps[i].enabled = i == shown;
                    }
                }
            }
        }

        readonly Ground ground;
        readonly Surfaces mats;
        readonly Junctions network;
        readonly List<LightGroup> groups = new List<LightGroup>();
        readonly Tiles hardware = new Tiles(90);
        readonly List<Vector2> bases = new List<Vector2>();
        readonly Material casing, inactive, red, amber, green;
        readonly HashSet<StopGate> visible = new HashSet<StopGate>();

        public Signals(Ground ground, Junctions network, Surfaces mats)
        {
            this.ground = ground;
            this.network = network;
            this.mats = mats;
            casing = mats.Lit(0x171b1b, .35f);
            inactive = mats.Lit(0x242927, .21f, .15f);
            red = mats.Glow(0xff0902, 2.55f);
            amber = mats.Glow(0xff9000, 2.25f);
            green = mats.Glow(0x00e555, 2.15f);
        }

        LightGroup Group(Junction node, bool alongX, bool pedestrian = false)
        {
            foreach (var set in groups)
            {
                if (set.node == node && set.alongX == alongX && set.pedestrian == pedestrian)
                {
                    return set;
                }
            }

            var group = new LightGroup(node, alongX, pedestrian);

            groups.Add(group);

            return group;
        }

        public void Build(Transform root)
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

                Arm(node, start, end, item.k, item.count, item.back, item.reverse);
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

                Arm(gate.node, basePoint, end, gate.node.protectedLeft && !gate.alongX ? 3 : 2,
                    gate.halfWidth > 5 ? 2 : 1, 0, 0);
                added++;
            }

            Debug.Log($"Seoul Drive forward signals {visible.Count}/{network.Gates.Count}, " +
                $"including {added} additional arms");

            foreach (var item in ground.Road.markers)
            {
                if (item.layer == "arm" && item.k == 7)
                {
                    PedestrianHead(item);
                }
            }

            hardware.Finish("교통 신호기", root);

            foreach (var group in groups)
            {
                group.Install(root);
            }

            UpdateAt(0);
        }

        void Pole(Vector2 point, float height, float radius)
        {
            foreach (var existing in bases)
            {
                if ((point - existing).sqrMagnitude < .48f)
                {
                    return;
                }
            }

            bases.Add(point);
            var g = hardware.At(point);
            Vector3 foot = ground.At(point);
            Vector3 up = Vector3.up;

            g.Tube(mats.post, foot, foot + up * height, radius, 9, radius * .75f);
            g.Tube(mats.charcoal, foot, foot + up * .63f, radius * 1.53f, 8, radius * 1.24f);
            g.Tube(mats.yellow, foot + up * .72f, foot + up * .82f, radius * 1.05f, 8);
        }

        void Arm(Junction node, Vector2 start, Vector2 end, int kind, int number, int back, int reverse)
        {
            var g = hardware.At(start);
            Vector2 span = end - start;
            Vector2 direction = span.normalized;
            Vector2 facing = -Plan.Right(direction);
            float baseY = ground.Height(start) + 5.94f;
            Vector3 p = Plan.InSpace(start, baseY);
            Vector3 q = Plan.InSpace(end, baseY);
            Vector3 up = Vector3.up;
            bool alongX = Mathf.Abs(facing.x) > .7f;
            var group = Group(node, alongX);

            Pole(start, 6.67f, .114f);
            g.Tube(mats.post, p, q, .086f, 8, .055f);
            g.Tube(mats.post, p + up * .56f, Vector3.Lerp(p, q, .49f), .033f, 6, .024f);

            if (span.magnitude > 8)
            {
                g.Tube(mats.charcoal, p + up * .66f, Vector3.Lerp(p, q, .88f), .014f, 5, .012f);
            }

            int heads = Mathf.Clamp(number, 1, span.magnitude >= 8 ? 3 : 2);

            for (int i = 0; i < heads; i++)
            {
                float distance = heads == 1 ? .84f : Mathf.Lerp(.32f, .934f, i / (heads - 1f));
                Vector3 center = Vector3.Lerp(p, q, distance) - up * .39f;

                g.Box(mats.post, center + up * .26f, new Vector3(.085f, .34f, .085f));
                Head(g, group, center, facing, kind == 3, true);

                if ((back == 2 || back == 3) && i < reverse)
                {
                    Head(g, group, center, -facing, back == 3, false);
                }
            }

            foreach (var gate in network.Gates)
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

        void Head(Geometry g, LightGroup set, Vector3 center, Vector2 face, bool four, bool shell)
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
                bool turn = four && i == 2;
                LightState state = i == 0 ? LightState.Red : i == 1 ? LightState.Yellow : LightState.Green;
                Material lamp = i == 0 ? red : i == 1 ? amber : green;

                g.Disk(inactive, p, normal, .16f, 16);
                g.Box(casing, p + Vector3.up * .18f + normal * .092f, new Vector3(.36f, .032f, .205f), rotation);

                p += normal * .012f;

                if (turn)
                {
                    var arrow = set.faces[(int)LightState.Left];

                    arrow.Panel(green, p, right * .26f, Vector3.up * .062f, normal);
                    arrow.Face(green, p - right * .165f, p + Vector3.up * .124f,
                        p - Vector3.up * .124f, normal);
                }
                else
                {
                    set.faces[(int)state].Disk(lamp, p, normal, .159f, 20);
                }

                if (i == 0)
                {
                    set.faces[(int)LightState.Left].Disk(red, p, normal, .159f, 20);
                }
            }
        }

        void PedestrianHead(StreetObject item)
        {
            var node = network.Closest(item.Position);
            float nearest = 9;
            Vector2 face = Vector2.zero;

            if (node == null)
            {
                return;
            }

            foreach (Walk crossing in ground.Road.walks)
            {
                var a = crossing.a.Position;
                var b = crossing.b.Position;
                float first = Vector2.Distance(a, item.Position);
                float second = Vector2.Distance(b, item.Position);
                float distance = Mathf.Min(first, second);

                if (distance < nearest)
                {
                    nearest = distance;
                    face = (first < second ? b - a : a - b).normalized;
                }
            }

            if (face == Vector2.zero)
            {
                return;
            }

            var g = hardware.At(item.Position);
            var normal = Plan.InSpace(face);
            var p = ground.At(item.Position, 2.65f) + normal * .185f;
            var rotation = Quaternion.LookRotation(normal);
            var set = Group(node, Mathf.Abs(face.x) > .7f, true);

            Pole(item.Position, 3.25f, .063f);
            g.Box(casing, p, new Vector3(.39f, .8f, .187f), rotation);

            for (int i = 0; i < 2; i++)
            {
                Vector3 head = p + normal * .103f + Vector3.up * (.188f - i * .376f);
                var body = set.faces[i];
                var side = Vector3.Cross(normal, Vector3.up);
                var color = i == 0 ? red : green;

                body.Disk(color, head + Vector3.up * .098f, normal, .038f, 9);
                body.Panel(color, head, side * .065f, Vector3.up * .113f, normal);

                for (int j = -1; j <= 1; j += 2)
                {
                    body.Beam(color, head - Vector3.up * .035f, head - Vector3.up * .127f
                        + side * (j * (i == 0 ? .022f : .068f)), .022f, .025f);
                }
            }
        }

        public void UpdateAt(float time)
        {
            foreach (var group in groups)
            {
                group.UpdateAt(time);
            }
        }
    }
}
