using UnityEngine;

namespace SeoulDrive
{
    public readonly struct WheelLoad
    {
        public readonly int spring;
        public readonly int damper;

        public WheelLoad(int percent, float ramp, float speed, float frontSlip, float longitudinal)
        {
            float budget = Mathf.Clamp(percent, 0, 25) * 100 * Mathf.Clamp01(ramp);
            float roadSpeed = Mathf.Abs(speed);
            float rolling = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.15f, 12.5f, roadSpeed));
            float load = Mathf.Clamp(1 - longitudinal * .027f, .82f, 1.18f);
            float slide = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.067f, .21f, Mathf.Abs(frontSlip)));

            // Passive steering feel. Front tyre saturation softens self-centring.
            // The damper acts on physical wheel velocity in DirectInput.
            float centering = (.145f + .655f * rolling) * load * (1 - slide * .58f);
            float resistance = .235f - .092f * rolling + .023f * Mathf.Max(0, load - 1);

            spring = Mathf.FloorToInt(budget * Mathf.Min(centering, 1 - resistance));
            damper = Mathf.FloorToInt(budget * resistance);
        }
    }
}
