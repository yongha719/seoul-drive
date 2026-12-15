using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Skyline
    {
        // Both halls face Dogok-ro. Keep the setback and the change in width
        // along the property line instead of extruding a single bounding box.
        void DepartmentStore(Geometry g, Building site, BuildingProfile profile)
        {
            var levels = new BuildingLevels(ground, site, profile);
            var roof = Plan.InSpace(levels.Center, levels.Eave);
            bool annex = profile.Landmark == TowerStyle.Annexe;
            float depth = annex ? 9.4f : 14.9f;
            float splice = levels.Highest + depth;
            var stone = mats.Lit(0xc8bba9, .28f);
            var reveal = mats.Lit(0x847771, .29f);

            for (int i = 0; i < site.p.Length; i++)
            {
                var p = site.p[i].Position;
                var q = site.p[(i + 1) % site.p.Length].Position;
                var a = Plan.InSpace(p, levels.Bottom);
                var b = Plan.InSpace(q, levels.Bottom);
                var eaveA = Plan.InSpace(p, levels.Eave);
                var eaveB = Plan.InSpace(q, levels.Eave);
                var n = Plan.InSpace(Plan.Right(q - p).normalized * levels.Winding);
                var side = Vector3.Cross(n, Up);
                var top = (eaveA + eaveB) * .5f;
                float span = (a - b).magnitude;
                var axis = Quaternion.LookRotation(n);

                g.Quad(stone, a, b, eaveB, eaveA, n);
                g.Face(mats.kerb, roof, eaveA, eaveB, Up);
                g.Box(reveal, top - Up * .33f, new Vector3(span, .72f, 1.1f), axis);
                g.Box(stone, top + Up * .14f, new Vector3(span + .12f, .29f, 1.36f), axis);

                if (span < 18)
                {
                    continue;
                }

                var cornice = new Vector3(top.x, splice, top.z);
                float panelHeight = levels.Eave - splice - 1.1f;
                var upper = cornice + Up * (.5f * panelHeight);

                g.Box(reveal, cornice + n * .28f, new Vector3(span, .93f, .97f), axis);
                g.Box(stone, cornice + n * .24f + Up * .44f, new Vector3(span, .21f, 1.18f), axis);

                if (n.x > .6f || Mathf.Abs(n.z) > .62f)
                {
                    DepartmentPanels(g, upper, n, side, span, panelHeight, annex, stone, reveal);
                }

                var head = cornice - Up * (depth - 5.06f);
                var setback = StreetFront(head, n);

                if (setback > 0)
                {
                    BusinessEntrance(site, n, head, side, span, setback);
                }

                float glass = cornice.y - head.y - .51f;
                var window = head + Up * (glass * .5f) + n * .081f;
                int panesWide = Mathf.CeilToInt(span / 1.84f);

                g.Panel(mats.DarkGlass(0x537983), window, side * span, Up * glass, n);

                for (int j = 0; j <= panesWide; j++)
                {
                    var post = window + side * (span * (j / (float)panesWide - .5f)) + n * .075f;

                    g.Box(mats.aluminium, post, new Vector3(.082f, glass, .14f), axis);
                }

                for (float band = 2.5f; band < glass; band += 3.1f)
                {
                    g.Panel(mats.aluminium, head + n * .13f + Up * band, side * span, Up * .086f, n);
                }

                if (n.x > .6f || n.z < -.6f)
                {
                    var plate = cornice + n * .85f - Up * 1.75f;

                    g.Box(stone, plate, new Vector3(20, 2.44f, .57f), axis);
                    labels.Write(g, "LOTTE", plate + n * .31f - side * 4.66f, side, Up, 7.52f, 1.87f, 0x462c33);
                    labels.Write(g, annex ? "강남점 별관" : "롯데백화점",
                        plate + n * .31f + side * 4.04f, side, Up, 8.52f, 1.45f, 0x422f2f);
                }
            }
        }

        void DepartmentPanels(
            Geometry g, Vector3 center, Vector3 n, Vector3 side,
            float span, float height, bool annex, Material stone, Material reveal)
        {
            var axis = Quaternion.LookRotation(n);
            int wings = annex ? 3 : 5;
            float width = (span - 4) / wings;
            var surround = mats.Lit(0xb0a69b, .31f);

            g.Panel(reveal, center + n * .035f, side * (span - 1.73f), Up * (height - 1.42f), n);

            for (int j = 0; j < wings; j++)
            {
                var p = center + side * (width * (j + .5f - wings * .5f)) + n * .34f;
                bool poster = annex ? j != 1 : j == 2;

                g.Box(surround, p, new Vector3(width - .41f, height - 2.04f, .67f), axis);
                g.Box(mats.plaster, p + n * .35f, new Vector3(width - 1.48f, height - 3.18f, .084f), axis);

                if (annex && j == 1)
                {
                    for (int level = -1; level <= 1; level++)
                    {
                        var slots = p + n * .413f + Up * (3.58f * level);

                        g.Panel(reveal, slots, side * (width - 1.38f), Up * 1.36f, n);
                    }
                }
                else
                {
                    for (float t = 1.97f; t < height - 2; t += 1.89f)
                    {
                        var row = p + Up * (t - .5f * height) + n * .417f;

                        g.Panel(stone, row, side * (width - 1.49f), Up * .032f, n);
                    }
                }

                if (poster)
                {
                    var front = p + n * .465f;
                    float widthAd = width - 3.7f;
                    float heightAd = height - 5.55f;
                    var ink = j == 0 ? mats.Lit(0x793842) : mats.Lit(0x2e504d);

                    g.Panel(ink, front, side * widthAd, Up * heightAd, n);
                    g.Disk(mats.Lit(0xe5b783), front + Up * (heightAd * .109f) + n * .041f, n,
                        Mathf.Min(widthAd * .29f, heightAd * .23f), 40);
                    labels.Write(g, "S E O U L", front + n * .084f - Up * (heightAd * .26f),
                        side, Up, widthAd * .76f, 1.45f);
                }
            }
        }
    }
}
