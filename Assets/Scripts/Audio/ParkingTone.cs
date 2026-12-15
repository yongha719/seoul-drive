using System;

namespace SeoulDrive
{
    internal struct ParkingTone
    {
        int previous;
        float elapsed;
        float envelope;
        double phase;

        internal float Sample(int level, float dt)
        {
            if (level == 0 && envelope <= 0)
            {
                previous = 0;

                return 0;
            }

            const double tau = Math.PI * 2;
            const float pitch = 965;
            float interval = level switch
            {
                1 => .56f,
                2 => .30f,
                3 => .16f,
                _ => 1f,
            };

            // Do not wait out the previous long gap when a pedestrian or a
            // vehicle suddenly appears very close to the bumper.
            if (level > previous)
            {
                elapsed = 0;
            }

            previous = level;

            bool sounding = level == 4 || (level > 0 && elapsed < .071f);

            elapsed += dt;
            phase += tau * pitch * dt;

            if (phase >= tau)
            {
                phase -= tau;
            }

            if (elapsed >= interval)
            {
                elapsed -= interval;
            }

            envelope = sounding ? Math.Min(1, envelope + dt / .006f) : Math.Max(0, envelope - dt / .008f);

            return envelope * .057f * (float)Math.Sin(phase);
        }
    }
}
