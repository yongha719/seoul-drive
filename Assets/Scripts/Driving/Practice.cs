using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public enum RunEnd
    {
        None, Finished, Collision, Person, Curb, OffRoute, Exercise,
    }

    public sealed class Practice
    {
        public const float StepSeconds = 1f / 120;
        public readonly Vehicle User = new Vehicle();
        public readonly Navigation Nav;
        public Traffic Traffic { get; private set; }
        public readonly FootTraffic People;
        public readonly Junctions Junctions;
        internal RearClearance Rear { get; private set; } = RearClearance.Empty;
        public Encounter Hazard => Traffic.Hazard;
        public StopGate Next { get; private set; }
        public float Clock { get; private set; }
        public float Duration { get; private set; }
        public float StopDistance { get; private set; }
        public float Following { get; private set; }
        public float TimeGap => User.Speed > 1 && Following < 100 ? Following / User.Speed : float.PositiveInfinity;
        public float EventSpeed { get; private set; }
        public LaneIndex.Lane Lane { get; private set; }
        public Controls Pedals { get; private set; }
        public int Indicator { get; private set; }
        public bool Flash => Indicator != 0 && Mathf.Repeat(Clock - indicatorStart, .74f) < .39f;
        public RunEnd Result { get; private set; }
        public bool Done => Result != RunEnd.None;
        public string Advice { get; private set; }
        public bool Warning { get; private set; }
        public float Speeding { get; private set; }
        public float ShortGap { get; private set; }
        public float TopSpeed { get; private set; }
        public float StoppingDistance { get; private set; } = -1;
        public int Stops { get; private set; }
        public int Reds { get; private set; }
        public int SolidLines { get; private set; }
        public int NoSignal { get; private set; }
        public int Recovered { get; private set; }
        public int GreenPasses { get; private set; }
        public bool MustYield { get; private set; }
        public bool BlindLeft { get; private set; }
        public bool BlindRight { get; private set; }
        public bool AutoHold { get; set; } = true;

        readonly Ground ground;
        readonly System.Random situations;
        float initialTime;
        int tick;
        TripMeter meter;

        internal DriveSplit Split => new DriveSplit(
            Duration,
            meter.Waiting,
            User.Odometer,
            Recovered,
            meter.Stops
        );

        Vector2 checkpoint;
        int checkpointLeg;
        float checkpointHeading;
        float lastSave;
        float indicatorStart;
        float noticeUntil;
        float lastLine;
        float stoppedFor;
        float offRoute;
        bool reachedTurn;
        StopGate stoppedAt;
        StopGate pendingTurn;
        bool requiresLeft;
        int approachLeg;

        ParkingSpace resting;
        float rested;

        public float RoadEnd { get; private set; }
        public int DepartureIndex { get; private set; }

        public Practice(Ground ground, Junctions junctions, int? situationSeed = null)
        {
            this.ground = ground;
            Junctions = junctions;
            Nav = new Navigation(ground.Streets);
            People = new FootTraffic(ground, junctions);
            situations = new System.Random(situationSeed ?? System.Environment.TickCount);
            Traffic = new Traffic(ground, junctions, streamBlocks: true) { Walkers = People };
        }

        public void New(Route route, TrafficDensity density = TrafficDensity.Normal, int departure = 0)
        {
            Start(route, density, departure, situations);
        }

        internal void StartRecorded(Route route, TrafficDensity density, int departure, int seed)
        {
            Start(route, density, departure, new System.Random(seed));
        }

        void Start(Route route, TrafficDensity density, int departure, System.Random sequence)
        {
            // Editor runs and input replays use exactly the same sequence
            // as the player. Only the times at which we yield can differ.
            using var startup = Prepare(route, density, departure, sequence);

            while (startup.MoveNext())
            {
                // No rendering between traffic steps.
            }
        }

        internal static int FreeSeed(System.Random sequence)
        {
            return sequence.Next(1, 1000000);
        }

        internal IEnumerator<float> PrepareFree(TrafficDensity density, int departure, int? seed = null)
        {
            var sequence = seed.HasValue ? new System.Random(seed.Value) : situations;

            return Prepare(Route.Free, density, departure, sequence);
        }

        IEnumerator<float> Prepare(
            Route route,
            TrafficDensity density,
            int departure,
            System.Random sequence)
        {
            var course = Course.All[(int)route];
            bool passing = route == Route.BlindSpot;
            bool free = route == Route.Free;

            if (sequence != situations || free || Nav.Course?.Route == Route.Free ||
                Traffic.Density != density || Traffic.HasRider != passing)
            {
                int seed = free ? FreeSeed(sequence) : 3157;

                Traffic = new Traffic(ground, Junctions, seed, density, passing, streamBlocks: true)
                {
                    Walkers = People,
                };
            }

            DepartureIndex = Mathf.Clamp(departure, 0, Departure.All.Length - 1);
            var spawn = Departure.All[DepartureIndex];

            User.Place(free ? spawn.Position : course.Start, free ? spawn.Heading : course.Heading, true);
            Nav.Reset(course);
            Nav.Track(User);

            initialTime = 4;

            if (course.Drill)
            {
                var crossing = Junctions.Closest(new Vector2(0, 2385));

                initialTime = crossing.Period + crossing.Approach(0).straight[0].at;
            }

            if (free)
            {
                int period = Junctions.DeparturePeriod;

                initialTime = period + sequence.Next(period);
            }

            tick = 0;
            meter = default;
            Duration = 0;
            Clock = initialTime;
            EventSpeed = 0;
            TopSpeed = 0;
            Speeding = 0;
            ShortGap = 0;
            Stops = 0;
            Reds = 0;
            NoSignal = 0;
            SolidLines = 0;
            Recovered = 0;
            GreenPasses = 0;

            ResetFeedback();
            SavePosition();

            if (free)
            {
                int count = 0;

                foreach (float _ in Traffic.Populate(User, Clock))
                {
                    count++;

                    yield return (float)count / Traffic.ArrivalTicks;
                }
            }
            else
            {
                Traffic.Reset(User, Clock, course.Event, sequence);
            }

            People.UpdateAt(Clock, User.Position, Hazard);
            Observe();
        }

        void ResetFeedback()
        {
            Rear = RearClearance.Empty;
            Pedals = default;
            Indicator = 0;
            indicatorStart = 0;
            Result = RunEnd.None;
            noticeUntil = -1;
            resting = null;
            rested = 0;
            lastLine = -5;
            offRoute = 0;
            stoppedFor = 0;
            stoppedAt = null;
            pendingTurn = null;
            RoadEnd = float.PositiveInfinity;
            reachedTurn = false;
            Advice = "";
            Warning = false;
            StoppingDistance = -1;
        }

        public void Restore()
        {
            if (Nav.Course.Drill || Nav.Route == Route.Mixed || Result == RunEnd.Finished)
            {
                New(Nav.Route, Traffic.Density);

                return;
            }

            bool resumeGuidance = Nav.Free && Nav.Guide.Active;
            var goal = Nav.Guide.Target;

            Recovered++;
            User.Place(checkpoint, checkpointHeading);
            Traffic.RestoreView(User, Clock);
            Nav.Reset(Nav.Course, checkpointLeg);
            Nav.Track(User);

            if (resumeGuidance)
            {
                Nav.Pin(User, goal);
            }

            ResetFeedback();
            People.UpdateAt(Clock, User.Position, Hazard);
            Observe();
        }

        void SavePosition()
        {
            checkpoint = User.Position;
            checkpointLeg = Nav.Leg;
            checkpointHeading = Plan.Heading(Nav.TargetDirection);
            lastSave = User.Odometer;
        }

        public void Signal(int side)
        {
            Indicator = Indicator == side ? 0 : side;
            indicatorStart = Clock;
            reachedTurn = false;
        }

        public void Shift()
        {
            if (User.Kph > 1)
            {
                Notice("멈춘 뒤 변속할 수 있습니다", true);

                return;
            }

            User.ChangeDirection();
            Rear = User.Reverse ? RearClearance.Scan(this) : RearClearance.Empty;
            Notice(User.Reverse ? "후진  R" : "주행  D", false);
        }

        public void Step(Controls input, float range)
        {
            if (Done)
            {
                return;
            }

            tick++;
            Duration = tick * StepSeconds;
            Clock = initialTime + Duration;
            Pedals = input;

            Vector2 oldPosition = User.Position;
            Vector2 oldNose = User.Nose;
            float oldHeading = User.Heading;
            float grade = ground.Grade(User.Position, User.Forward) + User.Ride.Grade;

            Hazard.WatchInput(input, Clock);
            User.AutoHold = AutoHold;
            User.Step(input, range, grade, StepSeconds);
            ground.Roll(User, StepSeconds);
            meter.Read(User.Kph);
            Nav.Track(User);
            People.UpdateAt(Clock, User.Position, Hazard);
            Traffic.PlayerSignal = Indicator;
            Traffic.Step(User, Clock, StepSeconds);

            if (User.Reverse && tick % 6 == 0)
            {
                Rear = RearClearance.Scan(this);
            }

            if (Hazard.Kind == Incident.Passing)
            {
                Hazard.ObserveLaneChange(User, Indicator, Clock, StepSeconds);
            }

            if (People.Contact(User) || Hazard.TouchesPerson(User))
            {
                End(RunEnd.Person);

                return;
            }

            if (Traffic.Contact(User) != null || Traffic.Parking.Contact(User))
            {
                End(RunEnd.Collision);

                return;
            }

            if (!ground.Fits(User.Position, User.Forward))
            {
                End(RunEnd.Curb);
                User.Revert(oldPosition, oldHeading);

                return;
            }

            Observe();
            RecordSignal(oldNose);
            RecordLane(oldPosition);
            TrackIndicators();
            TrackRoute();
        }

        void Observe()
        {
            Next = Junctions.Ahead(User.Nose, User.Forward);
            StopDistance = Next?.Distance(User.Nose) ?? float.PositiveInfinity;
            Lane = ground.Lines.Measure(User.Position, User.Forward);
            MustYield = People.InPath(User.Nose, User.Forward, 17);
            BlindLeft = false;
            BlindRight = false;
            Following = float.PositiveInfinity;

            var forwardAxis = User.Forward;
            var rightAxis = User.Right;
            bool curving = Mathf.Abs(User.WheelAngle) >= 46 && User.Speed < 12;

            foreach (var car in Traffic.Around(User.Position))
            {
                if (!car.visible || (car.pos - User.Position).sqrMagnitude > 112 * 112)
                {
                    continue;
                }

                Vector2 offset = car.pos - User.Position;
                float forward = Vector2.Dot(forwardAxis, offset);
                float across = Vector2.Dot(rightAxis, offset);
                float alignment = Vector2.Dot(forwardAxis, car.direction);

                if (curving && forward > 0 && offset.sqrMagnitude < 20 * 20)
                {
                    float gap = User.CurveGap(car.pos, car.direction, car.halfLength, car.halfWidth);

                    Following = Mathf.Min(Following, gap);
                }

                if (alignment < .62f)
                {
                    continue;
                }

                if (forward > 0 && Mathf.Abs(across) < car.halfWidth + .8f)
                {
                    Following = Mathf.Min(Following, forward - car.halfLength - Vehicle.HalfLength);
                }

                if (forward < car.halfLength + 1.5f && forward > -8 - car.halfLength &&
                    Mathf.Abs(across) > 1.38f && Mathf.Abs(across) < 5.7f)
                {
                    BlindLeft |= across < 0;
                    BlindRight |= across > 0;
                }
            }
        }

        void TrackRoute()
        {
            TopSpeed = Mathf.Max(TopSpeed, User.Kph);
            offRoute = Nav.Lost ? offRoute + StepSeconds : 0;

            if (User.Kph > Nav.Limit + 1)
            {
                Speeding += StepSeconds;
            }

            if (TimeGap < 1 && User.Kph > 15)
            {
                ShortGap += StepSeconds;
            }

            if (Nav.Free && tick % 12 == 0)
            {
                RoadEnd = PreviewPavement();
                CheckParking();
            }

            float checkpointInterval = Nav.Local ? 29 : 65;
            float intersectionRadius = Nav.Local ? 23 : 62;

            if (!Nav.Lost && !Nav.WrongWay && User.Odometer > lastSave + checkpointInterval &&
                !User.Reverse && RoadEnd > 20 &&
                Vector2.Dot(Nav.TargetDirection, User.Forward) > .97f &&
                Junctions.Closest(User.Position, intersectionRadius) == null &&
                ground.Fits(User.Position, Nav.TargetDirection) && Following > 15)
            {
                SavePosition();
            }

            if (offRoute > 2)
            {
                End(RunEnd.OffRoute);
            }
            else if (Nav.Course.Drill && Hazard.Completed)
            {
                End(RunEnd.Exercise);
            }
            else if (Nav.Arrived)
            {
                End(RunEnd.Finished);
            }
            else if (Clock > noticeUntil)
            {
                Advice = "";
                Warning = false;
            }
        }

        void CheckParking()
        {
            var bay = User.Kph < .18f ? Traffic.Parking.InSpace(User) : null;

            if (resting != bay)
            {
                resting = bay;
                rested = 0;
            }

            if (bay == null || rested > 1)
            {
                return;
            }

            rested += 12 * StepSeconds;

            if (rested > 1)
            {
                Notice(bay.reserved ? "전용 주차면입니다" : "주차선 안에 정차했습니다", bay.reserved);
            }
        }

        float PreviewPavement()
        {
            // Follow the matched street, independent of the temporary steering
            // angle. Warn where a lane ends, without treating a turn as a failure.
            Vector2 axis = Nav.TargetDirection;

            if (User.Reverse || Vector2.Dot(axis, User.Forward) < .94f)
            {
                return float.PositiveInfinity;
            }

            Vector2 side = Plan.Right(axis) * 2.2f;
            int distance = Nav.Local ? 35 : 69;

            for (int i = 5; i <= distance; i += 2)
            {
                Vector2 point = User.Position + axis * i;

                if (!ground.Paved(point) && !ground.Paved(point + side) && !ground.Paved(point - side))
                {
                    return i;
                }
            }

            return float.PositiveInfinity;
        }

        void ResolveTurn()
        {
            if (pendingTurn == null)
            {
                return;
            }

            float turn = Vector2.Dot(User.Forward, pendingTurn.right);
            bool followed = Nav.Free && (requiresLeft ? turn < -.78f : turn > .78f);

            if (followed || Nav.Leg > approachLeg || pendingTurn.Distance(User.Nose) > 0)
            {
                if (followed && requiresLeft)
                {
                    GreenPasses++;
                }

                pendingTurn = null;

                return;
            }

            // A planned turn alone does not exempt someone who stops and then
            // drives straight through a red light. Wait until the paths diverge.
            float beyond = Vector2.Dot(User.Nose - pendingTurn.node.center, pendingTurn.forward);
            bool otherDirection = requiresLeft ? turn > .78f : turn < -.78f;

            if (otherDirection || beyond > (requiresLeft ? 8 : 2))
            {
                pendingTurn = null;
                Reds++;
                Notice(requiresLeft ? "좌회전 신호에서 다른 방향으로 통과" : "정지 신호에서 직진 또는 좌회전", true);
            }
        }

        void RecordSignal(Vector2 before)
        {
            ResolveTurn();

            var crossed = Junctions.Crossed(before, User.Nose, User.Forward);

            if (crossed != null && !User.Reverse)
            {
                var state = crossed.At(Clock);
                bool stoppedTurn = (Nav.Free || Nav.Turning) && crossed == stoppedAt && !MustYield;
                bool protectedTurn = Nav.Free && state == LightState.Left;

                if (state == LightState.Green)
                {
                    GreenPasses++;
                }
                else if (state == LightState.Yellow)
                {
                    Notice("황색 신호에 정지선 통과", true);
                }
                else if (protectedTurn || stoppedTurn)
                {
                    pendingTurn = crossed;
                    requiresLeft = protectedTurn && !(stoppedTurn && Indicator == 1);
                    approachLeg = Nav.Leg;
                }
                else
                {
                    Reds++;
                    Notice("정지 신호에 정지선 통과", true);
                }

                stoppedAt = null;
                stoppedFor = 0;
            }

            bool waiting = Next != null && StopDistance >= 0 && StopDistance < 5 && User.Kph < .4f;

            stoppedFor = waiting ? stoppedFor + StepSeconds : 0;

            if (waiting && stoppedFor > .42f && stoppedAt != Next && Next.At(Clock) != LightState.Green)
            {
                stoppedAt = Next;
                StoppingDistance = StopDistance;
                Stops++;

                Notice($"정지선 앞 {StoppingDistance:F1} m 정차", false);
            }
        }

        void RecordLane(Vector2 before)
        {
            if (User.Reverse || User.Kph < 3 || Clock - lastLine < .8f ||
                !ground.Lines.Crossed(before, User.Position, out var stripe) ||
                Mathf.Abs(Vector2.Dot(stripe.axis, User.Forward)) < .68f)
            {
                return;
            }

            lastLine = Clock;

            if (stripe.solid)
            {
                SolidLines++;
                Notice(stripe.kind == 1 ? "중앙선 통과" : "실선 통과", true);

                return;
            }

            if (stripe.kind == 6)
            {
                Vector2 aligned = Vector2.Dot(stripe.axis, User.Forward) > 0 ? stripe.axis : -stripe.axis;
                float side = Vector2.Dot(User.Position - before, Plan.Right(aligned));

                if (side * Indicator <= 0 || Indicator == 2)
                {
                    NoSignal++;
                    Notice("방향지시등 없이 차로 변경", true);
                }
            }
        }

        void TrackIndicators()
        {
            if (Indicator == 0 || Indicator == 2)
            {
                return;
            }

            reachedTurn |= User.WheelAngle * Indicator > 70;

            if (reachedTurn && Mathf.Abs(User.WheelAngle) < 18 || Clock - indicatorStart > 30 && User.Kph > 8)
            {
                Indicator = 0;
            }
        }

        void Notice(string message, bool warning)
        {
            Warning = warning;
            Advice = message;
            noticeUntil = Clock + 2.9f;
        }

        void End(RunEnd result)
        {
            Result = result;
            EventSpeed = User.Kph;

            if (result == RunEnd.Person || result == RunEnd.Collision)
            {
                Hazard.Contact();
            }

            User.Stop();
        }
    }
}
