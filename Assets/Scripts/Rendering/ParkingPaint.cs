using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class StreetSurface
    {
        void ParkingMarkings(Transform parent, IScenerySink output)
        {
            HantiPaving(parent, output);

            foreach (var bay in ground.Parking.Spaces)
            {
                // The white dividers on 26-gil are original survey polylines.
                if (bay.lot == 26)
                {
                    continue;
                }

                BayOutline(bay);

                if (bay.reserved)
                {
                    AccessiblePanel(bay);
                }
                else if (bay.lot > 0)
                {
                    NumberPanel(bay);
                }
            }

            // The flared beginning of the row opposite the POSCO complex.
            var corner = new Vector2(50.43f, 2599.5f);
            var end = new Vector2(45.18f, 2601.37f);

            Strip(mats.white, corner, end, .12f, .017f);

            for (int i = 1; i < 5; i++)
            {
                var start = Vector2.Lerp(end, corner, .2f * i);
                var tip = start + new Vector2(.58f, 2601.46f - start.y);

                Strip(mats.white, start, tip, .13f, .018f);
            }

            Drain(new Vector2(60.2f, 2191.03f), Vector2.up, 10.8f);
        }

        void BayOutline(ParkingSpace bay)
        {
            var length = bay.Axis * (.5f * bay.length);
            var edge = bay.Outward * (bay.width * .5f - .046f);
            var forward = bay.Point + length;
            var back = bay.Point - length;
            var inside = back - edge;
            bool broken = bay.lot == 0;
            int strokes = broken ? 5 : 3;

            for (int i = 0; i < strokes; i++)
            {
                var a = inside + length * (2f * i / strokes);
                var b = inside + length * (2f * (i + (broken ? .62f : 1f)) / strokes);

                Strip(mats.white, a, b, .096f, .022f);
            }

            // Leave the outer edge open against the kerb.
            Strip(mats.white, back - edge, back + edge, .11f, .021f);

            if (bay.last || broken)
            {
                Strip(mats.white, forward - edge, forward + edge, .11f, .021f);
            }
        }

        void NumberPanel(ParkingSpace bay)
        {
            bool hanti = bay.lot == 63;
            var center = bay.Point - bay.Outward * (.5f * bay.width - .48f);
            var across = bay.Axis;
            var up = bay.Outward;

            if (hanti)
            {
                Strip(mats.Lit(0x256d9a), center - across * .65f, center + across * .65f, .69f, .021f);
            }

            string number = (bay.ordinal + 1).ToString("00");
            var along = Plan.InSpace(across, ground.Grade(center, across)).normalized;
            var away = Plan.InSpace(up, ground.Grade(center, up)).normalized;

            text.Write(
                paint.At(center), number, ground.At(center, .029f),
                -along, away, hanti ? .72f : .54f, hanti ? .55f : .36f,
                stretch: true);
        }

        void AccessiblePanel(ParkingSpace bay)
        {
            var center = bay.Point;
            var axis = bay.Axis;
            var right = Plan.Right(axis);
            var g = paint.At(center);
            var blue = mats.Lit(0x165e92, .24f);

            for (int i = -2; i <= 2; i++)
            {
                var mid = center + axis * (1.28f * i);

                Strip(blue, mid - axis * .64f, mid + axis * .64f, 2.15f, .016f);
            }

            Vector2 At(float x, float z) => center + right * x + axis * z;

            var hub = At(-.17f, -.255f);

            for (int i = 0; i < 26; i++)
            {
                float a = 1.92f + i * .166f;
                float b = a + .166f;
                var first = hub + (right * Mathf.Cos(a) + axis * Mathf.Sin(a)) * .42f;
                var last = hub + (right * Mathf.Cos(b) + axis * Mathf.Sin(b)) * .42f;

                Strip(mats.white, first, last, .118f, .028f);
            }

            var head = At(-.22f, .73f);

            g.Disk(mats.white, ground.At(head, .027f), ground.Up(head), .162f);
            Strip(mats.white, At(-.25f, .5f), At(-.17f, -.04f), .136f, .028f);
            Strip(mats.white, At(-.2f, .27f), At(.19f, .27f), .112f, .028f);
            Strip(mats.white, At(-.22f, -.03f), At(.31f, -.03f), .13f, .028f);
            Strip(mats.white, At(.27f, 0), At(.5f, -.49f), .13f, .028f);
            Strip(mats.white, At(.46f, -.5f), At(.69f, -.43f), .12f, .028f);
        }

        void Drain(Vector2 mid, Vector2 across, float width)
        {
            var along = Plan.Right(across);
            var steel = mats.Lit(0x747878, .31f, .43f);

            for (int i = -6; i < 6; i++)
            {
                var start = mid + across * (width * i / 12);
                var end = mid + across * (width * (i + 1) / 12);

                Strip(mats.charcoal, start, end, .285f, .011f);
                Strip(steel, start + along * .13f, end + along * .13f, .034f, .015f);
                Strip(steel, start - along * .13f, end - along * .13f, .034f, .015f);

                for (int slat = 0; slat < 10; slat++)
                {
                    var p = Vector2.Lerp(start, end, slat * .1f);

                    Strip(steel, p - along * .13f, p + along * .13f, .032f, .015f);
                }
            }
        }

        // The Hanti alley has a continuous two-colour brick pattern.
        // The waves and rings here are visual estimates, never lane lines.
        void HantiPaving(Transform parent, IScenerySink output)
        {
            var tile = new Tiles(90);
            const int rows = 214;
            const float pitch = .6f;

            Vector2 Point(int i, int side)
            {
                float z = 1868 + pitch * i;
                float x = 826.22f - (z - 1868) * .0118f;
                float center = x + .39f + Mathf.Sin(i * .147f) * .46f;

                return new Vector2(side switch
                {
                    0 => x - 3.76f,
                    1 => center - 1.32f,
                    2 => center + 1.32f,
                    _ => x + 3.71f,
                }, z);
            }

            for (int i = 0; i < rows; i++)
            {
                var group = tile.At(Point(i, 1));

                for (int band = 0; band < 3; band++)
                {
                    var a = Point(i, band);
                    var b = Point(i, band + 1);
                    var c = Point(i + 1, band + 1);
                    var d = Point(i + 1, band);
                    var material = band == 1 ? mats.slatePavers : mats.redPavers;

                    group.QuadUv(
                        material, ground.At(a, .012f), ground.At(b, .012f),
                        ground.At(c, .012f), ground.At(d, .012f), ground.Up(b),
                        a / 2.87f, b / 2.87f, c / 2.87f, d / 2.87f
                    );
                }

                if (i % 19 == 8)
                {
                    var p = .5f * (Point(i, 1) + Point(i, 2));

                    group.Disk(mats.Lit(0xd9a951), ground.At(p, .022f), ground.Up(p), .335f);
                }
            }

            tile.Finish("한티역 보도블록", parent, false, true, output: output);
        }
    }
}
