using System;
using UnityEngine;

namespace SeoulDrive
{
    public sealed class Vehicle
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

        public Vector2 Position { get; private set; }
        public Vector2 Forward => Plan.Forward(Heading);
        public Vector2 Right => Plan.Right(Forward);
        public Vector2 Nose => Position + Forward * HalfLength;
        public Vector2 EyePosition => Position + Right * SeatSide + Forward * (SeatStation - SeatBack);
        public float SeatBack { get; set; }
        public float Heading { get; private set; }
        public float Speed { get; private set; }
        public float Kph => Mathf.Abs(Speed) * 3.6f;
        public float WheelAngle { get; private set; }
        public float Acceleration { get; private set; }
        public float Cornering { get; private set; }
        public float FrontSlip { get; private set; }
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
        float shiftDelay;
        bool stoppedOnBrake;

        public void Place(Vector2 position, float heading, bool restart = false)
        {
            Position = position;
            Heading = heading;
            Reverse = false;
            WheelAngle = 0;
            Rpm = 800;
            Gear = 1;
            shiftDelay = 0;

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

            UpdateLongitudinal(input, dt);

            if (input.brake > .16f && Mathf.Abs(Speed) < .045f)
            {
                Speed = 0;
                Holding = true;
                stoppedOnBrake = true;
            }

            UpdateTransmission(dt);
            UpdateLateral(steer, dt);

            float distance = Speed * dt;
            Vector2 tangent = Plan.Forward(Heading + yawRate * dt * .5f);

            Position += tangent * distance + Plan.Right(tangent) * (lateral * dt);
            Heading = Mathf.Repeat(Heading + yawRate * dt + Mathf.PI, 2 * Mathf.PI) - Mathf.PI;
            Odometer += Mathf.Abs(distance);
            Rolling += distance;
        }

        void UpdateLongitudinal(Controls input, float dt)
        {
            float initial = Speed;
            float direction = Reverse ? -1 : 1;
            float velocity = Speed * direction;
            float pedal = input.brake > .08f || input.handbrake ? 0 : Mathf.Clamp01(input.gas);
            float brake = input.handbrake ? 1 : Mathf.Clamp01(input.brake);

            power = Mathf.MoveTowards(power, pedal, dt * (power < pedal ? 4.8f : 10));
            brakePressure = Mathf.MoveTowards(brakePressure, brake, dt * 9);

            float forceLimited = Friction * Gravity * StaticFrontShare / (1 + Friction * CgHeight / WheelBase);
            float traction = Mathf.Min(forceLimited, 77000 / (Mass * Mathf.Max(1, velocity)));
            float drive = traction * power * (shiftDelay > 0 ? .56f : 1);
            float creep = Mathf.Clamp01(1 - velocity / 1.8f) * .94f;
            float rolling = .123f + .00027f * velocity * velocity;
            float engineBraking = .17f * Mathf.Clamp01(velocity / 3) * (1 - power);
            float serviceBrake = brakePressure * 8.8f;
            float frontBias = Mathf.Lerp(.62f, .74f, brakePressure);
            float slope = Gravity * Grade * direction;
            float limiter = Reverse ? 7 : 36;

            // Longitudinal tyre demands per unit mass. Braking shifts load toward the front axle.
            frontDemand = Mathf.Max(drive, creep) - serviceBrake * frontBias - engineBraking;
            rearDemand = -serviceBrake * (1 - frontBias);

            float acceleration = frontDemand + rearDemand - rolling - slope - scrub;

            velocity = Holding ? 0 : Mathf.Clamp(velocity + acceleration * dt, 0, limiter);
            Speed = velocity * direction;
            Acceleration = Mathf.Lerp(Acceleration, (Speed - initial) / dt, 1 - Mathf.Exp(-dt * 14));
        }

        void UpdateTransmission(float dt)
        {
            shiftDelay = Mathf.Max(0, shiftDelay - dt);
            float upshift = 14 + power * 13 + (Gear - 1) * 17;

            if (!Reverse && shiftDelay == 0)
            {
                if (Kph > upshift && Gear < 6)
                {
                    Gear++;
                    shiftDelay = .17f;
                }
                else if (Kph < (Gear - 1) * 15 - 4 && Gear > 1)
                {
                    Gear--;
                    shiftDelay = .12f;
                }
            }

            float ratio = Gear switch
            {
                1 => 4.28f,
                2 => 2.52f,
                3 => 1.63f,
                4 => 1.23f,
                5 => 1.02f,
                _ => .81f,
            };
            float rpm = Mathf.Max(790 + power * 1050, Mathf.Abs(Speed) * ratio * 103);

            Rpm = Mathf.Lerp(Rpm, rpm, 1 - Mathf.Exp(-dt * 9));
        }

        static float LateralCapacity(float weightFraction, float longitudinal)
        {
            float grip = Gravity * Friction * weightFraction;
            float remaining = grip * grip - longitudinal * longitudinal;

            return Mass * Mathf.Sqrt(Mathf.Max(.01f, remaining));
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
                float transfer = -(frontDemand + rearDemand) * CgHeight / (Gravity * WheelBase);
                float frontShare = Mathf.Clamp(StaticFrontShare + transfer, .38f, .79f);
                float frontCapacity = LateralCapacity(frontShare, frontDemand);
                float rearCapacity = LateralCapacity(1 - frontShare, rearDemand);
                float frontStiffness = 85000 * Mathf.Sqrt(frontShare / StaticFrontShare);
                float rearStiffness = 94000 * Mathf.Sqrt((1 - frontShare) / (1 - StaticFrontShare));
                float front = frontCapacity * (float)Math.Tanh(frontSlip * frontStiffness / frontCapacity);
                float rear = rearCapacity * (float)Math.Tanh(rearSlip * rearStiffness / rearCapacity);

                // At large slip the tyres dissipate energy even with the brake pedal released.
                drag = Mathf.Clamp((front * frontSlip + rear * rearSlip) / Mass, 0, 4.6f);
                front = front * Mathf.Cos(steeringAngle) + Mass * frontDemand * Mathf.Sin(steeringAngle);
                sideAcceleration = (front + rear) / Mass;
                lateral += (sideAcceleration - Speed * yawRate) * dt;
                yawRate += (FrontArm * front - RearArm * rear) / YawInertia * dt;
            }

            yawRate = Mathf.Lerp(kinematicYaw, yawRate, blend);
            lateral = Mathf.Lerp(kinematicSide, lateral, blend);
            scrub = Mathf.Lerp(scrub, drag * blend, 1 - Mathf.Exp(-dt * 19));
            FrontSlip = Mathf.Lerp(FrontSlip, frontSlip * blend, 1 - Mathf.Exp(-dt * 18));
            Cornering = Mathf.Lerp(Cornering, sideAcceleration, 1 - Mathf.Exp(-dt * 12));
        }
    }
}
