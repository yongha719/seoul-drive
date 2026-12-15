using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public enum BodyKind
    {
        Sedan, Suv, Taxi, Bus, Scooter,
    }

    public enum TrafficDensity
    {
        Normal, Light, Busy,
    }

    public sealed partial class TrafficPath
    {
        public readonly Vector2 axis;
        public readonly Vector2 right;
        internal CorridorPace corridorPace;
        public readonly Vector2 origin;
        public readonly float length;
        public readonly float limit;
        public readonly float entryOffset;
        public LaneGuide guide { get; internal set; }
        public string name { get; internal set; }
        internal int mainIndex = -1;
        public readonly bool main;
        public readonly bool busLane;
        readonly float[] offsets;
        readonly StopGate[] stops;

        internal ReadOnlySpan<float> Samples => offsets;

        public TrafficPath(
            Ground ground, Junctions network, Vector2 from, Vector2 to,
            float cruise, Func<Vector2, float> lateral,
            bool main = false, bool busLane = false, float entryOffset = 0,
            bool fitted = false, string track = null)
        {
            origin = from;
            length = (to - from).magnitude;
            limit = cruise;
            axis = (to - from).normalized;
            right = Plan.Right(axis);
            this.main = main;
            this.entryOffset = entryOffset;
            this.busLane = busLane;

            int count = Mathf.CeilToInt(length / 3) + 1;

            if (track != null && ground.Layout != null)
            {
                offsets = ground.Layout.Track(track, count);
            }
            else
            {
                offsets = new float[count];
                FitTrack(ground, lateral, fitted);
            }

            if (fitted)
            {
                distance = new TravelDistance(offsets);
            }

            var relevant = new List<StopGate>();

            foreach (var gate in network.Gates)
            {
                float at = Along(gate.point);

                if (at >= entryOffset && at <= length && gate.Covers(At(at), axis))
                {
                    relevant.Add(gate);
                }
            }

            relevant.Sort((a, b) => Along(a.point).CompareTo(Along(b.point)));
            stops = relevant.ToArray();
        }

        void FitTrack(Ground ground, Func<Vector2, float> lateral, bool fitted)
        {
            var nearPaint = fitted ? null : new float[offsets.Length];

            for (int i = 0; i < offsets.Length; i++)
            {
                Vector2 point = origin + axis * (i * 3);
                float guide = lateral(point);

                if (fitted)
                {
                    offsets[i] = guide;

                    continue;
                }

                var lane = ground.Lines.Measure(point + right * guide, axis);

                // Survey lines can split at a turn bay. Retain the through path there.
                float widthLimit = busLane ? 4.8f : 4.25f;
                float adjustment = busLane ? 1.43f : .84f;

                if (lane.HasBoth && lane.Width > 2.45f && lane.Width < widthLimit &&
                    Mathf.Abs(lane.Deviation) < adjustment)
                {
                    guide -= lane.Deviation;
                }

                nearPaint[i] = guide;
            }

            for (int i = 0; !fitted && i < offsets.Length; i++)
            {
                float total = 0;

                for (int j = -3; j <= 3; j++)
                {
                    total += nearPaint[Mathf.Clamp(i + j, 0, offsets.Length - 1)] * (4 - Mathf.Abs(j));
                }

                offsets[i] = total / 16f;
            }

            if (busLane)
            {
                FitBusWidth(ground.Lines);
            }
        }

        void FitBusWidth(LaneIndex lines)
        {
            // A smoothed trajectory can cut the inside edge of a taper. Sample
            // at 1 m intervals and distribute only the necessary displacement
            // to adjacent control points. Keep the lane choice at turn pockets.
            const float clearance = 1.29f;
            var correction = new float[offsets.Length];

            for (int i = 1; i < offsets.Length - 1; i++)
            {
                float shift = 0;

                for (int metre = -1; metre <= 1; metre++)
                {
                    float station = i * 3 + metre;
                    var lane = lines.Measure(At(station), Direction(station));

                    if (!lane.HasBoth || lane.Width < 2.43f || lane.Width > 4.55f)
                    {
                        continue;
                    }

                    float margin = Mathf.Min(clearance, lane.Width * .5f);
                    float movement = Mathf.Clamp(0, margin - lane.left, lane.right - margin);

                    if (Mathf.Abs(movement) < .34f && Mathf.Abs(movement) > Mathf.Abs(shift))
                    {
                        shift = movement;
                    }
                }

                correction[i] = shift;
            }

            for (int i = 1; i < offsets.Length - 1; i++)
            {
                float nearby = correction[i - 1] + correction[i + 1];

                offsets[i] += correction[i] * .62f + nearby * .19f;
            }
        }

        public float Along(Vector2 pos)
        {
            return Vector2.Dot(pos - origin, axis);
        }

        public Vector2 At(float travel)
        {
            if (block != null)
            {
                return block.At(travel);
            }

            if (inner != null)
            {
                return BranchPoint(travel);
            }

            float u = Mathf.Clamp(travel / 3, 0, offsets.Length - 1.001f);
            int i = (int)u;
            float offset = Mathf.Lerp(offsets[i], offsets[i + 1], u - i);

            // The arterial surveys have an exact cardinal axis. Diagonal
            // driveways still use the full projection, including its rounding.
            if (axis.x == 0)
            {
                return new Vector2(origin.x + right.x * offset, origin.y + axis.y * travel);
            }

            if (axis.y == 0)
            {
                return new Vector2(origin.x + axis.x * travel, origin.y + right.y * offset);
            }

            return origin + travel * axis + right * offset;
        }

        public Vector2 Direction(float travel)
        {
            return (At(travel + 2) - At(travel - 2)).normalized;
        }

        internal StopGate StopAt(int site)
        {
            foreach (var gate in stops)
            {
                if (gate.node.Site == site)
                {
                    return gate;
                }
            }

            return null;
        }

        public StopGate NextGate(Vector2 front)
        {
            foreach (var gate in stops)
            {
                if (gate.Holds(front))
                {
                    return gate;
                }
            }

            return null;
        }

        public bool InJunction(Vector2 center, float halfLength)
        {
            foreach (var gate in stops)
            {
                float approach = gate.Distance(center);
                float leaving = Vector2.Dot(center - gate.node.center, axis);

                if (approach < halfLength + 2 && leaving < 21 + halfLength)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public sealed partial class TrafficCar
    {
        public TrafficPath lane;
        public int slot;
        internal DriverChoices decisions;
        internal bool holdingBrake;
        public readonly TrafficPath initial;
        public readonly BodyKind kind;
        public readonly int color;
        public readonly float halfLength;
        public readonly float halfWidth;
        internal readonly float initialCruise;
        public float cruise { get; private set; }
        public readonly float headway;
        public readonly float pullAway;
        public readonly float reaction;
        public readonly float standstillGap;
        public readonly float patience;
        public TrafficCar aheadCar;
        public float clearRoad;
        public float lastLeadSpeed;
        public float willingness;
        internal float decisionAfter;
        internal float requestUntil;
        internal TrafficPath request;
        internal float brakeRelease;
        internal TrafficWindow neighbors;
        float releaseTime;
        public float travel;
        public float rolling;
        public float curvature;
        public float speed;
        public float acceleration;
        public bool braking;
        public bool visible;
        public Vector2 pos, direction;
        public StopGate committed;
        public StopGate yieldAt;
        internal StopGate passingZebra;

        public TrafficCar(TrafficPath lane, BodyKind kind, int color, float cruise, System.Random drivers)
        {
            this.lane = lane;
            decisions = new DriverChoices(0, lane, 0);
            initial = lane;
            this.kind = kind;
            this.color = color;
            initialCruise = cruise;
            this.cruise = cruise;

            patience = (float)drivers.NextDouble();
            bool bus = kind == BodyKind.Bus;

            headway = bus ? 1.33f + .53f * patience : .73f + .43f * patience;
            standstillGap = bus ? 1.9f + .81f * patience : 1.04f + .77f * patience;
            pullAway = bus ? 1.26f + .3f * (1 - patience) : 2.07f + .82f * (1 - patience);
            if (kind == BodyKind.Scooter)
            {
                headway = .87f + .42f * patience;
                standstillGap = 1.23f + .62f * patience;
                pullAway = 2.41f + .8f * (1 - patience);
            }

            reaction = .36f + .46f * (float)drivers.NextDouble() + .20f * patience;
            halfLength = kind switch
            {
                BodyKind.Bus => 5.33f,
                BodyKind.Suv => 2.38f,
                BodyKind.Scooter => 1.05f,
                _ => 2.34f,
            };
            halfWidth = kind == BodyKind.Bus ? 1.24f : kind == BodyKind.Scooter ? .42f : .93f;
        }

        public bool WaitingToStart(float time, float gap, float leadSpeed, bool atLight)
        {
            // When the leader rolls forward, the driver first lifts the brake.
            // Never add this reaction time to braking or evasive decisions.
            float stoppedHeadway = atLight ? 4.5f : standstillGap + .53f;

            if (aheadCar != null)
            {
                stoppedHeadway = Mathf.Max(2.1f, stoppedHeadway);
            }

            if (speed < .085f && gap < stoppedHeadway && leadSpeed < .14f)
            {
                float delay = atLight ? reaction : reaction * .395f;

                releaseTime = time + delay;
            }

            return time < releaseTime;
        }

        public void Locate(float distance)
        {
            if (lane.block != null)
            {
                distance = Mathf.Repeat(distance, lane.length);
            }

            holdingBrake = false;
            travel = distance;
            pos = lane.At(distance);
            direction = lane.Direction(distance);
            visible = distance >= lane.entryOffset && distance < lane.length;
            ContinueAcross(distance);
            ApplyLaneChange();
            service?.FollowCurb(this);
            lane.delivery?.Pose(this, distance, ref pos, ref direction);

            if (!assigned)
            {
                transit?.Pose(this);
            }
        }

        public bool Overlaps(Vehicle vehicle)
        {
            return Overlaps(vehicle, pos, direction, halfLength, halfWidth);
        }

        internal static bool Overlaps(
            Vehicle vehicle,
            Vector2 pos,
            Vector2 direction,
            float halfLength,
            float halfWidth)
        {
            Vector2 delta = vehicle.Position - pos;
            float longDist = Mathf.Abs(Vector2.Dot(delta, direction));
            float sideDist = Mathf.Abs(Plan.Cross(delta, direction));
            float alignment = Mathf.Abs(Vector2.Dot(direction, vehicle.Forward));
            float perpendicular = Mathf.Abs(Plan.Cross(direction, vehicle.Forward));
            const float length = Vehicle.HalfLength - .08f;
            const float width = Vehicle.Width * .5f - .06f;

            return longDist < halfLength + length * alignment + width * perpendicular &&
                sideDist < halfWidth + width * alignment + length * perpendicular &&
                Mathf.Abs(Vector2.Dot(delta, vehicle.Forward)) < length + halfLength * alignment + halfWidth * perpendicular &&
                Mathf.Abs(Vector2.Dot(delta, vehicle.Right)) < width + halfWidth * alignment + halfLength * perpendicular;
        }
    }

    public sealed partial class Traffic
    {
        public readonly List<TrafficCar> Cars = new List<TrafficCar>();
        public readonly List<TrafficPath> Paths = new List<TrafficPath>();
        public readonly TrafficDensity Density;
        public readonly bool HasRider;
        internal LocalTraffic Local { get; private set; }
        internal ParkingSession Parking { get; }

        internal void Snapshot(ScenePose frame, Vector2 eye, float time)
        {
            spatial.Snapshot(frame, eye, time);

            foreach (var visit in alighting)
            {
                if (visit.Visible(time, eye))
                {
                    frame.Passengers.Add(new PassengerPose(visit, time));
                }
            }
        }

        public int CandidateCount => spatial.CandidateCount;
        public int OccupiedCells => spatial.OccupiedCells;
        public int PlayerSignal { get; set; }
        public int CooperativeYields { get; private set; }

        internal TrafficWindow Around(Vector2 point) => spatial.Local(point);

        readonly System.Random random;
        readonly System.Random drivers;
        readonly int populationSeed;
        public readonly Commute Reference = Commute.Read();
        readonly TrafficIndex spatial = new TrafficIndex();
        readonly Ground ground;
        readonly Junctions network;
        int decisionPhase;
        int decisionBatches;
        public int LastDecisions { get; private set; }

        public Traffic(
            Ground ground, Junctions junctions, int seed = 3157,
            TrafficDensity density = TrafficDensity.Normal, bool includeRider = false,
            bool streamBlocks = false)
        {
            this.ground = ground;
            network = junctions;
            network.Configure(density);
            Density = density;
            HasRider = includeRider;
            populationSeed = seed;
            Parking = new ParkingSession(ground.Parking, density, seed);
            reserveTicks = new System.Random(seed ^ 0x6928abc).Next(MinimumApproach, MaximumApproach + 1);
            random = new System.Random(seed);
            drivers = new System.Random(seed ^ 0x05d2754f);

            CreateCorridors();
            ConnectThroughLanes();
            CreateTurns();
            ConnectMedianTurns();
            CreateCurbStops();
            CreateEntries();

            foreach (var path in Paths)
            {
                ground.AttachPace(path);
            }

            CorridorPace.Attach(ground, Paths, Density);

            if (streamBlocks || ground.Blocks == null)
            {
                Local = new LocalTraffic(ground, ground.Circuits, seed, density, Cars.Count);
            }
            else
            {
                // Whole-district audits include every neighbourhood, even if
                // the stationary observer would never activate those circuits.
                CreateBlockTraffic(seed);
            }

            for (int i = 0; i < Paths.Count; i++)
            {
                Paths[i].group = 1UL << (i % 63);
            }

            int ordinal = 0;

            for (int i = 0; i < Cars.Count; i++)
            {
                TrafficCar car = Cars[i];

                if (i == 0 || Cars[i - 1].initial != car.initial)
                {
                    ordinal = 0;
                }

                car.slot = i;
                car.decisions = new DriverChoices(seed, car.initial, ordinal++);

                if (car.kind == BodyKind.Bus)
                {
                    car.transit = new BusService(ground, car, Density, seed ^ (7919 * i), this);
                }
            }
        }

        void Populate(TrafficPath path, int count)
        {
            bool bus = path.busLane;
            int coaches = bus ? Mathf.Min(count, ground.Transit.CoachCount(path, Density)) : 0;
            int ordered = 0;
            bool main = path.main;
            float speed = path.limit;

            for (int i = 0; i < count; i++)
            {
                int variation = random.Next(10);
                var kind = variation < 3 ? BodyKind.Suv : variation == 4 ? BodyKind.Taxi : BodyKind.Sedan;

                if (bus && i % 6 == 2)
                {
                    kind = BodyKind.Taxi;
                }

                // Stagger calls across the fleet, keeping a car before
                // the first bus on a mixed-use curb lane.
                int first = count > coaches ? 1 : 0;

                if (bus && ordered < coaches && i == first + ordered * count / coaches)
                {
                    kind = BodyKind.Bus;
                }

                float draw = (float)random.NextDouble();
                bool early = Density == TrafficDensity.Light;
                float pace = early ? .945f + .134f * draw : .89f + .16f * draw;

                if (main && kind != BodyKind.Bus)
                {
                    pace = early ? .99f + .102f * draw : .949f + .138f * draw;
                }

                float cruise = speed * pace;

                if (HasRider && path.mainIndex == 2 && i == 1)
                {
                    kind = BodyKind.Scooter;
                    cruise = 16.25f;
                }
                else if (!HasRider && (kind == BodyKind.Sedan || kind == BodyKind.Suv) &&
                    DeliveryRide(path, i))
                {
                    kind = BodyKind.Scooter;
                    cruise = speed * (.84f + .165f * draw);
                }

                int variant = random.Next(14);

                if (kind == BodyKind.Bus)
                {
                    float fraction = (ordered + (variant + .5f) / 14) / coaches;

                    variant = ground.Transit.Variant(path, Density, fraction);
                    ordered++;
                }

                var car = new TrafficCar(path, kind, variant, cruise, drivers);

                Cars.Add(car);
            }
        }

        internal const int ArrivalTicks = WarmupSeconds * WarmupHz;

        // The user, trip statistics and review tape have not started yet.
        public void StartInTraffic(Vehicle driver, float now, Action<float> observe = null)
        {
            foreach (float time in Populate(driver, now))
            {
                observe?.Invoke(time);
            }
        }

        internal IEnumerable<float> Populate(Vehicle driver, float now)
        {
            float start = now - WarmupSeconds;

            Reset(driver, start, staged: false);
            openApproach = true;

            for (int i = 1; i <= ArrivalTicks; i++)
            {
                float time = start + (float)i / WarmupHz;

                if (i == ArrivalTicks - reserveTicks)
                {
                    ReserveLane(driver);
                }

                Walkers?.UpdateAt(time, driver.Position, Hazard);
                Step(driver, time, 1f / WarmupHz);

                yield return time;
            }

            FinishArrival(driver);
            decisionBatches = 0;
            spatial.Rebuild(Cars);
        }

        public void Reset(
            Vehicle vehicle, float time, Incident incident = Incident.None,
            System.Random situations = null, bool staged = true)
        {
            incoming.Clear();

            foreach (var car in Cars)
            {
                car.Restore();
            }

            openApproach = false;
            passingArrival = null;
            DeferredAtStart = 0;
            streetLife = incident == Incident.None || incident == Incident.Mixed;
            AlleyEntries = 0;
            AlleyYields = 0;
            LongestGapWait = 0;

            int i = 0;

            foreach (var path in Paths)
            {
                int end = i + 1;

                while (end < Cars.Count && Cars[end].lane == path)
                {
                    end++;
                }

                int count = end - i;
                float spacing = path.busLane ? 21 : 17;
                int capacity = path.block != null ? count : Mathf.Max(1, Mathf.FloorToInt(path.SpawnLength / spacing));
                float segment = path.SpawnLength / Mathf.Min(count, capacity);
                float phase = path.block == null
                    ? (float)random.NextDouble() * .54f
                    : (float)localDrivers.NextDouble();
                int first = i;

                for (; i < end; i++)
                {
                    var car = Cars[i];

                    if (path.block != null)
                    {
                        float variation = ((float)localDrivers.NextDouble() - .5f) * .36f;
                        float at = (i - first + phase + variation) * segment;

                        PlaceBlock(ground, car, at, vehicle, true);

                        continue;
                    }

                    if (path.entry != null)
                    {
                        PlaceFeeder(car, i - first, vehicle);

                        continue;
                    }

                    if (i - first >= capacity)
                    {
                        // The remaining journeys start upstream, never inside
                        // an existing queue or in the middle of a junction.
                        car.Locate(path.entryOffset - 16 * (i - first - capacity + 1));
                        car.speed = 0;
                        car.acceleration = 0;

                        continue;
                    }

                    float slot = i - first + phase + .37f * (float)random.NextDouble();
                    float distance = path.entryOffset + slot * segment;

                    car.Locate(distance);
                    car.committed = null;
                    car.acceleration = 0;
                    car.braking = false;
                    car.speed = car.cruise * .78f;

                    if (car.transit?.CanStartAt(car) == false ||
                        path.InJunction(car.pos, car.halfLength) || OverCrossing(car) ||
                        network.Closest(car.pos, path.main ? 32 : 24) != null ||
                        Vector2.Distance(car.pos, vehicle.Position) < 20)
                    {
                        car.Locate(path.entryOffset - 12 - 16 * (i - first));
                        car.speed = 0;

                        continue;
                    }

                    ChooseStream(car);
                    ChoosePocket(car);

                    if (car.lane != path)
                    {
                        car.Locate(distance);
                    }

                    var gate = path.NextGate(car.pos);

                    // A car starting between the stop bar and far zebra must
                    // also have enough room to brake for an occupied crossing.
                    float reach = car.halfLength + car.speed * .32f + car.speed * car.speed / 8;
                    float half = .5f * reach;
                    var middle = car.pos + car.direction * half;
                    bool crossing = ground.NearCrosswalk(middle, half + .55f);

                    if (crossing || gate != null && gate.Distance(car.pos) < 40 && gate.At(time) != LightState.Green)
                    {
                        car.speed = 0;
                        car.braking = true;
                    }
                }
            }

            Local?.Reset(Cars, vehicle, time);
            ResetCurbStops(time, vehicle, staged);
            SetApproachSpeeds();
            decisionBatches = 0;
            CooperativeYields = 0;
            PreparedLaneChanges = 0;
            PlayerSignal = 0;
            Hazard.Begin(this, incident, time, vehicle, situations ?? random);
            spatial.Rebuild(Cars);
        }

        // A stopped driver influences the cars upstream before the first
        // decision cycle. Use the final lane after split and curb placement.
        void SetApproachSpeeds()
        {
            const float deceleration = 3.4f;
            const float reaction = .48f;
            const float allowance = reaction * deceleration;
            var rows = new Dictionary<TrafficPath, List<TrafficCar>>();

            foreach (var car in Cars)
            {
                var lane = car.lane;

                if (!car.visible || lane.entry != null || lane.block != null)
                {
                    continue;
                }

                car.speed = lane.PaceAt(car.travel, car.speed, car.patience);

                if (!rows.TryGetValue(lane, out var row))
                {
                    row = new List<TrafficCar>();
                    rows.Add(lane, row);
                }

                row.Add(car);
            }

            foreach (var row in rows.Values)
            {
                row.Sort((a, b) => b.travel.CompareTo(a.travel));

                for (int i = 1; i < row.Count; i++)
                {
                    var lead = row[i - 1];
                    var rear = row[i];
                    float gap = lead.travel - rear.travel - lead.halfLength - rear.halfLength;
                    float free = Mathf.Max(0, gap - rear.standstillGap);

                    // Invert v * reaction + v² / (2a), crediting only the
                    // distance that the lead vehicle needs under hard braking.
                    float space = free + lead.speed * lead.speed / 9;
                    float limit = Mathf.Sqrt(allowance * allowance + 2 * deceleration * space) - allowance;

                    rear.speed = Mathf.Min(rear.speed, Mathf.Min(limit, free / rear.headway));
                    rear.braking |= rear.speed < .25f;
                }
            }
        }

        bool OverCrossing(TrafficCar car)
        {
            // Include the far-side zebra even beyond the nominal junction.
            return ground.NearCrosswalk(car.pos, car.halfLength + 2.5f);
        }

        internal void RestoreView(Vehicle vehicle, float time)
        {
            Local?.Focus(Cars, vehicle, time);
            ClearNear(vehicle.Position);
        }

        public void ClearNear(Vector2 point)
        {
            foreach (var car in Cars)
            {
                if (!car.visible || Vector2.SqrMagnitude(car.pos - point) >= 13 * 13)
                {
                    continue;
                }

                ReturnUpstream(car, point);
            }

            decisionBatches = 0;
            spatial.Rebuild(Cars);
        }

        internal void ClearPopulation()
        {
            incoming.Clear();
            Cars.Clear();
            Local = null;
            decisionBatches = 0;
        }

        void PlanDrivers(Vehicle vehicle, float time, float dt)
        {
            // A driver observes the road at 12 Hz. Spread the observations
            // over the 120 Hz integrator so a whole queue does not reconsider
            // its gaps in the same frame. The first decision is synchronous,
            // including after switching from the cheaper warm-up timestep.
            int batches = Mathf.Max(1, Mathf.RoundToInt(1f / (12 * dt)));
            bool initial = decisionBatches != batches;

            if (initial)
            {
                decisionBatches = batches;
                decisionPhase = 0;
            }

            if (decisionPhase == 0)
            {
                Local?.Focus(Cars, vehicle, time);
                spatial.Rebuild(Cars);
                PlanStops(time);
            }

            int stride = initial ? 1 : batches;
            int decisions = 0;

            for (int i = decisionPhase; i < Cars.Count; i += stride)
            {
                var car = Cars[i];

                // A settled brake skips only the unchanged motion between
                // observations. Every driver still checks the queue at 12 Hz.
                car.holdingBrake = false;
                PlanSpeed(car, vehicle, time);
                car.CollectClaims();
                decisions++;
            }

            LastDecisions = decisions;

            if (initial || decisionPhase == batches / 2)
            {
                ConsiderLaneChange(vehicle, time);
            }

            decisionPhase = (decisionPhase + 1) % batches;
        }

        public void Step(Vehicle vehicle, float time, float dt)
        {
            Hazard.BeforeMotion(this, vehicle, time, dt);
            PlanDrivers(vehicle, time, dt);

            foreach (var car in Cars)
            {
                if (car.upstream || car.holdingBrake)
                {
                    continue;
                }

                if (!car.visible && car.lane.entry == null && car.lane.block == null)
                {
                    ApproachBoundary(car, time, dt);

                    continue;
                }

                car.AdvanceManeuver(dt);
                float maximum = car.emergencyBrake ? -7.6f : car.targetAcceleration;
                float response = car.emergencyBrake ? 54 : maximum < -4 ? 29 : 6.2f;

                car.acceleration = Mathf.MoveTowards(car.acceleration, maximum, response * dt);

                if (car.speed == 0 && car.acceleration <= 0 && car.destination == null && car.visible)
                {
                    car.brakeRelease = time + .19f;
                    car.braking = true;
                    car.holdingBrake = car.acceleration == maximum && car.cooldown == 0 &&
                        !car.assigned && !car.emergencyBrake;

                    continue;
                }

                float velocity = Mathf.Clamp(car.speed + car.acceleration * dt, 0, car.cruise + .8f);
                float metres = .5f * (velocity + car.speed) * dt;
                float distance = car.MoveAlong(metres);

                car.speed = velocity;

                if (car.acceleration < -.57f || car.speed < .25f || car.emergencyBrake)
                {
                    car.brakeRelease = time + .19f;
                }

                car.braking = time < car.brakeRelease;

                if (distance >= car.lane.length && car.initial.entry != null)
                {
                    car.Restore();
                    PlaceFeeder(car, 1, vehicle);

                    continue;
                }

                if (distance >= car.lane.length && car.lane.block == null)
                {
                    car.Restore();
                    distance = car.lane.entryOffset - 10 - car.decisions.ReturnDelay(48);
                }

                float entry = car.lane.entryOffset;
                bool arriving = car.travel < entry && distance >= entry;

                if (arriving && EntryBusy(car, vehicle))
                {
                    distance = entry - .5f;
                    car.speed = 0;
                }

                Vector2 original = car.direction;
                float step = distance - car.travel;

                if (step == 0 && car.destination == null)
                {
                    continue;
                }

                car.Advance(distance);

                if (arriving && car.visible)
                {
                    spatial.Arrive(car);
                }

                if (step > 0 && metres > 0 && car.visible)
                {
                    float curve = Plan.Cross(car.direction, original) / metres;
                    float responseRate = Mathf.Min(1, dt * 11);

                    car.rolling += metres;
                    car.curvature = Mathf.Lerp(car.curvature, Mathf.Clamp(curve, -.21f, .21f), responseRate);
                }
            }

            ReceiveTraffic(vehicle, time);
            Hazard.AfterMotion(vehicle, time);
        }

        bool EntryBusy(TrafficCar car, Vehicle vehicle)
        {
            TrafficPath lane = car.lane;
            Vector2 first = lane.At(lane.entryOffset);
            Vector2 delta = vehicle.Position - first;
            float along = Vector2.Dot(delta, lane.axis);

            if (lane.entry != null && delta.sqrMagnitude < 55 * 55)
            {
                return true;
            }

            if (along > -8 && along < 32 && Mathf.Abs(Vector2.Dot(delta, lane.right)) < 2.7f)
            {
                return true;
            }

            float approach = car.speed;

            foreach (var other in Around(first))
            {
                if (!other.visible || other.travel - lane.entryOffset > 44 || !lane.OccupiedBy(other))
                {
                    continue;
                }

                // Stage one journey at a time behind an existing queue. A
                // distant driver must be able to enter at that queue's pace.
                float gap = other.travel - lane.entryOffset - other.halfLength - car.halfLength - car.standstillGap;

                if (gap < 1.8f || lane.entry != null && other.travel < 22)
                {
                    return true;
                }

                float following = gap / car.headway;
                float closing = other.speed + gap * .52f;

                approach = Mathf.Min(approach, Mathf.Min(following, closing));
            }

            if (approach < car.speed)
            {
                car.speed = approach;
                car.acceleration = 0;
                car.targetAcceleration = 0;
            }

            return false;
        }

        // A moving platoon hides the back of a stationary queue. Reserve the
        // space those cars will occupy after braking, including standstill gaps.
        static bool BoxWillFill(TrafficCar car, float before, float required)
        {
            if (car.turn != null || car.destination != null)
            {
                return false;
            }

            float exit = car.travel + car.halfLength + before;
            float back = float.PositiveInfinity;
            float lastPosition = float.PositiveInfinity;

            foreach (TrafficCar other in car.neighbors)
            {
                if (!other.visible || !car.AheadOn(other.lane, other.travel) || other.travel <= exit ||
                    other.turn != null || other.InBay)
                {
                    continue;
                }

                float rear = other.travel - other.halfLength;

                if (other.acceleration < -1.7f && other.speed < 9)
                {
                    float braking = Mathf.Min(4.3f, -other.acceleration);

                    rear += other.speed * other.speed / (2 * braking);
                }
                else if (other.speed >= 1.3f || other.acceleration >= .21f)
                {
                    continue;
                }

                if (rear < back)
                {
                    back = rear;
                    lastPosition = other.travel;
                }
            }

            if (float.IsPositiveInfinity(back))
            {
                return false;
            }

            float available = back - exit - required;

            foreach (TrafficCar other in car.neighbors)
            {
                if (other.visible && car.AheadOn(other.lane, other.travel) && other.travel > car.travel &&
                    other.travel < lastPosition && other.turn == null && !other.InBay)
                {
                    available -= 2 * other.halfLength + other.standstillGap;
                }
            }

            return available < 0;
        }

        // A queue can advance into an intersection and stop again after
        // the entry signal is behind us. Do not move the last few metres
        // onto a zebra if there is nowhere for the rear bumper to go.
        void KeepExitFree(TrafficCar car, Vector2 front, ref float gap, ref float leader)
        {
            // A gap measured bumper to bumper can stay almost constant while a
            // tightly packed row starts and stops a few metres farther along.
            // Wait for the rear of our own vehicle to fit beyond the zebra.
            bool crossingTurn = car.turn?.stop != null && car.turn.stop.Distance(front) < 0;
            bool rollingQueue = car.aheadCar != null && leader < 5.45f && gap < 8.8f;
            var frontCar = car.aheadCar;

            // A single car can accelerate into a short opening and stop
            // again. Keep the crossing clear while the next row is stopped.
            bool shortOpening = frontCar?.aheadCar != null && leader < 7.4f &&
                frontCar.aheadCar.speed < 2.2f && frontCar.clearRoad < 18 &&
                car.speed < 5 && gap < 13;

            // The front of a coach can enter a crossing while the slowing
            // leader is still faster. Check clearance for the full body.
            bool coach = car.kind == BodyKind.Bus && car.aheadCar != null &&
                car.aheadCar.acceleration < -.48f && leader < 6.4f && gap < 14;
            bool closing = car.aheadCar != null && car.aheadCar.acceleration < -.7f &&
                leader + 1.65f * car.aheadCar.acceleration < 5.45f &&
                leader < car.speed && gap < 1.25f * car.speed + 2;

            // Once inside a protected turn the leader slows to round the bend.
            // Keep following its actual bumper. A second, imaginary stop at
            // the entrance can put us on the crossing when the arrow ends.
            bool sameArrow = car.turn?.left == true && car.aheadCar?.turn == car.turn;

            if ((crossingTurn || sameArrow) && leader > 1.3f)
            {
                return;
            }

            if (car.speed > (closing ? 9.5f : 7) || leader > 3.2f && !rollingQueue && !shortOpening && !closing && !coach ||
                gap > 36 || gap < .5f ||
                car.lane.entry != null && car.aheadCar == null ||
                car.turn != null && car.turn.begin - car.travel < gap + car.halfLength)
            {
                return;
            }

            var axis = car.Axis;
            float clearance = car.halfLength * 2 + car.standstillGap + 3.2f;
            float approach = closing ? Mathf.Max(2.4f, leader * .81f) : 2.4f;

            // A moving car still travels while it brakes. Even assuming a
            // firm 5.2 m/s² stop, its rear may clear the entire refuge. Do
            // not create an emergency stop on the stripes in that case.
            float roll = closing || coach ? leader * leader / 10.4f : 0;

            foreach (var crossing in network.Crossings.At(front))
            {
                Vector2 start = crossing.a.Position;
                Vector2 across = crossing.b.Position - start;
                float determinant = Plan.Cross(axis, across);

                if (Mathf.Abs(determinant) < 6)
                {
                    continue;
                }

                float ahead = Plan.Cross(start - front, across) / determinant;

                if (ahead < 2.4f || ahead > gap + approach || gap + roll > ahead + clearance)
                {
                    continue;
                }

                // If the queue only starts slowing as the nose reaches
                // the zebra, braking for its near edge can strand us across
                // it. Keep following the moving leader when there is still
                // space for the whole car after both vehicles brake.
                float braking = car.speed * (.22f + car.speed / 11);
                float needed = ahead + 2 * car.halfLength + car.standstillGap;

                if (closing && ahead < braking + .55f && gap + roll > needed)
                {
                    continue;
                }

                float fraction = Plan.Cross(start - front, axis) / determinant;

                if (fraction >= -.04f && fraction <= 1.04f)
                {
                    gap = Mathf.Max(.25f, ahead - 2.6f);
                    leader = 0;
                }
            }
        }

        static bool CannotEnterTurn(TrafficCar car, float time, float distance, float remaining)
        {
            var turn = car.turn;

            if (turn.stop == car.yieldAt)
            {
                return true;
            }

            // The bumper slows for the curve even when the road ahead is clear.
            // Project the approach speed at the stop bar, including an initial
            // pull-away from a queue. Preserve a decision to wait for this phase.
            float approach = Mathf.Max(0, turn.begin - car.travel - distance - 3.6f);
            float cap = Mathf.Sqrt(turn.cornerSpeed * turn.cornerSpeed + 3.3f * approach);
            float gain = 2 * Mathf.Clamp(car.acceleration, 0, car.pullAway) * distance;
            float rolling = Mathf.Sqrt(Mathf.Max(0, car.speed * car.speed + gain));
            float mean = .5f * (car.speed + Mathf.Min(rolling, cap));
            float arrival = distance / Mathf.Max(1, mean);

            float needed = turn.EntryZebra - car.travel + car.halfLength + 2.4f;

            if (needed > 0 && distance > .25f * car.speed + car.speed * car.speed / 8)
            {
                var walk = turn.stop.node.WalkAt(turn.stop.IncomingZebra, time);
                float pace = Mathf.Max(2.5f, Mathf.Min(cap, car.speed));

                if (walk.nextIn > 0 && needed / pace + .82f > walk.nextIn)
                {
                    return true;
                }
            }

            // The phase margin is for planning a comfortable stop. Inside
            // braking distance, keep going if the front can still cross on
            // the arrow. A queue, a person or an earlier stop decision wins.
            float braking = .36f * car.speed + car.speed * car.speed / 7;
            float buffer = car.speed > 2 && distance < braking
                ? .22f
                : .74f + .38f * car.patience;

            return arrival + buffer > remaining;
        }

        void PlanSpeed(TrafficCar car, Vehicle vehicle, float time)
        {
            if (car.lane.block != null)
            {
                PlanBlock(car, vehicle, time);

                return;
            }

            if (!car.visible)
            {
                car.targetAcceleration = car.lane.entry != null && car.speed > 2.9f ? 0 : car.pullAway;

                return;
            }

            float speed = car.speed;
            float free = car.pullAway;
            float limit = Mathf.Min(car.speedCap, car.cruise);
            float gap = 200;
            float stopRoom = float.PositiveInfinity;
            float receivingGap = 95;
            float receivingSpeed = car.cruise;
            float leader = car.cruise;

            car.aheadCar = null;
            ChooseStream(car);
            ChoosePocket(car);

            if (car.lane.inner != null && car.turn == null &&
                car.travel > car.lane.taper + TrafficPath.Widening)
            {
                car.indicator = 0;
            }

            var front = car.pos + car.Axis * car.halfLength;
            var gate = car.Bending ? null : car.lane.NextGate(front);

            // After the stop bar the turn still owns our trajectory. The next
            // light on the straight continuation does not control this car.
            if (car.turn != null && (car.turn.stop != gate || car.turn.reversal != null))
            {
                gate = null;
            }

            PickTurn(car, gate, vehicle, time);

            bool waitingAtLine = gate != null && car.yieldAt == gate;

            if (car.service != null)
            {
                ServiceCurb(car, time, vehicle, ref gap, ref leader);
            }

            if (car.kind == BodyKind.Bus && !car.assigned)
            {
                car.ServeStop(time, ref gap, ref leader, vehicle);
            }

            // A car ahead may be closer than our stop but keep driving.
            // Keep the independent brake target for the booked berth.
            if (leader == 0)
            {
                stopRoom = gap;
            }

            if (car.lane.mergeInto != null && car.destination == null)
            {
                float distance = car.lane.length - car.travel;
                float buffer = 25 + car.halfLength;

                gap = Mathf.Min(gap, distance - buffer);
                leader = 0;
            }

            if (car.lane.guide?.avenue?.Limit(car.pos + car.Axis * 18) == 30)
            {
                limit = Mathf.Min(limit, 8.25f);
            }

            if (car.lane.entry != null)
            {
                ApproachMainRoad(car, vehicle, time, ref limit, ref gap, ref leader);
            }
            else if (car.turn?.reversal != null)
            {
                PlanReturn(car, vehicle, time, ref limit, ref stopRoom, ref gap, ref leader);
            }
            else if (car.turn != null)
            {
                TurnSpeed(car, vehicle, time, ref limit, ref gap, ref leader);
            }

            if (car.lane.humps.Length > 0 && !car.Bending)
            {
                limit = car.lane.PaceAt(car.travel, limit, car.patience);
            }

            float v = speed / Mathf.Max(.5f, limit);
            float acceleration = free * (1 - v * v * v * v);

            // A decision to continue on yellow no longer applies when the queue
            // prevented entry. Recheck the light before the car can roll again.
            if (gate != null && gate == car.committed)
            {
                float remaining = gate.Distance(front);
                float stop = .16f * speed + speed * speed / 9.2f;
                float entryTime = remaining / Mathf.Max(.9f, speed);
                var arrival = gate.At(time + entryTime + .09f);
                bool delayed = arrival == LightState.Red || arrival == LightState.Left;

                if (remaining > .12f && (speed < .9f || delayed && remaining > stop + .7f))
                {
                    car.committed = null;
                    car.yieldAt = gate;
                }
            }

            if (gate != car.passingZebra)
            {
                car.passingZebra = null;
            }

            if (gate != null && gate != car.committed)
            {
                float distance = gate.Distance(front);
                var state = gate.At(time);

                bool leftOnly = car.turn?.stop == gate && car.turn.left;
                bool mustStop = leftOnly ? !gate.LeftAt(time) : state != LightState.Green;

                if (state == LightState.Red && car.turn?.stop == gate && !leftOnly)
                {
                    // A wide turn into the median crosses several streams.
                    // Do not accept a gap in just the receiving lane on red.
                    mustStop = car.turn.Scheduled || !MayTurnAfterStop(car, vehicle, distance, time);
                }

                if (leftOnly && !mustStop)
                {
                    float remaining = gate.LeftRemaining(time);

                    mustStop = remaining < 5.8f && CannotEnterTurn(car, time, distance, remaining);

                    float stopping = .32f * speed + speed * speed / 8;

                    if (!mustStop && distance < 42 && (speed < 1 || distance > stopping))
                    {
                        mustStop = LeftExitFull(car, time) || car.turn.ExitOpensToPedestrians(car, time);
                    }
                }

                if (!mustStop && car.turn?.stop == gate && !leftOnly && distance < 40)
                {
                    mustStop = WaitForTurnCrossings(car, time, distance);
                }

                if (!mustStop)
                {
                    car.yieldAt = null;
                }
                else if (!leftOnly && state == LightState.Yellow && gate != car.yieldAt &&
                    distance < speed * .55f + speed * speed / 8)
                {
                    car.committed = gate;
                }
                else
                {
                    // A driver who already decided to stop may not change their mind
                    // half way through yellow just because the gap has become smaller.
                    bool startingToBrake = car.yieldAt != gate;
                    float stoppingRoom = gate.StoppingRoom(distance, car.direction);

                    if (gate.UpstreamZebra > 0)
                    {
                        // A light can change as a vehicle reaches a zebra
                        // upstream of the actual bar. If a comfortable stop
                        // there is no longer possible, clear it to the bar.
                        float brakeOnset = .38f * speed + speed * speed / 6.7f;

                        if (startingToBrake && speed > 1.8f && stoppingRoom < brakeOnset)
                        {
                            car.passingZebra = gate;
                        }

                        if (car.passingZebra == gate)
                        {
                            stoppingRoom = gate.RoomAlongLane(distance, car.direction);
                        }
                    }

                    car.yieldAt = gate;
                    stopRoom = Mathf.Min(stopRoom, stoppingRoom);

                    if (stoppingRoom <= gap)
                    {
                        gap = stoppingRoom;
                        leader = 0;
                    }
                }
            }

            if (gate != car.committed)
            {
                car.committed = null;
            }

            ulong scan = car.ScanFor(gate);
            int count = car.neighbors.Count;
            var candidates = car.neighbors.Items;
            var axis = car.Axis;
            bool splitPossible = car.turn?.stop != null;
            bool followingLane = !car.Bending && car.lane.entry == null;
            float splitDistance = 0;

            for (int i = 0; i < count; i++)
            {
                var other = candidates[i];

                if ((scan & other.claims) == 0 || !other.visible || other == car)
                {
                    continue;
                }

                // In the uninterrupted part of a lane only the first bumper
                // matters. A request, turn, stop or a lane change still needs
                // the full negotiation below even for a car further away.
                if (followingLane && other.lane == car.lane && other.turn == null &&
                    other.request == null && other.clearing == null)
                {
                    if (other.travel <= car.travel)
                    {
                        continue;
                    }

                    if (car.through == null && car.destination == null && !car.GoingAround &&
                        other.transit == null && other.service == null)
                    {
                        float lower = other.travel - car.travel - (other.halfLength + car.halfLength);

                        // Discard only when a closer bumper is already known.
                        // The exact lane distance follows the original arc below.
                        if (lower > gap + .05f)
                        {
                            continue;
                        }
                    }
                }

                if (gate != null && other.turn != null && gate.Distance(front) > 0 &&
                    BlockedByTurn(car, other, gate, time))
                {
                    // A queue may be moving toward a second junction. Keep
                    // the speed of the nearest bumper even when that next
                    // junction is blocked. The stop line is a separate limit.
                    float bar = gate.Distance(front);

                    stopRoom = Mathf.Min(stopRoom, bar);

                    if (bar <= gap)
                    {
                        gap = bar;
                        leader = 0;
                    }
                }

                if (other.LookingForGap && other.waitForGap > 11 && other.lane.entry.to == car.lane)
                {
                    LeaveRoom(car, other, time, ref gap, ref leader, ref stopRoom);
                }

                var joining = other.Joining;
                bool turningIn = joining != null &&
                    (car.AheadOn(joining, other.turn.exit) || joining == car.destination) &&
                    (other.lane.entry != null || other.travel - other.turn.begin > other.turn.length * .23f);
                var projected = car.through != null && other.travel >= car.through.exit
                    ? car.through.to
                    : car.lane;
                bool split = splitPossible && car.FollowsSplit(other, out splitDistance);
                bool sameStream = split || turningIn || projected.OccupiedBy(other) ||
                    car.destination != null && car.destination.OccupiedBy(other);

                if (other.transit != null && (other.request == car.lane || other.destination == car.lane) &&
                    LeaveBusGap(car, other, time, ref gap, ref leader))
                {
                    continue;
                }

                if (other.request == car.lane && other.requestUntil > time &&
                    car.patience > .33f && car.speed < 12)
                {
                    float distance = Vector2.Dot(other.pos - car.pos, car.Axis) - car.halfLength - other.halfLength;

                    if (distance > 3.5f && distance < 23)
                    {
                        OfferGap(car, other.speed, distance, time, ref acceleration);
                    }
                }

                if (!sameStream)
                {
                    continue;
                }

                // Passing is possible only after the full vehicle has
                // cleared the lane. Keep reserving its path as it pulls in.
                if (other.InBay && car.lane == other.lane && car.service == null)
                {
                    if (other.service != null &&
                        !CurbExit.OffersRoom(other, car, time, other.service.Due))
                    {
                        continue;
                    }

                    if (other.transit != null && car.kind != BodyKind.Bus && car.turn == null &&
                        !other.transit.OffersRoom(other, car, time))
                    {
                        continue;
                    }
                }

                float separation;
                float pace = other.speed;

                if (split)
                {
                    separation = splitDistance;
                }
                else if (turningIn && other.lane.entry != null)
                {
                    // Keep the accepted gap through the first half of the turn.
                    // The entrant can still be more than one lane to our right
                    // and its initial movement is across, not down, our lane.
                    separation = Vector2.Dot(other.pos - car.pos, axis);
                    pace *= Mathf.Max(0, Vector2.Dot(other.Axis, axis));
                }
                else if (car.lane == other.lane && !car.Bending && !other.Bending)
                {
                    if (other.travel <= car.travel)
                    {
                        continue;
                    }

                    separation = car.lane.Between(car.travel, other.travel);
                }
                else if (car.lane == other.lane && car.turn != null && car.turn == other.turn)
                {
                    separation = other.travel - car.travel;
                }
                else if (car.Bending && car.lane == other.lane && other.travel < car.travel ||
                    (car.Bending || other.Bending) && Mathf.Abs(Plan.Cross(other.pos - car.pos, car.Axis)) > 3.7f)
                {
                    continue;
                }
                else
                {
                    separation = Vector2.Dot(other.pos - car.pos, axis);
                }

                if (separation <= 0)
                {
                    continue;
                }

                separation -= other.halfLength + car.halfLength;

                if (car.GoingAround && separation < 28 && car.BesideStop(other, separation))
                {
                    continue;
                }

                // When entering a different queue, the nearest leader
                // can still be driving away in the original lane.
                if (car.destination != null && separation < receivingGap &&
                    (other.lane == car.destination || other.destination == car.destination))
                {
                    receivingGap = separation;
                    receivingSpeed = pace;
                }

                // Look beyond a passing leader. Once a vehicle signals a
                // curb stop, leave room for its tail at the intended berth
                // even while it is still slowing down.
                if (other.CurbBlocked && separation > 0 && other.lane == car.lane &&
                    !car.GoingAround)
                {
                    float pullIn = other.service == null
                        ? 0
                        : Mathf.Max(0, other.service.At - other.travel);

                    stopRoom = Mathf.Min(stopRoom, separation + pullIn);
                }

                if (separation < gap)
                {
                    gap = separation;
                    leader = pace;
                    car.aheadCar = other;
                }
            }

            if (!openApproach && (passingArrival == null || !passingArrival.Contains(car)))
            {
                ConsiderDriver(car, vehicle, time, ref gap, ref leader, ref acceleration);
            }

            ConsiderObstructions(car, ref gap, ref leader);

            if (gate != null && car.committed != gate)
            {
                float before = gate.Distance(front);
                float required = gate.ExitLength + 2 * car.halfLength + car.standstillGap + 1;
                bool blocked = leader < 1.3f && gap > before && gap < before + required;
                var frontCar = car.aheadCar;

                // A prediction made after the last chance to wait at the
                // bar must not stop a left turn on the entrance zebra. Keep
                // responding to any actual obstacles and queues inside.
                float roomToHold = .32f * speed + speed * speed / 8;
                bool canHold = car.turn == null || speed < 1 || before >= roomToHold;

                if (!blocked && gate.WaitAtScramble(car, time, before, gap, leader, waitingAtLine))
                {
                    stopRoom = Mathf.Min(stopRoom, before);
                    car.yieldAt = gate;
                    blocked = gap >= before;
                }

                if (!blocked && canHold && frontCar != null &&
                    frontCar.acceleration < -.65f && leader < 8.5f)
                {
                    // A green light can outlast the space beyond it. Project
                    // the lead car's rear bumper until it comes to rest.
                    float deceleration = Mathf.Min(4.3f, -frontCar.acceleration);
                    float room = gap + leader * leader / (2 * deceleration) - before;

                    blocked = room > 0 && room < required;
                }

                if (before > 0 && before < 39 && (gap > before || leader > 1.3f) && !blocked)
                {
                    blocked = BoxWillFill(car, before, required);
                }

                if (blocked && car.turn?.stop == gate && car.turn.WaitingSpace(car, gap))
                {
                    blocked = false;
                }

                if (before > 0 && before < 39 && blocked)
                {
                    gap = Mathf.Min(gap, before);
                    leader = 0;
                    car.yieldAt = gate;
                }
            }

            if (gate != null && gate != car.passingZebra && gate.UpstreamZebra > 0 && leader < 2.5f)
            {
                float distance = gate.Distance(front);
                float room = gate.StoppingRoom(distance, car.direction);

                if (distance > gate.UpstreamZebra && gap > room && gap < room + 11 + car.halfLength * 2)
                {
                    gap = room;
                    leader = 0;
                }
            }

            KeepExitFree(car, front, ref gap, ref leader);
            car.clearRoad = gap;
            car.lastLeadSpeed = leader;

            if (gap < 95)
            {
                float headway = car.headway * Mathf.Lerp(.67f, 1, Mathf.InverseLerp(.5f, 8, speed));
                float ratio = GapDemand(car, speed, headway, leader, gap);

                if (receivingGap < 95 && receivingGap > gap && receivingSpeed < leader)
                {
                    float merging = GapDemand(car, speed, headway, receivingSpeed, receivingGap);

                    ratio = Mathf.Max(ratio, merging);
                }

                // A leader continuing straight does not release a follower
                // from its own red arrow or a crossing about to open. Keep
                // the stronger of the two brake demands, without adding them.
                if (leader > 0 && stopRoom < 95)
                {
                    float stop = car.standstillGap + speed * headway + speed * speed / 4.6f;

                    ratio = Mathf.Max(ratio, stop / Mathf.Max(.1f, stopRoom));
                }

                acceleration = FollowingAcceleration(car, acceleration, v, ratio, stopRoom);
            }

            if (car.lane.corridorPace != null)
            {
                int stream = car.lane.main ? car.lane.mainIndex / 2 : 1;
                float variation = (1.5f - stream) * 1.1f + (.5f - car.patience) * 3.4f;
                float station = Vector2.Dot(car.lane.axis, car.pos) + 20 + 1.25f * car.speed;
                float moving = car.lane.corridorPace.FreeSpeed(station, variation);
                float target = Mathf.Max(30f, car.lane.limit * 3.6f);

                float pace = car.cruise * moving / target;
                float relative = speed / Mathf.Max(.5f, pace);
                float demand = free * (1 - relative * relative * relative * relative);

                // The profile changes how much throttle to use. Never
                // add this correction to a queue, signal or corner brake.
                acceleration = Mathf.Min(acceleration, Mathf.Max(-.32f, demand));
            }

            bool atLight = gate != null && gate == car.yieldAt && gate.Distance(front) < 5;

            if (car.stopped || car.Boarding || car.service?.Held == true)
            {
                acceleration = -6;
            }
            else if (car.WaitingToStart(time, gap, leader, atLight))
            {
                acceleration = Mathf.Min(acceleration, -speed * 5);
            }

            car.targetAcceleration = Mathf.Clamp(acceleration, -8.9f, free);
        }

        static float GapDemand(TrafficCar car, float speed, float headway, float pace, float gap)
        {
            float approach = speed * (speed - pace) / 4.6f;
            float target = car.standstillGap + Mathf.Max(0, speed * headway + approach);

            return target / Mathf.Max(.1f, gap);
        }

        // The original IDM always subtracts a gap penalty, even when both
        // cars are moving at their desired pace with room to spare. Blend
        // toward the improved IDM on an open stretch of Teheran-ro. A driver
        // still reacts to congestion, brake onset and their own signal.
        float FollowingAcceleration(
            TrafficCar car,
            float wanted,
            float speedRatio,
            float gapRatio,
            float stopRoom)
        {
            float free = car.pullAway;
            float defensive = wanted - free * gapRatio * gapRatio;
            float leader = car.lastLeadSpeed;

            if (leader <= 1 || !car.lane.main || car.turn != null ||
                car.service != null || car.Bending || stopRoom <= 96 || car.clearRoad <= 1.6f)
            {
                return defensive;
            }

            float v = speedRatio;
            float nominal = free * (1 - v * v * v * v);
            float steady = gapRatio >= 1
                ? free * (1 - gapRatio * gapRatio) + Mathf.Min(0, nominal)
                : nominal * (1 - (float)Math.Pow(gapRatio, 2 * free / Mathf.Max(.01f, nominal)));

            var hour = Reference.At(Density, car.lane.axis.y > 0);
            float flow = Mathf.InverseLerp(15, 21.5f, hour.kph);
            float leadBrake = car.aheadCar?.acceleration ?? 0;
            float trust = flow * Mathf.InverseLerp(-3.2f, -.38f, leadBrake);
            float weight = Mathf.InverseLerp(1, 6, leader) * trust * (1 - .33f * car.patience);

            return Mathf.Lerp(defensive, Mathf.Min(wanted, steady), weight);
        }

        void ConsiderDriver(
            TrafficCar car,
            Vehicle vehicle,
            float time,
            ref float gap,
            ref float leader,
            ref float acceleration)
        {
            Vector2 delta = vehicle.Position - car.pos;
            // No queue spans more than 200 m in the current decision.
            if (delta.sqrMagnitude > 214 * 214)
            {
                return;
            }

            float speed = car.speed;
            var axis = car.Axis;
            float along = Vector2.Dot(delta, axis);
            float transverse = Mathf.Abs(Plan.Cross(delta, axis));
            float alignment = Vector2.Dot(vehicle.Forward, axis);
            float angle = Mathf.Abs(Vector2.Dot(vehicle.Right, axis));
            float width = .90f * Mathf.Abs(alignment) + angle * Vehicle.HalfLength;
            float ahead = along - car.halfLength - .93f * angle - Mathf.Abs(alignment) * Vehicle.HalfLength;

            float envelope = car.halfWidth + width + .22f;
            bool entering = false;

            // Project a converging car before it crosses the lane line. An adjacent
            // driver going parallel should not make this queue slow down.
            if (along > 0 && ahead < 45 && transverse < 5.6f && alignment > .62f)
            {
                Vector2 side = Plan.Right(axis);
                float closing = Mathf.Max(1, speed - vehicle.Speed * alignment);
                float horizon = Mathf.Clamp(ahead / closing, 0, 1.45f);
                float lateralSpeed = Vector2.Dot(vehicle.Forward, side) * vehicle.Speed;
                float trend = Mathf.Clamp(.42f * vehicle.Cornering * horizon * horizon, -1.35f, 1.35f);
                float future = Vector2.Dot(delta, side) + horizon * lateralSpeed + trend;

                entering = Mathf.Abs(future) < envelope;
            }
            else if (ahead > 0 && ahead < 38 && transverse < 24 && Mathf.Abs(alignment) < .45f)
            {
                float angleAtCrossing = Plan.Cross(axis, vehicle.Forward);
                float across = Plan.Cross(axis, delta) / angleAtCrossing;
                float center = Plan.Cross(delta, vehicle.Forward) / angleAtCrossing;
                float crossingGap = center - car.halfLength - Vehicle.Width * .5f;

                if (crossingGap > 0 &&
                    CrossesFirst(car, crossingGap, center, across, vehicle.Speed, Vehicle.HalfLength))
                {
                    ahead = crossingGap;
                    entering = true;
                }
            }

            // During our own lane change the player's car can be directly in
            // the receiving lane while it is still far from our current centre.
            if (car.destination != null && along > 0 && ahead < 95)
            {
                var target = car.destination.At(car.travel + along);
                float separation = Mathf.Abs(Vector2.Dot(vehicle.Position - target, car.destination.right));

                entering |= separation < envelope;
            }

            if (along > 0 && ahead < gap && (transverse < envelope || entering))
            {
                gap = ahead;
                leader = Mathf.Max(0, alignment * vehicle.Speed);
                car.aheadCar = null;
            }

            else if (!car.assigned && Mathf.Abs(PlayerSignal) == 1 && alignment > .94f && transverse > envelope &&
                transverse < 4.95f && ahead > 2 && ahead < 20 &&
                PlayerSignal * Vector2.Dot(delta, car.lane.right) < 0 && car.patience > .25f)
            {
                OfferGap(car, vehicle.Speed, ahead, time, ref acceleration);
            }
        }

        public TrafficCar Contact(Vehicle vehicle)
        {
            foreach (var car in Around(vehicle.Position))
            {
                if (car.visible && (vehicle.Position - car.pos).sqrMagnitude < 80 && car.Overlaps(vehicle))
                {
                    return car;
                }
            }

            return null;
        }
    }
}
