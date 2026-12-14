using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;

namespace SeoulDrive
{
    public sealed class Roadside
    {
        public readonly List<(Vector2 center, Vector2 direction)> Stops = new List<(Vector2, Vector2)>();

        readonly Ground ground;
        readonly Junctions junctions;
        readonly Surfaces mats;
        readonly Lettering labels;
        readonly Tiles furniture = new Tiles(96);
        readonly Tiles details = new Tiles(98);
        readonly List<Vector2> occupied = new List<Vector2>();
        readonly Random rng = new Random(139);
        readonly Material signGreen, signBlue, red, dark, steel;
        static readonly Vector3 Up = Vector3.up;
        Planting planting;

        public Roadside(Ground ground, Junctions network, Surfaces materials, Lettering text)
        {
            this.ground = ground;
            junctions = network;
            mats = materials;
            labels = text;
            signGreen = mats.Lit(0x006649, .25f);
            signBlue = mats.Lit(0x10528d, .31f);
            red = mats.Lit(0xbf2521, .34f);
            dark = mats.Lit(0x303939, .27f, .39f);
            steel = mats.Lit(0x797c7c, .32f, .34f);
        }

        public void Build(Transform root, City city)
        {
            foreach (var mark in ground.Road.markers)
            {
                if (mark.layer == "arm")
                {
                    occupied.Add(mark.Position);
                }
            }

            Transit(city);
            DirectionBoards();
            planting = new Planting(ground, mats, root);
            Avenue(new Vector2(0, -95), Vector2.up, 3045, 16.8f, 1f, true);
            Avenue(new Vector2(-112, 1429), Vector2.right, 713, 15.7f, .87f);
            Avenue(new Vector2(-105, 2019), Vector2.right, 713, 10f, .85f);
            Avenue(new Vector2(480, 1345), Vector2.up, 805, 10f, .77f, south: true);
            Avenue(new Vector2(-155, 875), Vector2.right, 332, 19.4f, .95f);

            Median();
            SpeedLimit(new Vector2(18.3f, 222), Vector2.up, 50);
            SpeedLimit(new Vector2(18.1f, 610), Vector2.up, 50);
            SpeedLimit(new Vector2(-17.2f, 1110), Vector2.down, 50);
            SpeedLimit(new Vector2(18.5f, 1210), Vector2.up, 50);
            SpeedLimit(new Vector2(-16.7f, 1741), Vector2.down, 50);
            SpeedLimit(new Vector2(23.3f, 2093), Vector2.up, 50);
            SpeedLimit(new Vector2(18.5f, 2220), Vector2.up, 50);
            SpeedLimit(new Vector2(463.1f, 1962), Vector2.down, 30);
            SpeedLimit(new Vector2(469.1f, 1590), Vector2.down, 30);
            SpeedLimit(new Vector2(493.6f, 1499), Vector2.up, 30);

            furniture.Finish("가로등과 안내표지", root);
            details.Finish("보도 시설", root, true, false, 9);
        }

        void Transit(City city)
        {
            foreach (var item in city.points)
            {
                Vector2 p = new Vector2(item.x, item.z);
                bool branch = p.x > 50 && p.y > 1260 && p.y < 2170;
                bool eastWest = !branch || p.x > 450 && p.x < 510;
                float roadAxis = eastWest ? (branch ? Traffic.SouthCenter(p.y) : 0) :
                    (p.y < 1740 ? 1429 : 2019);
                float offset = eastWest ? p.x - roadAxis : roadAxis - p.y;
                Vector2 dir = (eastWest ? Vector2.up : Vector2.right) * Mathf.Sign(offset);
                Vector2 outside = Plan.Right(dir);

                if (Mathf.Abs(offset) > 32 || Mathf.Abs(offset) < 5)
                {
                    continue;
                }

                for (int i = 0; i < 14 && ground.Paved(p - outside * 1.3f); i++)
                {
                    p += outside * .6f;
                }

                if (ground.Paved(p) || junctions.Closest(p, 22) != null)
                {
                    continue;
                }

                if (item.kind == "bus_stop")
                {
                    Shelter(p, dir, item.name);
                }
                else
                {
                    Subway(p, dir, item.name);
                }

                occupied.Add(p);
            }
        }

        void Shelter(Vector2 p, Vector2 dir, string name)
        {
            var g = furniture.At(p);
            Vector3 position = ground.At(p, .14f);
            Vector3 along = Plan.InSpace(dir);
            Vector3 outer = Plan.InSpace(Plan.Right(dir));
            Quaternion rot = Quaternion.LookRotation(along);

            Stops.Add((p, dir));
            g.Box(steel, position + Up * 2.72f, new Vector3(1.96f, .16f, 6.55f), rot);
            g.Box(mats.glass, position + outer * .75f + Up * 1.56f,
                new Vector3(.09f, 1.91f, 5.8f), rot);
            g.Box(mats.Lit(0x998065), position + outer * .28f + Up * .5f,
                new Vector3(.52f, .09f, 4.9f), rot);

            for (int i = -1; i <= 1; i++)
            {
                var end = position + outer * .63f + along * (i * 2.85f);

                g.Tube(steel, end - Up * .23f, end + Up * 2.7f, .078f, 7);
            }

            Vector3 band = position + Up * 2.48f - outer * .96f;
            Vector3 post = position - along * 3.87f;
            Vector3 board = post + Up * 2.39f;

            g.Panel(signBlue, band, along * 6.5f, Up * .47f, -outer);
            labels.Write(g, name, band - outer * .016f, -along, Up, 5.75f, .33f);
            g.Tube(mats.post, post, post + Up * 3.46f, .065f);
            g.Box(signBlue, board, new Vector3(.57f, 1.84f, .14f), rot);
            labels.Write(g, "BUS", board + Up * .63f - along * .08f, outer, Up, .47f, .25f);
            labels.Write(g, "146", board + Up * .21f - along * .08f, outer, Up, .41f, .18f);
            labels.Write(g, "341", board - Up * .04f - along * .08f, outer, Up, .41f, .18f);
        }

        void Subway(Vector2 p, Vector2 dir, string number)
        {
            var g = furniture.At(p);
            Vector3 along = Plan.InSpace(dir);
            Vector3 right = Plan.InSpace(Plan.Right(dir));
            Vector3 post = ground.At(p, .12f) + right * .6f;
            Vector3 center = post + Up * 2.5f;
            Quaternion rot = Quaternion.LookRotation(along);

            g.Box(dark, center - Up * .13f, new Vector3(.64f, 4.78f, .42f), rot);
            g.Box(signGreen, center + Up * 1.72f, new Vector3(.66f, .79f, .45f), rot);
            g.Disk(mats.white, center + Up * 1.72f - along * .24f, -along, .243f);
            labels.Write(g, "2", center + Up * 1.72f - along * .25f, right, Up, .35f, .44f, 0x189e41);
            labels.Write(g, number, center - along * .22f + Up * .83f, right, Up, .48f, .53f, 0xffce49);
            labels.Write(g, "출구", center - along * .22f + Up * .32f, right, Up, .45f, .28f);

            for (int i = 0; i < 2; i++)
            {
                var origin = post + right * (i * 2.5f) + along * 4.1f + Up * .56f;

                g.Box(steel, origin, new Vector3(.19f, 1.12f, 7.4f), rot);
                g.Box(mats.aluminium, origin + Up * .58f, new Vector3(.33f, .09f, 7.5f), rot);
            }
        }

        bool Clear(Vector2 p, float distance)
        {
            foreach (var item in occupied)
            {
                if ((item - p).sqrMagnitude < distance * distance)
                {
                    return false;
                }
            }

            return true;
        }

        void Avenue(Vector2 origin, Vector2 axis, int length, float width, float size,
            bool main = false, bool south = false)
        {
            for (int i = 0; i * 10 < length; i++)
            {
                var middle = origin + axis * (i * 10f);

                if (south)
                {
                    middle.x = Traffic.SouthCenter(middle.y);
                }

                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 right = Plan.Right(axis) * side;
                    Vector2 curb = middle + right * (width * .61f);
                    float maximum = width + (main ? 8 : 5);

                    for (float r = width * .61f; r < maximum && ground.Paved(curb); r += .32f)
                    {
                        curb += right * .32f;
                    }

                    var tree = curb + right * (1.53f + .7f * (float)rng.NextDouble());

                    if (ground.Paved(tree) || !ground.Paved(curb - right) || !Clear(tree, 3.4f) ||
                        junctions.Closest(tree, main ? 30 : 19) != null)
                    {
                        continue;
                    }

                    planting.Add(tree, size);

                    var g = details.At(tree);

                    g.Box(mats.Lit(0x52483c), ground.At(tree, .142f),
                        new Vector3(1.4f, .036f, 1.4f));

                    if (i % 3 == 0)
                    {
                        Vector2 light = tree + axis * 4.55f - right * .7f;

                        if (!ground.Paved(light) && Clear(light, 2.2f))
                        {
                            Streetlamp(light, -right, false);
                        }
                    }

                    if (i % 4 != 0 && !main)
                    {
                        continue;
                    }

                    Vector2 railing = curb + right * .42f;

                    if (i % 5 < 3)
                    {
                        Rail(railing, axis, right);
                    }

                    if (i % 3 == 1)
                    {
                        Vector3 pos = ground.At(tree + axis * 3f);
                        Vector3 outwards = Plan.InSpace(right);
                        Quaternion rotation = Quaternion.LookRotation(outwards);

                        g.Box(mats.Lit(0x626a69), pos + Up * .76f, new Vector3(1.04f, 1.45f, .61f), rotation);
                        g.Box(mats.post, pos + Up * 1.5f, new Vector3(1.12f, .08f, .69f), rotation);
                    }
                }
            }
        }

        void Rail(Vector2 origin, Vector2 axis, Vector2 right)
        {
            var g = details.At(origin);
            Vector3 previous = Vector3.zero;

            for (int i = -2; i <= 2; i++)
            {
                var pos = origin + axis * (i * 2.43f);
                var basePoint = ground.At(pos);

                if (ground.Paved(pos) || !ground.Paved(pos - right * 1.25f))
                {
                    previous = Vector3.zero;

                    continue;
                }

                g.Tube(dark, basePoint, basePoint + Up * 1.12f, .052f, 6);
                g.Tube(mats.yellow, basePoint + Up * .97f, basePoint + Up * 1.04f, .056f, 5, .056f, false);

                if (previous != Vector3.zero)
                {
                    g.Beam(dark, previous + Up * 1.09f, basePoint + Up * 1.09f, .057f, .063f);
                    g.Beam(dark, previous + Up * .51f, basePoint + Up * .51f, .04f, .042f);
                    g.Beam(steel, previous + Up * .76f, basePoint + Up * .76f, .036f, .03f);
                }

                previous = basePoint;
            }
        }

        void Streetlamp(Vector2 position, Vector2 arm, bool doubleArm)
        {
            var g = furniture.At(position);
            Vector3 foot = ground.At(position);
            float height = doubleArm ? 10.2f : 8.65f;
            Vector3 tip = foot + Up * height;

            g.Tube(steel, foot, tip, .149f, 9, .085f);
            g.Tube(dark, foot, foot + Up * .61f, .226f, 9, .175f);

            for (int side = 1; side >= (doubleArm ? -1 : 1); side -= 2)
            {
                Vector3 d = Plan.InSpace(arm) * side;
                var mid = tip + Up * .87f + d * 1.67f;
                var end = mid + Up * .41f + d * 1.78f;

                g.Tube(steel, tip, mid, .088f, 6, .067f);
                g.Tube(steel, mid, end, .068f, 6, .055f);
                g.Beam(dark, end, end + d * 1.41f + Up * .14f, .54f, .135f);
                g.Beam(mats.plaster, end + d * .18f - Up * .059f,
                    end + d * 1.3f + Up * .025f, .38f, .065f);
            }
        }

        void Median()
        {
            for (int i = 106; i < 2940; i += 2)
            {
                var p = new Vector2(Mathf.Lerp(.13f, .83f, Mathf.InverseLerp(430, 1900, i)), i);
                bool laneEachSide = ground.Paved(p - Vector2.right * 4) &&
                    ground.Paved(p + Vector2.right * 4);

                if (ground.Paved(p) || !laneEachSide || junctions.Closest(p, 23) != null)
                {
                    continue;
                }

                if (i % 40 == 0 && !ground.Paved(p + Vector2.up * 3))
                {
                    Streetlamp(p, Vector2.right, true);
                }
                else if (i % 16 == 6 && Clear(p, 8) &&
                    !ground.Paved(p + Vector2.up * 3) && !ground.Paved(p - Vector2.up * 3))
                {
                    planting.Add(p, .81f);
                }

                var g = details.At(p);

                for (int side = -1; side <= 1; side += 2)
                {
                    var border = p + Vector2.right * (1.18f * side);

                    if (!ground.Paved(border))
                    {
                        planting.Shrubs(g, border, .6f + .28f * (float)rng.NextDouble());
                    }
                }
            }
        }

        void SpeedLimit(Vector2 pos, Vector2 forward, int limit)
        {
            var g = furniture.At(pos);
            var foot = ground.At(pos);
            var along = Plan.InSpace(forward);
            var across = Plan.InSpace(Plan.Right(forward));
            var arm = foot + Up * 6.2f;
            var tip = arm - across * 5.2f;
            var face = tip + across * .69f - along * .16f - Up * .51f;

            g.Tube(steel, foot, arm, .099f, 8, .067f);
            g.Tube(steel, arm, tip, .075f, 7, .052f);
            g.Tube(steel, arm - Up * .85f, arm - across * 1.67f, .027f, 5);
            g.Tube(steel, face + along * .026f, face, .57f, 28);
            g.Disk(red, face - along * .012f, -along, .56f, 32);
            g.Disk(mats.white, face - along * .021f, -along, .44f, 32);
            labels.Write(g, limit.ToString(), face - along * .032f, across, Up, .74f, .78f, 0x151816);
        }

        void DirectionBoards()
        {
            Board(243, 1, 17.37f, "역삼역", "Yeoksam Stn", "테헤란로8길", "Teheran-ro 8-gil", "국기원입구");
            Board(716, 1, 20.2f, "선릉역", "Seolleung Stn", "매봉역", "Maebong Stn", "역삼역");
            Board(1284, 1, 20, "선릉역", "Seolleung Stn", "도곡동", "Dogok-dong", "언주로");
            Board(1864, 1, 22.5f, "삼성역", "Samseong Stn", "한티역", "Hanti Stn", "선릉역");
            Board(2584, 1, 20.8f, "삼성역", "Samseong Stn", "대치동", "Daechi-dong", "포스코사거리");
            Board(2170, -1, 20.4f, "역삼역", "Yeoksam Stn", "선릉공원", "Seolleung", "선릉역");
            Board(1572, -1, 20.4f, "역삼역", "Yeoksam Stn", "성수대교", "Seongsu Br", "언주로");
            Board(1000, -1, 18.4f, "강남역", "Gangnam Stn", "논현동", "Nonhyeon-dong", "역삼역");
            Board(416, -1, 17.8f, "강남역", "Gangnam Stn", "국기원", "Kukkiwon", "국기원입구");
        }

        void Board(
            float station, int sign, float distance, string through, string throughEn,
            string right, string rightEn, string name)
        {
            var point = new Vector2(sign * distance, station);
            var g = furniture.At(point);
            var foot = ground.At(point);
            var normal = Vector3.back * sign;
            var across = Vector3.right * sign;
            var tip = foot + Up * 7.6f;
            var end = tip - across * 11;
            var center = tip - across * 7.95f + normal * .25f - Up * .53f;
            var rotation = Quaternion.LookRotation(normal);

            occupied.Add(point);
            g.Tube(steel, foot, tip + Up, .175f, 10, .123f);
            g.Tube(steel, tip, end, .106f, 8);
            g.Tube(steel, tip - Up * .98f, end - Up * .98f, .085f, 7);
            g.Tube(steel, tip + Up * .95f, end + across * .33f, .028f, 6);
            g.Box(steel, center, new Vector3(7.15f, 2.12f, .143f), rotation);
            g.Panel(mats.white, center + normal * .08f, across * 7.08f, Up * 2.08f, normal);
            g.Panel(signGreen, center + normal * .09f, across * 6.96f, Up * 1.97f, normal);

            var header = center + Up * 1.52f;
            var face = center + normal * .127f;

            g.Box(signBlue, header, new Vector3(3.56f, .85f, .13f), rotation);
            labels.Write(g, name, header + normal * .082f, across, Up, 3.19f, .59f);
            g.Panel(mats.white, face, across * .044f, Up * 1.78f, normal);
            labels.Write(g, through, face - across * 1.46f + Up * .33f, across, Up, 2.13f, .78f);
            labels.Write(g, throughEn, face - across * 1.44f - Up * .31f, across, Up, 2.31f, .31f);
            labels.Write(g, right, face + across * 1.51f + Up * .33f, across, Up, 2.18f, .78f);
            labels.Write(g, rightEn, face + across * 1.48f - Up * .31f, across, Up, 2.25f, .31f);

            var leftTip = face - across * 2.91f;
            var rightTip = face + across * 2.84f;

            g.Panel(mats.white, leftTip - Up * .1f, across * .108f, Up * 1.06f, normal);
            g.Face(mats.white, leftTip + Up * .67f, leftTip + Up * .26f - across * .26f,
                leftTip + Up * .26f + across * .26f, normal);
            g.Panel(mats.white, rightTip - Up * .2f, across * .109f, Up * .83f, normal);
            g.Panel(mats.white, rightTip + Up * .19f + across * .14f, across * .38f, Up * .12f, normal);
            g.Face(mats.white, rightTip + Up * .19f + across * .5f,
                rightTip + Up * .43f + across * .195f, rightTip - Up * .06f + across * .195f, normal);
        }
    }
}
