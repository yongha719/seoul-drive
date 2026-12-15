using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed class Walker
    {
        const float Ramp = .62f;
        public readonly Junction node;
        public readonly int style;
        public readonly bool alongX;
        public Vector2 Position { get; private set; }
        public Vector2 Forward { get; private set; }
        float swivel;

        // The next intended crossing and the way the body is facing
        // are separate while the pedestrian is waiting at the kerb.
        public Vector2 Facing
        {
            get
            {
                if (swivel <= 0)
                {
                    return Forward;
                }

                float direction = (style & 1) == 0 ? 1 : -1;
                float angle = Mathf.PI * swivel;

                return Forward * Mathf.Cos(angle) + Plan.Right(Forward) * (direction * Mathf.Sin(angle));
            }
        }

        public float Stride { get; private set; }
        public bool Moving { get; private set; }
        internal readonly Walk zebra;
        internal float StartsIn { get; private set; }

        readonly int crossing;
        readonly int side;
        readonly Vector2 start;
        readonly Vector2 end;
        readonly Vector2 axis;
        readonly float length;
        readonly float pace;
        float lastUpdate = float.NaN;
        float duration;
        float elapsed;

        internal Walker(Junction node, Walk zebra, int crossingNumber, int rank, int count)
        {
            this.node = node;
            this.zebra = zebra;
            style = crossingNumber * 7 + rank;
            side = crossingNumber + rank;

            var refuge = zebra.waiting;
            var from = zebra.a.Position;
            var to = zebra.b.Position;

            crossing = node.Crossing(from, to);
            alongX = Mathf.Abs(to.x - from.x) > Mathf.Abs(to.y - from.y);
            axis = (refuge.b.Position - refuge.a.Position).normalized;

            // The baker reserves these same parallel tracks at both kerbs.
            int hand = (side & 1) == 0 ? 1 : -1;
            float lateral = count == 1 ? 0 : hand * (.425f + .85f * (rank / 2));
            var offset = Plan.Right(axis) * (lateral + refuge.shift);

            start = refuge.a.Position + offset;
            end = refuge.b.Position + offset;
            length = (end - start).magnitude;
            pace = 1.19f + .044f * (style * 31 % 11);
        }

        float Delay(SignalWindow window, int wave)
        {
            int slot = (style * 17 + wave * 19) & 63;
            float delay = .17f + slot * .041f;

            float midpoint = zebra.waiting.midpoint;

            if (midpoint > 0)
            {
                float centreTravel = .5f * (length / pace + Ramp);

                delay = midpoint - centreTravel + .32f * delay;
            }

            return Mathf.Clamp(delay, .12f, window.green * .77f);
        }

        float Duration(SignalWindow window, float delay)
        {
            return Mathf.Min(window.Length - delay - .1f, length / pace + Ramp);
        }

        static float Progress(float age, float total)
        {
            if (age <= 0)
            {
                return 0;
            }

            if (age >= total)
            {
                return 1;
            }

            // Integrate the first and last steps instead of snapping to full speed.
            float edge = Mathf.Min(age, total - age);
            float metres = edge < Ramp ? .5f * edge * edge / Ramp : edge - .5f * Ramp;
            float fraction = metres / (total - Ramp);

            return age < total * .5f ? fraction : 1 - fraction;
        }

        internal Vector2 Forecast(float seconds)
        {
            if (seconds <= StartsIn)
            {
                return Position;
            }

            float future = Progress(elapsed + seconds, duration);

            return Forward == axis
                ? Vector2.Lerp(start, end, future)
                : Vector2.Lerp(end, start, future);
        }

        public void UpdateAt(float time)
        {
            if (lastUpdate == time)
            {
                return;
            }

            lastUpdate = time;

            var phase = node.WalkAt(crossing, time);
            bool returning = ((phase.sequence + side) & 1) != 0;
            float delay = Delay(phase.current, phase.sequence);

            elapsed = phase.elapsed - delay;
            duration = Duration(phase.current, delay);

            swivel = 0;

            if (elapsed >= duration)
            {
                float sinceArrival = elapsed - duration;
                float turnTime = 1.03f + .064f * (style % 6);
                float turn = Mathf.Clamp01((sinceArrival - .16f) / turnTime);

                swivel = 1 - turn * turn * (3 - 2 * turn);
                returning = !returning;
                delay = Delay(phase.next, phase.sequence + 1);
                elapsed = -phase.nextIn - delay;
                duration = Duration(phase.next, delay);
            }

            float progress = Progress(elapsed, duration);

            Position = Vector2.Lerp(start, end, returning ? 1 - progress : progress);
            Forward = returning ? -axis : axis;
            Moving = elapsed >= 0;
            StartsIn = Mathf.Max(0, -elapsed);
            Stride = progress * length * 4.46f + style % 35;
        }
    }

    public sealed class FootTraffic
    {
        public readonly List<Walker> Nearby = new List<Walker>();
        readonly Ground ground;
        readonly Junctions network;
        FacilityIndex<Walker> people;
        FacilityIndex<Walker> crossings;
        int activeHour;
        readonly List<Walker> duringExercise = new List<Walker>();
        const float Visible = 225;
        float clock;
        bool special;

        bool Omitted(Walker person)
        {
            return special && Mathf.Abs(person.node.center.y - 2385) < 3;
        }

        // Rendering uses a circle around the viewer. Each driver queries the
        // approaches to its own crossing, even if no player can see that road.
        internal List<Walker> At(Vector2 point)
        {
            var local = crossings.At(point);

            if (special)
            {
                duringExercise.Clear();
            }

            foreach (var person in local)
            {
                person.UpdateAt(clock);

                if (special && !Omitted(person))
                {
                    duringExercise.Add(person);
                }
            }

            return special ? duringExercise : local;
        }

        public FootTraffic(Ground ground, Junctions junctions)
        {
            this.ground = ground;
            network = junctions;
            IndexCrossings();
        }

        void IndexCrossings()
        {
            activeHour = network.All[0].Hour;
            people = new FacilityIndex<Walker>(165);
            crossings = new FacilityIndex<Walker>(48);

            foreach (var walk in ground.Road.walks)
            {
                Vector2 a = walk.a.Position;
                Vector2 b = walk.b.Position;
                Vector2 delta = b - a;
                var node = network.Closest((a + b) * .5f, 42);

                if (node == null || walk.waiting == null || delta.magnitude < 8 ||
                    node.Approach(node.Crossing(a, b)).walk.Length == 0)
                {
                    continue;
                }

                int count = walk.waiting.PeopleAt(activeHour);

                for (int rank = 0; rank < count; rank++)
                {
                    var person = new Walker(node, walk, walk.waiting.sequence, rank, count);

                    people.Add(person, node.center, node.center, Visible);
                    crossings.Add(person, a, b, 49);
                }
            }
        }

        public void UpdateAt(float time, Vector2 user, Encounter hazard)
        {
            UpdateAt(time, user, hazard.Kind == Incident.Crossing && hazard.PedestrianVisible);
        }

        public void UpdateAt(float time, Vector2 user, bool specialCrossing)
        {
            if (network.All[0].Hour != activeHour)
            {
                IndexCrossings();
            }

            clock = time;
            special = specialCrossing;
            Nearby.Clear();

            foreach (var person in people.At(user))
            {
                if ((user - person.node.center).sqrMagnitude > Visible * Visible)
                {
                    continue;
                }

                if (Omitted(person))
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
            foreach (var person in At(nose))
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
