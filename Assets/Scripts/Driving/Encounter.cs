using System;
using UnityEngine;
using Random = System.Random;

namespace SeoulDrive
{
    public enum Incident
    {
        None, SuddenStop, CutIn, Crossing, Mixed, Passing,
    }

    public sealed partial class Encounter
    {
        public Incident Kind { get; private set; }
        public bool Active => onset >= 0 && !Completed;
        public bool Completed { get; private set; }
        public bool PedestrianVisible { get; private set; }
        public Vector2 Person { get; private set; }
        public float Reaction { get; private set; }
        public float BusClearDelay { get; private set; } = -1;
        public float DistanceAtClear { get; private set; }
        public float EntrySpeed { get; private set; }
        public float ClosestGap { get; private set; }
        public float PeakBraking { get; private set; }
        public bool Avoided { get; private set; }
        public TrafficCar Actor { get; private set; }
        public bool TestBypassed { get; private set; }
        public float Elapsed { get; private set; }
        public float Onset => onset;
        public bool Yielded { get; private set; }
        public bool PassedClose { get; private set; }

        float onset = -1;
        float brakeDuration;
        float threshold;
        float triggerStation;
        float pedestrianSpeed;
        bool approaching;
        bool mixed;
        bool leadChangingLane;
        float nextSearch;
        int targetIndex;
        float earliest;

        public string Title => Kind switch
        {
            Incident.SuddenStop => "앞차 급제동",
            Incident.CutIn => "옆 차 끼어들기",
            Incident.Crossing => "가려진 횡단보도",
            Incident.Passing => "사각지대와 이륜차",
            _ => "일반 주행",
        };

        public void Begin(Traffic traffic, Incident request, float now, Vehicle user, Random random)
        {
            mixed = request == Incident.Mixed;
            Kind = mixed ? (Incident)random.Next(1, 4) : request;
            Actor = null;
            Completed = false;
            Avoided = false;
            Yielded = false;
            PassedClose = false;
            TestBypassed = false;
            PedestrianVisible = false;
            approaching = false;
            leadChangingLane = false;
            nextSearch = -1;
            onset = -1;
            Elapsed = 0;
            EntrySpeed = 0;
            Reaction = -1;
            BusClearDelay = -1;
            DistanceAtClear = 0;
            ClosestGap = float.PositiveInfinity;
            PeakBraking = 0;
            threshold = mixed ? random.Next(16, 24) : 20;
            brakeDuration = mixed ? random.Next(26, 44) / 10f : 3.45f;
            pedestrianSpeed = mixed ? random.Next(18, 24) * .1f : 2.05f;
            triggerStation = Kind == Incident.Crossing ? 2384 : 2210;
            targetIndex = 1;
            earliest = mixed ? random.Next(510, 1325) : 2144;

            if (request == Incident.None)
            {
                return;
            }

            if (request == Incident.Passing)
            {
                PrepareRider(traffic, user);

                return;
            }

            if (!mixed || user.Position.y > 1910)
            {
                SetScene(traffic, user);
            }
        }

        void SetScene(Traffic traffic, Vehicle user)
        {
            if (approaching)
            {
                return;
            }

            approaching = true;
            bool crossing = Kind == Incident.Crossing;
            int alongside = targetIndex < 3 ? targetIndex + 1 : targetIndex - 1;
            int laneNumber = crossing ? 3 : Kind == Incident.CutIn ? alongside : targetIndex;
            var lane = traffic.EastLane(laneNumber);
            float at = crossing ? 2369.1f : Mathf.Max(2110, user.Position.y) + 28;

            foreach (var car in traffic.Cars)
            {
                if ((car.lane != lane && car.initial != lane) || crossing != (car.kind == BodyKind.Bus))
                {
                    continue;
                }

                if (mixed && car.visible && Vector2.Distance(car.pos, user.Position) < 255)
                {
                    continue;
                }

                if (Actor == null || Mathf.Abs(car.pos.y - at) < Mathf.Abs(Actor.pos.y - at))
                {
                    Actor = car;
                }
            }

            if (Actor == null)
            {
                TestBypassed = true;
                Completed = true;

                return;
            }

            foreach (var car in traffic.Cars)
            {
                bool inApproach = car.lane == traffic.EastLane(targetIndex) || car.lane == traffic.EastLane(alongside);
                bool inWay = car.lane == lane || inApproach;
                float visibleDistance = mixed ? 260 : -20;

                if (car != Actor && inWay && car.pos.y > user.Position.y + visibleDistance && car.pos.y < at + 88)
                {
                    car.Restore();
                    car.Locate(-35 - car.color * 11);
                    car.speed = 0;
                }
            }

            Actor.Restore();
            Actor.lane = lane;
            Actor.assigned = true;
            Actor.cooldown = 45;
            Actor.stopped = crossing;
            Actor.speedCap = crossing ? 0 : 10.7f;
            Actor.speed = crossing ? 0 : 2.8f;
            Actor.acceleration = 0;
            Actor.targetAcceleration = 0;
            Actor.Locate(lane.Along(new Vector2(0, at)));

            if (crossing)
            {
                Person = new Vector2(18.36f, triggerStation);
                PedestrianVisible = true;
            }
        }

        public void BeforeMotion(Traffic traffic, Vehicle user, float time, float dt)
        {
            if (Kind == Incident.Crossing && Completed && PedestrianVisible)
            {
                Person += Vector2.left * (pedestrianSpeed * dt);
                PedestrianVisible = Person.x > -17.35f;

                return;
            }

            if (Kind == Incident.None || Completed)
            {
                return;
            }

            if (Kind == Incident.Passing)
            {
                RiderApproach(user, time);

                return;
            }

            if (!approaching)
            {
                if (user.Position.y < earliest || Mathf.Abs(user.Position.x) > 22 || user.Forward.y < .65f)
                {
                    return;
                }

                targetIndex = NearestLane(traffic, user);

                if (Kind != Incident.Crossing && time >= nextSearch)
                {
                    nextSearch = time + .1f;

                    if (FindInTraffic(traffic, user, time))
                    {
                        return;
                    }
                }

                if (user.Position.y < 1810)
                {
                    return;
                }

                SetScene(traffic, user);
            }

            if (Actor == null)
            {
                return;
            }

            if (!Active)
            {
                PrepareTrigger(traffic, user, time);

                return;
            }

            Elapsed = time - onset;
            PeakBraking = Mathf.Max(PeakBraking, -user.Acceleration);

            if (Kind == Incident.Crossing)
            {
                float stride = pedestrianSpeed * Mathf.Clamp01(.45f + Elapsed * 2);

                Person += Vector2.left * (stride * dt);

                if (Person.x < 2.2f)
                {
                    Actor.stopped = false;
                    Actor.speedCap = Actor.cruise;
                }
            }
            else if (Kind == Incident.SuddenStop)
            {
                Actor.emergencyBrake = Elapsed < brakeDuration;
            }
            else if (Kind == Incident.CutIn && Actor.destination == null && Actor.lane != traffic.EastLane(targetIndex))
            {
                Yielded = true;
                Actor.speedCap = Actor.cruise;
            }
        }

        static int NearestLane(Traffic traffic, Vehicle user)
        {
            int found = 1;
            float nearest = 2.2f;

            for (int i = 0; i < 4; i++)
            {
                var path = traffic.EastLane(i);
                float delta = Mathf.Abs(path.At(path.Along(user.Position)).x - user.Position.x);

                if (delta < nearest)
                {
                    nearest = delta;
                    found = i;
                }
            }

            return found;
        }

        void TryOpenGap(Traffic traffic, TrafficPath lane, Vehicle user)
        {
            // One lead vehicle can move away first. Use the same dashed-line and
            // headway checks as a normal lane change. No car disappears from view.
            int neighbour = targetIndex == 0 ? 1 : targetIndex - 1;
            TrafficPath next = traffic.EastLane(neighbour);

            foreach (var car in traffic.Cars)
            {
                float gap = car.pos.y - car.halfLength - user.Nose.y;

                if (car.lane != lane || !car.visible || car.kind == BodyKind.Bus ||
                    car.assigned || car.destination != null || car.turn != null || car.cooldown > 0 ||
                    car.speed < 7 || gap < 10 || gap > 30 ||
                    !traffic.CanCrossAt(car, next) || !traffic.SpaceFor(car, next, user, 10, 8, out _))
                {
                    continue;
                }

                car.Merge(next, 1.25f, 3.35f);
                leadChangingLane = true;

                return;
            }
        }

        bool FindInTraffic(Traffic traffic, Vehicle user, float time)
        {
            if (user.Speed < 7 || user.Speed > 16)
            {
                return false;
            }

            var lane = traffic.EastLane(targetIndex);
            var gate = lane.NextGate(user.Nose);
            bool merging = Kind == Incident.CutIn;
            float minimumGap = merging ? Mathf.Max(9, user.Speed) : user.Speed * 1.26f;
            float maximumGap = threshold + (merging ? 11 : 6);
            float maximumDifference = merging ? 4.5f : 3.3f;

            if (gate == null || gate.Distance(user.Nose) < 117 || traffic.NearJunction(user.Position))
            {
                return false;
            }

            foreach (var car in traffic.Cars)
            {
                float gap = car.pos.y - car.halfLength - user.Nose.y;

                if (!car.visible || !car.lane.main || car.lane.axis.y < 0 || car.turn != null ||
                    car.destination != null || car.kind == BodyKind.Bus || car.speed < 6 ||
                    gap < minimumGap || gap > maximumGap ||
                    Mathf.Abs(car.speed - user.Speed) > maximumDifference)
                {
                    continue;
                }

                if (merging)
                {
                    // The other driver signals before drifting over. Estimate the gap at the line,
                    // then check both neighbours and the player's closing speed independently.
                    float projectedGap = gap + (car.speed - user.Speed) * 1.8f;

                    if (projectedGap < 8 || projectedGap > 29 ||
                        car.lane == lane || Mathf.Abs(user.Position.x - car.pos.x) > 4.4f ||
                        !traffic.CanCrossAt(car, lane) || !traffic.SpaceFor(car, lane, user, 7, 7, out _))
                    {
                        continue;
                    }

                    car.Merge(lane, .78f, 2.73f);
                    car.speedCap = Mathf.Max(5.6f, user.Speed * .72f);
                }
                else if (car.lane == lane)
                {
                    car.emergencyBrake = true;
                }
                else
                {
                    continue;
                }

                Actor = car;
                Actor.assigned = true;
                approaching = true;
                Trigger(user, time);

                return true;
            }

            if (merging && !leadChangingLane && gate.Distance(user.Nose) > 153)
            {
                TryOpenGap(traffic, lane, user);
            }

            return false;
        }

        void PrepareTrigger(Traffic traffic, Vehicle user, float time)
        {
            float z = user.Nose.y;
            float gap = Actor.pos.y - Actor.halfLength - z;

            if (Kind == Incident.Crossing)
            {
                float distance = triggerStation - z;
                float entry = Mathf.Clamp(user.Speed * 3.1f + 3f, 15, 46);

                if (distance <= entry && distance > 0)
                {
                    Trigger(user, time);
                }
                else if (distance < 0)
                {
                    Release(true);
                }

                return;
            }

            float progress = Mathf.InverseLerp(2040, 2120, z);
            float launch = Mathf.Clamp01(1 - Mathf.Max(0, gap - 26) / 11f);
            float follow = Mathf.Max(launch * 8.5f, user.Speed + (threshold - gap) * .32f);

            Actor.speedCap = Mathf.Clamp(follow, 0, Mathf.Lerp(2, 11.9f, progress));

            float releaseGap = 56;

            if (mixed && Kind == Incident.CutIn)
            {
                // Distance closed while the adjacent driver takes up the throttle
                // and builds speed. Keep the normal lane-change veto below.
                float speed = Mathf.Clamp(user.Speed, 0, 16);
                float speedUp = speed * speed / (2 * Actor.pullAway);
                float response = (.36f + Actor.reaction * .53f) * speed;

                releaseGap = Mathf.Clamp(threshold + speedUp + response + 6, 56, 95);
            }

            Actor.stopped = gap > releaseGap && z < 2120;

            bool closeEnough = gap >= 10 && gap <= threshold + 6;
            bool fastEnough = user.Speed > 6.75f && Actor.speed > 5.1f;
            bool nearTurn = Actor.pos.y > 2334 || z > 2320;

            if (nearTurn || gap < -4)
            {
                Release(true);

                return;
            }

            if (!closeEnough || !fastEnough || z < 2144 || NearestLane(traffic, user) != targetIndex)
            {
                return;
            }

            if (Kind == Incident.CutIn)
            {
                var destination = traffic.EastLane(targetIndex);
                float projected = gap + (Actor.speed - user.Speed) * 1.8f;

                if (mixed && (projected < 8 || !traffic.CanCrossAt(Actor, destination)))
                {
                    return;
                }

                if (!traffic.SpaceFor(Actor, destination, user, 7, 7, out _))
                {
                    return;
                }

                Actor.Merge(destination, .72f, 2.65f);
                Actor.speedCap = Mathf.Max(6, user.Speed * .74f);
            }
            else
            {
                Actor.emergencyBrake = true;
            }

            Trigger(user, time);
        }

        void Trigger(Vehicle user, float time)
        {
            onset = time;
            EntrySpeed = user.Kph;
        }

        public void WatchInput(Controls controls, float time)
        {
            if (Active && Reaction < 0 && (controls.brake >= .10f || controls.handbrake))
            {
                Reaction = Mathf.Max(0, time - onset);
            }
        }

        // Segment versus oriented footprint. Both the sight line and the bus
        // occupy eye height. Only the bus is considered, independent of camera mode.
        internal static bool BusBlocks(Vector2 eye, Vector2 target, TrafficCar bus)
        {
            var first = eye - bus.pos;
            var last = target - bus.pos;
            var axis = bus.direction;
            var side = Plan.Right(axis);
            float front = Vector2.Dot(first, axis);
            float rear = Vector2.Dot(last, axis);
            float left = Vector2.Dot(first, side);
            float right = Vector2.Dot(last, side);

            if (Mathf.Min(front, rear) > bus.halfLength || Mathf.Max(front, rear) < -bus.halfLength ||
                Mathf.Min(left, right) > bus.halfWidth || Mathf.Max(left, right) < -bus.halfWidth)
            {
                return false;
            }

            Vector2 ray = target - eye;
            float distance = Mathf.Abs(Plan.Cross(ray, first));
            float radius = bus.halfLength * Mathf.Abs(Plan.Cross(ray, axis))
                + bus.halfWidth * Mathf.Abs(Plan.Cross(ray, side));

            return distance <= radius;
        }

        public void AfterMotion(Vehicle user, float time)
        {
            if (!Active || Kind == Incident.Passing)
            {
                return;
            }

            Vector2 obstacle = Kind == Incident.Crossing ? Person : Actor.pos;
            float radius = Kind == Incident.Crossing ? .3f : Actor.halfLength;
            float lateral = Kind == Incident.Crossing ? .34f : Actor.halfWidth;
            var relative = obstacle - user.Position;
            float along = Vector2.Dot(relative, user.Forward);
            float side = Mathf.Abs(Vector2.Dot(relative, user.Right));

            if (along > 0 && side < lateral + Vehicle.Width * .5f)
            {
                float gap = Mathf.Max(0, along - Vehicle.HalfLength - radius);

                ClosestGap = Mathf.Min(ClosestGap, gap);
            }

            bool past = user.Position.y > obstacle.y + 7;

            if (Kind == Incident.Crossing)
            {
                if (BusClearDelay < 0 && along > 0 && !BusBlocks(user.EyePosition, Person, Actor))
                {
                    BusClearDelay = time - onset;
                    DistanceAtClear = Mathf.Max(0, along - Vehicle.HalfLength);
                }

                PassedClose |= along < 0 && along > -4 && side < 3.4f && user.Kph > 14;

                if (time - onset > 9.6f)
                {
                    Release(false);
                }
            }
            else if (time - onset > 6.7f || past)
            {
                Release(false);
            }
        }

        public bool TouchesPerson(Vehicle user)
        {
            if (!PedestrianVisible)
            {
                return false;
            }

            return PedestrianContact(user, Person);
        }

        public static bool PedestrianContact(Vehicle user, Vector2 pos)
        {
            Vector2 fromCar = pos - user.Position;

            return Mathf.Abs(Vector2.Dot(fromCar, user.Forward)) < Vehicle.HalfLength + .24f &&
                Mathf.Abs(Vector2.Dot(fromCar, user.Right)) < Vehicle.Width * .5f + .24f;
        }

        public void Contact()
        {
            if (Active || approaching && !Completed)
            {
                Release(false);
                Avoided = false;
                ClosestGap = 0;
            }
        }

        void Release(bool bypassed)
        {
            TestBypassed = bypassed;
            Completed = true;
            Avoided = !bypassed;
            // The final frame of a stopped exercise must keep the pedestrian at the point of contact.
            PedestrianVisible = Kind == Incident.Crossing && !bypassed;

            if (Actor != null)
            {
                Actor.stopped = false;
                Actor.speedCap = Actor.cruise;
                Actor.emergencyBrake = false;
                Actor.assigned = false;
            }
        }
    }
}
