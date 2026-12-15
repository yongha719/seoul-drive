using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Vehicle
    {
        // A generic naturally aspirated 2.0 L automatic. Calibrated references
        // and assumptions for this model are documented in Docs/Handling.md.
        static readonly float[] Ratios = { 3.38f, 4.28f, 2.52f, 1.63f, 1.23f, 1.02f, .81f };
        const float FinalDrive = 3.65f;
        const float RollingRadius = .335f;
        const float Efficiency = .895f;
        const float Idle = 790;
        float shiftDelay;
        float shiftLock;
        float converter;
        float shiftLength;

        float Ratio => Ratios[Reverse ? 0 : Gear] * FinalDrive;
        float OutputRpm => Mathf.Abs(Speed) * (60 / (2 * Mathf.PI * RollingRadius));

        static float EngineTorque(float rpm)
        {
            if (rpm < 1800)
            {
                return Mathf.Lerp(111, 157, Mathf.InverseLerp(Idle, 1800, rpm));
            }

            if (rpm < 3200)
            {
                return Mathf.Lerp(157, 181, (rpm - 1800) / 1400);
            }

            if (rpm < 4800)
            {
                return Mathf.Lerp(181, 196, (rpm - 3200) / 1600);
            }

            return Mathf.Lerp(196, 173, (rpm - 4800) / 1700);
        }

        void ReadPedals(Controls input, float dt)
        {
            float gas = input.brake > .08f || input.handbrake ? 0 : Mathf.Clamp01(input.gas);
            float brake = input.handbrake ? 1 : Mathf.Clamp01(input.brake);
            float opening = gas * (.86f + .14f * gas);
            float pedalTime = opening > power ? .102f : .047f;
            float pressureTime = brake > brakePressure ? .045f : .063f;

            power += (opening - power) * (1 - Mathf.Exp(-dt / pedalTime));
            brakePressure += (brake - brakePressure) * (1 - Mathf.Exp(-dt / pressureTime));
        }

        void ShiftGear(int next)
        {
            shiftLength = next > Gear ? .28f : .22f;
            shiftDelay = shiftLength;
            shiftLock = .74f;
            Gear = next;
        }

        void UpdateTransmission(float dt)
        {
            shiftDelay = Mathf.Max(0, shiftDelay - dt);
            shiftLock = Mathf.Max(0, shiftLock - dt);

            float axle = OutputRpm * FinalDrive;
            float upAt = 1880 + 4200 * power * Mathf.Sqrt(power);
            float downAt = 1040 + 2010 * power * power;

            if (!Reverse && Kph < 3.2f && Gear > 1)
            {
                Gear = 1;
                shiftDelay = 0;
            }
            else if (!Reverse && shiftLock <= 0 && !Holding)
            {
                if (Gear < 6 && axle * Ratios[Gear] > upAt && brakePressure < .035f)
                {
                    ShiftGear(Gear + 1);
                }
                else if (Gear > 1 && axle * Ratios[Gear] < downAt &&
                    axle * Ratios[Gear - 1] < upAt - 210)
                {
                    ShiftGear(Gear - 1);
                }
            }

            float turbine = OutputRpm * Ratio;
            float coupling = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0, 2260, turbine));
            float stall = Idle + 1510 * power;
            float target = Mathf.Max(Idle, Mathf.Lerp(stall, Mathf.Max(turbine, stall), coupling));

            converter = 1 + .57f * (1 - coupling);
            Rpm = Mathf.Lerp(Rpm, Mathf.Min(6680, target), 1 - Mathf.Exp(-dt * 11));
        }

        void UpdateLongitudinal(float dt)
        {
            float initial = Speed;
            float direction = Reverse ? -1 : 1;
            float velocity = Speed * direction;
            float torque = EngineTorque(Rpm) * power * converter;
            float drive = torque * Ratio * Efficiency / (RollingRadius * Mass);

            if (shiftDelay > 0)
            {
                float blend = Mathf.Sin(Mathf.PI * shiftDelay / shiftLength);

                drive *= 1 - .51f * blend;
            }

            float unloading = Mathf.InverseLerp(.02f, .19f, brakePressure);
            float creep = Mathf.Clamp01(1 - velocity / 2.08f) * .96f * (1 - .63f * unloading);
            float engineDrag = .14f + Mathf.Max(0, Rpm - 970) * .000119f;
            float coast = engineDrag * Mathf.Clamp01(velocity / 3.2f) * (1 - power);
            float pedalForce = brakePressure * (.77f + .23f * brakePressure);
            float brakes = pedalForce * 8.8f;
            float rolling = .118f + .00026f * velocity * velocity;
            float grade = Gravity * Grade * direction / Mathf.Sqrt(1 + Grade * Grade);
            float throttle = drive + creep * Mathf.Clamp01(1 - drive / 3.6f);
            float limit = Friction * Gravity * StaticFrontShare / (1 + Friction * CgHeight / WheelBase);

            throttle = Mathf.Min(limit, throttle);

            // Estimate longitudinal load transfer including a short pitch lag.
            // Reversing swaps the sign of the demand at the contact patch.
            float transfer = (brakes + coast - throttle) * direction * CgHeight / (Gravity * WheelBase);

            loadTransfer += (transfer - loadTransfer) * (1 - Mathf.Exp(-dt / .078f));
            FrontWeight = Mathf.Clamp(StaticFrontShare + loadTransfer, .34f, .81f);

            // Front drive, drag on the driven axle, and a progressively front-biased brake.
            // Redistribute only the unused service brake capacity between axles.
            float frontMax = Friction * Gravity * FrontWeight;
            float rearMax = Friction * Gravity * (1 - FrontWeight);
            float frontBias = Mathf.Lerp(.62f, .75f, brakePressure);
            float frontBrake = Mathf.Min(frontMax, brakes * frontBias);
            float rearBrake = Mathf.Min(rearMax, brakes - frontBrake);

            frontBrake = Mathf.Min(frontMax, brakes - rearBrake);
            frontDemand = Mathf.Clamp(throttle - frontBrake - coast, -frontMax, frontMax);
            rearDemand = -rearBrake;

            float acceleration = frontDemand + rearDemand - rolling - grade - scrub;
            float maximum = Reverse ? 7 : 36;

            velocity = Holding ? 0 : Mathf.Clamp(velocity + acceleration * dt, 0, maximum);
            Speed = velocity * direction;
            Acceleration = Mathf.Lerp(Acceleration, (Speed - initial) / dt, 1 - Mathf.Exp(-dt * 14));
        }
    }
}
