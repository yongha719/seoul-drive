using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;

namespace SeoulDrive
{
    public sealed partial class Roadside
    {
        public readonly List<(Vector2 center, Vector2 direction)> Stops = new List<(Vector2, Vector2)>();

        readonly Ground ground;
        readonly Junctions junctions;
        readonly Surfaces mats;
        readonly Lettering labels;
        readonly Tiles furniture = new Tiles(96);
        readonly Tiles details = new Tiles(98);
        KerbPlan kerbs;
        internal KerbPlan Layout => kerbs;
        internal System.Action<StreetEmitter> Emit { get; set; }
        internal ConcoursePlan Concourse { get; private set; }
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

        internal void Prepare(City city)
        {
            kerbs = new KerbPlan(ground, junctions, city);
            Concourse = new ConcoursePlan(ground, city, kerbs);
            ground.Walkways = WalkingSource.Read(Concourse);
        }

        public void Build(Transform root, City city, IScenerySink output = null)
        {
            if (kerbs == null)
            {
                Prepare(city);
            }

            planting = new Planting(ground, mats, root, output);

            Transit();
            TaxiRanks();
            ParkingOffices();
            DirectionBoards();
            MedianSigns();
            PlantSurvey();
            Median();

            foreach (var road in ground.Guides.avenues)
            {
                Furnish(road);
            }

            StationBicycles();
            Parks(ParkPlan.Read(), root, output);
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

            AlleyLamps();
            furniture.Finish("가로등과 안내표지", root, output: output, kind: SceneryKind.Roadside);
            details.Finish("보도 시설", root, true, false, 9, output);
        }

        void PlantSurvey()
        {
            int aligned = 0;

            foreach (var tree in kerbs.trees)
            {
                var p = tree.position;
                bool boulevard = Mathf.Abs(p.x) < 28 && p.y > 0;
                float scale = tree.crown switch
                {
                    0 => 1.04f,
                    1 => .96f,
                    2 => 1.00f,
                    3 => 1.03f,
                    _ => .79f,
                };

                if (tree.shift < .01f)
                {
                    aligned++;
                }

                planting.Add(p, boulevard ? scale * 1.14f : scale, tree.crown);

                if (Mathf.Abs(p.x) > 2.8f)
                {
                    var g = details.At(p);

                    g.Box(mats.Lit(0x52483c), ground.At(p, .143f),
                        new Vector3(1.16f, .036f, 1.16f), ground.Orientation(p, Vector2.up));
                }
            }

            Debug.Log($"Seoul Drive street trees {kerbs.trees.Count}, original coordinates {aligned}");
        }

        void Furnish(Avenue road)
        {
            var bands = road.sections;
            float next = bands[0].at;
            int index = 0;

            for (int i = 1; i < bands.Length; i++)
            {
                RoadBand a = bands[i - 1];
                RoadBand b = bands[i];

                while (next < b.at)
                {
                    float t = Mathf.InverseLerp(a.at, b.at, next);

                    FitCurb(road, a, b, t, false, index);
                    FitCurb(road, a, b, t, true, index);

                    next += 10;
                    index++;
                }
            }
        }

        void FitCurb(Avenue road, RoadBand a, RoadBand b, float t, bool high, int index)
        {
            float first = high ? a.high : a.low;
            float last = high ? b.high : b.low;
            float station = Mathf.Lerp(a.at, b.at, t);
            float value = Mathf.Lerp(first, last, t);
            var curb = road.alongX ? new Vector2(station, value) : new Vector2(value, station);
            var axis = (b.Position(road.alongX) - a.Position(road.alongX)).normalized;
            var right = Plan.Right(axis) * (road.alongX == high ? -1 : 1);
            bool main = road.guide == "테헤란로" && station > 0;

            // Junction flares and access mouths take precedence over the
            // estimated avenue envelope. Do not bridge them with railings.
            if (!ground.Paved(curb - right * 1.1f) || ground.Paved(curb + right * .5f) ||
                ground.NearCrosswalk(curb, 6) || junctions.Closest(curb, main ? 25 : 17) != null)
            {
                return;
            }

            if (index % 3 == 0)
            {
                PlaceLight(curb, axis, right);
            }

            bool protectedStretch = main && station > 2050 && station < 2670;

            if (protectedStretch || main && index % 5 < 3 || !main && index % 7 == 0)
            {
                Rail(curb + right * .43f, axis, right);
            }

            if (index % 12 != 1 || road.local)
            {
                return;
            }

            Vector2 spot = curb + right * 1.8f;

            if (!kerbs.Clear(spot, 1.75f) || kerbs.BlocksFootpath(spot))
            {
                return;
            }

            var g = details.At(spot);
            Vector3 pos = ground.At(spot, .1f);
            Vector3 outward = Plan.InSpace(right);
            Quaternion rotation = Quaternion.LookRotation(outward);

            kerbs.Reserve(spot);
            g.Box(mats.Lit(0x626a69), pos + Up * .76f, new Vector3(1.04f, 1.45f, .61f), rotation);
            g.Box(mats.post, pos + Up * 1.5f, new Vector3(1.12f, .08f, .69f), rotation);
        }

        void PlaceLight(Vector2 curb, Vector2 axis, Vector2 right)
        {
            for (int i = 0; i < 7; i++)
            {
                float delta = (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2) * 1.1f;
                var light = curb + axis * delta + right * 1.21f;

                if (kerbs.Clear(light, 1.92f) && !ground.Paved(light - right * .55f) &&
                    !kerbs.BlocksFootpath(light) && !ground.NearCrosswalk(light, 4.4f))
                {
                    kerbs.Reserve(light);
                    Streetlamp(light, -right, false);

                    return;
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

                if (!kerbs.Clear(pos, .6f) || !ground.Paved(pos - right * 1.25f) ||
                    ground.NearCrosswalk(pos, 3.4f))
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

            if (!doubleArm && Mathf.Abs(position.x) < 26 && Mathf.Abs(arm.x) > .9f)
            {
                AvenueBanner(g, foot, Plan.InSpace(arm));
            }

            for (int side = 1; side >= (doubleArm ? -1 : 1); side -= 2)
            {
                Vector3 d = Plan.InSpace(arm) * side;
                var mid = tip + Up * .87f + d * 1.67f;
                var end = mid + Up * .41f + d * 1.78f;

                g.Tube(steel, tip, mid, .088f, 6, .067f);
                g.Tube(steel, mid, end, .068f, 6, .055f);
                g.Beam(dark, end, end + d * 1.41f + Up * .14f, .54f, .135f);
                Emit?.Invoke(StreetEmitter.Pole(end + d * .74f - Up * .105f, d, doubleArm));
                g.Beam(mats.lantern, end + d * .18f - Up * .059f,
                    end + d * 1.3f + Up * .025f, .38f, .065f);
            }
        }

        void AlleyLamps()
        {
            foreach (var site in new AlleyLighting(ground, kerbs).Place())
            {
                var g = furniture.At(site.foot);
                var basePoint = ground.At(site.foot);
                var arm = Plan.InSpace(site.facing);
                var top = basePoint + Up * 5.48f;
                var joint = top + arm * .82f + Up * .45f;
                var end = joint + arm * 1.17f + Up * .07f;
                var centre = end - arm * .373f;

                g.Tube(steel, basePoint, top, .109f, 7, .061f);
                g.Tube(dark, basePoint, basePoint + Up * .49f, .157f, 7, .124f);
                g.Tube(steel, top, joint, .058f, 6, .046f);
                g.Tube(steel, joint, end, .051f, 6, .041f);
                g.Beam(dark, joint + arm * .34f, end, .33f, .117f);
                g.Beam(mats.lantern, centre - arm * .30f - Up * .091f, end - arm * .08f - Up * .059f, .275f, .046f);
                Emit?.Invoke(StreetEmitter.Local(centre - Up * .132f, arm));
            }
        }

        void Median()
        {
            var links = ground.Road.pavedMedians;

            foreach (var link in links)
            {
                if (link.last - link.first > 24)
                {
                    RefugeRail(link, -1);
                    RefugeRail(link, 1);
                }
            }

            int next = 0;

            for (int i = 106; i < 2940; i += 2)
            {
                while (next < links.Length && links[next].last + 1 < i)
                {
                    next++;
                }

                if (next < links.Length && links[next].first - 1 < i)
                {
                    continue;
                }

                var p = new Vector2(Mathf.Lerp(.13f, .83f, Mathf.InverseLerp(430, 1900, i)), i);
                bool laneEachSide = ground.Paved(p - Vector2.right * 4) &&
                    ground.Paved(p + Vector2.right * 4);

                if (ground.Paved(p) || !laneEachSide || junctions.Closest(p, 23) != null)
                {
                    continue;
                }

                if (i % 40 == 0 && kerbs.Clear(p, 2.23f) && !ground.Paved(p + Vector2.up * 3))
                {
                    Streetlamp(p, Vector2.right, true);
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

        void RefugeRail(PavedMedian link, int side)
        {
            Vector3 previous = Vector3.zero;
            int segments = Mathf.CeilToInt((link.last - link.first - 4) / 2.12f);

            for (int i = 0; i <= segments; i++)
            {
                float z = Mathf.Lerp(link.first + 2, link.last - 2, (float)i / segments);
                var center = new Vector2(1, z);
                var outward = Vector2.right * side;
                float width = 0;

                while (width < 2.2f && !ground.Paved(center + outward * width))
                {
                    width += .1f;
                }

                Vector2 p = center + outward * (width - .36f);

                // The walks on opposite carriageways are staggered. Leave
                // an opening only on the side where each zebra actually ends.
                if (width < .7f || !kerbs.Clear(p, .43f) || ground.NearCrosswalk(p, 3.78f))
                {
                    previous = Vector3.zero;

                    continue;
                }

                var g = furniture.At(p);
                Vector3 basePoint = ground.At(p, .139f);
                float height = side < 0 ? .94f : 1.35f;

                g.Tube(dark, basePoint, basePoint + Up * height, .047f, 7);
                g.Tube(steel, basePoint + Up * (height - .04f), basePoint + Up * (height + .012f), .059f, 7);

                if (previous != Vector3.zero)
                {
                    g.Beam(steel, previous + Up * height, basePoint + Up * height, .068f, .066f);

                    for (int level = 1; level < 4; level++)
                    {
                        Vector3 rise = Up * (.18f + level * .147f);

                        g.Beam(dark, previous + rise, basePoint + rise, .035f, .036f);
                    }
                }

                previous = basePoint;
            }
        }

        void SpeedLimit(Vector2 pos, Vector2 forward, int limit)
        {
            pos = kerbs.FitSupport(pos, Plan.Right(forward), .85f);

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
            g.Disk(mats.limitRing, face - along * .012f, -along, .56f, 32);
            g.Disk(mats.reflectiveWhite, face - along * .021f, -along, .44f, 32);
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
            var target = new Vector2(sign * distance, station);
            var point = kerbs.FitSupport(target, Vector2.right * sign, .95f);
            var g = furniture.At(point);
            var foot = ground.At(point);
            var normal = Vector3.back * sign;
            var across = Vector3.right * sign;
            var tip = foot + Up * 7.6f;
            var end = tip - across * 11;
            var center = tip - across * 7.95f + normal * .25f - Up * .53f;
            var rotation = Quaternion.LookRotation(normal);

            g.Tube(steel, foot, tip + Up, .175f, 10, .123f);
            g.Tube(steel, tip, end, .106f, 8);
            g.Tube(steel, tip - Up * .98f, end - Up * .98f, .085f, 7);
            g.Tube(steel, tip + Up * .95f, end + across * .33f, .028f, 6);
            g.Box(steel, center, new Vector3(7.15f, 2.12f, .143f), rotation);
            g.Panel(mats.reflectiveWhite, center + normal * .08f, across * 7.08f, Up * 2.08f, normal);
            g.Panel(mats.guideSign, center + normal * .09f, across * 6.96f, Up * 1.97f, normal);

            var header = center + Up * 1.52f;
            var face = center + normal * .127f;

            g.Box(mats.streetName, header, new Vector3(3.56f, .85f, .13f), rotation);
            labels.Write(g, name, header + normal * .082f, across, Up, 3.19f, .59f, illuminated: true);
            g.Panel(mats.reflectiveWhite, face, across * .044f, Up * 1.78f, normal);
            labels.Write(g, through, face - across * 1.46f + Up * .33f, across, Up, 2.13f, .78f, illuminated: true);
            labels.Write(g, throughEn, face - across * 1.44f - Up * .31f, across, Up, 2.31f, .31f, illuminated: true);
            labels.Write(g, right, face + across * 1.51f + Up * .33f, across, Up, 2.18f, .78f, illuminated: true);
            labels.Write(g, rightEn, face + across * 1.48f - Up * .31f, across, Up, 2.25f, .31f, illuminated: true);

            var leftTip = face - across * 2.91f;
            var rightTip = face + across * 2.84f;

            g.Panel(mats.reflectiveWhite, leftTip - Up * .1f, across * .108f, Up * 1.06f, normal);
            g.Face(mats.reflectiveWhite, leftTip + Up * .67f, leftTip + Up * .26f - across * .26f,
                leftTip + Up * .26f + across * .26f, normal);
            g.Panel(mats.reflectiveWhite, rightTip - Up * .2f, across * .109f, Up * .83f, normal);
            g.Panel(mats.reflectiveWhite, rightTip + Up * .19f + across * .14f, across * .38f, Up * .12f, normal);
            g.Face(mats.reflectiveWhite, rightTip + Up * .19f + across * .5f,
                rightTip + Up * .43f + across * .195f, rightTip - Up * .06f + across * .195f, normal);
        }
    }
}
