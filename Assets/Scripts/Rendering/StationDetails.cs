using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Roadside
    {
        void AvenueBanner(Geometry g, Vector3 foot, Vector3 arm)
        {
            var outward = Vector3.Cross(Up, arm);
            var center = foot + Up * 4.43f + arm * .66f;
            var accent = Mathf.Repeat(foot.z, 150) > 75 ? signBlue : signGreen;

            g.Beam(steel, foot + Up * 5.37f, foot + Up * 5.37f + arm * 1.21f, .046f, .046f);
            g.Beam(steel, foot + Up * 3.49f, foot + Up * 3.49f + arm * 1.21f, .043f, .043f);

            for (int direction = -1; direction <= 1; direction += 2)
            {
                Vector3 n = outward * direction;
                Vector3 along = arm * direction;
                Vector3 panel = center + n * .014f;

                g.Panel(mats.plaster, center, arm * .81f, Up * 1.86f, n);
                g.Panel(accent, panel - Up * .73f, arm * .81f, Up * .41f, n);
                g.Panel(accent, panel + Up * .86f, arm * .81f, Up * .12f, n);
                labels.Write(g, "서", panel + Up * .48f, along, Up, .48f, .49f, 0x242f3b);
                labels.Write(g, "울", panel - Up * .04f, along, Up, .48f, .49f, 0x242f3b);
                labels.Write(g, "강남구", panel + n * .01f - Up * .73f, along, Up, .67f, .21f);
            }
        }

        void StationBicycles()
        {
            int present = 0;
            int capacity = 0;

            foreach (var row in kerbs.bikeRows)
            {
                var g = details.At(row.At(row.count / 2));
                var along = Plan.InSpace(row.forward);
                var outward = Plan.InSpace(row.Across);
                var axis = Plan.InSpace(row.Axis);
                var cross = Vector3.Cross(Up, axis);
                var random = new System.Random(1429 ^ row.station.id);
                float availability = .18f + .63f * (float)random.NextDouble();

                capacity += row.count;

                for (int i = 0; i < row.count; i++)
                {
                    var location = row.At(i);
                    var basePos = ground.At(location, .14f);
                    var dock = basePos - cross * .195f + axis * .47f;
                    var cap = dock + Up * .61f;

                    g.Tube(steel, dock - Up * .1f, cap, .069f, 7);
                    g.Tube(signGreen, cap - Up * .09f, cap + Up * .015f, .076f, 7);
                    g.Beam(dark, cap, cap + cross * .123f, .134f, .073f);

                    if (i == 0)
                    {
                        StationNumber(g, dock, along, outward, row.station.id);
                    }

                    if ((float)random.NextDouble() < availability)
                    {
                        Bicycle(g, basePos, axis, cross);
                        present++;
                    }
                }
            }

            Debug.Log($"Seoul Drive bike rentals {kerbs.bikeRows.Count}, {present}/{capacity} docks occupied");
        }

        void StationNumber(Geometry g, Vector3 foot, Vector3 along, Vector3 outward, int id)
        {
            var center = foot + Up * 2.21f;
            var upper = center + Up * .199f;
            var rotation = Quaternion.LookRotation(outward);

            g.Tube(mats.post, foot, center, .042f, 7);
            g.Box(mats.white, center, new Vector3(.68f, .72f, .063f), rotation);
            g.Box(signGreen, upper, new Vector3(.691f, .326f, .074f), rotation);

            for (int side = -1; side <= 1; side += 2)
            {
                var face = outward * (.044f * side);
                var right = along * side;

                labels.Write(g, "따릉이", upper + face, right, Up, .55f, .208f);
                labels.Write(g, id.ToString(), center + face - Up * .16f,
                    right, Up, .55f, .216f, 0x12493c);
            }
        }

        void Bicycle(Geometry g, Vector3 p, Vector3 forward, Vector3 cross)
        {
            Vector3 rear = p - forward * .54f + Up * .303f;
            Vector3 front = rear + forward * 1.08f;
            Vector3 pedal = rear + forward * .4f;
            Vector3 seat = pedal + Up * .57f - forward * .14f;
            Vector3 fork = front - forward * .15f + Up * .52f;

            for (int i = 0; i < 2; i++)
            {
                Vector3 hub = i == 0 ? front : rear;
                Vector3 last = hub + Up * .303f;

                for (int j = 1; j <= 14; j++)
                {
                    float angle = 2 * Mathf.PI * j / 14;
                    Vector3 rim = hub + (Up * Mathf.Cos(angle) + forward * Mathf.Sin(angle)) * .303f;

                    g.Beam(dark, last, rim, .046f, .046f);

                    if (j % 2 == 0)
                    {
                        g.Beam(steel, hub, rim, .009f, .009f);
                    }

                    last = rim;
                }
            }

            // Open front basket, sloping frame, rear mudguard and reflector.
            var basket = front + Up * .51f + forward * .041f;
            var rot = Quaternion.LookRotation(forward);

            g.Box(dark, basket - Up * .1f, new Vector3(.318f, .024f, .246f), rot);

            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 tip = basket + forward * (.128f * side);

                g.Box(steel, tip + Up * .1f, new Vector3(.36f, .026f, .02f), rot);
                g.Box(steel, basket + Up * .1f + cross * (.168f * side),
                    new Vector3(.02f, .026f, .256f), rot);

                for (int bar = -1; bar <= 1; bar++)
                {
                    var stem = tip + cross * (.147f * bar);

                    g.Beam(dark, stem - Up * .1f, stem + Up * .1f, .016f, .016f);
                }
            }

            var tail = rear + Up * .334f - forward * .036f;

            g.Box(signGreen, tail, new Vector3(.08f, .044f, .32f), rot);
            g.Box(red, tail - forward * .17f, new Vector3(.068f, .059f, .026f), rot);
            g.Beam(signGreen, rear, seat, .032f, .032f);
            g.Beam(mats.white, rear, pedal, .044f, .044f);
            g.Beam(mats.white, pedal, seat, .046f, .046f);
            g.Beam(mats.white, pedal, fork, .054f, .054f);
            g.Beam(signGreen, seat - Up * .27f, fork, .045f, .045f);
            g.Beam(signGreen, front, fork + Up * .17f, .05f, .05f);
            g.Beam(dark, seat - forward * .12f, seat + forward * .12f, .15f, .05f);
            g.Beam(dark, fork + Up * .17f - cross * .29f, fork + Up * .17f + cross * .29f, .033f, .033f);
        }
    }
}
