using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    // Parallel lanes share a longitudinal station. At widened approaches the
    // left lane turns off, and four through streams continue from lanes 2–5.
    // Give each stream its own approach and a single receiving lane.
    internal sealed class ThroughLane
    {
        internal readonly TrafficPath from;
        internal readonly TrafficPath to;
        internal readonly StopGate gate;
        internal readonly float open;
        internal readonly float begin;
        internal readonly float exit;
        internal ThroughLane outside;

        internal ThroughLane(TrafficPath from, TrafficPath to, StopGate gate, float open)
        {
            this.from = from;
            this.to = to;
            this.gate = gate;
            this.open = open;
            begin = from.Along(gate.point) + 2;
            exit = from.Along(gate.node.center) + 13;

            from.links ??= new List<ThroughLane>(2);
            from.links.Add(this);
        }

        internal static float Blend(float t)
        {
            return t * t * (3 - 2 * t);
        }

        internal Vector2 At(float station)
        {
            float t = Mathf.InverseLerp(begin, exit, station);

            return Vector2.Lerp(from.At(station), to.At(station), Blend(t));
        }

        internal Vector2 Direction(float station)
        {
            return (At(station + 1.5f) - At(station - 1.5f)).normalized;
        }
    }

    public sealed partial class TrafficPath
    {
        internal List<ThroughLane> links;
        internal readonly TrafficPath inner;
        internal readonly float taper;
        internal const float Widening = 36;
        readonly float lateralStep;

        // A branch shares the parent guide and stop array. It has no source
        // population, no separate spawn and no storage for the rest of the road.
        internal TrafficPath(TrafficPath parent, float open, float width)
        {
            inner = parent;
            axis = parent.axis;
            right = parent.right;
            origin = parent.origin;
            length = parent.length;
            limit = parent.limit;
            stops = parent.stops;
            main = parent.main;
            busLane = parent.busLane;
            guide = parent.guide;
            mainIndex = parent.mainIndex;
            name = parent.name;
            entryOffset = parent.entryOffset;
            taper = open;
            lateralStep = width;
        }

        // The new strip is still part of the original lane until the tail of
        // the leading car has moved away. Include partially completed merges.
        internal bool OccupiedBy(TrafficCar other)
        {
            if (other.lane == this || other.destination == this)
            {
                return true;
            }

            if (inner != null && (other.lane == inner || other.destination == inner))
            {
                return other.travel - other.halfLength < taper + Widening * .68f;
            }

            return other.lane.inner == this &&
                other.travel - other.halfLength < other.lane.taper + Widening * .68f;
        }

        internal Vector2 BranchPoint(float station)
        {
            float t = Mathf.Clamp01((station - taper) / Widening);

            return inner.At(station) + right * (lateralStep * ThroughLane.Blend(t));
        }

        internal ThroughLane AtGate(StopGate gate)
        {
            if (links != null)
            {
                foreach (var link in links)
                {
                    if (link.gate == gate)
                    {
                        return link;
                    }
                }
            }

            return null;
        }

        internal ThroughLane Approach(float station)
        {
            if (links != null)
            {
                foreach (var lane in links)
                {
                    if (station >= lane.open - 13 && station < lane.exit)
                    {
                        return lane;
                    }
                }
            }

            return null;
        }
    }

    public sealed partial class TrafficCar
    {
        internal ThroughLane through;
        internal TrafficPath preferred;
        internal float preferenceEnd;

        internal bool AheadOn(TrafficPath path, float at)
        {
            return (through == null || at < through.exit ? lane : through.to) == path;
        }

        internal void ContinueAcross(float station)
        {
            if (through == null || station < through.begin || turn != null)
            {
                return;
            }

            if (station >= through.exit)
            {
                lane = through.to;
                preferred = through.from.inner == null ? through.from : null;
                preferenceEnd = station + 185 + 150 * patience;
                through = null;
                planned = null;
                indicator = 0;
                cooldown = Mathf.Max(cooldown, 4);
                pos = lane.At(station);
                direction = lane.Direction(station);

                return;
            }

            pos = through.At(station);
            direction = through.Direction(station);
        }
    }

    internal readonly struct LaneGuidance
    {
        internal readonly int Incoming;
        internal readonly int Outgoing;
        internal readonly bool UTurnOnly;
        internal bool LeftOnly => Incoming == 1 && Outgoing == 0 && !UTurnOnly;
        internal bool RightOnly => Incoming > 1 && Outgoing == 0;

        internal LaneGuidance(int incoming, int outgoing, bool uTurnOnly = false)
        {
            Incoming = incoming;
            Outgoing = outgoing;
            UTurnOnly = uTurnOnly;
        }
    }

    public sealed partial class Traffic
    {
        internal LaneGuidance ApproachLane(Vector2 position, StopGate gate)
        {
            if (gate == null || gate.approach > 1 || gate.Distance(position) > 190)
            {
                return default;
            }

            var inside = mainLanes[gate.approach];
            float station = inside.Along(position);
            float nearest = 2.25f;
            var guidance = default(LaneGuidance);

            if (inside.turns.TryGetValue(gate, out var turn) && turn.exclusive)
            {
                var reversal = turn.alternate;

                if (reversal != null && station > reversal.from.taper + .56f * TrafficPath.Widening &&
                    station <= reversal.begin + 4 && Mathf.Abs(reversal.from.At(station).x - position.x) < 1.45f)
                {
                    return new LaneGuidance(1, 0, uTurnOnly: true);
                }

                float distance = Mathf.Abs(inside.At(station).x - position.x);

                if (distance < nearest)
                {
                    nearest = distance;
                    guidance = new LaneGuidance(1, 0);
                }
            }

            for (int i = 1; i <= 4; i++)
            {
                var path = mainLanes[2 * Mathf.Min(i, 3) + gate.approach];
                var movement = path.AtGate(gate);

                if (i == 4)
                {
                    movement = movement?.outside;

                    if (movement != null && station < movement.open + TrafficPath.Widening * .6f)
                    {
                        continue;
                    }
                }

                if (movement == null)
                {
                    continue;
                }

                if (movement.from.pockets != null)
                {
                    foreach (var branch in movement.from.pockets)
                    {
                        if (branch.left || branch.stop != gate ||
                            station < branch.from.taper + TrafficPath.Widening * .6f)
                        {
                            continue;
                        }

                        float offset = Mathf.Abs(branch.from.At(station).x - position.x);

                        if (offset < nearest)
                        {
                            nearest = offset;
                            guidance = new LaneGuidance(i + 2, 0);
                        }
                    }
                }

                float distance = Mathf.Abs(movement.from.At(station).x - position.x);

                if (distance < nearest)
                {
                    nearest = distance;
                    guidance = new LaneGuidance(i + 1, i);
                }
            }

            return guidance;
        }

        internal readonly List<ThroughLane> Connections = new List<ThroughLane>(20);

        void Widen(int site, int side, float station, float width)
        {
            var outer = mainLanes[6 + side];
            var gate = network.Gates.Find(candidate =>
                candidate.node.Site == site && candidate.approach == side);
            float open = outer.Along(new Vector2(0, station));
            var branch = new TrafficPath(outer, open, width);
            ThroughLane previous = null;

            for (int i = 0; i < 4; i++)
            {
                var to = mainLanes[side + 2 * i];
                var from = i == 3 ? branch : mainLanes[side + 2 * i + 2];
                var movement = new ThroughLane(from, to, gate, open);

                Connections.Add(movement);

                if (i == 3)
                {
                    previous.outside = movement;
                }

                previous = movement;
            }
        }

        void ConnectThroughLanes()
        {
            foreach (var lanes in ground.Guides.widening)
            {
                Widen(lanes.site, lanes.side, lanes.at, lanes.width);
            }
        }

        void ChooseStream(TrafficCar car)
        {
            if (car.through != null || car.lane.links == null || car.destination != null ||
                car.turn != null || car.assigned || car.service != null)
            {
                return;
            }

            var link = car.lane.Approach(car.travel);

            if (link == null)
            {
                return;
            }

            car.through = link;

            if (link.outside == null)
            {
                return;
            }

            // Buses keep their curb-side route. Other drivers may elect to
            // take the new lane at the taper, never by jumping a formed queue.
            bool bus = car.kind == BodyKind.Bus;
            bool beginning = car.travel < link.open + 1;

            if (bus || beginning && car.decisions.Turn() < .54)
            {
                car.through = link.outside;
                car.lane = link.outside.from;
                car.indicator = 1;
            }
        }
    }
}
