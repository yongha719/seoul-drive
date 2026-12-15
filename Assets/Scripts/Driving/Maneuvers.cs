using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class TrafficPath
    {
        internal TrafficPath towardCurb;
        internal TrafficPath towardMedian;

        internal bool Parallel => towardCurb != null || towardMedian != null;
    }

    public sealed partial class TrafficCar
    {
        TrafficCar yieldingTo;
        float courtesyUntil;

        internal void SaveSpace(TrafficCar other, float time)
        {
            yieldingTo = other;
            courtesyUntil = time + 1.25f;
        }

        internal bool SavingSpace(TrafficCar other, float time)
        {
            return yieldingTo == other && time <= courtesyUntil;
        }

        public TrafficPath destination;
        public float speedCap;
        public float targetAcceleration;
        public bool emergencyBrake;
        public bool stopped;
        public int indicator;
        public float cooldown;
        public bool assigned;
        public float Progress => Mathf.Clamp01(elapsed / Mathf.Max(.01f, duration));
        float duration, elapsed;
        bool abort;
        float mergeRate;
        public bool GoingAround { get; private set; }

        // Reserve the receiving lane as soon as a driver accepts a gap.
        // For a few seconds their centre can still be on the side street.
        public TrafficPath Joining => turn != null && (lane.entry == null ? Bending : entered)
            ? turn.to
            : null;

        public void Restore()
        {
            ResetRightTurn();
            passingVan = false;

            if (Delivers)
            {
                lane.delivery.Reset();
            }

            service?.Reset(0);
            service = null;

            if (kind == BodyKind.Taxi)
            {
                StartTaxiTrip();
            }

            upstream = false;
            holdingBrake = false;
            lane = initial;
            cruise = initialCruise;
            firstLook = -1;
            entered = false;
            invitedBy = null;
            offeredSetback = 0;
            yieldingTo = null;
            waitForGap = 0;
            destination = null;
            planned = null;
            choosingLane = null;
            passedPocket = null;
            nextGapCheck = 0;
            committed = null;
            yieldAt = null;
            passingZebra = null;
            turn = null;
            clearing = null;
            through = null;
            preferred = null;
            speedCap = float.PositiveInfinity;
            emergencyBrake = false;
            stopped = false;
            targetAcceleration = 0;
            releaseTime = 0;
            curvature = 0;
            rolling = 0;
            indicator = 0;
            cooldown = 0;
            assigned = false;
            elapsed = 0;
            abort = false;

            aheadCar = null;
            request = null;
            clearRoad = 200;
            lastLeadSpeed = cruise;
            decisionAfter = 0;
            requestUntil = 0;
            willingness = 0;
            brakeRelease = -1;
            GoingAround = false;
            mergeRate = 0;

            ResetStops();
        }

        public void Merge(TrafficPath next, float signalLead, float seconds, bool goingAround = false)
        {
            holdingBrake = false;
            GoingAround = goingAround;
            request = null;
            destination = next;
            claims |= next.Group;
            through = null;
            mergeRate = 1;
            duration = seconds;
            elapsed = -signalLead;
            abort = false;
            indicator = Vector2.Dot(next.At(travel) - pos, lane.right) > 0 ? 1 : -1;
        }

        public void CancelMerge()
        {
            abort = true;
        }

        public void AdvanceManeuver(float dt)
        {
            if (cooldown > 0)
            {
                cooldown = Mathf.Max(0, cooldown - dt);
            }

            if (destination == null)
            {
                return;
            }

            mergeRate = Mathf.MoveTowards(mergeRate, abort ? -1 : 1, dt * 5.5f);

            if (abort)
            {
                elapsed += elapsed <= 0 ? -dt : dt * Mathf.Clamp01(speed / 4) * mergeRate;

                if (elapsed > 0)
                {
                    return;
                }
            }
            else
            {
                // A driver can signal while waiting. Turning the wheels does
                // not move a stationary car sideways into an occupied lane.
                elapsed += elapsed < 0 ? dt : dt * Mathf.Clamp01(speed / 4);

                if (elapsed < duration)
                {
                    return;
                }

                lane = destination;
                preferred = null;
                choosingLane = null;
                planned = null;
            }

            indicator = 0;
            destination = null;
            cooldown = abort ? 3.8f : 10 + 8 * patience;
            GoingAround = false;
            elapsed = 0;
        }

        void ApplyLaneChange()
        {
            if (destination == null || elapsed < 0)
            {
                return;
            }

            // Quintic blend gives zero lateral speed and acceleration at both ends.
            float t = Progress;
            float mix = t * t * t * (10 - 15 * t + 6 * t * t);
            float rate = 30 * t * t * (1 - t) * (1 - t) / duration;
            Vector2 target = destination.At(travel);
            Vector2 shift = (target - pos) * rate * mergeRate;
            Vector2 travelDirection = Vector2.Lerp(direction, destination.Direction(travel), mix);

            pos = Vector2.Lerp(pos, target, mix);
            direction = (travelDirection * Mathf.Max(4, speed) + shift).normalized;
        }
    }

    public sealed partial class Traffic
    {
        public readonly Encounter Hazard = new Encounter();
        public FootTraffic Walkers { get; set; }

        public TrafficPath EastLane(int index)
        {
            return mainLanes[index * 2];
        }

        public bool NearJunction(Vector2 pos)
        {
            return network.Closest(pos, 47) != null;
        }

        public bool CanCrossAt(TrafficCar car, TrafficPath next)
        {
            if (car.travel < next.entryOffset || car.travel >= next.length ||
                next.approachOnly != null && car.travel >= next.approachOnly.begin)
            {
                return false;
            }

            return ground.Lines.Crossed(car.pos, next.At(car.travel), out var stripe) &&
                !stripe.solid && stripe.kind == 6;
        }

        public bool SpaceFor(
            TrafficCar driver, TrafficPath next, Vehicle user,
            float front, float rear, out bool userBlocks)
        {
            userBlocks = false;
            var axis = next.axis;
            var location = next.At(driver.travel);
            var delta = user.Position - location;

            if (Mathf.Abs(Vector2.Dot(next.right, delta)) < 2.4f)
            {
                float along = Vector2.Dot(axis, delta);
                float approach = Vector2.Dot(axis, user.Forward * user.Speed) - driver.speed;
                float predicted = along + approach * 1.6f;
                float clearance = rear + Vehicle.HalfLength + driver.halfLength;

                if (along < front + 5 && along > -clearance ||
                    along < 0 && predicted > -3.3f - Vehicle.HalfLength - driver.halfLength ||
                    along > 0 && predicted < 4 + Vehicle.HalfLength + driver.halfLength)
                {
                    userBlocks = true;

                    return false;
                }
            }

            var candidates = driver.neighbors;
            int count = candidates?.Count ?? Cars.Count;

            for (int i = 0; i < count; i++)
            {
                var other = candidates == null ? Cars[i] : candidates[i];

                if (!other.visible || other == driver || !next.OccupiedBy(other) && other.Joining != next)
                {
                    continue;
                }

                float distance = Vector2.Dot(other.pos - location, axis);
                float length = driver.halfLength + other.halfLength;
                float change = (other.speed - driver.speed) * 1.85f;

                if (distance >= 0 && distance + Mathf.Min(0, change) < front + length ||
                    distance < 0 && -distance - Mathf.Max(0, change) < rear + length)
                {
                    return false;
                }
            }

            return true;
        }

        bool LeaveBusGap(
            TrafficCar car, TrafficCar bus, float time, ref float gap, ref float leader)
        {
            if (car.assigned || car.turn != null || car.destination != null ||
                car.service != null || car.kind == BodyKind.Bus || car.committed != null)
            {
                return false;
            }

            float distance = Vector2.Dot(bus.pos - car.pos, car.lane.axis)
                - car.halfLength - bus.halfLength;
            float spare = 4.95f - car.standstillGap;
            float closing = Mathf.Max(0, car.speed - bus.speed);
            float stopping = closing * .34f + closing * closing / 6.4f;

            if (!car.SavingSpace(bus, time))
            {
                if (bus.request != car.lane || time > bus.requestUntil || car.patience < .24f ||
                    bus.speed > 4.2f || distance < stopping + 4.5f || distance > 36 || distance > gap)
                {
                    return false;
                }

                CooperativeYields++;
            }

            // A bus may reserve the lane, cancel and try again while the
            // follower is already slowing down. Keep the space through
            // that short pause and until the front axle has moved across.
            if (distance <= spare || bus.lane == car.lane || bus.Progress > .42f)
            {
                return false;
            }

            car.SaveSpace(bus, time);

            if (distance - spare < gap)
            {
                gap = distance - spare;
                leader = bus.speed;
                car.aheadCar = bus;
            }

            return true;
        }

        void OfferGap(TrafficCar car, float mergingSpeed, float distance, float time, ref float acceleration)
        {
            float difference = car.speed - mergingSpeed;
            float target = 4.6f + .96f * car.speed;

            if (distance > target && difference < .4f)
            {
                return;
            }

            if (car.willingness < time)
            {
                CooperativeYields++;
            }

            car.willingness = time + 1.4f;

            float deceleration = .48f * difference + .11f * (target - distance);

            acceleration = Mathf.Min(acceleration, Mathf.Clamp(-deceleration, -2.2f, .58f));
        }

        void JoinThroughLane(TrafficCar driver, TrafficPath next, Vehicle user, float time)
        {
            bool bus = driver.kind == BodyKind.Bus;
            float remaining = driver.lane.length - driver.travel;

            if (time < driver.nextGapCheck || !bus && remaining > 119 - 28 * driver.patience)
            {
                return;
            }

            // The end-of-lane waiting point can mask the actual lead car
            // after an interrupted merge. Preserve physical queue order
            // even if the driver's braking target is now behind them.
            if (!bus)
            {
                foreach (var ahead in driver.neighbors)
                {
                    float along = ahead.travel - driver.travel;

                    if (ahead.visible && ahead.lane == driver.lane && along > 0 && along < 28)
                    {
                        driver.nextGapCheck = time + .24f;

                        return;
                    }
                }
            }

            bool waiting = driver.request == next;
            float pace = Mathf.Clamp01(driver.speed / 8);
            float front = Mathf.Lerp(3.8f, 6.5f, pace);
            // A stopped driver offering a gap can settle at 3.5 m. Leave
            // enough room to accept that offer without forcing them back.
            float rear = Mathf.Lerp(3.2f, 7.25f, pace);

            driver.nextGapCheck = time + .23f;
            driver.indicator = Vector2.Dot(next.At(driver.travel) - driver.pos, driver.lane.right) > 0 ? 1 : -1;

            if (SpaceFor(driver, next, user, front, rear, out _))
            {
                float lead = waiting ? .24f : .87f;
                float duration = (bus ? 4.45f : 2.75f) + .54f * driver.patience;

                driver.Merge(next, lead, duration);

                return;
            }

            driver.request = next;
            driver.requestUntil = time + 1.5f;
        }

        void ConsiderLaneChange(Vehicle user, float time)
        {
            foreach (var car in Cars)
            {
                if (car.destination != null)
                {
                    if (car.Progress < .31f && !SpaceFor(car, car.destination, user, 3.6f, 2.7f, out _))
                    {
                        car.CancelMerge();
                    }

                    continue;
                }

                if (car.request != null && car.requestUntil <= time)
                {
                    car.indicator = 0;
                    car.request = null;
                }

                if (car.visible && car.lane.mergeInto != null && car.turn == null)
                {
                    JoinThroughLane(car, car.lane.mergeInto, user, time);

                    continue;
                }

                if (car.visible && !car.assigned && car.transit != null)
                {
                    var required = car.transit.RequiredLane(car);

                    if (required != null)
                    {
                        int step = required.mainIndex > car.lane.mainIndex ? 2 : -2;
                        var next = mainLanes[car.lane.mainIndex + step];

                        JoinThroughLane(car, next, user, time);
                    }

                    continue;
                }

                if (!car.visible || car.assigned || car.service != null || car.turn != null ||
                    car.choosingLane != null || car.through != null || !car.lane.Parallel ||
                    car.cooldown > 0 || time < car.decisionAfter ||
                    car.kind == BodyKind.Bus || car.speed < 1.7f ||
                    car.travel - car.lane.entryOffset < 35 || car.lane.length - car.travel < 95)
                {
                    continue;
                }

                bool behindStop = car.aheadCar != null && car.aheadCar.CurbBlocked &&
                    car.clearRoad > 7 && car.clearRoad < 55;
                bool choosing = car.preferred != null && car.travel < car.preferenceEnd;

                // A courier may indicate and use the adjacent lane to go
                // around a stopped vehicle. Never invent a gap along a door.
                if (car.kind == BodyKind.Scooter && !behindStop && !choosing)
                {
                    continue;
                }

                car.decisionAfter = time + (behindStop || choosing ? .43f : 1.72f) + .44f * car.patience;

                if (network.Closest(car.pos, 44) != null)
                {
                    continue;
                }

                var gate = car.lane.NextGate(car.pos);
                float reserve = behindStop ? 49 : 76;

                if (gate != null && gate.Distance(car.pos) < reserve)
                {
                    continue;
                }

                if (choosing && !behindStop && ReturnToLane(car, user, time))
                {
                    continue;
                }

                if (!behindStop && (car.kind == BodyKind.Scooter || car.speed < 4.4f || car.clearRoad > 45 ||
                    car.cruise - car.lastLeadSpeed < .68f + car.patience * 1.6f))
                {
                    continue;
                }

                var left = car.lane.towardMedian;
                var right = car.lane.towardCurb;
                bool preferLeft = behindStop || right == null || left != null && car.decisions.Change() < .5;

                if (TryNeighbour(car, preferLeft ? left : right, user, behindStop, time))
                {
                    continue;
                }

                if (!behindStop && car.request == null)
                {
                    TryNeighbour(car, preferLeft ? right : left, user, false, time);
                }
            }
        }

        bool ReturnToLane(TrafficCar car, Vehicle user, float time)
        {
            // Returning immediately would move the whole queue in lockstep.
            // Wait for a dashed line, a useful gap and room to match its flow.
            var target = car.preferred;

            if (!CanCrossAt(car, target) || LeftPocketAhead(target, car.pos))
            {
                return false;
            }

            float space = 5.7f + 2 * car.patience;
            bool requested = car.request == target;

            if (SpaceFor(car, target, user, space, space - 1, out bool blocked))
            {
                car.Merge(target, requested ? .31f : 1.02f, 3.07f + .76f * car.patience);

                return true;
            }

            if (!blocked && car.request == null && car.clearRoad < 32 &&
                car.speed > 3.1f && car.patience < .57f)
            {
                car.request = target;
                car.requestUntil = time + 1.88f;
                car.indicator = 1;
            }

            return requested;
        }

        bool TryNeighbour(TrafficCar car, TrafficPath next, Vehicle user, bool bypass, float time)
        {
            if (next == null || !CanCrossAt(car, next) || LeftPocketAhead(next, car.pos))
            {
                return false;
            }

            if (!car.lane.main)
            {
                // Station coordinates agree on a bend, but the measured
                // carriageway can flare or split at a median. Check the line
                // near the crossover and the separation along the move.
                float mid = car.travel + 2.6f * car.speed;
                float width = Vector2.Distance(next.At(mid), car.lane.At(mid));

                if (width < 2.6f || width > 4.2f ||
                    !ground.Lines.Crossed(car.lane.At(mid), next.At(mid), out var mark) ||
                    mark.solid || mark.kind != 6)
                {
                    return false;
                }
            }

            float available = 150;
            float pace = car.cruise;

            foreach (var other in car.neighbors)
            {
                if (!next.OccupiedBy(other) && other.Joining != next)
                {
                    continue;
                }

                float ahead = Vector2.Dot(other.pos - car.pos, car.lane.axis);

                if (ahead > 0 && ahead < available)
                {
                    available = ahead;
                    pace = other.speed;
                }
            }

            float toUser = Vector2.Dot(user.Position - car.pos, next.axis);

            if (toUser > 0 && toUser < available)
            {
                var target = next.At(car.travel + toUser);
                float lateral = Mathf.Abs(Vector2.Dot(user.Position - target, next.right));

                if (lateral < 2.4f)
                {
                    available = toUser;
                    pace = Mathf.Max(0, user.Speed * Vector2.Dot(user.Forward, next.axis));
                }
            }

            // A real alternative should save time or get around a stopped vehicle.
            float gain = Mathf.Min(pace, car.cruise) - car.lastLeadSpeed;

            if (!bypass && (available < car.clearRoad + 3 || gain < .6f + 1.3f * car.patience ||
                car.decisions.Change() > .48 - .25 * car.patience))
            {
                return false;
            }

            float front = bypass ? 5.6f : 8.5f;
            float rear = bypass ? 5.1f : 7.4f;

            if (SpaceFor(car, next, user, front, rear, out _))
            {
                float signal = car.request != null ? .24f : bypass ? .94f : 1.23f;
                float seconds = bypass ? 2.55f + .53f * car.patience : 3.11f + .77f * car.patience;

                if (bypass && !car.CanPassCurb(signal, seconds))
                {
                    return false;
                }

                car.Merge(next, signal, seconds, bypass);

                if (bypass)
                {
                    Bypasses++;
                }

                return true;
            }

            if (bypass && car.clearRoad > 9 && car.request == null)
            {
                car.request = next;
                car.requestUntil = time + 2.5f;
                car.indicator = -1;
            }

            return false;
        }

        void ConsiderObstructions(TrafficCar car, ref float gap, ref float leader)
        {
            if (car.clearing != null &&
                (car.clearing.to != car.lane || car.travel > car.clearing.exit + 20))
            {
                car.clearing = null;
            }

            var nearest = network.Closest(car.pos, 80);

            if (Walkers != null && nearest != null)
            {
                foreach (var person in Walkers.At(car.pos))
                {
                    // The exit zebra can lie past the end of the curve. Keep
                    // watching its full width after entering the receiving lane.
                    if (car.clearing != null)
                    {
                        float before = car.clearing.PedestrianGap(car, person);

                        if (before < gap && before < 95)
                        {
                            gap = before;
                            leader = 0;
                        }
                    }

                    ConsiderFootTraffic(car, person.Position, person, ref gap, ref leader);
                }
            }

            if (Hazard.PedestrianVisible)
            {
                ConsiderFootTraffic(car, Hazard.Person, null, ref gap, ref leader);
            }

            if (nearest == null || (nearest.center - car.pos).sqrMagnitude >= 61 * 61 || gap <= 0)
            {
                return;
            }

            // A driver who still occupies the box must clear before the next stream enters.
            var axis = car.Axis;

            float limitSquared = CrossingRangeSquared(gap);
            int count = car.neighbors.Crossings.Count;
            var candidates = car.neighbors.Crossings.Items;

            for (int i = 0; i < count; i++)
            {
                var other = candidates[i];
                Vector2 crossing = other.planningAxis;

                // A car peeking from a side road stops outside the main lane.
                // It explicitly accepts a gap before it can cross our path.
                float parallel = crossing.x * axis.x + crossing.y * axis.y;

                if (parallel < -.45f || parallel > .45f ||
                    !other.visible || other.lane == car.lane ||
                    other.lane.entry != null && !other.entered ||
                    CompatibleLeft(car.turn, other.turn))
                {
                    continue;
                }

                Vector2 relative = other.pos - car.pos;

                if (relative.sqrMagnitude > limitSquared)
                {
                    continue;
                }

                // Use both trajectories. With a diagonal crossing, projecting
                // onto the other car's tangent can drag a cleared left turn
                // back into the box even when its rear has passed us.
                float angle = Plan.Cross(axis, crossing);
                float across = Plan.Cross(axis, relative) / angle;
                float toCenter = Plan.Cross(relative, crossing) / angle;
                float ahead = toCenter - car.halfLength - other.halfWidth;

                if (ahead < 0 || ahead > 38 || ahead >= gap)
                {
                    continue;
                }

                // A car pulling out of a queue under the previous green can accelerate
                // into the conflict before a constant-speed prediction would see it.
                float arrival = Mathf.Min(2.1f, ahead / Mathf.Max(3, car.speed));
                float gain = Mathf.Clamp(other.acceleration, 0, 2.5f) * arrival * .5f;

                if (CrossesFirst(car, ahead, toCenter, across, other.speed + gain, other.halfLength))
                {
                    gap = ahead;
                    leader = 0;
                }
            }
        }

        internal static float CrossingRangeSquared(float gap)
        {
            // CrossesFirst requires either overlap or a shorter approach.
            // Eight metres covers half a bus, half the widest vehicle and
            // clearance. With |dot| <= .45, the squared centre distance
            // cannot exceed (2 + 2 * .45) times the squared arm length.
            float reach = Mathf.Min(gap, 38) + 8;

            return 3 * reach * reach;
        }

        // A vehicle delayed inside the junction can move again after our light goes green.
        // Yield to the closer front, before the other vehicle actually covers this lane.
        static bool CrossesFirst(
            TrafficCar car, float ahead, float toCenter, float across,
            float otherSpeed, float halfLength)
        {
            float clearance = halfLength + car.halfWidth + 1;
            float eta = Mathf.Min(2.1f, ahead / Mathf.Max(3, car.speed));
            float projected = across + otherSpeed * eta;
            bool alreadyThere = Mathf.Abs(across) < clearance && projected < clearance + .25f;
            bool crossingFirst = across < -clearance && -across < toCenter &&
                otherSpeed > .18f && projected > -clearance - .85f && projected < clearance;

            return alreadyThere || crossingFirst;
        }

        static float SideAtCrossing(TrafficPath lane, Vector2 point)
        {
            float station = lane.Along(point);
            Vector2 right = lane.distance == null ? lane.right : Plan.Right(lane.Direction(station));

            return Vector2.Dot(point - lane.At(station), right);
        }

        static void ConsiderFootTraffic(
            TrafficCar car, Vector2 person, Walker walker, ref float gap, ref float leader)
        {
            Vector2 relative = person - car.pos;
            Vector2 axis = car.Axis;
            float ahead = Vector2.Dot(relative, axis) - car.halfLength - .48f;
            float lateral = Mathf.Abs(Plan.Cross(relative, axis));

            if (ahead <= 0 || ahead >= gap || ahead > 40 || lateral > 9)
            {
                return;
            }

            // A driver just restarting from a queue can see a walker about
            // to step off the near kerb. Do not nose ahead while the person
            // is approaching our lane. A moving driver uses the shorter
            // rear-clearance prediction below.
            bool resuming = walker != null && !car.Bending && car.destination == null &&
                car.speed < 1.05f && ahead < 8 && walker.StartsIn < 1 &&
                Mathf.Abs(Vector2.Dot(walker.Forward, axis)) < .53f;

            if (resuming)
            {
                float side = SideAtCrossing(car.lane, person);
                float future = SideAtCrossing(car.lane, walker.Forecast(5.45f));

                if (side * future <= 0 ||
                    Mathf.Abs(future) < car.halfWidth + .82f && Mathf.Abs(future) < Mathf.Abs(side))
                {
                    gap = ahead;
                    leader = 0;

                    return;
                }
            }

            if (lateral > 6)
            {
                return;
            }

            // Check the actual lane at the crosswalk. A straight ray from the stop line
            // can intersect the opposite pavement on a curved or staggered approach.
            if (!car.Bending && car.destination == null)
            {
                float station = car.lane.Along(person);
                Vector2 center = car.lane.At(station);

                lateral = Mathf.Abs(Vector2.Dot(person - center, car.lane.right));
            }

            float margin = walker == null || walker.Moving ? 1.27f : .79f;
            bool conflict = lateral < car.halfWidth + margin;

            if (!conflict && walker != null && !car.Bending && lateral < 6 &&
                Mathf.Abs(Vector2.Dot(walker.Forward, car.Axis)) < .53f)
            {
                // Check when the rear bumper would actually clear a zebra.
                // A signal can let someone start walking while we are crossing.
                float time = (ahead + 2 * car.halfLength + .48f) / Mathf.Max(2, car.speed);
                Vector2 future = walker.Forecast(Mathf.Min(3.2f, time + .38f));
                // On a skewed crossing the future footfall is at a different
                // road station. Project each one on the local lane normal.
                float side = SideAtCrossing(car.lane, person);
                float later = SideAtCrossing(car.lane, future);

                conflict = side * later <= 0 || Mathf.Abs(later) < car.halfWidth + .64f;
            }

            if (conflict)
            {
                gap = ahead;
                leader = 0;
            }
        }
    }
}
