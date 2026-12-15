using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    // The renderer reads poses. A replay never rewinds or advances any physics state.
    public readonly struct DriverPose
    {
        public readonly Vector2 Position, Forward;
        public readonly float Rpm, Kph, Speed, Acceleration, Cornering, Odometer, Rolling, WheelAngle;
        internal readonly RearClearance Rear;
        public readonly bool BrakeLights, Reverse;
        public readonly float Clock, Duration;
        internal readonly float Lift, Pitch, Roll;
        public readonly Controls Pedals;
        public readonly bool BlindLeft, BlindRight, Flash;
        public readonly int Indicator;
        public readonly int Leg, Limit, Gear;
        public readonly Route Route;
        public readonly TrafficDensity Density;
        public readonly string Street;
        public readonly float UntilTurn;
        public readonly int NextTurn, Segment;
        public readonly IReadOnlyList<Vector2> Trail;
        public readonly bool PedestrianVisible, Walking, SpecialCrossing;
        public readonly Vector2 Person;

        public DriverPose(Practice exercise)
        {
            var driver = exercise.User;

            Position = driver.Position;
            Forward = driver.Forward;
            Rpm = driver.Rpm;
            Kph = exercise.Done ? exercise.EventSpeed : driver.Kph;
            Speed = driver.Speed;
            Acceleration = driver.Acceleration;
            Cornering = driver.Cornering;
            Odometer = driver.Odometer;
            Rolling = driver.Rolling;
            WheelAngle = driver.WheelAngle;
            Lift = driver.Ride.Lift;
            Pitch = driver.Ride.Pitch;
            Roll = driver.Ride.Roll;
            BrakeLights = driver.BrakeLights;
            Reverse = driver.Reverse;
            Rear = exercise.Rear;
            Clock = exercise.Clock;
            Duration = exercise.Duration;
            Pedals = exercise.Pedals;
            BlindLeft = exercise.BlindLeft;
            BlindRight = exercise.BlindRight;
            Flash = exercise.Flash;
            Indicator = exercise.Indicator;
            Route = exercise.Nav.Route;
            Density = exercise.Traffic.Density;
            Street = exercise.Nav.DisplayStreet;
            Leg = exercise.Nav.Leg;
            Limit = exercise.Nav.Limit;
            Gear = driver.Gear;
            UntilTurn = exercise.Nav.UntilTurn;
            NextTurn = exercise.Nav.ShowTurn ? exercise.Nav.Turn : 0;
            Segment = exercise.Nav.TrailSegment;
            Trail = exercise.Nav.Trail;
            PedestrianVisible = exercise.Hazard.PedestrianVisible;
            Person = exercise.Hazard.Person;
            Walking = exercise.Hazard.Active || exercise.Hazard.Completed;
            SpecialCrossing = exercise.Hazard.Kind == Incident.Crossing && exercise.Hazard.PedestrianVisible;
        }

        public Vector2 Right => Plan.Right(Forward);
    }

    public readonly struct TrafficPose
    {
        public readonly Vector2 position, forward;
        public readonly float travel, acceleration, corner, steer, door;
        // A circuit can unload before the driver replays this frame.
        // Store the appearance in the pose, without retaining a live car.
        public readonly int slot;
        readonly byte model;
        public readonly byte color;
        public readonly sbyte flashing;
        public BodyKind kind => (BodyKind)model;
        public readonly bool brake;
        public readonly byte entry, exit, sign;
        internal TaxiMeter Meter => (TaxiMeter)sign;
        internal bool Freight => kind == BodyKind.Suv && sign > 0;
        internal bool Unloading => kind == BodyKind.Suv && sign == 2;

        internal TrafficPose(int slot, BodyKind kind, byte color, Vector2 position, Vector2 forward) : this()
        {
            this.slot = slot;
            this.color = color;
            this.position = position;
            this.forward = forward;
            model = (byte)kind;
        }

        public TrafficPose(TrafficCar car, float time)
        {
            slot = car.slot;
            model = (byte)car.kind;
            color = checked((byte)car.color);
            position = car.pos;
            forward = car.direction;
            acceleration = car.acceleration * Mathf.Clamp01(car.speed * 1.65f);
            travel = car.rolling;
            brake = car.braking;
            door = car.service?.Door ?? 0;
            entry = car.transit?.Door(time, true) ?? 0;
            exit = car.transit?.Door(time, false) ?? 0;
            sign = car.kind == BodyKind.Taxi ? (byte)car.meter : car.transit?.Sign ?? 0;
            // Shared bytes have different meanings by model. A rider
            // records boot contact and shoulder check instead of bus doors.
            if (car.kind == BodyKind.Scooter)
            {
                float support = Mathf.InverseLerp(1.88f, .13f, car.speed);
                int head = Mathf.Abs(car.indicator) == 1 ? car.indicator : 0;
                float check = head * (1 - Mathf.InverseLerp(.16f, .62f, car.Progress));

                entry = (byte)Mathf.RoundToInt(support * 255);
                exit = (byte)Mathf.RoundToInt(127 + 127 * check);
            }

            if (car.Delivers)
            {
                var visit = car.lane.delivery;

                sign = 1;

                if (visit.Stage == DeliveryStage.Unloading)
                {
                    sign = 2;
                    door = visit.LoadingTime(time);
                    entry = CargoDoor(door, 5.36f);
                    exit = CargoDoor(door, 6.82f);
                    brake = time - visit.Arrival < 1.45f || visit.Ready - time < 1.61f;
                }
            }

            flashing = 0;
            corner = car.curvature * car.speed * car.speed;
            float wheelbase = car.kind == BodyKind.Bus ? 5.88f : car.kind == BodyKind.Scooter ? 1.42f : Vehicle.WheelBase;

            steer = Mathf.Atan(wheelbase * car.curvature) * Mathf.Rad2Deg;

            if (car.indicator != 0 && Mathf.Repeat(time + car.color * .14f, .752f) < .39f)
            {
                flashing = checked((sbyte)car.indicator);
            }
        }

        static byte CargoDoor(float phase, float start)
        {
            float t = Mathf.InverseLerp(start, start + 1.25f, Mathf.Abs(phase));

            return (byte)Mathf.RoundToInt(255 * Mathf.SmoothStep(0, 1, t));
        }
    }

    // Store passenger streams once per actual bus visit. A replay must
    // never ask a live driver for the stop or queue that was visible then.
    internal readonly partial struct BusVisit
    {
        internal readonly BusStation station;
        internal readonly int board, alight, style;
        internal readonly float elapsed, distance;
        internal readonly Vector2 front, rear;

        internal BusVisit(TrafficCar car, float time)
        {
            var bus = car.transit;
            var call = bus.Current;

            station = call.station;
            board = bus.Board;
            alight = bus.Alight;
            style = car.slot + station.id;
            elapsed = bus.Arrival < 0 ? -1 : time - bus.Arrival;
            distance = call.travel - car.travel;

            // Passengers already on the pavement stay there when the bus moves.
            front = bus.Threshold + bus.Direction * BusCall.DoorOffset;
            rear = bus.Threshold + bus.Direction * .66f;
        }
    }

    // Passenger state outlives the vehicle's reservation. A car can pull
    // away or be recycled while the person continues along the pavement.
    internal readonly struct TaxiExit
    {
        internal readonly Vector2 seat, landing, walk, forward;
        internal readonly float start, duration;
        internal readonly int style;

        internal TaxiExit(TrafficCar car)
        {
            var stop = car.service;

            start = stop.Arrival + 1.08f;
            forward = car.direction;
            seat = car.pos + car.lane.right * .45f - forward * .681f;
            landing = stop.Pavement;
            walk = stop.WalkEnd - landing;
            style = car.slot * 29 + car.color;
            duration = walk.magnitude / (1.14f + .071f * (style % 5));
        }

        internal bool Done(float now) => now >= start + 3.18f + duration;

        internal bool Visible(float now, Vector2 eye)
        {
            return now >= start && !Done(now) && (landing - eye).sqrMagnitude < 160 * 160;
        }
    }

    public readonly struct PassengerPose
    {
        public readonly Vector2 waiting, seat, facing, forward;
        public readonly float approaching;
        public readonly float walking;
        public readonly bool alighting;
        public readonly int style;

        public PassengerPose(TrafficCar taxi, float time)
        {
            var stop = taxi.service;

            waiting = stop.Pavement;
            forward = taxi.direction;
            facing = -taxi.lane.right;
            walking = 0;
            alighting = false;
            seat = taxi.pos - facing * .45f - taxi.direction * .681f;
            style = taxi.slot * 29 + taxi.color;
            approaching = stop.Arrival < 0 ? 0 : Mathf.InverseLerp(.35f, 3.05f, time - stop.Arrival);
        }

        internal PassengerPose(TaxiExit exit, float time)
        {
            float age = time - exit.start;
            float walked = Mathf.Clamp01((age - 3.18f) / exit.duration);
            float turn = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(2.54f, 3.47f, age));

            alighting = true;
            approaching = 1 - Mathf.InverseLerp(0, 2.58f, age);
            waiting = exit.landing + exit.walk * walked;
            walking = exit.walk.magnitude * walked;
            seat = exit.seat;
            forward = exit.forward;
            facing = Vector2.Lerp(Plan.Right(forward), exit.walk.normalized, turn);
            style = exit.style;
        }
    }

    public sealed class ScenePose
    {
        public const float Visibility = 365;
        public DriverPose Driver { get; private set; }
        internal ParkingSession Parking { get; private set; }
        public readonly List<TrafficPose> Cars = new List<TrafficPose>();
        internal readonly List<BusVisit> Buses = new List<BusVisit>();
        public readonly List<PassengerPose> Passengers = new List<PassengerPose>();

        public void Capture(Practice sim, Vector2? eye = null)
        {
            Driver = new DriverPose(sim);
            Parking = sim.Traffic.Parking;
            Cars.Clear();
            Passengers.Clear();
            Buses.Clear();
            sim.Traffic.Snapshot(this, eye ?? Driver.Position, sim.Clock);
        }

        internal void Add(TrafficCar car, float time)
        {
            Cars.Add(new TrafficPose(car, time));

            if (!car.assigned && car.transit?.Planned == true)
            {
                Buses.Add(new BusVisit(car, time));
            }

            if (car.Activity == StreetActivity.TaxiPickup && !car.service.Leaving &&
                (car.service.Arrival < 0 || time - car.service.Arrival < 3.05f || car.service.Door > 0))
            {
                Passengers.Add(new PassengerPose(car, time));
            }
        }
    }

    public sealed class ReviewTape
    {
        const int FramesPerSecond = 60;
        const int Capacity = 16 * FramesPerSecond;
        readonly ScenePose[] frames = new ScenePose[Capacity];
        readonly Practice sim;
        int amount;
        int head;
        int substep;
        bool saved;
        public float Time { get; private set; }
        public bool Playing { get; private set; }
        public float Rate { get; private set; }
        public bool CanReview => amount >= 12;
        public float Length => Mathf.Max(0, amount - 1) / (float)FramesPerSecond;
        public float StartTime => amount > 0 ? frames[Oldest].Driver.Clock : 0;
        public float Trigger => sim.Hazard.Onset - StartTime;
        public bool HasEvent => Trigger >= 0 && Trigger <= Length;
        public float BrakeAt => HasEvent && sim.Hazard.Reaction >= 0 ? Trigger + sim.Hazard.Reaction : -1;
        public float BusClearAt => HasEvent && sim.Hazard.BusClearDelay >= 0 ? Trigger + sim.Hazard.BusClearDelay : -1;
        public float ResponseAt => sim.Hazard.Kind == Incident.Passing ? sim.Hazard.ChangeTime - StartTime : BrakeAt;
        int Oldest => (head - amount + Capacity) % Capacity;

        public ScenePose Current
        {
            get
            {
                int index = Mathf.Clamp(Mathf.RoundToInt(Time * FramesPerSecond), 0, amount - 1);

                return frames[(Oldest + index) % Capacity];
            }
        }

        public ReviewTape(Practice practice)
        {
            sim = practice;

            for (int i = 0; i < Capacity; i++)
            {
                frames[i] = new ScenePose();
            }
        }

        public void Clear()
        {
            amount = 0;
            head = 0;
            substep = 0;
            saved = false;
            Playing = false;
            Time = 0;

            Record();
        }

        public void Record()
        {
            if (saved || substep++ % 2 != 0 && !sim.Done)
            {
                return;
            }

            frames[head].Capture(sim);
            head = (head + 1) % Capacity;
            amount = Mathf.Min(amount + 1, Capacity);

            // In the longer mixed course keep the event, even after the journey continues.
            saved = sim.Nav.Route == Route.Mixed && sim.Hazard.Completed && sim.Hazard.Onset >= 0;
        }

        public void Begin()
        {
            Rate = .5f;
            Time = HasEvent ? Mathf.Max(0, Trigger - 3) : Mathf.Max(0, Length - 7);
            Playing = CanReview;
        }

        public void TogglePlaying()
        {
            if (Time >= Length)
            {
                Time = 0;
            }

            Playing = !Playing;
        }

        public void ChangeSpeed()
        {
            Rate = Rate < .5f ? .5f : Rate < 1 ? 1 : .25f;
        }

        public void SeekNear(float seconds, float tolerance)
        {
            float nearest = seconds;
            float best = tolerance;

            void Consider(float mark)
            {
                float distance = Mathf.Abs(mark - seconds);

                if (mark >= 0 && mark <= Length && distance < best)
                {
                    best = distance;
                    nearest = mark;
                }
            }

            if (HasEvent)
            {
                Consider(Trigger);
                Consider(BusClearAt);
                Consider(ResponseAt);
            }

            Seek(nearest);
        }

        public void Seek(float seconds)
        {
            Time = Mathf.Clamp(seconds, 0, Length);
            Playing = false;
        }

        public void Update(float dt)
        {
            if (!Playing)
            {
                return;
            }

            Time = Mathf.Min(Length, Time + dt * Rate);
            Playing = Time < Length;
        }
    }
}
