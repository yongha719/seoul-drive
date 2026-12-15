using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    // Local coordinates follow the rear axle. Both the driver and load are
    // reconstructed from one recorded phase, never from the live traffic.
    internal struct ParcelStep
    {
        internal Vector2 feet;
        internal float yaw;
        internal float stride;
        internal bool walking;
        internal float seat;
        internal float lean;
        internal float glance;
        internal Vector3 left;
        internal Vector3 right;
        internal float holdLeft;
        internal float holdRight;
        internal bool box;
        internal Vector3 centre;
        internal float tilt;

        static float Ease(float start, float end, float time)
        {
            float t = Mathf.InverseLerp(start, end, time);

            return t * t * (3 - 2 * t);
        }

        internal static bool Sample(in TrafficPose van, out ParcelStep motion)
        {
            float seconds = Mathf.Abs(van.door);

            motion = default;

            if (!van.Unloading || seconds < .53f)
            {
                return false;
            }

            if (seconds < 5.25f)
            {
                motion.Cab(seconds, van.door < 0);
            }
            else if (seconds < 9)
            {
                motion.Handles(seconds, van.entry, van.exit);
            }
            else
            {
                motion.Sort(seconds - 9);
            }

            return true;
        }

        void Cab(float time, bool returning)
        {
            float outside = Ease(.54f, 1.54f, time);
            float back = Mathf.InverseLerp(1.42f, 4.27f, time);
            float round = Ease(3.57f, 4.81f, time);
            float turn = Ease(3.93f, 5.25f, time);
            float step = back * 3.60f + round * 1.085f;
            float from = returning ? 0 : 180;
            float to = returning ? -90 : 90;

            feet = new Vector2(-.51f - .8f * outside + round * 1.09f, .45f - 3.67f * back);
            seat = 1 - outside;
            stride = (returning ? -step : step) * 4.7f;
            walking = time > 1.39f && time < 4.81f;
            yaw = Mathf.Lerp(from, to, Ease(3.63f, 4.23f, time));
            yaw = Mathf.Lerp(yaw, 0, turn);
            yaw = Mathf.Lerp(returning ? -40 : 310, yaw, outside);
        }

        void Handles(float time, byte first, byte second)
        {
            float inward = Ease(8.13f, 9, time);
            float across = Ease(6.29f, 6.93f, time);
            float phase = time < 6.73f ? 5.36f : 6.82f;
            int side = time < 6.73f ? -1 : 1;
            float angle = (side < 0 ? first : second) / 255f * 103 * Mathf.Deg2Rad;
            float reach = Ease(phase - .25f, phase + .07f, time);
            float release = Ease(phase + 1.07f, phase + 1.39f, time);
            float towards = Mathf.Sin(angle);

            feet.x = Mathf.Lerp(-.22f, .22f, across);
            feet.y = Mathf.Lerp(-3.22f, -2.77f, inward);
            feet.y += (.25f - .34f * towards) * reach * (1 - release);
            walking = inward > 0 || across > 0 && across < 1;
            stride = 1.57f + (across * .45f + inward * .48f) * 5.4f;
            lean = (22 - 12 * towards) * reach * (1 - release);
            glance = 16 * reach;

            float handle = side * (.542f - .4f * Mathf.Cos(angle));
            var wrist = new Vector3(handle - feet.x, 1.025f, -2.44f - .4f * towards - feet.y);
            float hold = reach * (1 - release);

            if (side < 0)
            {
                left = wrist;
                holdLeft = hold;
            }
            else
            {
                right = wrist;
                holdRight = hold;
            }
        }

        void Sort(float time)
        {
            // Draw a labelled parcel from the top shelf, step clear of the
            // open doors, check it and place it back in the stack.
            float t = Mathf.Min(time, 15 - time);
            float reach = Ease(.26f, 1.41f, t);
            float lift = Ease(1.48f, 2.41f, t);
            float back = Ease(2.25f, 3.69f, t);
            float turn = Ease(3.35f, 4.59f, t);
            float read = Ease(4.86f, 6.72f, t);
            float check = Mathf.Sin(time * 2.86f) * read;
            float handle = Ease(.08f, 1.26f, t);

            feet = new Vector2(.22f - back * .13f, -2.77f - back * .69f);
            yaw = turn * 61 + check * 5;
            stride = 1.57f - back * 4.79f;
            walking = back > 0 && back < 1;
            lean = 32 * reach - 27 * lift + 5 * read;
            glance = 6 * reach + 13 * lift + 12 * read;
            holdLeft = handle;
            holdRight = handle;

            if (time <= .02f || time >= 14.98f)
            {
                return;
            }

            box = true;
            centre = new Vector3(0, 1.325f + .036f * lift - .216f * back, .666f - .318f * lift);
            centre.y += .012f * check;
            tilt = -17 * read - 4 * check;
            left = centre + new Vector3(-.194f, -.068f, -.073f);
            right = centre + new Vector3(.194f, -.068f, -.073f);
        }
    }

    public sealed partial class Pedestrians
    {
        readonly List<Transform> parcels = new List<Transform>(3);
        Surfaces materials;

        Transform NewParcel()
        {
            var tape = materials.Lit(0xe6cd90, .46f);
            var card = materials.Lit(0xc4975c, .17f);
            var label = materials.Lit(0xf6f2e9, .26f);
            var print = materials.Lit(0x262b31, .2f);
            var box = new Geometry();

            box.Box(card, zero, new Vector3(.365f, .232f, .262f));
            box.Box(tape, zero, new Vector3(.049f, .236f, .266f));
            box.Box(label, new Vector3(.036f, .12f, -.01f), new Vector3(.173f, .004f, .13f));

            for (int i = 0; i < 21; i++)
            {
                float x = -.028f + i * .0064f;
                float w = i % 3 == 1 ? .004f : .002f;

                box.Box(print, new Vector3(x, .123f, .018f), new Vector3(w, .002f, .032f));
            }

            for (int i = 0; i < 4; i++)
            {
                float width = i % 2 == 1 ? .081f : .109f;

                box.Box(print, new Vector3(.027f, .123f, -.012f - .011f * i), new Vector3(width, .002f, .004f));
            }

            return box.Finish("배송 상자", group).transform;
        }

        void SortParcels(ScenePose frame, Vector2 eye)
        {
            int placed = 0;

            foreach (var van in frame.Cars)
            {
                if (!van.Unloading || (van.position - eye).sqrMagnitude > 74 * 74 ||
                    !ParcelStep.Sample(van, out var motion))
                {
                    continue;
                }

                var side = Plan.Right(van.forward);
                var point = van.position + side * motion.feet.x + van.forward * motion.feet.y;
                var heading = Plan.Forward(Plan.Heading(van.forward) + motion.yaw * Mathf.Deg2Rad);
                int outfit = van.color % 2 == 0 ? 10 : 2;
                var worker = Next(outfit, point);
                var foot = ground.At(point);

                worker.Pose(
                    foot, heading, motion.stride, motion.walking,
                    entering: motion.seat, radiansPerMetre: 4.7f, parcel: motion
                );

                if (!motion.box)
                {
                    continue;
                }

                if (placed == parcels.Count)
                {
                    parcels.Add(NewParcel());
                }

                var box = parcels[placed++];
                var basis = Quaternion.LookRotation(Plan.InSpace(heading));

                box.gameObject.SetActive(true);
                box.SetPositionAndRotation(
                    foot + basis * motion.centre,
                    basis * Quaternion.Euler(motion.tilt, 0, 0)
                );
            }

            for (int i = placed; i < parcels.Count; i++)
            {
                parcels[i].gameObject.SetActive(false);
            }
        }
    }
}
