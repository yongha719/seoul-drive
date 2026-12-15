using UnityEngine;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    // Every joint is expressed relative to the same character root. This lets
    // us solve directly for a planted foot even across the step of a low bus.
    internal sealed class CommuterPose
    {
        internal readonly Vector3[] position = new Vector3[Clothing.Joints];
        internal readonly Quaternion[] rotation = new Quaternion[Clothing.Joints];

        internal void Solve(
            Clothing outfit, float phase, bool moving, bool seated,
            float cadence, float entering, RiderStep stair, ParcelStep parcel = default)
        {
            var rest = outfit.anchors;
            float rhythm = moving ? Mathf.Cos(phase) : 0;
            float shift = seated ? 0 : moving ? Mathf.Sin(phase) * .019f : .004f * Mathf.Sin(phase);
            float lean = seated ? 5.5f : 2.6f + 41 * Mathf.Sin(entering * Mathf.PI * .78f);
            float depth = seated ? 1 : entering;
            float swing = rhythm * Mathf.Clamp01(4.46f / cadence) * (1 - depth);

            if (stair.stairs)
            {
                lean += 4;
                swing *= .75f;
            }

            lean += parcel.lean;
            rotation[0] = Quaternion.Euler(0, swing * 4, -shift * 34);
            position[0] = rest[0] + right * shift;
            float height = Mathf.Lerp(rest[0].y, seated ? .625f : .565f, depth);

            for (int side = 0; side < 2; side++)
            {
                int hip = 4 + side * 6;
                float cycle = moving ? Mathf.Repeat(phase / (2 * Mathf.PI) + side * .5f, 1) : .25f;
                float through = Mathf.Clamp01(cycle * 2 - 1);
                float advance = cycle < .5f ? 1 - cycle * 4 : Mathf.SmoothStep(-1, 1, through);
                float reach = advance * Mathf.PI / (2 * cadence);
                float clearance = Mathf.Sin(through * Mathf.PI) * (stair.walking ? .134f : .091f);
                float amplitude = stair.stairs ? 1.04f : Mathf.Clamp01(4.46f / cadence);
                float lift = clearance * amplitude * (1 - depth);
                float forwardFoot = Mathf.Lerp(reach, seated ? .448f : .353f, depth);
                float ankleHeight = rest[hip + 2].y + lift + stair.FootHeight(forwardFoot);

                if (entering > 0)
                {
                    float threshold = side == 0 ? .08f : .36f;
                    float inside = Mathf.InverseLerp(threshold, threshold + .52f, entering);

                    ankleHeight += Mathf.SmoothStep(0, .379f, inside);
                }

                var socket = rotation[0] * (rest[hip] - rest[0]);
                float x = rest[hip].x * (seated ? .87f : 1.025f);

                position[hip] = position[0] + socket;
                position[hip + 2] = new Vector3(x, ankleHeight, forwardFoot);
                rotation[hip + 2] = Quaternion.Euler(lift * 85, side == 0 ? -5 : 5, 0);

                // The lower of the two reachable hip heights determines the
                // shared pelvis position. Never lengthen one leg mid-stride.
                var delta = position[hip] - position[hip + 2];
                float span = Distance(rest[hip], rest[hip + 1]) + Distance(rest[hip + 1], rest[hip + 2]) - .006f;
                float vertical = Mathf.Sqrt(Mathf.Max(.01f, span * span - delta.x * delta.x - delta.z * delta.z));

                height = Mathf.Min(height, ankleHeight + vertical - socket.y);
            }

            float drop = height - rest[0].y;

            position[0].y = height;
            position[1] = Child(0, 1, rest);
            rotation[1] = Quaternion.Euler(lean, -swing * 6.2f, shift * 67);
            position[2] = Child(1, 2, rest);
            rotation[2] = Quaternion.Euler(lean * .9f, -swing * 3, shift * 23);
            position[3] = Child(2, 3, rest);

            float glance = moving ? -swing * 3 : 9 * Mathf.Sin(.48f * phase + outfit.style);

            rotation[3] = Quaternion.Euler(lean * .74f + parcel.glance + .8f * Mathf.Cos(phase), glance, shift * 23);

            for (int side = 0; side < 2; side++)
            {
                int hip = 4 + side * 6;

                position[hip].y += drop;
                Knee(rest, hip);
                int shoulder = hip + 3;
                float effort = side == 0 ? parcel.holdLeft : parcel.holdRight;

                Arm(rest, shoulder, swing, side == 0 ? -1 : 1, depth);

                if (effort > 0)
                {
                    var target = side == 0 ? parcel.left : parcel.right;

                    Reach(rest, shoulder, target, effort, side == 0 ? -1 : 1);
                }
            }
        }

        // Two-bone inverse kinematics with a downward, outward elbow.
        // Clamp the wrist to its anatomical reach before solving the bend.
        void Reach(Vector3[] rest, int shoulder, Vector3 target, float weight, int side)
        {
            int elbow = shoulder + 1;
            int wrist = shoulder + 2;
            float upper = Distance(rest[elbow], rest[shoulder]);
            float lower = Distance(rest[wrist], rest[elbow]);
            var goal = Lerp(position[wrist], target, weight);
            var delta = goal - position[shoulder];
            var axis = delta.normalized;
            float length = Mathf.Clamp(delta.magnitude, Mathf.Abs(upper - lower) + .005f, upper + lower - .002f);
            var hint = new Vector3(.58f * side, -1, -.33f);
            var bend = ProjectOnPlane(hint, axis).normalized;
            float along = (upper * upper + length * length - lower * lower) / (2 * length);
            float height = Mathf.Sqrt(Mathf.Max(0, upper * upper - along * along));

            position[elbow] = position[shoulder] + axis * along + bend * height;
            position[wrist] = position[shoulder] + axis * length;
            rotation[shoulder] = Quaternion.FromToRotation(rest[elbow] - rest[shoulder],
                position[elbow] - position[shoulder]);
            rotation[elbow] = Quaternion.FromToRotation(rest[wrist] - rest[elbow],
                position[wrist] - position[elbow]);
            rotation[wrist] = Quaternion.Slerp(rotation[elbow], Quaternion.Euler(-32, -side * 30, 0), weight);
        }

        Vector3 Child(int parent, int child, Vector3[] rest)
        {
            return position[parent] + rotation[parent] * (rest[child] - rest[parent]);
        }

        void Knee(Vector3[] rest, int hip)
        {
            int knee = hip + 1;
            int ankle = hip + 2;
            var leg = position[ankle] - position[hip];
            var thigh = rest[knee] - rest[hip];
            var calf = rest[ankle] - rest[knee];
            float length = leg.magnitude;
            float along = (thigh.sqrMagnitude + leg.sqrMagnitude - calf.sqrMagnitude) / (2 * length);
            float bend = Mathf.Sqrt(Mathf.Max(0, thigh.sqrMagnitude - along * along));
            var flex = Cross(leg, right).normalized;

            position[knee] = position[hip] + leg * (along / length) + flex * bend;
            rotation[hip] = Quaternion.FromToRotation(thigh, position[knee] - position[hip]);
            rotation[knee] = Quaternion.FromToRotation(calf, position[ankle] - position[knee]);
        }

        void Arm(Vector3[] rest, int shoulder, float swing, float side, float seated)
        {
            int elbow = shoulder + 1;
            int hand = elbow + 1;
            float drive = swing * side;
            var upper = new Vector3(side * .17f, -1, -.12f + drive * .32f + seated * .24f);
            var lower = new Vector3(
                side * (.04f - seated * .37f),
                -1 + seated * .54f,
                .235f + drive * .34f + seated * .92f
            );

            position[shoulder] = Child(1, shoulder, rest);
            rotation[shoulder] = Quaternion.FromToRotation(rest[elbow] - rest[shoulder], upper);
            position[elbow] = Child(shoulder, elbow, rest);
            rotation[elbow] = Quaternion.FromToRotation(rest[hand] - rest[elbow], lower);
            position[hand] = Child(elbow, hand, rest);
            rotation[hand] = Quaternion.AngleAxis(12 + 24 * seated, right) * rotation[elbow];
        }
    }
}
