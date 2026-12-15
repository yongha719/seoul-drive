using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    // Separate turn movements connect measured approach lanes. Distances along both legs
    // remain in metres even as a vehicle passes from one road to the next.
    public sealed partial class TurnLink
    {
        public readonly TrafficPath from;
        public readonly TrafficPath to;
        public readonly StopGate stop;
        public readonly bool left;
        public readonly bool exclusive;
        public bool Scheduled => to.guide?.median == true;
        public readonly float begin;
        public readonly float exit;
        internal readonly float exitSpan;
        public readonly float length;
        public readonly float cornerSpeed;
        readonly Vector2 a, b, c, d;
        readonly Dictionary<Walk, float> crossingDistance = new Dictionary<Walk, float>();
        const int Samples = 32;
        readonly float[] distance = new float[Samples + 1];

        public TurnLink(
            TrafficPath from, TrafficPath to, StopGate gate,
            float radius, Vector2? unsignalled = null,
            bool exclusive = false, float exitRadius = 0)
        {
            this.from = from;
            this.to = to;
            stop = gate;
            this.exclusive = exclusive;
            left = Vector2.Dot(to.axis, from.right) < 0;
            cornerSpeed = Mathf.Sqrt(radius * 1.88f);
            var corner = from.At(from.Along(unsignalled ?? gate.node.center));

            for (int i = 0; i < 3; i++)
            {
                corner = to.At(to.Along(corner));
                corner = from.At(from.Along(corner));
            }

            begin = from.Along(corner) - radius;
            exitSpan = exitRadius > 0 ? exitRadius : radius;

            exit = to.Along(corner) + exitSpan;
            a = from.At(begin);
            d = to.At(exit);
            b = a + from.Direction(begin) * (.552285f * radius);
            c = d - to.Direction(exit) * (.552285f * exitSpan);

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
            if (reversal != null)
            {
                SampleReturn(metres, out position, out direction);

                return;
            }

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
            // On a tight right at Gangnam Station the front axle crosses
            // the stop line just as the driver begins to steer.
            float latestBar = left ? -3 : 1.35f;

            bool crossesBar = reversal == null && stop != null;

            if (crossesBar && stop.Distance(a) > latestBar || begin < 12 || exit > to.length - 35)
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

        internal float HoldLength { get; private set; }
        internal float EntryZebra { get; private set; } = float.NegativeInfinity;
        float exitZebra;
        int exitCrossing = -1;

        internal void FindCrossings(List<Walk> crossings)
        {
            float approach = float.NegativeInfinity;
            float departure = float.PositiveInfinity;

            // Survey zebras can be on the curve itself, not just beyond its
            // end. Cache their chainage once, independently of any walker.
            foreach (var zebra in crossings)
            {
                var start = zebra.waiting?.a.Position ?? zebra.a.Position;
                var finish = zebra.waiting?.b.Position ?? zebra.b.Position;
                var across = finish - start;

                bool incoming = Mathf.Abs(Vector2.Dot(across.normalized, from.axis)) <
                    Mathf.Abs(Vector2.Dot(across.normalized, to.axis));
                var origin = from.At(begin - 20);
                float along = -20;

                for (int i = 0; i <= Samples + 1; i++)
                {
                    bool beyond = i > Samples;
                    var end = beyond ? to.At(exit + 20) : Point(i / (float)Samples);
                    var step = end - origin;
                    float determinant = Plan.Cross(step, across);
                    float next = beyond ? length + 20 : distance[i];

                    if (Mathf.Abs(determinant) > .0001f)
                    {
                        float t = Plan.Cross(start - origin, across) / determinant;
                        float u = Plan.Cross(start - origin, step) / determinant;

                        if (t >= 0 && t <= 1 && u >= -.035f && u <= 1.035f)
                        {
                            float station = Mathf.Lerp(along, next, t);

                            crossingDistance.Add(zebra, station);

                            if (incoming)
                            {
                                approach = Mathf.Max(approach, station);
                            }
                            else
                            {
                                if (station < departure)
                                {
                                    departure = station;
                                    exitZebra = begin + station;
                                    exitCrossing = stop.node.Crossing(start, finish);
                                }
                            }

                            break;
                        }
                    }

                    origin = end;
                    along = next;
                }
            }

            // Centreline to centreline less both zebra half-widths and
            // a waiting margin ahead. A bus may have to wait further back.
            EntryZebra = begin + approach;
            HoldLength = departure - approach - 6.5f;
        }

        internal bool WaitingSpace(TrafficCar car, float gap)
        {
            if (left || Scheduled || exitCrossing < 0 || float.IsNegativeInfinity(EntryZebra) ||
                HoldLength <= 2 * car.halfLength + .8f)
            {
                return false;
            }

            // 'gap' is measured from our nose to the obstruction. At rest
            // our rear must clear the entrance stripes and the waiting area.
            float rearAtRest = car.travel + gap - car.halfLength - car.standstillGap;

            return rearAtRest > EntryZebra + 3.4f;
        }

        internal bool WaitingForNewArrow(TrafficCar car, float time)
        {
            if (!left || stop == null || car.Bending || car.speed > .75f ||
                EntryZebra - car.travel < car.halfLength + 2.6f)
            {
                return false;
            }

            // A tail queued past the bar may not yet have entered the
            // junction. A walk ending does not grant a new left turn.
            return stop.Distance(car.pos + car.Axis * car.halfLength) < 0 && !stop.LeftAt(time);
        }

        internal bool ExitOpensToPedestrians(TrafficCar car, float time)
        {
            if (exitCrossing < 0)
            {
                return false;
            }

            // Crossing a wide boulevard may take longer than the clearance
            // between the arrow ending and the walk phase on the far side.
            float pace = car.kind == BodyKind.Bus ? 4.3f : cornerSpeed * .86f;
            float gain = Mathf.Max(0, pace - car.speed);
            float delay = gain * gain / (2 * car.pullAway * pace);
            float along = exitZebra - car.travel;
            float arrival = (along - car.halfLength - 2) / pace + delay;
            float clear = (along + car.halfLength + 2) / pace + delay;
            var walk = stop.node.WalkAt(exitCrossing, time);

            return walk.Active && walk.current.Length - walk.elapsed >= arrival ||
                walk.nextIn > 0 && walk.nextIn < clear + .45f;
        }

        internal float PedestrianGap(TrafficCar car, Walker walker)
        {
            if (!crossingDistance.TryGetValue(walker.zebra, out float chainage))
            {
                return 95;
            }

            float distance = car.lane == to
                ? exit + (chainage - length) - car.travel
                : begin + chainage - car.travel;
            float nose = distance - car.halfLength;

            if (nose <= 0 || distance > 36)
            {
                return 95;
            }

            // Yield while a person is still using this continuous zebra or
            // will step off the kerb before the rear of this car can clear.
            float clearing = (distance + car.halfLength + 2) / Mathf.Max(2, car.speed);
            bool imminent = walker.StartsIn < Mathf.Min(4, clearing + .4f);

            return walker.Moving || imminent ? Mathf.Max(.1f, nose - 2.35f) : 95;
        }
    }

    public sealed partial class TrafficCar
    {
        public TurnLink turn;
        internal TurnLink clearing;
        public StopGate planned;
        public bool Bending => turn != null && travel >= turn.begin;
        public Vector2 Axis => Bending || lane.block != null || lane.distance != null
            ? direction
            : lane.axis;

        // A median service and an ordinary left turn initially use the
        // same pocket. Their tangents can be a lane apart while a long
        // rear overhang is still crossing the other driver's trajectory.
        internal bool FollowsSplit(TrafficCar other, out float distance)
        {
            distance = 0;

            if (turn?.stop == null)
            {
                return false;
            }

            var path = other.turn ?? other.clearing;

            if (path == null || path == turn || path.from != turn.from ||
                path.stop != turn.stop || path.left != turn.left)
            {
                return false;
            }

            float station = other.turn != null
                ? other.travel
                : path.begin + path.length + other.travel - path.exit;

            distance = station - travel;

            return distance > 0;
        }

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

            ResetRightTurn();
            clearing = turn.stop == null ? null : turn;
            lane = turn.to;

            if (initial.entry == null)
            {
                float preference = Mathf.Clamp(initialCruise / initial.limit, .90f, 1.06f);

                cruise = lane.limit * preference;
            }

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
        internal readonly List<TurnLink> MedianTurns = new List<TurnLink>();

        void CreateTurns()
        {
            // Services and ordinary cars can share the same turn pocket
            // but leave on different curves. They queue in one lane.
            var pockets = new Dictionary<(TrafficPath, StopGate, float, float), TrafficPath>();

            foreach (var movement in ground.Guides.turns)
            {
                var parent = Lane(movement.incoming);
                var to = Lane(movement.outgoing);
                var gate = parent.StopAt(movement.site);

                if (gate == null)
                {
                    continue;
                }

                if (parent.main && parent.busLane)
                {
                    var stream = parent.AtGate(gate);

                    parent = stream?.outside?.from ?? parent;
                }

                TrafficPath from = parent;

                if (movement.branchWidth != 0)
                {
                    float open = parent.Along(parent.guide.Origin(movement.branchAt));

                    var key = (parent, gate, open, movement.branchWidth);

                    if (!pockets.TryGetValue(key, out from))
                    {
                        from = new TrafficPath(parent, open, -movement.branchWidth);
                        pockets.Add(key, from);
                    }
                }

                var link = new TurnLink(
                    from, to, gate, movement.radius,
                    exclusive: movement.exclusive,
                    exitRadius: movement.exitRadius
                );

                // The district bake has checked every swept path against
                // pavement. The active arrow still depends on this hour.
                if (ground.Layout == null && !link.Usable(ground) ||
                    link.left && (!gate.HasArrow || gate.Program.leftLanes == 0))
                {
                    continue;
                }

                link.FindCrossings(network.Crossings.At(gate.node.center));
                Turns.Add(link);

                if (link.Scheduled)
                {
                    // Serving a central platform is a specific service path.
                    // Keep the ordinary lane's turning options independent.
                    continue;
                }

                from.turns.Add(gate, link);

                if (!link.exclusive)
                {
                    continue;
                }

                if ((from.main || movement.terminal) && from.inner == null)
                {
                    from.outside = link.left ? from.towardCurb : from.towardMedian;
                }

                // A main lane can both end here and give drivers an earlier
                // chance to move over. Most painted turn lanes reopen after
                // the intersection, so only the former shorten the spline.
                if (movement.terminal || from.outside == null)
                {
                    from.approachOnly = link;
                }

                if (movement.branchWidth != 0)
                {
                    parent.pockets ??= new List<TurnLink>(2);
                    parent.pockets.Add(link);
                }
            }

            foreach (var lane in Paths)
            {
                if (lane.pockets == null)
                {
                    continue;
                }

                // A second left lane on an already dedicated approach is
                // offered to those choosing the turn, in ChooseApproach.
                for (int i = lane.pockets.Count - 1; i >= 0; i--)
                {
                    var choice = lane.pockets[i];

                    if (lane.turns.TryGetValue(choice.stop, out var turn) && turn.exclusive)
                    {
                        lane.innerTurn = choice;
                        lane.pockets.RemoveAt(i);
                    }
                }
            }
        }

        void PickTurn(TrafficCar car, StopGate gate, Vehicle driver, float time)
        {
            if (gate == null || car.assigned || car.service != null ||
                car.destination != null || car.turn != null || car.planned == gate)
            {
                return;
            }

            if (car.kind == BodyKind.Bus)
            {
                var movement = car.transit?.turn;

                if (movement != null && movement.from == car.lane &&
                    movement.stop == gate && gate.Distance(car.pos) < 100)
                {
                    car.PlanTurn(movement);
                }

                return;
            }

            if (!car.lane.turns.TryGetValue(gate, out var link))
            {
                return;
            }

            if (link.exclusive)
            {
                ChooseApproach(car, link, driver, time);

                return;
            }

            if (gate.Distance(car.pos) > 65)
            {
                return;
            }

            car.planned = gate;

            if (link.begin - car.travel < 17 || car.decisions.Turn() > Commute.TurnShare(Density, link))
            {
                return;
            }

            // A late decision after a lane change, or a car spawned in the
            // approach, must not require braking past the protected stop line.
            float stopping = car.speed * .42f + car.speed * car.speed / 6.6f;

            if (link.left && gate.Distance(car.pos) - car.halfLength < stopping + 1.2f)
            {
                return;
            }

            car.PlanTurn(link);
        }

        // Paired protected arcs have been checked over all combinations of
        // vehicle positions, not just two cars travelling at the same speed.
        static bool CompatibleLeft(TurnLink first, TurnLink second)
        {
            return first?.left == true && second?.left == true &&
                first.stop != null && second.stop?.node == first.stop.node &&
                first.stop.alongX == second.stop.alongX;
        }

        static bool BlockedByTurn(TrafficCar car, TrafficCar other, StopGate gate, float time)
        {
            var movement = other.turn;

            // Test the same front point as NextGate. Subtracting half the
            // car length at the centre fails on curved lanes or a skew bar.
            if (movement?.stop == null || movement.stop.node != gate.node ||
                movement.stop.Holds(other.pos + other.Axis * other.halfLength))
            {
                return false;
            }

            // A vehicle can stop just beyond a bar that is well back from
            // the zebra. Its new arrow is still red, so the cross street is
            // free. Followers on its own lane still see the physical car.
            if (movement.WaitingForNewArrow(other, time))
            {
                return false;
            }

            if (movement == car.turn)
            {
                // Do not queue across the first zebra when the preceding
                // vehicle must yield just around the corner. A protected
                // left still discharges continuously along the same arc.
                float metres = other.travel - movement.begin;
                float available = movement.HoldLength - 2 * other.halfLength;

                return !movement.left && available < 2 * car.halfLength + 3.5f &&
                    metres < movement.length - 2;
            }

            if (CompatibleLeft(car.turn, movement))
            {
                return false;
            }

            bool continuing = !movement.left && car.lane == movement.from &&
                car.turn == null && car.destination == null;

            if (other.Bending && (movement.left || continuing))
            {
                // Project the entire turning body onto the follower's lane.
                // A left turn can still overhang the opposite lane. A right
                // turn may be waiting clear of us on the outgoing corner.
                float at = car.lane.Along(other.pos);
                Vector2 axis = car.lane.Direction(at);
                float offset = Mathf.Abs(Plan.Cross(axis, other.pos - car.lane.At(at)));
                float length = Mathf.Abs(Plan.Cross(axis, other.direction)) * other.halfLength;
                float width = Mathf.Abs(Vector2.Dot(axis, other.direction)) * other.halfWidth;

                if (offset < car.halfWidth + length + width + .35f)
                {
                    return true;
                }

                if (continuing)
                {
                    return false;
                }
            }

            // Wait behind the stop bar when the previous car is still yielding
            // at the far crosswalk, or an earlier phase is merging into this lane.
            return car.lane == movement.from || car.AheadOn(movement.to, movement.exit) ||
                gate.alongX && movement.left;
        }

        void TurnSpeed(
            TrafficCar car, Vehicle user, float time,
            ref float speedCap, ref float gap, ref float leader)
        {
            TurnLink turn = car.turn;
            float remaining = turn.begin - car.travel;
            float approach = Mathf.Max(0, remaining - 3.6f);
            float limit = Mathf.Sqrt(turn.cornerSpeed * turn.cornerSpeed + 3.3f * approach);

            if (car.kind == BodyKind.Bus)
            {
                limit = Mathf.Min(limit, Mathf.Sqrt(4.3f * 4.3f + 2.9f * approach));
            }

            speedCap = Mathf.Min(speedCap, car.LeavingOnRed ? 3.55f : limit);

            if (remaining > 57)
            {
                return;
            }

            if (turn.WaitingForNewArrow(car, time))
            {
                gap = Mathf.Min(gap, car.standstillGap * .95f);
                leader = 0;

                return;
            }

            float available = 95;
            float exitSpeed = 0;

            if (Walkers != null)
            {
                foreach (var person in Walkers.At(turn.to.At(turn.exit)))
                {
                    available = Mathf.Min(available, turn.PedestrianGap(car, person));
                }
            }

            foreach (var other in car.neighbors)
            {
                if (!other.visible || other == car || !other.AheadOn(turn.to, turn.exit))
                {
                    continue;
                }

                float exitGap = other.travel - turn.exit;

                // A stopped through car can block the inside of a right
                // turn before it reaches the tangent at the end. A forecast
                // based on time to the tangent misses a stationary obstacle.
                bool stoppedInside = !turn.left && !other.Bending && other.speed < 1.25f &&
                    exitGap + other.halfLength > -turn.exitSpan;

                if ((exitGap > -other.halfLength - 2 || stoppedInside) && exitGap < 14)
                {
                    float room = remaining + turn.length + exitGap - car.halfLength - other.halfLength;

                    if (room < available)
                    {
                        // A car that has just completed our turn still leads
                        // the same queue. Treating its rear as a stationary
                        // obstruction can trigger an emergency stop on green.
                        float slowing = Mathf.Min(0, other.acceleration);
                        float pace = Mathf.Max(0, other.speed + 1.5f * slowing);

                        available = room;
                        exitSpeed = other.clearing == turn ? pace : 0;
                    }
                }
                else if (exitGap < 0 && exitGap > -23 && other.speed > .5f)
                {
                    float otherArrival = -exitGap / Mathf.Max(other.speed, 1.25f);
                    float turnArrival = (remaining + turn.length) / Mathf.Max(2, car.speed);

                    float conflict = remaining + turn.length * .32f;

                    if (otherArrival < turnArrival + 1.5f && turnArrival > 1.05f && conflict <= available)
                    {
                        available = conflict;
                        exitSpeed = 0;
                    }
                }
            }

            float toUser = turn.to.Along(user.Position);
            float side = (turn.to.At(toUser) - user.Position).magnitude;

            if (side < 2.3f && toUser > turn.exit - 6 && toUser < turn.exit + 16)
            {
                float room = remaining + turn.length + toUser - turn.exit - car.halfLength - Vehicle.HalfLength;

                if (room <= available)
                {
                    available = room;
                    exitSpeed = 0;
                }
            }

            if (available < 95 && available < gap)
            {
                gap = available;
                leader = exitSpeed;
            }
        }
    }
}
