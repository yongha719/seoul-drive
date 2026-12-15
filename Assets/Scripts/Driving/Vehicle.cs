using System;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Vehicle
    {
        public const float Length = 4.72f;
        public const float Width = 1.85f;
        public const float WheelBase = 2.82f;
        public const float SteeringRatio = 14.4f;
        public const float HalfLength = Length * .5f;
        public const float SeatSide = -.37f;
        public const float SeatStation = -.16f;

        const float Mass = 1550;
        const float FrontArm = 1.21f;
        const float RearArm = WheelBase - FrontArm;
        const float YawInertia = 2650;
        const float Gravity = 9.81f;
        const float Friction = .94f;
        const float CgHeight = .53f;
        const float StaticFrontShare = RearArm / WheelBase;

        internal Suspension Ride;

        public Vector2 Position { get; private set; }
        public Vector2 Forward { get; private set; } = Vector2.up;
        public Vector2 Right => Plan.Right(Forward);
        public Vector2 Nose => Position + Forward * HalfLength;
        public Vector2 EyePosition => Position + Right * SeatSide + Forward * (SeatStation - SeatBack);
        public float SeatBack { get; set; }
        float heading;

        public float Heading
        {
            get => heading;
            private set
            {
                heading = value;
                Forward = Plan.Forward(value);
            }
        }
        public float Speed { get; private set; }
        public float Kph => Mathf.Abs(Speed) * 3.6f;
        public float WheelAngle { get; private set; }
        public float Acceleration { get; private set; }
        public float Cornering { get; private set; }
        public float FrontSlip { get; private set; }
        public float SteeringLoad { get; private set; }
        public float FrontWeight { get; private set; } = StaticFrontShare;
        public float Grade { get; private set; }
        public float Rpm { get; private set; } = 800;
        public int Gear { get; private set; } = 1;
        public bool Reverse { get; private set; }
        public bool AutoHold { get; set; } = true;
        public bool Holding { get; private set; } = true;
        public bool BrakeLights => brakePressure > .025f || Holding;
        public float Odometer { get; private set; }
        public float Rolling { get; private set; }

        float lateral;
        float yawRate;
        float power;
        float brakePressure;
        float frontDemand;
        float rearDemand;
        float scrub;
        float frontRelaxed;
        float rearRelaxed;
        float loadTransfer;
        bool stoppedOnBrake;

        public void Place(Vector2 position, float heading, bool restart = false)
        {
            Position = position;
            Heading = heading;
            Ride = default;
            Reverse = false;
            WheelAngle = 0;
            Rpm = 800;
            Gear = 1;
            shiftDelay = 0;
            shiftLock = 0;

            Stop();

            if (restart)
            {
                Odometer = 0;
                Rolling = 0;
            }
        }

        public void Stop()
        {
            yawRate = 0;
            lateral = 0;
            Speed = 0;
            Acceleration = 0;
            Cornering = 0;
            FrontSlip = 0;
            power = 0;
            brakePressure = 0;
            frontDemand = 0;
            rearDemand = 0;
            scrub = 0;
            frontRelaxed = 0;
            rearRelaxed = 0;
            loadTransfer = 0;
            SteeringLoad = 0;
            FrontWeight = StaticFrontShare;
            Holding = true;
            stoppedOnBrake = false;
        }

        public void ChangeDirection()
        {
            if (Mathf.Abs(Speed) > .3f)
            {
                return;
            }

            Stop();
            Reverse = !Reverse;
            Gear = 1;
        }

        public void Revert(Vector2 position, float heading)
        {
            Position = position;
            Heading = heading;
            Stop();
        }

        // Integrate the low speed bicycle about the rear axle. The guide
        // follows the bumper corners including their overhang, not the wheels.
        internal static Vector2 RearCorner(float wheelAngle, float reversed, float side)
        {
            float bend = Mathf.Tan(wheelAngle * Mathf.Deg2Rad / SteeringRatio) / WheelBase;

            if (Mathf.Abs(bend) < .000001f)
            {
                return new Vector2(side, -HalfLength - reversed);
            }

            float yaw = -reversed * bend;
            float half = Mathf.Sin(yaw * .5f);
            var axle = new Vector2(2 * half * half / bend, -RearArm + Mathf.Sin(yaw) / bend);
            var axis = Plan.Forward(yaw);

            return axle - axis * (HalfLength - RearArm) + Plan.Right(axis) * side;
        }

        public void PreviewSteering(Controls input, float range)
        {
            WheelAngle = Mathf.Clamp(input.steer, -1, 1) * range * .5f;
        }

        public void Step(Controls input, float range, float grade, float dt)
        {
            Grade = grade;

            PreviewSteering(input, range);

            bool release = input.gas > .045f || (!AutoHold && stoppedOnBrake);

            if (release && !input.handbrake && input.brake < .12f)
            {
                Holding = false;
                stoppedOnBrake = false;
            }

            if (input.handbrake && Kph < .6f)
            {
                Holding = true;
                stoppedOnBrake = false;
            }

            float steer = WheelAngle * Mathf.Deg2Rad / SteeringRatio;

            ReadPedals(input, dt);
            UpdateTransmission(dt);
            UpdateLongitudinal(dt);

            if (input.brake > .16f && Mathf.Abs(Speed) < .045f)
            {
                Speed = 0;
                Holding = true;
                stoppedOnBrake = true;
            }

            UpdateLateral(steer, dt);

            float distance = Speed * dt;
            Vector2 tangent = Plan.Forward(Heading + yawRate * dt * .5f);

            Position += tangent * distance + Plan.Right(tangent) * (lateral * dt);
            Heading = Mathf.Repeat(Heading + yawRate * dt + Mathf.PI, 2 * Mathf.PI) - Mathf.PI;
            Odometer += Mathf.Abs(distance);
            Rolling += distance;
        }

        static float LateralCapacity(float weightFraction, float longitudinal)
        {
            float grip = Gravity * Friction * weightFraction;
            float remaining = grip * grip - longitudinal * longitudinal;

            return Mass * Mathf.Sqrt(Mathf.Max(.01f, remaining));
        }

        // At city turning speeds the front of the vehicle looks past the
        // tangent. Measure headway along the rear-axle circle instead of
        // projecting a car in the exit lane onto a straight line.
        internal float CurveGap(Vector2 center, Vector2 heading, float halfLength, float halfWidth)
        {
            if (Reverse || Speed > 12 || Mathf.Abs(WheelAngle) < 46)
            {
                return float.PositiveInfinity;
            }

            var delta = center - Position;
            float side = Mathf.Sign(WheelAngle);
            float along = Vector2.Dot(delta, Forward);
            float across = Vector2.Dot(delta, Right) * side;

            if (along < 0 || across < .6f)
            {
                return float.PositiveInfinity;
            }

            float steering = Mathf.Abs(WheelAngle) * Mathf.Deg2Rad / SteeringRatio;
            float radius = WheelBase / Mathf.Tan(steering);
            float outward = radius - across;
            float ahead = along + RearArm;
            float circle = Mathf.Sqrt(radius * radius + RearArm * RearArm);
            float span = Mathf.Sqrt(outward * outward + ahead * ahead);

            if (Mathf.Abs(span - circle) > halfWidth + Width * .5f)
            {
                return float.PositiveInfinity;
            }

            float angle = Mathf.Atan2(ahead, outward) - Mathf.Atan2(RearArm, radius);
            float alignment = Vector2.Dot(heading, Plan.Forward(Heading + side * angle));

            if (angle <= 0 || angle > 1.62f || alignment < .63f)
            {
                return float.PositiveInfinity;
            }

            return circle * angle - halfLength - HalfLength;
        }

        void UpdateLateral(float steeringAngle, float dt)
        {
            float kinematicYaw = Speed * Mathf.Tan(steeringAngle) / WheelBase;
            float kinematicSide = RearArm * kinematicYaw;
            float blend = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(3, 6.5f, Speed));
            float sideAcceleration = Speed * kinematicYaw;
            float frontSlip = 0;
            float drag = 0;

            if (blend > 0)
            {
                // Dynamic bicycle at road speeds, with a smooth tyre-force limit.
                frontSlip = steeringAngle - Mathf.Atan2(lateral + FrontArm * yawRate, Speed);
                float rearSlip = -Mathf.Atan2(lateral - RearArm * yawRate, Speed);
                float frontShare = FrontWeight;
                float frontCapacity = LateralCapacity(frontShare, frontDemand);
                float rearCapacity = LateralCapacity(1 - frontShare, rearDemand);
                float frontStiffness = 85000 * Mathf.Sqrt(frontShare / StaticFrontShare);
                float rearStiffness = 94000 * Mathf.Sqrt((1 - frontShare) / (1 - StaticFrontShare));
                // The patch deforms over a short distance. Filtering slip
                // (before saturation) keeps the combined friction limit intact.
                frontRelaxed += (frontSlip - frontRelaxed) * (1 - Mathf.Exp(-Speed * dt / .34f));
                rearRelaxed += (rearSlip - rearRelaxed) * (1 - Mathf.Exp(-Speed * dt / .41f));

                float front = frontCapacity * (float)Math.Tanh(frontRelaxed * frontStiffness / frontCapacity);
                float rear = rearCapacity * (float)Math.Tanh(rearRelaxed * rearStiffness / rearCapacity);
                float usage = Mathf.Abs(front) / frontCapacity;

                SteeringLoad = Mathf.Lerp(SteeringLoad, usage, 1 - Mathf.Exp(-dt * 16));

                // At large slip the tyres dissipate energy even with the brake pedal released.
                drag = Mathf.Clamp((front * frontSlip + rear * rearSlip) / Mass, 0, 4.6f);
                front = front * Mathf.Cos(steeringAngle) + Mass * frontDemand * Mathf.Sin(steeringAngle);
                sideAcceleration = (front + rear) / Mass;
                lateral += (sideAcceleration - Speed * yawRate) * dt;
                yawRate += (FrontArm * front - RearArm * rear) / YawInertia * dt;
            }
            else
            {
                frontRelaxed = 0;
                rearRelaxed = 0;
                SteeringLoad = Mathf.MoveTowards(SteeringLoad, 0, dt * 6);
            }

            yawRate = Mathf.Lerp(kinematicYaw, yawRate, blend);
            lateral = Mathf.Lerp(kinematicSide, lateral, blend);
            scrub = Mathf.Lerp(scrub, drag * blend, 1 - Mathf.Exp(-dt * 19));
            FrontSlip = Mathf.Lerp(FrontSlip, frontSlip * blend, 1 - Mathf.Exp(-dt * 18));
            Cornering = Mathf.Lerp(Cornering, sideAcceleration, 1 - Mathf.Exp(-dt * 12));
        }
    }
}
