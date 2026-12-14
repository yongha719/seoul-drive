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
        public readonly Navigation Nav = new Navigation();
        public Traffic Traffic { get; private set; }
        public readonly FootTraffic People;
        public readonly Junctions Junctions;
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
        StopGate pendingRight;
        int approachLeg;

        public Practice(Ground ground, Junctions junctions, int? situationSeed = null)
        {
            this.ground = ground;
            Junctions = junctions;
            People = new FootTraffic(ground, junctions);
            situations = new System.Random(situationSeed ?? System.Environment.TickCount);
            Traffic = new Traffic(ground, junctions) { Walkers = People };
        }

        public void New(Route route, TrafficDensity density = TrafficDensity.Normal)
        {
            var course = Course.All[(int)route];
            var traffic = course.Drill ? TrafficDensity.Normal : density;
            bool passing = route == Route.BlindSpot;

            if (Traffic.Density != traffic || Traffic.HasRider != passing)
            {
                Traffic = new Traffic(ground, Junctions, density: traffic, includeRider: passing)
                {
                    Walkers = People,
                };
            }

            User.Place(course.Start, course.Heading, true);
            Nav.Reset(course);
            Nav.Track(User);

            initialTime = course.Drill ? Junctions.All[8].Period - Junctions.All[8].offset : 4;
            tick = 0;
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
            Traffic.Reset(User, Clock, course.Event, situations);
            People.UpdateAt(Clock, User.Position, Hazard);
            Observe();
        }

        void ResetFeedback()
        {
            Pedals = default;
            Indicator = 0;
            indicatorStart = 0;
            Result = RunEnd.None;
            noticeUntil = -1;
            lastLine = -5;
            offRoute = 0;
            stoppedFor = 0;
            stoppedAt = null;
            pendingRight = null;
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

            Recovered++;
            User.Place(checkpoint, checkpointHeading);
            Traffic.ClearNear(checkpoint);
            Nav.Reset(Nav.Course, checkpointLeg);
            Nav.Track(User);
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
            float grade = ground.Grade(User.Position, User.Forward);

            Hazard.WatchInput(input, Clock);
            User.AutoHold = AutoHold;
            User.Step(input, range, grade, StepSeconds);
            Nav.Track(User);
            People.UpdateAt(Clock, User.Position, Hazard);
            Traffic.Step(User, Clock, StepSeconds);

            if (Hazard.Kind == Incident.Passing)
            {
                Hazard.ObserveLaneChange(User, Indicator, Clock, StepSeconds);
            }

            if (People.Contact(User) || Hazard.TouchesPerson(User))
            {
                End(RunEnd.Person);

                return;
            }

            if (Traffic.Contact(User) != null)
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

            foreach (var car in Traffic.Cars)
            {
                if (!car.visible || (car.pos - User.Position).sqrMagnitude > 112 * 112)
                {
                    continue;
                }

                Vector2 offset = car.pos - User.Position;
                float forward = Vector2.Dot(User.Forward, offset);
                float across = Vector2.Dot(User.Right, offset);
                float alignment = Vector2.Dot(User.Forward, car.direction);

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

            if (!Nav.Lost && !Nav.WrongWay && User.Odometer > lastSave + 65 &&
                Vector2.Dot(Nav.TargetDirection, User.Forward) > .97f &&
                Junctions.Closest(User.Position, 62) == null &&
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

        void CheckRightTurn()
        {
            if (pendingRight == null)
            {
                return;
            }

            if (Nav.Leg > approachLeg || pendingRight.Distance(User.Nose) > 0)
            {
                pendingRight = null;

                return;
            }

            // A planned turn alone does not exempt someone who stops and then
            // drives straight through a red light. Wait until the paths diverge.
            float beyond = Vector2.Dot(User.Nose - pendingRight.node.center, pendingRight.forward);

            if (beyond > 2)
            {
                pendingRight = null;
                Reds++;
                Notice("정지 신호에서 직진", true);
            }
        }

        void RecordSignal(Vector2 before)
        {
            CheckRightTurn();

            var crossed = Junctions.Crossed(before, User.Nose, User.Forward);

            if (crossed != null && !User.Reverse)
            {
                var state = crossed.At(Clock);
                bool stoppedTurn = Nav.Turning && crossed == stoppedAt && !MustYield;

                if (state == LightState.Green)
                {
                    GreenPasses++;
                }
                else if (state == LightState.Yellow)
                {
                    Notice("황색 신호에 정지선 통과", true);
                }
                else if (stoppedTurn)
                {
                    pendingRight = crossed;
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
