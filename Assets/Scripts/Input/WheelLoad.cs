using UnityEngine;

namespace SeoulDrive
{
    public readonly struct WheelLoad
    {
        public readonly int spring;
        public readonly int damper;

        public WheelLoad(
            int percent, float ramp, float speed, float frontSlip, float longitudinal,
            float steeringLoad = 0, float frontWeight = .57f, float roadMotion = 0)
        {
            float budget = Mathf.Clamp(percent, 0, 25) * 100 * Mathf.Clamp01(ramp);
            float roadSpeed = Mathf.Abs(speed);
            float rolling = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.15f, 12.5f, roadSpeed));
            float normal = (frontWeight - .57f) / .57f;
            float load = Mathf.Clamp(1 - longitudinal * .013f + normal * .54f, .82f, 1.18f);
            float slide = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.067f, .21f, Mathf.Abs(frontSlip)));

            // Passive steering feel. Front tyre saturation softens self-centring.
            // The damper acts on physical wheel velocity in DirectInput.
            float trail = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.68f, .98f, steeringLoad));
            float grip = 1 - Mathf.Max(slide, trail * .81f) * .58f;
            float centering = (.145f + .655f * rolling) * load * grip;
            float resistance = .235f - .092f * rolling + .023f * Mathf.Max(0, load - 1) + .025f * trail;

            // Resistance only. Suspension travel can increase the damper
            // inside the same budget, without a powered steering impulse.
            resistance += Mathf.Clamp01(roadMotion) * .108f;
            spring = Mathf.FloorToInt(budget * Mathf.Min(centering, 1 - resistance));
            damper = Mathf.FloorToInt(budget * resistance);
        }
    }
}
