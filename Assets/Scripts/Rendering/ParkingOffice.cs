using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Roadside
    {
        void ParkingOffices()
        {
            foreach (var fixture in kerbs.parking)
            {
                var p = ground.At(fixture.point, .136f);
                var face = Plan.InSpace(fixture.facing);
                var across = Vector3.Cross(face, Up);

                switch (fixture.kind)
                {
                    case ParkingFixtureKind.Booth:
                        Booth(p, face, across);
                        break;
                    case ParkingFixtureKind.Meter:
                        Meter(p, face, across);
                        break;
                    case ParkingFixtureKind.Board:
                        ParkingBoard(p, across);
                        break;
                    case ParkingFixtureKind.Guard:
                        PavementGuard(p, across);
                        break;
                }
            }
        }

        void PavementGuard(Vector3 p, Vector3 side)
        {
            var g = details.At(p.Xz());
            var head = p + Up * .81f;
            var cap = mats.aluminium;

            for (int i = -1; i <= 1; i += 2)
            {
                var foot = p + side * (.81f * i);
                var bend = foot + Up * .665f;
                var basePoint = ground.At(foot.Xz(), .13f);

                g.Tube(steel, basePoint - Up * .01f, basePoint + Up * .053f, .091f, 10);
                g.Tube(cap, basePoint, bend, .032f);
                g.Tube(mats.yellow, bend - Up * .23f, bend - Up * .066f, .034f);
                g.Tube(cap, bend, head + side * (.669f * i), .032f);
            }

            g.Tube(cap, head - side * .68f, head + side * .68f, .032f);
            g.Tube(steel, p - side * .81f + Up * .4f, p + side * .81f + Up * .4f, .025f);
        }

        void ParkingBoard(Vector3 basePoint, Vector3 forward)
        {
            var g = furniture.At(basePoint.Xz());
            var panel = basePoint + Up * 2.49f;
            var frame = Quaternion.LookRotation(forward);

            g.Tube(steel, basePoint - Up * .09f, panel, .046f);
            g.Box(mats.white, panel, new Vector3(.73f, .94f, .069f), frame);

            for (int i = -1; i <= 1; i += 2)
            {
                var face = forward * i;
                var side = Vector3.Cross(face, Up);
                var middle = panel + face * .037f;

                g.Panel(signBlue, middle, side * .69f, Up * .89f, face);
                labels.Write(g, "P", middle + face * .004f + Up * .127f, side, Up, .54f, .66f);
                labels.Write(g, "공영주차장", middle + face * .004f - Up * .29f, side, Up, .614f, .153f);
            }
        }

        void Meter(Vector3 p, Vector3 face, Vector3 side)
        {
            var g = details.At(p.Xz());
            var rot = Quaternion.LookRotation(face);
            var blue = mats.Lit(0x15569c, .31f, .11f);
            var screen = mats.DarkGlass(0x101d2d);
            var front = p + face * .15f;
            var keys = front + Up * 1.15f;

            g.Box(steel, p + Up * .085f, new Vector3(.33f, .205f, .29f), rot);
            g.Box(blue, p + Up * .85f, new Vector3(.325f, 1.63f, .274f), rot);
            g.Box(mats.white, p + Up * .864f + face * .017f, new Vector3(.265f, 1.45f, .25f), rot);
            g.Box(dark, p + Up * 1.609f, new Vector3(.355f, .206f, .3f), rot);
            g.Box(dark, p + Up * 1.423f + face * .051f, new Vector3(.333f, .042f, .385f), rot);
            g.Panel(screen, front + Up * 1.296f, side * .224f, Up * .19f, face);
            g.Panel(mats.aluminium, keys, side * .182f, Up * .085f, face);

            for (int i = -1; i <= 1; i++)
            {
                var row = keys + side * (i * .049f) + face * .004f;

                g.Panel(dark, row, side * .038f, Up * .025f, face);
            }

            g.Panel(dark, front + Up * .95f, side * .13f, Up * .043f, face);
            g.Panel(blue, front + Up * .54f, side * .214f, Up * .53f, face);
            labels.Write(g, "P", front + face * .005f + Up * .668f, side, Up, .143f, .207f);
            labels.Write(g, "주차요금", front + face * .005f + Up * .419f, side, Up, .183f, .057f);
            labels.Write(g, "카드결제", front + face * .007f + Up * 1.051f, side, Up, .185f, .062f, 0x275381);
        }

        void Booth(Vector3 p, Vector3 face, Vector3 side)
        {
            var g = furniture.At(p.Xz());
            var close = details.At(p.Xz());
            var rot = Quaternion.LookRotation(face);
            var sill = mats.Lit(0x72777c, .36f, .49f);
            var body = mats.Lit(0xb4b8ba, .49f, .23f);
            var glass = mats.DarkGlass(0x294355);
            var fascia = p + Up * 2.426f;
            var window = p + Up * 1.61f;

            g.Box(sill, p + Up * .093f, new Vector3(2.23f, .26f, 1.41f), rot);
            g.Box(body, p + Up * .601f, new Vector3(2.19f, .932f, 1.37f), rot);
            g.Box(glass, window, new Vector3(2.105f, 1.164f, 1.294f), rot);
            g.Box(sill, window + Up * .613f, new Vector3(2.24f, .145f, 1.418f), rot);
            g.Box(dark, fascia, new Vector3(2.354f, .294f, 1.55f), rot);
            g.Box(body, fascia + Up * .174f, new Vector3(2.397f, .078f, 1.584f), rot);
            g.Box(mats.aluminium, p + Up * 1.081f, new Vector3(2.234f, .091f, 1.444f), rot);

            for (int i = -1; i <= 1; i += 2)
            {
                var jamb = p + side * (i * 1.066f);
                var board = fascia + side * (i * 1.181f);
                var along = face * -i;

                g.Box(sill, jamb + face * .65f + Up * 1.17f, new Vector3(.098f, 2.18f, .107f), rot);
                g.Box(sill, jamb - face * .65f + Up * 1.17f, new Vector3(.098f, 2.18f, .107f), rot);
                g.Box(mats.aluminium, jamb + Up * 1.61f, new Vector3(.054f, 1.114f, .051f), rot);
                labels.Write(g, "공영주차장", board, along, Up, 1.17f, .206f);

                var slat = window + side * (i * .463f);

                close.Box(steel, slat + face * .659f, new Vector3(.063f, 1.139f, .042f), rot);
                close.Box(mats.aluminium, slat - face * .654f, new Vector3(.028f, 1.139f, .028f), rot);
            }

            var label = fascia + face * .778f;
            var counter = p + Up * 1.11f + face * .745f;
            var card = window + face * .673f + side * .744f;
            var panel = card + face * .005f;

            g.Panel(signBlue, label, side * 2.306f, Up * .264f, face);
            labels.Write(g, "공영주차장 관리소", label + face * .004f, side, Up, 2.05f, .205f);
            close.Box(dark, counter, new Vector3(.902f, .043f, .238f), rot);
            close.Panel(mats.white, card, side * .45f, Up * .59f, face);
            labels.Write(close, "주차요금", panel + Up * .2f, side, Up, .388f, .084f, 0x1c497c);

            for (int i = 0; i < 5; i++)
            {
                close.Panel(steel, panel + Up * (.093f - .061f * i), side * .347f, Up * .014f, face);
            }

            var spot = p + face * .63f;

            Cone(ground.At((spot + side * 1.71f).Xz(), .139f));
            Cone(ground.At((spot - side * 1.72f).Xz(), .139f));
        }

        void Cone(Vector3 point)
        {
            var g = details.At(point.Xz());
            var orange = mats.Lit(0xff671f);

            g.Box(mats.rubber, point + Up * .027f, new Vector3(.372f, .062f, .372f));
            g.Tube(orange, point + Up * .054f, point + Up * .653f, .157f, 10, .039f);
            g.Tube(mats.white, point + Up * .329f, point + Up * .437f, .111f, 10, .086f);
            g.Tube(mats.white, point + Up * .49f, point + Up * .555f, .077f, 10, .065f);
        }
    }
}
