using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Skyline
    {
        float Threshold(Vector3 head)
        {
            return ground.Height(head.Xz()) + BuildingLevels.Paving + .075f - head.y;
        }

        void ThresholdStep(
            Geometry g, Vector3 head, Vector3 side, Vector3 normal,
            float width, float level, Quaternion rotation, bool doorway = true)
        {
            Vector3 sill = head + Up * level;
            Vector3 left = sill - side * (width * .5f) + normal * .091f;
            Vector3 right = sill + side * (width * .5f) + normal * .091f;
            float depth = Mathf.Min(width * .6f, 2.12f);
            float lower = Mathf.Min(Threshold(left), Threshold(right)) - .31f;

            g.Quad(mats.concrete, left + Up * lower, right + Up * lower, right, left, normal);

            if (!doorway)
            {
                return;
            }

            g.Box(mats.kerb, sill + normal * .227f - Up * .071f,
                new Vector3(depth, .155f, .45f), rotation);
        }

        void BusinessEntrance(
            Building b, Vector3 n, Vector3 mid, Vector3 side,
            float span, float setback)
        {
            Geometry g = shops.At(mid.Xz());
            var rotation = Quaternion.LookRotation(n);
            var edge = b.built > 2007 || b.id % 3 == 0 ? mats.aluminium : mats.kerb;
            var accent = b.id % 2 == 0 ? mats.charcoal : mats.post;
            int bays = Mathf.Clamp(Mathf.RoundToInt(span / 5.7f), 1, 14);
            float width = span / bays;
            Vector3 entry = mid - side * (width * .5f * ((bays + 1) % 2));
            float projection = Mathf.Clamp(setback - 1.25f, .56f, 3.45f);
            float visorLevel = Mathf.Min(-.88f, Threshold(entry) + 3.71f);

            g.Box(edge, mid + n * .22f - Up * .16f, new Vector3(span, .45f, .55f), rotation);

            for (int i = 0; i < bays; i++)
            {
                var unit = mid + side * (width * (i + .5f) - .5f * span);
                float y = Threshold(unit);
                var window = unit + n * .08f + Up * (.5f * (y - .52f));
                float h = -y - .52f;
                bool door = i == (bays - 1) / 2;
                Material inside = door || b.id % 3 == 0 ? interiors[7] : interiors[3];

                g.Panel(inside, window, side * width, Up * h, n);

                for (int j = 0; j < 4; j++)
                {
                    float x = width * (.25f * j - .5f);
                    Vector3 mullion = window + side * x + n * .042f;

                    if (j == 0)
                    {
                        g.Box(edge, mullion, new Vector3(.31f, h + .57f, .39f), rotation);
                    }
                    else
                    {
                        g.Panel(accent, mullion, side * .056f, Up * h, n);
                    }
                }

                g.Panel(accent, window + Up * (.22f * h) + n * .052f, side * width, Up * .09f, n);

                ThresholdStep(g, unit, side, n, width, y, rotation, door);

                if (door)
                {
                    float bar = y + 1.03f;

                    for (int sign = -1; sign <= 1; sign += 2)
                    {
                        Vector3 handle = unit + side * (.16f * sign) + n * .22f + Up * bar;

                        g.Box(mats.aluminium, handle, new Vector3(.046f, .76f, .043f), rotation);
                    }
                }
            }

            Vector3 hood = entry + n * (projection * .5f) + Up * visorLevel;
            float visor = Mathf.Min(width * 1.34f, span - .18f);

            g.Box(accent, hood, new Vector3(visor, .27f, projection), rotation);
            g.Box(edge, hood + Up * .17f, new Vector3(visor + .15f, .07f, projection + .18f), rotation);
            g.Box(mats.Glow(0xf6e6c6), hood + n * (projection * .4f) - Up * .14f,
                new Vector3(visor * .8f, .025f, .09f), rotation);

            if (string.IsNullOrWhiteSpace(b.name))
            {
                return;
            }

            var fascia = entry + Up * (visorLevel + .46f) + n * .54f;
            float plaque = Mathf.Min(span - .34f, Mathf.Max(4, b.name.Length * .68f));

            g.Panel(mats.charcoal, fascia, side * plaque, Up * .66f, n);
            labels.Write(g, b.name, fascia + n * .026f, side, Up, plaque - .4f, .44f);
        }

        void Residential(
            Building b, Vector3 n, Vector3 mid, Vector3 side,
            float span, float upper, int floors, float setback)
        {
            Geometry g = shops.At(mid.Xz());
            var rotation = Quaternion.LookRotation(n);
            var accent = b.built > 2001 ? mats.aluminium : mats.charcoal;
            var origin = mid + n * .085f;
            float clearance = Mathf.Max(.2f, setback - 1.1f);
            float overhang = Mathf.Min(clearance, .86f);
            float entryX = (b.id % 2 == 0 ? 1 : -1) * (.5f * span - 1.65f);
            Vector3 entrance = origin + side * entryX;
            float curb = Threshold(entrance);
            float lintel = Mathf.Min(-.28f, curb + 2.65f);
            var glass = entrance + Up * ((lintel + curb) * .5f);

            g.Box(mats.concrete, origin + n * .04f, new Vector3(span, .25f, .33f), rotation);
            g.Panel(mats.charcoal, glass, side * 2.05f, Up * (lintel - curb), n);
            g.Panel(mats.glass, glass + n * .04f, side * 1.63f, Up * (lintel - curb - .23f), n);
            g.Box(accent, glass + n * .06f, new Vector3(.067f, lintel - curb, .09f), rotation);
            g.Box(accent, entrance + Up * lintel + n * (overhang * .5f),
                new Vector3(2.4f, .15f, overhang), rotation);
            g.Box(mats.concrete, entrance + Up * (curb + .06f) + n * (overhang * .51f),
                new Vector3(2.36f, .18f, overhang), rotation);

            if (span >= 7.5f)
            {
                var bay = origin - side * (entryX * .6f);
                float access = Threshold(bay);
                var opening = bay + Up * (.5f * (access - .32f));
                float wide = Mathf.Min(span - 4.1f, 6.25f);

                g.Panel(b.id % 3 == 1 ? mats.rubber : mats.post, opening, side * wide, Up * (-access - .32f), n);

                if (b.id % 3 != 1)
                {
                    for (float y = -.46f; y > access; y -= .24f)
                    {
                        g.Panel(mats.charcoal, bay + Up * y + n * .021f, side * wide, Up * .019f, n);
                    }
                }
                else
                {
                    var post = opening + n * .056f;

                    g.Box(mats.kerb, post, new Vector3(.33f, -access - .3f, .25f), rotation);
                    labels.Write(g, "P", entrance + side * -Mathf.Sign(entryX) * 1.28f - Up,
                        side, Up, .4f, .46f, 0x184883);
                }
            }

            float pitch = upper / (floors - 1);

            if (setback >= 3 && span > 6 && span < 40)
            {
                var pipe = origin + side * (span * .5f - .31f);

                g.Tube(mats.post, pipe + Up * curb, pipe + Up * upper, .057f, 6);

                for (int i = 0; i < Mathf.Min(4, floors - 1); i++)
                {
                    var floor = origin + Up * (pitch * i);
                    float deck = Mathf.Clamp(span * .42f, 2.4f, 6.2f);
                    float level = Mathf.Clamp(pitch * .33f, .76f, 1.08f);
                    Vector3 rim = floor + n * .66f + side * (span * .13f);

                    g.Box(mats.plaster, rim - n * .32f, new Vector3(deck, .15f, .8f), rotation);
                    g.Box(accent, rim + Up * level, new Vector3(deck, .065f, .065f), rotation);
                    g.Panel(mats.glass, rim + Up * (level * .54f), side * deck, Up * (level * .78f), n);

                    for (int j = -1; j <= 1; j++)
                    {
                        Vector3 bar = rim + Up * (level * .5f) + side * (j * (deck * .5f - .04f)) + n * .04f;

                        g.Panel(accent, bar, side * .066f, Up * level, n);
                    }
                }
            }

            if (b.id % 4 != 0 && span > 7)
            {
                Vector3 condenser = origin - side * (span * .37f) + Up * .64f + n * .2f;

                g.Box(mats.plaster, condenser, new Vector3(.92f, .65f, .42f), rotation);
                g.Tube(mats.post, condenser + n * .215f, condenser + n * .237f, .244f, 12);
                g.Tube(mats.charcoal, condenser + n * .239f, condenser + n * .255f, .2f, 12);
            }
        }
    }
}
