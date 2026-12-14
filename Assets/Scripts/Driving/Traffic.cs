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

    public sealed class TrafficPath
    {
        public readonly Vector2 axis;
        public readonly Vector2 right;
        public readonly Vector2 origin;
        public readonly float length;
        public readonly float limit;
        public readonly bool main;
        public readonly bool busLane;
        readonly float[] offsets;
        readonly StopGate[] stops;

        public TrafficPath(
            Ground ground, Junctions network, Vector2 from, Vector2 to,
            float cruise, Func<Vector2, float> lateral, bool main = false, bool busLane = false)
        {
            origin = from;
            length = (to - from).magnitude;
            limit = cruise;
            axis = (to - from).normalized;
            right = Plan.Right(axis);
            this.main = main;
            this.busLane = busLane;
            offsets = new float[Mathf.CeilToInt(length / 3) + 1];

            var nearPaint = new float[offsets.Length];

            for (int i = 0; i < offsets.Length; i++)
            {
                Vector2 point = origin + axis * (i * 3);
                float guide = lateral(point);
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

            for (int i = 0; i < offsets.Length; i++)
            {
                float total = 0;

                for (int j = -3; j <= 3; j++)
                {
                    total += nearPaint[Mathf.Clamp(i + j, 0, offsets.Length - 1)] * (4 - Mathf.Abs(j));
                }

                offsets[i] = total / 16f;
            }

            var relevant = new List<StopGate>();

            foreach (var gate in network.Gates)
            {
                float at = Along(gate.point);

                if (at >= 0 && at <= length && gate.Covers(At(at), axis))
                {
                    relevant.Add(gate);
                }
            }

            relevant.Sort((a, b) => Along(a.point).CompareTo(Along(b.point)));
            stops = relevant.ToArray();
        }

        public float Along(Vector2 pos)
        {
            return Vector2.Dot(pos - origin, axis);
        }

        public Vector2 At(float travel)
        {
            float u = Mathf.Clamp(travel / 3, 0, offsets.Length - 1.001f);
            int i = (int)u;
            float offset = Mathf.Lerp(offsets[i], offsets[i + 1], u - i);

            return origin + travel * axis + right * offset;
        }

        public Vector2 Direction(float travel)
        {
            return (At(travel + 2) - At(travel - 2)).normalized;
        }

        public StopGate NextGate(Vector2 front)
        {
            foreach (var gate in stops)
            {
                if (gate.Distance(front) > -.04f)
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
        public readonly TrafficPath initial;
        public readonly BodyKind kind;
        public readonly int color;
        public readonly float halfLength;
        public readonly float halfWidth;
        public readonly float cruise;
        public readonly float headway;
        public readonly float pullAway;
        public readonly float reaction;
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

        public TrafficCar(TrafficPath lane, BodyKind kind, int color, float cruise, System.Random drivers)
        {
            this.lane = lane;
            initial = lane;
            this.kind = kind;
            this.color = color;
            this.cruise = cruise;

            float patience = (float)drivers.NextDouble();
            bool bus = kind == BodyKind.Bus;

            headway = (bus ? 1.46f : 1.13f) + .43f * patience;
            pullAway = (bus ? 1.26f : 1.78f) + (1 - patience) * (bus ? .3f : .77f);
            reaction = .43f + .46f * (float)drivers.NextDouble() + .18f * patience;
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
            if (speed < .085f && gap < 4.5f && leadSpeed < .14f)
            {
                float delay = atLight ? reaction : reaction * .51f;

                releaseTime = time + delay;
            }

            return time < releaseTime;
        }

        public void Locate(float distance)
        {
            travel = distance;
            pos = lane.At(distance);
            direction = lane.Direction(distance);
            visible = distance >= 0 && distance < lane.length;
            ApplyLaneChange();
        }

        public bool Overlaps(Vehicle vehicle)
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
        readonly System.Random random;
        readonly System.Random drivers;
        readonly Ground ground;
        readonly Junctions network;
        float thinkIn;

        public Traffic(
            Ground ground, Junctions junctions, int seed = 3157,
            TrafficDensity density = TrafficDensity.Normal, bool includeRider = false)
        {
            this.ground = ground;
            network = junctions;
            Density = density;
            HasRider = includeRider;
            random = new System.Random(seed);
            drivers = new System.Random(seed ^ 0x05d2754f);

            CreateMainRoad();
            CreateCrossStreets();
            CreateTurns();
        }

        void CreateMainRoad()
        {
            for (int i = 0; i < 4; i++)
            {
                int lane = i;

                Add(new Vector2(0, -205), new Vector2(0, 2985), 13.4f, 119 + 7 * i,
                    p => Eastbound(p.y, lane), main: true, bus: i == 3);
                Add(new Vector2(0, 2960), new Vector2(0, -198), 13.3f, 128 + 6 * i,
                    p => 3.86f + 3.1f * lane - Mathf.InverseLerp(690, 1920, p.y) * .79f,
                    main: true, bus: i == 3);
            }
        }

        static float Eastbound(float station, int lane)
        {
            float offset = 4.08f + 3.11f * lane + Mathf.InverseLerp(900, 1950, station) * .85f;

            if (station < -26)
            {
                return Mathf.Lerp(offset, 2.36f + 3.15f * lane, Mathf.InverseLerp(-97, -36, station));
            }

            // The median widens and then narrows just east of Gangnam Station.
            float beyond = 5.53f + 2.98f * lane;

            if (station <= 41)
            {
                return Mathf.Lerp(2.36f + 3.15f * lane, beyond, Mathf.InverseLerp(-26, 15, station));
            }

            return Mathf.Lerp(beyond, offset, Mathf.InverseLerp(47, 79, station));
        }

        void CreateCrossStreets()
        {
            Cross(321, 103, 9, 61, LaneGuide.Gukgiwon);
            Cross(875, 198, 12, 67, LaneGuide.YeoksamStation);
            Cross(875, 190, 11, 89, LaneGuide.YeoksamStation, 2);
            Cross(2741, 205, 11, 80, LaneGuide.Posco);

            for (int i = 0; i < 2; i++)
            {
                int slot = 2 * i;

                Cross(1429, 135, 12, 91, LaneGuide.Eonju, slot, 626, 81);
                Cross(2019, 137, 10, 106, LaneGuide.Seolleung, slot, 622, 101);

                Add(new Vector2(0, 1280), new Vector2(0, 2140), 9.7f, 105,
                    p => 484 + LaneGuide.Yeoksam.Sample(p.y, slot));
                Add(new Vector2(0, 2140), new Vector2(0, 1280), 9.7f, 115,
                    p => -484 - LaneGuide.Yeoksam.Sample(p.y, slot + 1));
            }

            Add(new Vector2(189, 1925), new Vector2(189, 2120), 8.7f, 70,
                p => LaneGuide.Jinseon.Sample(p.y, 0));
            Add(new Vector2(189, 2120), new Vector2(189, 1925), 8.7f, 79,
                p => -LaneGuide.Jinseon.Sample(p.y, 1));
        }

        public static float SouthCenter(float z)
        {
            var guide = LaneGuide.Yeoksam;

            return 484 + .5f * (guide.Sample(z, 2) + guide.Sample(z, 3));
        }

        void Cross(
            float z, float north, float speed, float spacing, LaneGuide guide,
            int slot = 0, float south = 0, float returnSpacing = 0)
        {
            var start = new Vector2(-north, z);
            var end = new Vector2(south > 0 ? south : north, z);
            float inbound = returnSpacing > 0 ? returnSpacing : spacing;

            Add(start, end, speed, spacing, p => -guide.Sample(p.x, slot));
            Add(end, start, speed, inbound, p => guide.Sample(p.x, slot + 1));
        }

        void Add(
            Vector2 from, Vector2 to, float speed, float spacing,
            Func<Vector2, float> lateral, bool main = false, bool bus = false)
        {
            var path = new TrafficPath(ground, network, from, to, speed, lateral, main, bus);
            float factor = Density switch
            {
                TrafficDensity.Light => .58f,
                TrafficDensity.Busy => main ? 1.94f : 1.38f,
                _ => 1,
            };
            int count = Mathf.Max(2, Mathf.RoundToInt(path.length * factor / spacing));

            Paths.Add(path);

            for (int i = 0; i < count; i++)
            {
                int variation = random.Next(10);
                var kind = variation < 3 ? BodyKind.Suv : variation == 4 ? BodyKind.Taxi : BodyKind.Sedan;

                if (bus && i % 7 == 1)
                {
                    kind = BodyKind.Bus;
                }

                float cruise = speed * (.8f + .21f * (float)random.NextDouble());

                if (HasRider && Paths.Count == 3 && i == 1)
                {
                    kind = BodyKind.Scooter;
                    cruise = 16.25f;
                }

                var car = new TrafficCar(path, kind, random.Next(14), cruise, drivers);

                Cars.Add(car);
            }
        }

        public void Reset(
            Vehicle vehicle, float time, Incident incident = Incident.None,
            System.Random situations = null)
        {
            foreach (var car in Cars)
            {
                car.Restore();
            }

            int i = 0;

            foreach (var path in Paths)
            {
                int end = i + 1;

                while (end < Cars.Count && Cars[end].lane == path)
                {
                    end++;
                }

                int count = end - i;
                float segment = path.length / count;
                float phase = (float)random.NextDouble() * .54f;
                int first = i;

                for (; i < end; i++)
                {
                    var car = Cars[i];
                    float distance = (i - first + phase + .37f * (float)random.NextDouble()) * segment;

                    car.Locate(distance);
                    car.committed = null;
                    car.acceleration = 0;
                    car.braking = false;
                    car.speed = car.cruise * .78f;

                    if (path.InJunction(car.pos, car.halfLength) || OverCrossing(car) ||
                        network.Closest(car.pos, path.main ? 32 : 24) != null ||
                        Vector2.Distance(car.pos, vehicle.Position) < 20)
                    {
                        car.Locate(-12 - 16 * (i - first));
                        car.speed = 0;

                        continue;
                    }

                    var gate = path.NextGate(car.pos);

                    if (gate != null && gate.Distance(car.pos) < 40 && gate.At(time) != LightState.Green)
                    {
                        car.speed = 0;
                        car.braking = true;
                    }
                }
            }

            thinkIn = 0;
            driverIndex = 0;
            Hazard.Begin(this, incident, time, vehicle, situations ?? random);
        }

        bool OverCrossing(TrafficCar car)
        {
            // Crosswalks on the far side can extend beyond the nominal junction.
            foreach (var walk in ground.Road.walks)
            {
                if (Plan.DistanceTo(walk.a.Position, walk.b.Position, car.pos) < car.halfLength + 2.5f)
                {
                    return true;
                }
            }

            return false;
        }

        public void ClearNear(Vector2 point)
        {
            foreach (var car in Cars)
            {
                if (Vector2.SqrMagnitude(car.pos - point) < 13 * 13)
                {
                    car.Restore();
                    car.Locate(-18 - random.Next(100));
                    car.speed = 0;
                }
            }
        }

        public void Step(Vehicle vehicle, float time, float dt)
        {
            Hazard.BeforeMotion(this, vehicle, time, dt);
            thinkIn -= dt;

            if (thinkIn <= 0)
            {
                thinkIn = .075f;

                foreach (var car in Cars)
                {
                    PlanSpeed(car, vehicle, time);
                }

                ConsiderLaneChange(vehicle);
            }

            foreach (var car in Cars)
            {
                car.AdvanceManeuver(dt);
                float maximum = car.emergencyBrake ? -7.6f : car.targetAcceleration;
                float response = car.emergencyBrake ? 54 : maximum < -4 ? 29 : 6.2f;

                car.acceleration = Mathf.MoveTowards(car.acceleration, maximum, response * dt);

                float velocity = Mathf.Clamp(car.speed + car.acceleration * dt, 0, car.cruise + .8f);
                float distance = car.travel + .5f * (velocity + car.speed) * dt;

                car.speed = velocity;
                car.braking = car.acceleration < -.65f || car.speed < .25f;

                if (distance >= car.lane.length)
                {
                    distance = -10 - random.Next(48);
                    car.Restore();
                }

                if (car.travel < 0 && distance >= 0 && EntryBusy(car))
                {
                    distance = -.5f;
                    car.speed = 0;
                }

                Vector2 original = car.direction;
                float step = distance - car.travel;

                car.Advance(distance);

                if (step > 0 && car.visible)
                {
                    float curve = Plan.Cross(car.direction, original) / step;
                    float responseRate = Mathf.Min(1, dt * 11);

                    car.rolling += step;
                    car.curvature = Mathf.Lerp(car.curvature, Mathf.Clamp(curve, -.21f, .21f), responseRate);
                }
            }

            Hazard.AfterMotion(vehicle, time);
        }

        bool EntryBusy(TrafficCar car)
        {
            foreach (var other in Cars)
            {
                if (other.lane == car.lane && other.travel >= 0 && other.travel < 22)
                {
                    return true;
                }
            }

            return false;
        }

        void PlanSpeed(TrafficCar car, Vehicle vehicle, float time)
        {
            float speed = car.speed;
            float free = car.pullAway;
            float limit = Mathf.Min(car.speedCap, car.cruise);
            float gap = 200;
            float leader = car.cruise;

            if (!car.visible)
            {
                car.targetAcceleration = free;

                return;
            }

            var front = car.pos + car.Axis * car.halfLength;
            var gate = car.Bending ? null : car.lane.NextGate(front);

            PickTurn(car, gate);

            if (car.kind == BodyKind.Bus && !car.assigned)
            {
                car.ServeStop(time, ref gap, ref leader);
            }

            if (Navigation.SpeedLimit(car.pos + car.Axis * 18) == 30)
            {
                limit = Mathf.Min(limit, 8.25f);
            }

            if (car.turn != null)
            {
                TurnSpeed(car, vehicle, ref limit, ref gap, ref leader);
            }

            float v = speed / Mathf.Max(.5f, limit);
            float acceleration = free * (1 - v * v * v * v);

            if (gate != null && gate != car.committed)
            {
                float distance = gate.Distance(front);
                var state = gate.At(time);

                bool leftOnly = car.turn != null && car.turn.left;
                bool mustStop = state != (leftOnly ? LightState.Left : LightState.Green);

                if (leftOnly && !mustStop)
                {
                    float available = gate.node.ArrowRemaining(time);
                    float arrival = distance / Mathf.Max(1, speed);

                    // Do not enter at the end of a protected arrow when still in a queue.
                    mustStop = available < 2.7f && arrival + .17f > available;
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
                    car.yieldAt = gate;
                    gap = Mathf.Min(distance, gap);
                    leader = 0;
                }
            }

            if (gate != car.committed)
            {
                car.committed = null;
            }

            foreach (var other in Cars)
            {
                if (!other.visible || other == car)
                {
                    continue;
                }

                if (gate != null && other.turn != null && gate.Distance(front) > 0 &&
                    BlockedByTurn(car, other, gate))
                {
                    gap = Mathf.Min(gap, gate.Distance(front));
                    leader = 0;
                }

                bool turningIn = other.Bending && other.turn.to == car.lane &&
                    other.travel - other.turn.begin > other.turn.length * .23f;
                bool sameStream = turningIn || other.lane == car.lane || other.lane == car.destination ||
                    other.destination == car.lane ||
                    other.destination != null && other.destination == car.destination;

                if (!sameStream)
                {
                    continue;
                }

                float separation = Vector2.Dot(other.pos - car.pos, car.Axis);

                if (car.lane == other.lane && car.turn != null && car.turn == other.turn)
                {
                    separation = other.travel - car.travel;
                }
                else if (car.Bending && car.lane == other.lane && other.travel < car.travel ||
                    (car.Bending || other.Bending) && Mathf.Abs(Plan.Cross(other.pos - car.pos, car.Axis)) > 3.7f)
                {
                    continue;
                }

                if (separation <= 0)
                {
                    continue;
                }

                separation -= other.halfLength + car.halfLength;

                if (separation < gap)
                {
                    gap = separation;
                    leader = other.speed;
                }
            }

            Vector2 delta = vehicle.Position - car.pos;
            float along = Vector2.Dot(delta, car.Axis);
            float transverse = Mathf.Abs(Plan.Cross(delta, car.Axis));
            float alignment = Vector2.Dot(vehicle.Forward, car.Axis);
            float angle = Mathf.Abs(Vector2.Dot(vehicle.Right, car.Axis));
            float width = .90f * Mathf.Abs(alignment) + angle * Vehicle.HalfLength;
            float ahead = along - car.halfLength - .93f * angle - Mathf.Abs(alignment) * Vehicle.HalfLength;

            float envelope = car.halfWidth + width + .22f;
            bool entering = false;

            // Project a converging car before it crosses the lane line. An adjacent
            // driver going parallel should not make this queue slow down.
            if (along > 0 && ahead < 45 && transverse < 5.6f && alignment > .62f)
            {
                Vector2 side = Plan.Right(car.Axis);
                float closing = Mathf.Max(1, speed - vehicle.Speed * alignment);
                float horizon = Mathf.Clamp(ahead / closing, 0, 1.45f);
                float lateralSpeed = Vector2.Dot(vehicle.Forward, side) * vehicle.Speed;
                float trend = Mathf.Clamp(.42f * vehicle.Cornering * horizon * horizon, -1.35f, 1.35f);
                float future = Vector2.Dot(delta, side) + horizon * lateralSpeed + trend;

                entering = Mathf.Abs(future) < envelope;
            }
            else if (ahead > 0 && ahead < 38 && transverse < 24 && Mathf.Abs(alignment) < .45f)
            {
                float across = Vector2.Dot(delta, vehicle.Forward);

                entering = CrossesFirst(car, ahead, along, across, vehicle.Speed, Vehicle.HalfLength);
            }

            if (along > 0 && ahead < gap && (transverse < envelope || entering))
            {
                gap = ahead;
                leader = Mathf.Max(0, alignment * vehicle.Speed);
            }

            ConsiderObstructions(car, ref gap, ref leader);

            if (gate != null && car.committed != gate)
            {
                float before = gate.Distance(front);
                float toCenter = Vector2.Dot(gate.node.center - gate.point, gate.forward);
                float farSide = toCenter + (gate.node.full ? 17 : 12);
                float required = farSide + 2 * car.halfLength + 2;
                bool stoppedQueue = leader < 1.3f && gap > before && gap < before + required;

                if (before > 0 && before < 38 && stoppedQueue)
                {
                    gap = before;
                    leader = 0;
                }
            }

            if (gap < 95)
            {
                float target = 1.94f + Mathf.Max(0, speed * car.headway + speed * (speed - leader) / 4.6f);
                float ratio = target / Mathf.Max(.1f, gap);

                acceleration -= free * ratio * ratio;
            }

            bool atLight = gate != null && gate == car.yieldAt && gate.Distance(front) < 5;

            if (car.stopped || car.Boarding)
            {
                acceleration = -6;
            }
            else if (car.WaitingToStart(time, gap, leader, atLight))
            {
                acceleration = Mathf.Min(acceleration, -speed * 5);
            }

            car.targetAcceleration = Mathf.Clamp(acceleration, -8.9f, free);
        }

        public TrafficCar Contact(Vehicle vehicle)
        {
            foreach (var car in Cars)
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
