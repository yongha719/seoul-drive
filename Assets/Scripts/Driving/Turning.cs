using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    // Separate turn movements connect measured approach lanes. Distances along both legs
    // remain in metres even as a vehicle passes from one road to the next.
    public sealed class TurnLink
    {
        public readonly TrafficPath from;
        public readonly TrafficPath to;
        public readonly StopGate stop;
        public readonly bool left;
        public readonly float begin;
        public readonly float exit;
        public readonly float length;
        public readonly float cornerSpeed;
        readonly Vector2 a, b, c, d;
        const int Samples = 32;
        readonly float[] distance = new float[Samples + 1];

        public TurnLink(TrafficPath from, TrafficPath to, StopGate gate, float radius)
        {
            this.from = from;
            this.to = to;
            stop = gate;
            left = Vector2.Dot(to.axis, from.right) < 0;
            cornerSpeed = Mathf.Sqrt(radius * 1.88f);
            var corner = from.At(from.Along(gate.node.center));

            for (int i = 0; i < 3; i++)
            {
                corner = to.At(to.Along(corner));
                corner = from.At(from.Along(corner));
            }

            begin = from.Along(corner) - radius;
            exit = to.Along(corner) + radius;
            a = from.At(begin);
            d = to.At(exit);
            b = a + from.Direction(begin) * (.552285f * radius);
            c = d - to.Direction(exit) * (.552285f * radius);

            Vector2 last = a;

            for (int i = 1; i <= Samples; i++)
            {
                Vector2 p = Point(i / (float)Samples);

                distance[i] = distance[i - 1] + (p - last).magnitude;
                last = p;
            }

            length = distance[Samples];
        }

        Vector2 Point(float t)
        {
            float s = 1 - t;

            return s * s * s * a + 3 * s * s * t * b + 3 * s * t * t * c + t * t * t * d;
        }

        public void Sample(float metres, out Vector2 position, out Vector2 direction)
        {
            int i = 1;

            while (i < Samples && distance[i] < metres)
            {
                i++;
            }

            float t = (i - 1 + Mathf.InverseLerp(distance[i - 1], distance[i], metres)) / Samples;
            float s = 1 - t;

            position = Point(t);
            direction = (s * s * (b - a) + 2 * s * t * (c - b) + t * t * (d - c)).normalized;
        }

        public bool Usable(Ground ground)
        {
            if (stop.Distance(a) > -3 || begin < 12 || exit > to.length - 35)
            {
                return false;
            }

            for (int i = 0; i <= Samples; i++)
            {
                Sample(distance[i], out var p, out var dir);

                if (!ground.Fits(p, dir))
                {
                    return false;
                }
            }

            return true;
        }

        public bool CrossingOccupied(Walker p)
        {
            if (!p.Moving)
            {
                return false;
            }

            var diff = p.Position - d;
            float along = Vector2.Dot(diff, to.axis);
            float side = Vector2.Dot(diff, to.right);
            float approach = Vector2.Dot(p.Forward, to.right);

            return along > -6 && along < 17 && (Mathf.Abs(side) < 4 || Mathf.Abs(side + approach * 5) < 5);
        }
    }

    public sealed partial class TrafficCar
    {
        public TurnLink turn;
        public StopGate planned;
        public bool Bending => turn != null && travel >= turn.begin;
        public Vector2 Axis => Bending ? direction : lane.axis;

        public void Advance(float next)
        {
            if (turn == null || next < turn.begin)
            {
                Locate(next);

                return;
            }

            float into = next - turn.begin;

            if (into < turn.length)
            {
                travel = next;
                turn.Sample(into, out pos, out direction);

                return;
            }

            float at = turn.exit + into - turn.length;

            lane = turn.to;
            committed = null;
            planned = null;
            cooldown = 11;
            turn = null;
            indicator = 0;
            Locate(at);
        }
    }

    public sealed partial class Traffic
    {
        public readonly List<TurnLink> Turns = new List<TurnLink>();
        readonly Dictionary<(TrafficPath, StopGate), TurnLink> byApproach =
            new Dictionary<(TrafficPath, StopGate), TurnLink>();

        void CreateTurns()
        {
            // Paths 0–7 run east/west, 8–15 serve the other intersections.
            // Each entry joins the outer lane to the corresponding outbound lane.
            Link(6, 8, 8.5f);
            Link(9, 6, 9);
            Link(7, 9, 9);
            Link(8, 7, 9);
            Link(6, 12, 11.5f);
            Link(12, 7, 11);
            Link(7, 13, 10);
            Link(13, 6, 11.5f);

            for (int i = 0; i < 2; i++)
            {
                int south = 22 + 2 * i;
                int north = south + 1;

                Link(6, south, 10.6f);
                Link(south, 7, 10.6f);
                Link(7, north, 10.6f);
                Link(north, 6, 10.6f);

                // The two large junctions also have a protected turn phase.
                float leftRadius = i == 0 ? 24.5f : 18.5f;

                Link(0, north - 6, leftRadius);
                Link(1, south - 6, leftRadius);

                // The approach to Eonju-ro has a shorter distance from the
                // stop bar to the outside lane than the Seolleung-ro turn.
                Link(26, south, i == 0 ? 8.5f : 10.4f);
                Link(south, 27, 10.4f);
                Link(27, north, 10.4f);
                Link(north, 26, 10.4f);
            }
        }

        void Link(int incoming, int outgoing, float radius)
        {
            TrafficPath from = Paths[incoming];
            TrafficPath to = Paths[outgoing];
            var crossing = to.At(to.Along(from.origin));
            var point = from.At(from.Along(crossing));

            crossing = to.At(to.Along(point));
            point = from.At(from.Along(crossing));

            var gate = from.NextGate(point - from.axis * 63);

            if (gate == null || (gate.node.center - point).sqrMagnitude > 42 * 42)
            {
                return;
            }

            var link = new TurnLink(from, to, gate, radius);

            if (!link.Usable(ground) || link.left && !gate.node.protectedLeft)
            {
                return;
            }

            Turns.Add(link);
            byApproach.Add((from, gate), link);
        }

        void PickTurn(TrafficCar car, StopGate gate)
        {
            if (gate == null || car.assigned || car.kind == BodyKind.Bus || car.destination != null ||
                car.turn != null || car.planned == gate || gate.Distance(car.pos) > 65)
            {
                return;
            }

            car.planned = gate;

            if (!byApproach.TryGetValue((car.lane, gate), out var link))
            {
                return;
            }

            if (link.begin - car.travel < 17 || random.NextDouble() > (link.left ? .27 : .38))
            {
                return;
            }

            car.turn = link;
            car.indicator = link.left ? -1 : 1;
        }

        static bool BlockedByTurn(TrafficCar car, TrafficCar other, StopGate gate)
        {
            var movement = other.turn;

            if (movement == null || movement.stop.node != gate.node ||
                movement.stop.Distance(other.pos) >= other.halfLength)
            {
                return false;
            }

            // Wait behind the stop bar when the previous car is still yielding
            // at the far crosswalk, or an earlier phase is merging into this lane.
            return car.lane == movement.from || car.lane == movement.to ||
                gate.alongX && movement.left;
        }

        void TurnSpeed(TrafficCar car, Vehicle user, ref float speedCap, ref float gap, ref float leader)
        {
            TurnLink turn = car.turn;
            float remaining = turn.begin - car.travel;
            float approach = Mathf.Max(0, remaining - 3.6f);
            float limit = Mathf.Sqrt(turn.cornerSpeed * turn.cornerSpeed + 3.3f * approach);

            speedCap = Mathf.Min(speedCap, limit);

            if (remaining > 57)
            {
                return;
            }

            float available = 95;

            if (Walkers != null)
            {
                foreach (var person in Walkers.Nearby)
                {
                    if (turn.CrossingOccupied(person))
                    {
                        available = Mathf.Max(0, remaining + turn.length * .37f - car.halfLength);

                        break;
                    }
                }
            }

            foreach (var other in Cars)
            {
                if (!other.visible || other == car || other.lane != turn.to)
                {
                    continue;
                }

                float exitGap = other.travel - turn.exit;

                if (exitGap > -other.halfLength - 2 && exitGap < 14)
                {
                    available = Mathf.Min(available, remaining + turn.length + exitGap - car.halfLength - other.halfLength);
                }
                else if (exitGap < 0 && exitGap > -23 && other.speed > .5f)
                {
                    float otherArrival = -exitGap / Mathf.Max(other.speed, 1.25f);
                    float turnArrival = (remaining + turn.length) / Mathf.Max(2, car.speed);

                    if (otherArrival < turnArrival + 1.5f && turnArrival > 1.05f)
                    {
                        available = Mathf.Min(available, remaining + turn.length * .32f);
                    }
                }
            }

            float toUser = turn.to.Along(user.Position);
            float side = (turn.to.At(toUser) - user.Position).magnitude;

            if (side < 2.3f && toUser > turn.exit - 6 && toUser < turn.exit + 16)
            {
                available = Mathf.Min(available, remaining + turn.length + toUser - turn.exit - car.halfLength - Vehicle.HalfLength);
            }

            if (available < gap)
            {
                gap = available;
                leader = 0;
            }
        }
    }
}
