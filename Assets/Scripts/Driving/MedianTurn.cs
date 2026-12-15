using System;
using UnityEngine;

namespace SeoulDrive
{
    [Serializable]
    public sealed class MedianTurn
    {
        public int site;
        public string incoming;
        public string outgoing;
        public float at;
        public float width;
        public float share;
        public string sign;
        public bool walkOnly;
    }

    // A U-turn through a break in the median has its own waiting point
    // and checks every opposing lane, including the receiving queue.
    public sealed partial class TurnLink
    {
        internal readonly MedianTurn reversal;
        internal TurnLink alternate;
        readonly Vector2 centre;
        readonly float returnRadius;

        internal TurnLink(TrafficPath source, TrafficPath target, StopGate gate, MedianTurn plan)
        {
            reversal = plan;
            stop = gate;
            left = true;
            exclusive = true;
            begin = source.Along(source.guide.Origin(plan.at));
            from = new TrafficPath(source, begin - TrafficPath.Widening, -plan.width);
            to = target;
            a = from.At(begin);
            exit = to.Along(a);
            d = to.At(exit);
            centre = (a + d) * .5f;
            returnRadius = Vector2.Dot(a - centre, from.right);
            length = Mathf.PI * returnRadius;
            cornerSpeed = Mathf.Sqrt(returnRadius * 1.42f);

            if (Vector2.Dot(source.axis, target.axis) > -.999f || returnRadius < 5 ||
                !plan.walkOnly || gate.Distance(a) < returnRadius + 12)
            {
                throw new ArgumentException($"Invalid median movement at {plan.site}");
            }

            for (int i = 1; i <= Samples; i++)
            {
                distance[i] = length * i / Samples;
            }
        }

        void SampleReturn(float metres, out Vector2 position, out Vector2 heading)
        {
            float angle = Mathf.Clamp01(metres / length) * Mathf.PI;
            float s = Mathf.Sin(angle);
            float c = Mathf.Cos(angle);

            position = centre + (from.right * c + from.axis * s) * returnRadius;
            heading = from.axis * c - from.right * s;
        }

        internal bool ClearPhase(float time, float approachSeconds)
        {
            var phase = stop.node.WalkAt(stop.IncomingZebra, time);
            float needed = 4.4f + length / cornerSpeed + approachSeconds;

            return phase.Active && phase.elapsed > .8f &&
                phase.current.Length - phase.elapsed > needed;
        }

        internal bool OccupiesReturn(
            Vector2 position, Vector2 heading,
            float halfLength, float halfWidth, float speed)
        {
            var delta = position - a;
            float across = -Vector2.Dot(delta, from.right);
            float along = Vector2.Dot(delta, from.axis);
            float overlap = Mathf.Abs(Vector2.Dot(heading, from.axis));
            float diagonal = Mathf.Abs(Vector2.Dot(heading, from.right));
            float width = halfWidth * overlap + halfLength * diagonal;
            float extent = halfLength * overlap + halfWidth * diagonal;

            // Traffic behind the median and the parallel protected queue
            // must remain free to advance while a car waits in this pocket.
            if (across + width < -.6f || across - width > 2 * returnRadius + 1.74f)
            {
                return false;
            }

            bool receiving = across + width > 2 * returnRadius - 1.55f;
            float beyond = receiving ? 13 : 3.3f;
            float towards = -speed * Vector2.Dot(heading, from.axis);

            return along > -beyond - extent &&
                along < returnRadius + extent + 3.5f + Mathf.Max(0, towards) * 8.6f;
        }
    }

    public sealed partial class TrafficCar
    {
        internal void PlanApproach(TurnLink link)
        {
            var alternate = link.alternate;

            if (alternate != null && kind != BodyKind.Bus && travel < alternate.from.taper - 3 &&
                decisions.Turn() < alternate.reversal.share)
            {
                lane = alternate.from;
                link = alternate;
            }

            PlanTurn(link);
        }
    }

    public sealed partial class Traffic
    {
        void ConnectMedianTurns()
        {
            foreach (var plan in ground.Guides.reversals)
            {
                var source = Lane(plan.incoming);
                var target = Lane(plan.outgoing);
                var gate = source.StopAt(plan.site);
                var protectedTurn = source.turns[gate];
                var link = new TurnLink(source, target, gate, plan);

                if (!protectedTurn.left || !protectedTurn.exclusive ||
                    ground.Layout == null && !link.Usable(ground))
                {
                    throw new InvalidOperationException($"Check the median opening at {plan.site}");
                }

                protectedTurn.alternate = link;
                link.from.approachOnly = link;
                MedianTurns.Add(link);
            }
        }

        bool ReturnIsClear(TrafficCar car, Vehicle driver, float time)
        {
            var turn = car.turn;
            float approach = Mathf.Max(0, turn.begin - car.travel - 3) / Mathf.Max(car.speed, 2);

            if (!turn.ClearPhase(time, approach))
            {
                return false;
            }

            if (!openApproach && turn.OccupiesReturn(
                driver.Position, driver.Forward, Vehicle.HalfLength,
                Vehicle.Width * .5f, driver.Speed))
            {
                return false;
            }

            foreach (var other in car.neighbors)
            {
                if (other == car || !other.visible)
                {
                    continue;
                }

                if (turn.OccupiesReturn(
                    other.pos, other.direction, other.halfLength, other.halfWidth, other.speed))
                {
                    return false;
                }
            }

            return true;
        }

        void PlanReturn(
            TrafficCar car, Vehicle driver, float time,
            ref float limit, ref float signalRoom, ref float gap, ref float leader)
        {
            var turn = car.turn;
            float approach = turn.begin - car.travel;
            float room = Mathf.Max(0, approach - 3.8f);
            float cap = Mathf.Sqrt(turn.cornerSpeed * turn.cornerSpeed + 3.15f * room);

            limit = Mathf.Min(limit, cap);

            if (car.Bending || approach > 96)
            {
                return;
            }

            float before = approach - car.halfLength;
            float braking = .23f * car.speed + car.speed * car.speed / 7.8f;

            if (before < braking && car.speed > 1 || ReturnIsClear(car, driver, time))
            {
                car.yieldAt = null;

                return;
            }

            signalRoom = before;
            car.yieldAt = turn.stop;
            gap = Mathf.Min(gap, before);
            leader = 0;
        }
    }
}
