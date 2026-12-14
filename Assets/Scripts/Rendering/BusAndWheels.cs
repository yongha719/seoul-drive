using UnityEngine;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    public sealed partial class Coachwork
    {
        void CityBus()
        {
            var floor = new Section(.212f, 1.134f, 5.24f, 5.25f, .075f);
            var skirt = new Section(.438f, 1.218f, 5.33f, 5.33f, .068f);
            var waist = new Section(1.31f, 1.235f, 5.318f, 5.311f, .067f);
            var top = new Section(2.947f, 1.199f, 5.18f, 5.273f, .08f);
            var cap = new Section(3.079f, 1.115f, 5.054f, 5.18f, .094f);

            Wrap(black, floor, skirt);
            Wrap(finish, skirt, waist);
            Wrap(windows, waist, top);
            Wrap(finish, top, cap, true);
            body.Box(mats.white, new Vector3(0, 3.188f, -.55f), new Vector3(1.727f, .25f, 5.32f));

            string number = variant % 2 == 0 ? "146" : "341";

            foreach (int sign in new[] { -1, 1 })
            {
                Vector3 front = forward * sign;
                Vector3 side = right * sign;
                Vector3 route = front * (sign < 0 ? 5.304f : 5.23f) + up * 2.653f;
                Vector3 tailLight = new Vector3(1.033f * sign, .872f, -5.284f);
                Vector3 headlamp = new Vector3(1.032f * sign, .72f, 5.29f);
                var blink = sign == -1 ? leftBlinker : rightBlinker;

                body.Box(black, route, new Vector3(2.143f, .421f, .086f));
                labels.Write(body, number, route + front * .049f, left * sign, up, 1.7f, .489f, 0xffcf40);
                body.Box(tail, tailLight, new Vector3(.21f, .738f, .105f));
                brakes.Box(stop, tailLight + back * .063f, new Vector3(.143f, .443f, .048f));
                blink.Box(amber, tailLight + back * .065f + up * .303f, new Vector3(.155f, .101f, .049f));
                body.Box(black, headlamp, new Vector3(.288f, .5f, .096f));
                body.Box(strip, headlamp + forward * .063f, new Vector3(.183f, .151f, .042f));
                blink.Box(amber, headlamp + forward * .063f + up * .13f, new Vector3(.185f, .075f, .04f));

                body.Box(mats.white, side * 1.229f + up * 1.179f, new Vector3(.018f, .171f, 10.02f));
                body.Box(mats.white, side * 1.237f + up * .878f + back * 1.314f, new Vector3(.026f, .683f, 2.385f));
                labels.Write(body, "서울  " + number, side * 1.254f + up * .865f + back * 1.314f,
                    forward * sign, up, 2.1f, .527f, 0x124c9d);

                if (!detail)
                {
                    continue;
                }

                for (int i = 0; i <= 7; i++)
                {
                    Vector3 column = side * 1.217f + up * 2.051f + forward * (i * 1.321f - 4.604f);

                    body.Box(black, column, new Vector3(.059f, 1.598f, .102f));
                }

                body.Box(black, side * 1.223f + up * 2.35f, new Vector3(.033f, .056f, 9.862f));
                body.Beam(black, side * 1.091f + up * 2.647f + forward * 5.063f,
                    side * 1.396f + up * 2.418f + forward * 5.297f, .071f, .066f);
                body.Box(black, side * 1.394f + up * 2.208f + forward * 5.275f, new Vector3(.183f, .51f, .181f));
            }

            body.Box(finish, new Vector3(0, 1.629f, -5.298f), new Vector3(2.257f, .749f, .045f));
            labels.Write(body, "서울 시내버스", new Vector3(0, 1.819f, -5.33f), right, up, 1.723f, .232f);
            brakes.Box(stop, new Vector3(0, 2.923f, -5.288f), new Vector3(.671f, .066f, .044f));

            if (!detail)
            {
                return;
            }

            for (int i = 0; i < 6; i++)
            {
                body.Box(black, new Vector3(0, 1.057f + i * .075f, -5.327f), new Vector3(1.547f, .033f, .03f));
            }

            foreach (float z in new[] { .659f, 4.241f })
            {
                body.Box(black, new Vector3(1.243f, 1.397f, z), new Vector3(.024f, 2.25f, 1.363f));

                foreach (int sign in new[] { -1, 1 })
                {
                    body.Box(windows, new Vector3(1.264f, 1.546f, z + sign * .32f), new Vector3(.022f, 1.75f, .56f));
                    body.Box(mats.yellow, new Vector3(1.278f, .374f, z + sign * .32f), new Vector3(.013f, .044f, .567f));
                }
            }

            Plate(.679f);
        }

        void Wheels()
        {
            float track = bus ? 1.24f : .932f;

            foreach (int side in new[] { -1, 1 })
            {
                for (int axis = 0; axis < 2; axis++)
                {
                    float z = axis == 0 ? axle : -axle;
                    var outward = right * side;
                    var low = new Vector3(track * side, wheelRadius, z);
                    var center = low + outward * .006f;

                    body.Disk(black, low, outward, wheelRadius * 1.107f, detail ? 32 : 12);

                    if (!detail)
                    {
                        body.Tube(mats.rubber, center - outward * .227f, center, wheelRadius, 12);
                        body.Disk(metal, center + outward * .007f, outward, wheelRadius * .613f, 12);

                        continue;
                    }

                    var rim = new Geometry();
                    var hub = center - outward * .1135f;
                    var edge = outward * .1135f;
                    var face = edge + outward * .018f;
                    float r = wheelRadius * .655f;
                    int spokes = bus ? 8 : variant % 2 == 0 ? 5 : 7;

                    rim.Tube(mats.rubber, -edge, edge, wheelRadius, 28);
                    rim.Disk(black, edge + outward * .002f, outward, wheelRadius * .704f, 25);
                    rim.Ring(metal, edge + outward * .013f, outward, wheelRadius * .672f, .011f, 28, 5);
                    rim.Ring(mats.rubber, edge - outward * .015f, outward, wheelRadius * .887f, .035f, 28, 6);
                    rim.Disk(mats.post, edge + outward * .004f, outward, wheelRadius * .504f, 24);

                    for (int j = 0; j < spokes; j++)
                    {
                        float angle = j * 2 * Mathf.PI / spokes;
                        Vector3 radial = new Vector3(0, Mathf.Cos(angle), Mathf.Sin(angle));
                        Vector3 tangent = Vector3.Cross(radial, outward);

                        rim.Quad(metal, face - tangent * .032f, face + tangent * .032f,
                            face + radial * r + tangent * .029f, face + radial * r - tangent * .016f, outward);
                    }

                    rim.Tube(metal, face - outward * .005f, face + outward * .012f, r * .284f, 12);
                    rim.Disk(mats.charcoal, face + outward * .014f, outward, r * .156f, 12);

                    var renderer = rim.Finish("Rim", root);

                    renderer.transform.localPosition = hub;
                }
            }
        }
    }
}
