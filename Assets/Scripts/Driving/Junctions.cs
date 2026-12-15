using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public enum LightState
    {
        Red,
        Green,
        Yellow,
        Left,
    }

    public sealed class StopGate
    {
        // Use the same station tolerance for retaining a gate and deciding
        // that a turning car has left its queue to enter the junction.
        internal const float StationTolerance = .04f;
        public readonly Junction node;
        public readonly Vector2 point;
        public readonly Vector2 forward;
        public readonly Vector2 right;
        public readonly float halfWidth;
        public readonly float skew;
        public readonly bool alongX;
        internal readonly int approach;
        internal int IncomingZebra => approach switch
        {
            0 => 2,
            1 => 3,
            2 => 1,
            _ => 0,
        };

        internal SignalApproach Program => node.Approach(approach);
        internal SignalWindow FirstGreen => Program.straight[0];
        internal bool HasArrow => Program.turn.Length > 0;
        internal float LeftRemaining(float time) => node.LeftRemaining(approach, time);
        public bool LeftAt(float time) => LeftRemaining(time) > 0;
        public readonly bool measured;
        public readonly string source;
        public bool MedianOnly { get; internal set; }
        internal StopGate busBar;
        public float ExitLength { get; private set; }
        int diagonal = -1;

        public float UpstreamZebra { get; private set; }

        internal float StoppingRoom(float distance, Vector2 direction)
        {
            if (UpstreamZebra == 0 || distance < UpstreamZebra)
            {
                return distance;
            }

            return RoomAlongLane(Mathf.Max(0, distance - UpstreamZebra - 3.4f), direction);
        }

        internal float RoomAlongLane(float distance, Vector2 direction)
        {
            // At a skewed bar the longitudinal distance in the drawing
            // differs from the distance travelled along the lane.
            float projection = Vector2.Dot(direction, forward) - skew * Vector2.Dot(direction, right);

            return distance / Mathf.Max(.7f, projection);
        }

        internal void FindExit(List<Walk> crossings)
        {
            float center = Vector2.Dot(node.center - point, forward);

            ExitLength = center + (node.full ? 17 : 12);

            foreach (Walk walk in crossings)
            {
                Vector2 a = walk.a.Position;
                Vector2 b = walk.b.Position;
                float first = Vector2.Dot(a - point, right);
                float last = Vector2.Dot(b - point, right);

                float alignment = Mathf.Abs(Vector2.Dot((b - a).normalized, forward));

                if (alignment > .52f && alignment < .86f && (b - a).sqrMagnitude > 144 &&
                    ((a + b) * .5f - node.center).sqrMagnitude < 12 * 12)
                {
                    diagonal = node.Crossing(a, b);
                }

                if (Mathf.Min(first, last) > halfWidth || Mathf.Max(first, last) < -halfWidth)
                {
                    continue;
                }

                float before = Distance((a + b) * .5f);

                if (before > 0 && before < 24 && alignment < .65f && (b - a).sqrMagnitude >= 64)
                {
                    UpstreamZebra = Mathf.Max(UpstreamZebra, before);
                }

                if (alignment > .38f)
                {
                    continue;
                }

                float far = Mathf.Max(-Distance(a), -Distance(b));

                if (far > center && far < center + 43)
                {
                    // The survey line runs along the middle of the zebra.
                    ExitLength = Mathf.Max(ExitLength, far + 3.4f);
                }
            }
        }

        // At a scramble a car cannot safely store between the two outer
        // zebras. Check the end of the moving queue against the next walk.
        internal bool WaitAtScramble(
            TrafficCar car,
            float time,
            float distance,
            float gap,
            float leader,
            bool waiting)
        {
            if (diagonal < 0 || distance > 23 || car.speed > 8 || car.turn != null)
            {
                return false;
            }

            float stopping = .42f * car.speed + car.speed * car.speed / 6.4f;

            if (!waiting && (car.aheadCar == null || leader > 8.5f || gap > 10 || distance < stopping))
            {
                return false;
            }

            WalkPhase phase = node.WalkAt(diagonal, time);

            if (phase.nextIn > 11 || phase.nextIn <= 0)
            {
                return false;
            }

            // Include one following interval if the platoon compresses.
            float pace = Mathf.Max(3, Mathf.Min(leader, car.speed + .5f));
            float travel = distance + ExitLength + 2 * car.halfLength;

            return waiting || travel / pace + car.headway > phase.nextIn;
        }

        public StopGate(
            Junction junction, Vector2 center, Vector2 direction,
            float width, Vector2? endA = null, Vector2? endB = null, string id = "")
        {
            node = junction;
            point = center;
            forward = direction;
            right = Plan.Right(direction);
            halfWidth = width * .5f;
            approach = SignalProgram.Approach(direction);
            alongX = approach >= 2;
            source = id;

            if (endA.HasValue && endB.HasValue)
            {
                Vector2 delta = endB.Value - endA.Value;
                float lateral = Vector2.Dot(right, delta);

                if (Mathf.Abs(lateral) > 1)
                {
                    skew = Vector2.Dot(forward, delta) / lateral;
                    measured = true;
                }
            }
        }

        public float Distance(Vector2 position)
        {
            var difference = point - position;

            return Vector2.Dot(difference, forward) - skew * Vector2.Dot(difference, right);
        }

        internal bool Holds(Vector2 front)
        {
            return Distance(front) > -StationTolerance;
        }

        public float Offset(Vector2 position)
        {
            return Vector2.Dot(position - point, right);
        }

        public bool Covers(Vector2 position, Vector2 direction)
        {
            return Vector2.Dot(direction, forward) > .66f &&
                Mathf.Abs(Offset(position)) < halfWidth + .65f &&
                (busBar == null || !busBar.Covers(position, direction));
        }

        public LightState At(float time)
        {
            return node.State(approach, time);
        }
    }

    public sealed class Junctions
    {
        public readonly List<Junction> All = new List<Junction>();
        public readonly List<StopGate> Gates = new List<StopGate>();
        internal readonly FacilityIndex<Junction> LocalNodes = new FacilityIndex<Junction>(80);
        internal readonly FacilityIndex<StopGate> Approaches = new FacilityIndex<StopGate>(64);
        internal readonly FacilityIndex<Walk> Crossings = new FacilityIndex<Walk>(64);
        const float NodeRadius = 80;
        const float ApproachLength = 400;

        public Junctions(RoadData map)
        {
            foreach (var walk in map.walks)
            {
                Crossings.Add(walk, walk.a.Position, walk.b.Position, 48);
            }

            var marks = new Dictionary<string, PaintLine>();

            foreach (var line in map.paint)
            {
                if (line.k == 4)
                {
                    marks[line.id] = line;
                }
            }

            foreach (var site in SignalProgram.Read())
            {
                var center = new Vector2(site.centerX, site.centerZ);
                var node = new Junction(site.name, center, site.full, site);

                All.Add(node);
                LocalNodes.Add(node, center, center, NodeRadius);

                foreach (var stop in site.stops)
                {
                    AddGate(node, stop, marks);
                }
            }

            Configure(TrafficDensity.Normal);
        }

        public void Configure(TrafficDensity density)
        {
            int hour = Commute.Hour(density);

            DeparturePeriod = 0;

            foreach (var node in All)
            {
                node.SelectHour(hour);
                DeparturePeriod = Math.Max(DeparturePeriod, node.Period);
            }
        }

        public int DeparturePeriod { get; private set; }

        void AddGate(Junction node, SignalStop spec, Dictionary<string, PaintLine> marks)
        {
            var target = new Vector2(spec.x, spec.z);
            var forward = spec.Forward;
            StopGate gate;

            if (string.IsNullOrEmpty(spec.line))
            {
                gate = new StopGate(node, target, forward, spec.width);
            }
            else
            {
                // Extend the assigned survey line across its own approach,
                // retaining its longitudinal offset and slope.
                var line = marks[spec.line];
                var a = line.p[0].Position;
                var b = line.p[line.p.Length - 1].Position;
                float width = Mathf.Max(spec.width, (b - a).magnitude);
                var measured = new StopGate(node, (a + b) * .5f, forward, width, a, b, line.id);
                var location = target + forward * measured.Distance(target);

                gate = new StopGate(node, location, forward, width, a, b, line.id);
            }

            if (!string.IsNullOrEmpty(spec.busMark))
            {
                var paint = marks[spec.busMark];
                var first = paint.p[0].Position;
                var last = paint.p[paint.p.Length - 1].Position;
                var middle = (first + last) * .5f;

                gate.busBar = new StopGate(
                    node, middle, forward, (last - first).magnitude, first, last, paint.id
                )
                {
                    MedianOnly = true,
                };
            }

            Register(node, gate);

            if (gate.busBar != null)
            {
                Register(node, gate.busBar);
            }
        }

        void Register(Junction node, StopGate gate)
        {
            // Include both ends of a skewed bar and the crossing tolerance.
            float extra = (gate.halfWidth + .65f) * (1 + Mathf.Abs(gate.skew)) + 4;
            Vector2 start = gate.point - gate.forward * ApproachLength;

            gate.FindExit(Crossings.At(node.center));
            node.Gates.Add(gate);
            Gates.Add(gate);
            Approaches.Add(gate, start, gate.point, extra);
        }

        public Junction Closest(Vector2 point, float radius = 65)
        {
            float min = radius * radius;
            Junction found = null;

            var candidates = radius <= NodeRadius ? LocalNodes.At(point) : All;

            foreach (var node in candidates)
            {
                float distance = (node.center - point).sqrMagnitude;

                if (distance < min)
                {
                    found = node;
                    min = distance;
                }
            }

            return found;
        }

        public StopGate Ahead(Vector2 point, Vector2 heading, float max = 400)
        {
            StopGate best = null;
            var candidates = max <= ApproachLength ? Approaches.At(point) : Gates;

            foreach (var gate in candidates)
            {
                if (!gate.Covers(point, heading))
                {
                    continue;
                }

                float distance = gate.Distance(point);

                if (distance > -.12f && distance < max)
                {
                    best = gate;
                    max = distance;
                }
            }

            return best;
        }

        public StopGate Crossed(Vector2 previous, Vector2 next, Vector2 heading)
        {
            var candidates = (previous - next).sqrMagnitude <= 16 ? Approaches.At(next) : Gates;

            foreach (var gate in candidates)
            {
                if (gate.Covers(next, heading) && gate.Distance(previous) >= 0 && gate.Distance(next) < 0)
                {
                    return gate;
                }
            }

            return null;
        }
    }
}
