using UnityEngine;

namespace SeoulDrive
{
    // The left boot lifts clear of the floorboard, swings out, then touches
    // the road. The same function runs in reverse as the rider pulls away.
    internal readonly struct CourierLeg
    {
        internal readonly Vector3 hip;
        internal readonly Vector3 thigh;
        internal readonly Vector3 shin;
        readonly Vector3 peg;
        readonly Vector3 target;
        readonly Vector3 pole;

        internal CourierLeg(Vector3 hip, Vector3 knee, Vector3 ankle)
        {
            this.hip = hip;
            peg = ankle;
            thigh = knee - hip;
            shin = ankle - knee;
            target = new Vector3(-.342f, .086f, -.107f);
            pole = Vector3.ProjectOnPlane(thigh, ankle - hip).normalized;
        }

        internal void Fit(float planted, out Vector3 knee, out Vector3 ankle)
        {
            float outwards = Mathf.InverseLerp(0, .44f, planted);
            float contact = Mathf.InverseLerp(.42f, 1, planted);

            ankle = Vector3.Lerp(peg, target, Mathf.SmoothStep(0, 1, planted));
            ankle.x = Mathf.SmoothStep(peg.x, target.x, outwards);
            ankle.y = Mathf.SmoothStep(peg.y, target.y, contact) +
                .034f * Mathf.Sin(Mathf.PI * outwards);

            var span = ankle - hip;
            var bend = Vector3.ProjectOnPlane(pole, span).normalized;
            float along = (thigh.sqrMagnitude - shin.sqrMagnitude + span.sqrMagnitude) /
                (2 * span.magnitude);
            float across = Mathf.Sqrt(Mathf.Max(0, thigh.sqrMagnitude - along * along));

            knee = hip + span.normalized * along + bend * across;
        }
    }

    internal sealed class CourierPose
    {
        readonly Transform upper;
        readonly Transform lower;
        readonly Transform boot;
        readonly Transform helmet;
        readonly CourierLeg leg;

        internal CourierPose(Transform scooter)
        {
            upper = scooter.Find("Thigh");
            lower = scooter.Find("Shin");
            boot = scooter.Find("Boot");
            helmet = scooter.Find("Helmet");
            leg = new CourierLeg(upper.localPosition, lower.localPosition, boot.localPosition);
        }

        internal void Set(float support, float steer, float glance, float acceleration)
        {
            leg.Fit(support, out var knee, out var ankle);

            upper.localRotation = Quaternion.FromToRotation(leg.thigh, knee - leg.hip);
            lower.localRotation = Quaternion.FromToRotation(leg.shin, ankle - knee);
            lower.localPosition = knee;
            boot.localPosition = ankle;
            boot.localRotation = Quaternion.Euler(0, -9 * support, 0);

            float yaw = Mathf.Clamp(steer * 1.4f + 23 * glance, -30, 30);
            float nod = Mathf.Clamp(-.87f * acceleration, -3, 5) + 3 * support;

            helmet.localRotation = Quaternion.Euler(nod, yaw, 0);
        }
    }
}
