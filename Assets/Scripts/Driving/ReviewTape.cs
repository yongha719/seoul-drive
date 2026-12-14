using UnityEngine;

namespace SeoulDrive
{
    // The renderer reads poses. A replay never rewinds or advances any physics state.
    public readonly struct DriverPose
    {
        public readonly Vector2 Position, Forward;
        public readonly float Rpm, Kph, Speed, Acceleration, Cornering, Odometer, Rolling, WheelAngle;
        public readonly bool BrakeLights, Reverse;
        public readonly float Clock, Duration;
        public readonly Controls Pedals;
        public readonly bool BlindLeft, BlindRight, Flash;
        public readonly int Indicator;
        public readonly int Leg, Limit;
        public readonly Route Route;
        public readonly float UntilTurn;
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
            BrakeLights = driver.BrakeLights;
            Reverse = driver.Reverse;
            Clock = exercise.Clock;
            Duration = exercise.Duration;
            Pedals = exercise.Pedals;
            BlindLeft = exercise.BlindLeft;
            BlindRight = exercise.BlindRight;
            Flash = exercise.Flash;
            Indicator = exercise.Indicator;
            Route = exercise.Nav.Route;
            Leg = exercise.Nav.Leg;
            Limit = exercise.Nav.Limit;
            UntilTurn = exercise.Nav.UntilTurn;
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
        public readonly float travel, acceleration, corner, steer;
        public readonly int flashing;
        public readonly bool brake, visible;

        public TrafficPose(TrafficCar car, float time)
        {
            position = car.pos;
            forward = car.direction;
            acceleration = car.acceleration * Mathf.Clamp01(car.speed * 1.65f);
            travel = car.rolling;
            brake = car.braking;
            visible = car.visible;
            flashing = 0;
            corner = car.curvature * car.speed * car.speed;
            float wheelbase = car.kind == BodyKind.Bus ? 5.5f : car.kind == BodyKind.Scooter ? 1.42f : Vehicle.WheelBase;

            steer = Mathf.Atan(wheelbase * car.curvature) * Mathf.Rad2Deg;

            if (car.indicator != 0 && Mathf.Repeat(time + car.color * .14f, .752f) < .39f)
            {
                flashing = car.indicator;
            }
        }
    }

    public sealed class ScenePose
    {
        public DriverPose Driver { get; private set; }
        public readonly TrafficPose[] Cars;

        public ScenePose(int size)
        {
            Cars = new TrafficPose[size];
        }

        public void Capture(Practice sim)
        {
            Driver = new DriverPose(sim);

            for (int i = 0; i < Cars.Length; i++)
            {
                Cars[i] = new TrafficPose(sim.Traffic.Cars[i], sim.Clock);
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
                frames[i] = new ScenePose(practice.Traffic.Cars.Count);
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
