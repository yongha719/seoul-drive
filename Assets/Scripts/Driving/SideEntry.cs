using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    [Serializable]
    public sealed class AlleyMouth
    {
        public long way;
        public string into;
        public bool start;
        public float offset;
    }

    public sealed partial class TrafficPath
    {
        internal TurnLink entry;
        internal float edgeClearance = -1.26f;
        internal float alleyCrossing = float.NegativeInfinity;
    }

    public sealed partial class TrafficCar
    {
        internal float firstLook = -1;
        internal bool entered;
        internal float waitForGap;
        internal TrafficCar invitedBy;
        internal float invitationUntil;
        internal float offeredSetback;
        public bool LookingForGap => lane.entry != null && !entered && firstLook >= 0;
    }

    public sealed partial class Traffic
    {
        const float YieldLine = 9.35f;
        const float QueueWait = 14;
        // For the 6.35 m turn this leaves at least 9.19 m from the
        // receiving bumper to the end of the arc, including our half-length.
        const float RearSpace = 6.85f;
        bool streetLife;
        public int AlleyYields { get; private set; }
        public int AlleyEntries { get; private set; }
        public float LongestGapWait { get; private set; }

        void CreateEntries()
        {
            var roads = new Dictionary<long, LocalWay>();

            foreach (var road in ground.Area.roads)
            {
                roads.Add(road.id, road);
            }

            foreach (var source in ground.Guides.entries)
            {
                AddEntry(roads[source.way], source);
            }
        }

        void AddEntry(LocalWay road, AlleyMouth source)
        {
            if (road.oneWay && source.start)
            {
                throw new InvalidOperationException($"Reversed alley {road.id}");
            }

            var line = road.p;
            Vector2 mouth = source.start ? line[0].Position : line[^1].Position;
            Vector2 outer = source.start ? line[1].Position : line[^2].Position;
            Vector2 forward = (mouth - outer).normalized;
            float penetration = Mathf.Min(35, Vector2.Distance(mouth, outer));
            Vector2 center = mouth + Plan.Right(forward) * source.offset;
            Vector2 start = center - forward * penetration;
            Vector2 end = center + forward * 8;
            TrafficPath to = Lane(source.into);

            string key = $"side/{source.way}/{source.start}";
            var path = new TrafficPath(ground, network, start, end, 4.6f, _ => 0, track: key);
            var entry = new TurnLink(path, to, null, 6.35f, mouth);

            if (entry.left || ground.Layout == null && !entry.Usable(ground))
            {
                throw new InvalidOperationException($"Invalid approach from {road.id} to {source.into}");
            }

            path.entry = entry;
            path.alleyKey = key;
            path.edgeClearance = ground.Layout?.WaitingLine(key) ?? WaitingLine(entry);
            path.alleyCrossing = FindAlleyCrossing(entry);
            Paths.Add(path);

            int population = Density == TrafficDensity.Light ? 1 : 2;

            for (int i = 0; i < population; i++)
            {
                var type = random.Next(3) == 0 ? BodyKind.Suv : BodyKind.Sedan;
                var car = new TrafficCar(path, type, random.Next(14), 11.7f + (float)random.NextDouble(), drivers);

                Cars.Add(car);
            }
        }

        float FindAlleyCrossing(TurnLink entry)
        {
            var lane = entry.from;
            Vector2 corner = lane.At(entry.begin);
            float before = float.NegativeInfinity;

            foreach (var walk in network.Crossings.At(corner))
            {
                Vector2 origin = walk.a.Position;
                Vector2 line = walk.b.Position - origin;
                float area = Plan.Cross(lane.axis, line);

                if (Mathf.Abs(area) < 3)
                {
                    continue;
                }

                float portion = Plan.Cross(origin - corner, lane.axis) / area;
                float distance = Plan.Cross(corner - origin, line) / area;

                // The normal second look would leave the rear of the
                // car in the crossing. Take it from the near side.
                if (portion >= -.04f && portion <= 1.04f && distance >= -3 &&
                    distance < lane.edgeClearance + 6.5f)
                {
                    before = Mathf.Max(before, distance);
                }
            }

            return before;
        }

        float WaitingLine(TurnLink entry)
        {
            Vector2 start = entry.from.At(entry.begin);
            TrafficPath main = entry.to;
            float mouth = main.Along(start);
            float setback = Vector2.Dot(start - main.At(mouth), main.right);
            float width = 6;

            // The centreline of a wide bus bay can be several metres outside
            // the normal through lane. Measure the kerb on both sides of the
            // opening, where the approach itself no longer widens the tarmac.
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 sample = main.At(mouth + side * 8.5f);
                float edge = 0;

                while (edge < width && ground.Paved(sample + main.right * edge))
                {
                    edge += .1f;
                }

                width = Mathf.Min(width, edge);
            }

            // Include the entering car's overhang while it waits to commit.
            return Mathf.Max(-1.26f, width + 2.5f - setback);
        }

        void PlaceFeederAtRear(TrafficCar car)
        {
            car.Locate(-32 - car.decisions.ReturnDelay(98));
            car.turn = car.lane.entry;
            car.indicator = 1;
        }

        void PlaceFeeder(TrafficCar car, int index, Vehicle vehicle)
        {
            bool staged = streetLife && index == 0 &&
                (Density != TrafficDensity.Light || random.NextDouble() < .55);
            float distance = staged
                ? car.lane.entry.begin - random.Next(3, 15)
                : -32 - car.decisions.ReturnDelay(98);

            if (!streetLife)
            {
                distance = -3000;
            }

            car.Locate(distance);

            while (distance >= 0 && OverCrossing(car))
            {
                distance -= 2;
                car.Locate(distance);
            }

            if ((distance < 0 && staged) || Vector2.Distance(car.pos, vehicle.Position) < 17)
            {
                distance = -26;
                car.Locate(distance);
            }

            car.speed = distance >= 0 ? 1.8f : 0;
            car.braking = false;
            car.acceleration = 0;
            car.turn = car.lane.entry;
            car.indicator = 1;
            car.firstLook = -1;
            car.entered = false;
            car.waitForGap = 0;
        }

        void ApproachMainRoad(
            TrafficCar car, Vehicle user, float time,
            ref float limit, ref float gap, ref float leader)
        {
            var turn = car.lane.entry;
            float remaining = turn.begin - car.travel;

            limit = Mathf.Min(limit, car.entered ? 4.7f : 3.55f);

            if (car.entered)
            {
                FollowExitQueue(car, turn, ref gap, ref leader);

                return;
            }

            float keepClear = car.lane.alleyCrossing + car.halfLength + 2.1f;
            float peek = Mathf.Max(car.lane.edgeClearance, keepClear);
            float firstStop = Mathf.Max(.87f, peek + 1.36f);

            if (remaining < firstStop + .78f && car.speed < .36f && car.firstLook < 0)
            {
                car.firstLook = time;
            }

            bool looking = car.firstLook >= 0;

            if (looking)
            {
                car.waitForGap = time - car.firstLook;
                LongestGapWait = Mathf.Max(LongestGapWait, car.waitForGap);
            }

            // Look first, then creep forward for a second view over the edge.
            float pause = 1.15f + car.reaction;
            bool creep = looking && car.waitForGap > pause;

            if (creep && ClearToEnter(car, user))
            {
                car.entered = true;
                AlleyEntries++;

                return;
            }

            float target = creep ? peek : firstStop;

            if (creep)
            {
                limit = Mathf.Min(limit, .81f);
            }

            gap = Mathf.Min(gap, Mathf.Max(0, remaining - target + car.standstillGap));
            leader = 0;
        }

        static void FollowExitQueue(TrafficCar car, TurnLink turn, ref float gap, ref float leader)
        {
            float finish = turn.begin + turn.length - car.travel;

            foreach (var other in car.neighbors)
            {
                if (!other.visible || other == car ||
                    other.lane != turn.to && other.destination != turn.to)
                {
                    continue;
                }

                float beyond = turn.to.Along(other.pos) - turn.exit;

                if (beyond < 0 || beyond > 30)
                {
                    continue;
                }

                float distance = finish + beyond - other.halfLength - car.halfLength;

                if (distance < gap)
                {
                    gap = distance;
                    leader = other.speed;
                    car.aheadCar = other;
                }
            }
        }

        void LeaveRoom(
            TrafficCar driver,
            TrafficCar waiting,
            float time,
            ref float gap,
            ref float leader,
            ref float stopRoom)
        {
            // An occasional driver leaves the mouth clear. The entrant still
            // inspects real front and rear clearances, including the user's car.
            var previous = waiting.invitedBy;
            float exit = waiting.lane.entry.exit;
            bool slow = waiting.waitForGap > QueueWait && driver.speed < 2.8f;
            bool keeping = previous == driver && waiting.offeredSetback > 0 &&
                time <= waiting.invitationUntil;
            // Once a driver accepts, the stopping point must not jump
            // several metres back when their speed crosses the creep threshold.
            float setback = keeping ? waiting.offeredSetback : slow ? YieldLine : 12.8f;
            float available = exit - setback - driver.travel - driver.halfLength;

            if (previous != null && (time > waiting.invitationUntil ||
                previous.lane != driver.lane || !previous.visible ||
                previous.travel + previous.halfLength > exit - Mathf.Max(YieldLine, waiting.offeredSetback) + .3f))
            {
                waiting.invitedBy = null;
            }

            bool nearer = slow && waiting.invitedBy != null &&
                driver.travel > waiting.invitedBy.travel && available > 0;

            if (waiting.invitedBy == null || nearer)
            {
                float braking = .52f * driver.speed + driver.speed * driver.speed / 4.6f;

                // In a stationary queue the car immediately ahead may cover
                // the mouth. Wait for it to move before releasing the next row.
                bool queued = slow && available < 14;
                float corner = driver.turn != null ? driver.turn.begin - driver.travel : float.MaxValue;
                bool distantTurn = waiting.waitForGap > 22 && corner - available > 22;
                bool turningSoon = driver.turn != null && !distantTurn &&
                    (!queued || corner < 20);
                // Even an impatient driver at a standstill can keep a gap
                // when the same car has been waiting since before the queue
                // stopped. Moving traffic still needs a willing driver.
                bool stopped = queued && driver.speed < .24f && waiting.waitForGap > 22;
                // As a moving queue compresses it can cover the whole
                // junction until the next signal. A driver already slowing
                // down behind it may leave space before traffic bottoms out.
                bool closingRow = waiting.waitForGap > 24 && driver.speed < 11.2f &&
                    driver.lastLeadSpeed + .65f < driver.speed && driver.clearRoad < 23 &&
                    driver.clearRoad + driver.halfLength < exit - driver.travel;
                bool generous = waiting.waitForGap > 45 || closingRow;
                float willingness = stopped ? 0 : generous ? .10f : queued ? .16f : .34f;
                float minimum = waiting.halfLength + RearSpace + .05f;
                float margin = queued ? Mathf.Max(.05f, minimum - YieldLine) : 2;

                // At about 40 km/h the comfortable stopping distance itself
                // can be longer than 32 m. When somebody has waited a long
                // time, allow a second to recognise the gap before braking.
                float preview = generous
                    ? Mathf.Max(32, braking + margin + driver.speed)
                    : 32;

                // A front bumper can be crossing the mouth as the next
                // driver starts slowing. Keep following the moving bumper
                // until it clears the line we have offered to hold.
                float overlap = waiting.waitForGap > 15 ? driver.halfLength * 2 : 0;

                // Leave room before the row has stopped across the alley.
                // Anticipate the leader only when deciding to offer, never
                // when an entrant actually takes the gap.
                if (closingRow)
                {
                    overlap += Mathf.Min(16, driver.lastLeadSpeed * 1.65f);
                }

                if (driver.patience < willingness || driver.speed > 11.6f || driver.assigned ||
                    driver.stopped || turningSoon || driver.service != null || driver.destination != null ||
                    available < braking + margin || available > preview || !queued && available > gap + overlap)
                {
                    return;
                }

                waiting.invitedBy = driver;
                waiting.offeredSetback = setback;
                waiting.invitationUntil = time + (queued ? 33 : 11);
                AlleyYields++;
            }

            if (waiting.invitedBy == driver && available > -.3f)
            {
                stopRoom = Mathf.Min(stopRoom, available);
                driver.cooldown = Mathf.Max(driver.cooldown, 1);

                if (available < gap)
                {
                    gap = available;
                    leader = 0;
                }
            }
        }

        bool ClearToEnter(TrafficCar driver, Vehicle user)
        {
            TurnLink turn = driver.lane.entry;
            TrafficPath road = turn.to;
            Vector2 exit = road.At(turn.exit);
            Vector2 delta = user.Position - exit;
            float ahead = Vector2.Dot(delta, road.axis);
            float side = Vector2.Dot(delta, road.right);
            float approach = Vector2.Dot(user.Forward, road.axis) * user.Speed;
            float window = Mathf.Lerp(4.3f, 3.1f, Mathf.InverseLerp(4, 18, driver.waitForGap));

            if (side > -2.65f && side < 6 && ahead < 10 &&
                ahead > -14 - Mathf.Max(0, approach) * window)
            {
                return false;
            }

            bool offered = driver.invitedBy != null && driver.waitForGap > QueueWait &&
                driver.invitationUntil >= driver.firstLook + driver.waitForGap;
            bool stoppedRow = offered && driver.invitedBy.speed < .35f && driver.waitForGap > 28;
            float unusedArc = 0;

            if (stoppedRow)
            {
                var inviting = driver.invitedBy;
                float space = turn.exit - inviting.travel - inviting.halfLength;
                float surplus = space - driver.halfLength - RearSpace;

                unusedArc = Mathf.Min(turn.length * .26f, 1.75f + Mathf.Clamp(surplus, 0, .85f));
            }

            foreach (TrafficCar other in driver.neighbors)
            {
                if (other == driver || !other.visible || other.lane != road && other.destination != road)
                {
                    continue;
                }

                float longitudinal = Vector2.Dot(other.pos - exit, road.axis);
                // A slow driver can ease into an offered space and stop
                // short of the end of the arc. Keep the rear approach clear
                // for the entire turn, even when the downstream row is still.
                float bodies = other.halfLength + driver.halfLength;
                float front = offered && other.speed < 2.1f ? .98f : 3.8f;
                float behind = offered && other.speed < 1.5f ? RearSpace : 8.8f;
                float aheadSpace = bodies + front;
                float behindSpace = bodies + behind + other.speed * window;

                if (stoppedRow && other.speed < .35f && other.lane == road)
                {
                    // In a stationary queue the leading bumper can stop
                    // part way through the bend. Reserve any extra portion
                    // of that bend at the back of the same gap.
                    aheadSpace -= unusedArc;
                }

                if (stoppedRow)
                {
                    behindSpace += Mathf.Max(0, unusedArc - 1.75f);
                }

                if (longitudinal < aheadSpace && longitudinal > -behindSpace)
                {
                    return false;
                }
            }

            if (Walkers != null && Walkers.InPath(driver.pos, driver.Axis, 8))
            {
                return false;
            }

            return true;
        }
    }
}
