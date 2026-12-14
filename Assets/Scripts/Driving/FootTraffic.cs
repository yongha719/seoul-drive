using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed class Walker
    {
        public readonly Junction node;
        public readonly int style;
        public readonly bool alongX;
        public Vector2 Position { get; private set; }
        public Vector2 Forward { get; private set; }
        public float Stride { get; private set; }
        public bool Moving { get; private set; }
        readonly Vector2 start;
        readonly Vector2 end;
        readonly float length;
        readonly float delay;
        readonly float duration;
        readonly float circuit;

        public Walker(Junction node, Vector2 from, Vector2 to, int variant)
        {
            this.node = node;
            style = variant;
            alongX = Mathf.Abs(to.x - from.x) > Mathf.Abs(to.y - from.y);
            length = (to - from).magnitude;
            Forward = (to - from).normalized;

            var refuge = Forward * .72f;
            var offset = Plan.Right(Forward) * (.35f + .24f * (variant % 3));
            float available = (alongX ? node.CrossTime : node.ThroughTime) - 2.5f;

            start = from - refuge + offset;
            end = to + refuge + offset;
            circuit = node.Period;
            delay = (variant % 4) * .43f;
            duration = Mathf.Min(available - delay, (length + 1.44f) / (1.26f + .083f * (variant % 5)));
        }

        public void UpdateAt(float time)
        {
            float phase = time + node.offset - (alongX ? node.CrossStart : 0) - 1.5f;
            int cycle = Mathf.FloorToInt(phase / circuit);
            float elapsed = Mathf.Repeat(phase, circuit) - delay;
            float t = Mathf.Clamp01(elapsed / duration);
            bool returning = ((cycle + style) & 1) != 0;
            var direction = (end - start).normalized;

            Position = Vector2.Lerp(start, end, returning ? 1 - t : t);
            Forward = returning ? -direction : direction;
            Moving = elapsed >= 0 && elapsed < duration;
            Stride = t * (length + 1.44f) * 4.46f + style;
        }
    }

    public sealed class FootTraffic
    {
        public readonly List<Walker> Nearby = new List<Walker>();
        readonly List<Walker> people = new List<Walker>();

        public FootTraffic(Ground ground, Junctions junctions)
        {
            int slot = 0;

            foreach (var walk in ground.Road.walks)
            {
                Vector2 a = walk.a.Position;
                Vector2 b = walk.b.Position;
                Vector2 delta = b - a;
                var node = junctions.Closest((a + b) * .5f, 42);

                if (node == null || delta.magnitude < 8 || !node.crossTraffic && Mathf.Abs(delta.x) < 8)
                {
                    continue;
                }

                people.Add(new Walker(node, a, b, slot++));

                if (delta.magnitude > 15 && slot % 4 != 1)
                {
                    people.Add(new Walker(node, b, a, slot + 2));
                    slot += 2;
                }
            }
        }

        public void UpdateAt(float time, Vector2 user, Encounter hazard)
        {
            UpdateAt(time, user, hazard.Kind == Incident.Crossing && hazard.PedestrianVisible);
        }

        public void UpdateAt(float time, Vector2 user, bool specialCrossing)
        {
            Nearby.Clear();

            foreach (var person in people)
            {
                if ((user - person.node.center).sqrMagnitude > 225 * 225)
                {
                    continue;
                }

                if (specialCrossing && Mathf.Abs(person.node.center.y - 2385) < 3)
                {
                    continue;
                }

                person.UpdateAt(time);
                Nearby.Add(person);
            }
        }

        public bool Contact(Vehicle user)
        {
            foreach (var p in Nearby)
            {
                if ((p.Position - user.Position).sqrMagnitude < 10 && Encounter.PedestrianContact(user, p.Position))
                {
                    return true;
                }
            }

            return false;
        }

        public bool InPath(Vector2 nose, Vector2 heading, float distance)
        {
            foreach (var person in Nearby)
            {
                Vector2 diff = person.Position - nose;
                float ahead = Vector2.Dot(diff, heading);
                float side = Mathf.Abs(Vector2.Dot(diff, Plan.Right(heading)));

                if (person.Moving && ahead > 0 && ahead < distance && side < 4)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
