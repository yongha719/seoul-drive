using UnityEngine;

namespace SeoulDrive
{
    // Vertical motion relative to the road grade. Four unsprung masses drive
    // heave, pitch and roll of one rigid sprung body. All state is in SI units.
    internal struct Suspension
    {
        const float HalfTrack = .795f;
        const float Front = 1.21f;
        const float Rear = Vehicle.WheelBase - Front;
        const float Midpoint = (Rear - Front) * .5f;
        const float Sprung = 1380;
        const float PitchInertia = 2050;
        const float RollInertia = 665;
        const float Tyre = 202000;

        struct Wheel
        {
            internal float road;
            internal float height;
            internal float speed;
            internal float load;
            internal float strokeRate;

            internal float Sense(IRoadSurface ground, Vector2 point, Vector2 forward)
            {
                road = ground.Rise(point);

                if (road == 0)
                {
                    return 0;
                }

                const float halfPatch = .085f;
                var extent = forward * halfPatch;
                float leading = ground.Rise(point + extent);
                float trailing = ground.Rise(point - extent);

                road = (leading + 4 * road + trailing) / 6;

                return (leading - trailing) / (2 * halfPatch);
            }

            internal float Integrate(
                float body, float velocity, bool front, float bar, float dt)
            {
                float mass = front ? 44 : 41;
                float staticLoad = (mass + Sprung * (front ? Rear : Front) / (2 * Vehicle.WheelBase)) * 9.81f;
                float spring = front ? 24000 : 22000;
                float damper = front ? 1950 : 1780;
                float compression = height - body;

                strokeRate = speed - velocity;

                // The damper opens a high-speed bypass. Near full travel the
                // bump rubber takes load progressively, even at low velocity.
                float fast = Mathf.Max(0, Mathf.Abs(strokeRate) - .34f);
                float damping = damper * (strokeRate - Mathf.Sign(strokeRate) * .52f * fast);
                float rubber = Mathf.Max(0, Mathf.Abs(compression) - .071f);
                float force = spring * compression + damping + bar +
                    Mathf.Sign(compression) * rubber * rubber * 1300000;

                // Forces are departures from the static equilibrium. A tyre
                // off the ground has zero normal force and cannot pull down.
                load = Mathf.Max(-staticLoad, Tyre * (road - height));
                speed += (load - force) * (dt / mass);
                height += speed * dt;

                return force;
            }
        }

        Wheel fl, fr, rl, rr;
        float rise, nose, bank;
        float verticalSpeed, pitchRate, rollRate;
        float awake;

        internal float Lift => rise - Midpoint * nose;
        internal float Pitch => -nose * Mathf.Rad2Deg;
        internal float Roll => bank * Mathf.Rad2Deg;
        internal float FrontRoad => (fl.road + fr.road) * .5f;
        internal float RearRoad => (rl.road + rr.road) * .5f;
        internal float VerticalAcceleration { get; private set; }
        internal float Steering { get; private set; }
        internal float FrontNoise { get; private set; }
        internal float RearNoise { get; private set; }
        internal float Grade { get; private set; }

        internal void Step(IRoadSurface ground, Vector2 center, Vector2 forward, float dt)
        {
            var lateral = Plan.Right(forward) * HalfTrack;
            var front = center + forward * (Vehicle.WheelBase * .5f);
            var rear = center - forward * (Vehicle.WheelBase * .5f);
            float frontGrade = fl.Sense(ground, front - lateral, forward) +
                fr.Sense(ground, front + lateral, forward);
            float rearGrade = rl.Sense(ground, rear - lateral, forward) +
                rr.Sense(ground, rear + lateral, forward);

            if (FrontRoad + RearRoad > 0)
            {
                awake = 3.5f;
            }
            else if (awake <= 0)
            {
                return;
            }
            else
            {
                awake -= dt;

                if (awake <= 0)
                {
                    this = default;

                    return;
                }
            }

            float grade = (frontGrade * Rear + rearGrade * Front) / (2 * Vehicle.WheelBase);

            Grade = Mathf.Clamp(grade, -.12f, .12f);

            // Two substeps at the normal 120 Hz vehicle tick resolve wheel hop.
            Integrate(dt * .5f);
            Integrate(dt * .5f);

            float frontMotion = AxleMotion(fl, fr);
            float rearMotion = AxleMotion(rl, rr);
            float change = Mathf.Clamp01(dt * 21);

            FrontNoise = Mathf.Max(frontMotion, FrontNoise * (1 - dt * 17));
            RearNoise = Mathf.Max(rearMotion, RearNoise * (1 - dt * 17));
            Steering += (frontMotion - Steering) * change;
        }

        static float AxleMotion(Wheel a, Wheel b)
        {
            float motion = Mathf.Abs(a.strokeRate) + Mathf.Abs(b.strokeRate);
            float load = Mathf.Abs(a.load) + Mathf.Abs(b.load);

            return Mathf.Clamp01(motion * .42f + load * .000056f);
        }

        void Integrate(float dt)
        {
            float left = bank * HalfTrack;
            float rate = rollRate * HalfTrack;
            float forward = rise + nose * Front;
            float back = rise - nose * Rear;
            float upFront = verticalSpeed + pitchRate * Front;
            float upRear = verticalSpeed - pitchRate * Rear;
            float frontBar = (fl.height - fr.height + 2 * left) * 6150;
            float rearBar = (rl.height - rr.height + 2 * left) * 3900;

            float a = fl.Integrate(forward - left, upFront - rate, true, frontBar, dt);
            float b = fr.Integrate(forward + left, upFront + rate, true, -frontBar, dt);
            float c = rl.Integrate(back - left, upRear - rate, false, rearBar, dt);
            float d = rr.Integrate(back + left, upRear + rate, false, -rearBar, dt);

            VerticalAcceleration = (a + b + c + d) / Sprung;
            verticalSpeed += VerticalAcceleration * dt;
            pitchRate += ((a + b) * Front - (c + d) * Rear) * (dt / PitchInertia);
            rollRate += ((b - a) + (d - c)) * HalfTrack * (dt / RollInertia);

            rise += verticalSpeed * dt;
            nose += pitchRate * dt;
            bank += rollRate * dt;
        }
    }
}
