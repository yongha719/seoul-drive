using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Skyline
    {
        int fittedBuildings;
        int groundSigns;
        int upperSigns;

        // The business survey locates a building, without door coordinates.
        // Score strong street edges and avoid signing the same address on
        // every face. Keep station passages clear of panels and awnings.
        int TradingFace(Building b, BuildingLevels levels)
        {
            if (b.trades == null || b.trades.Length == 0)
            {
                return -1;
            }

            int best = -1;
            float score = 0;

            for (int i = 0; i < b.p.Length; i++)
            {
                var p = b.p[i].Position;
                var q = b.p[(i + 1) % b.p.Length].Position;
                float span = (q - p).magnitude;

                if (span < 5 || Concourse != null && Concourse.doors.Contains((b.id, i)))
                {
                    continue;
                }

                var face = Plan.InSpace(Plan.Right(q - p).normalized * levels.Winding);
                var mid = Plan.InSpace((p + q) * .5f, levels.Soffit);
                float road = StreetFront(mid, face);

                if (road <= 0)
                {
                    continue;
                }

                // Sample on both ends too. A single ray may touch a driveway.
                var side = Plan.InSpace((q - p) * .32f);
                float left = StreetFront(mid + side, face);
                float right = StreetFront(mid - side, face);
                float frontage = Mathf.Min(36, span) / (5 + road);
                float weight = 1 + (left > 0 ? .37f : 0) + (right > 0 ? .37f : 0);

                if (frontage * weight > score)
                {
                    score = frontage * weight;
                    best = i;
                }
            }

            return best;
        }

        void UpperShops(
            Building b, BuildingProfile profile, Vector3 origin, Vector3 facing,
            Vector3 side, float span, float height, float setback)
        {
            if (profile.Storeys < 2 || height < 2.45f ||
                profile.Office && (profile.Storeys >= 16 || b.built >= 2015 && b.area > 980))
            {
                return;
            }

            var g = shops.At(origin.Xz());
            var rotation = Quaternion.LookRotation(facing);
            float pitch = height / (profile.Storeys - 1);
            bool hangs = setback > 3.5f && span > 7.5f && b.id % 3 == 1;

            foreach (var use in b.trades)
            {
                if (use.floor == 1 || use.floor > profile.Storeys || pitch < 2)
                {
                    continue;
                }

                float baseLevel = pitch * (use.floor - 2);
                float y = baseLevel + Mathf.Min(.93f, .29f * pitch);
                float width = Mathf.Min(span - 1.2f, 2.5f + .92f * use.sign.Length);
                float anchor = ((b.id + use.floor) % 2 == 0 ? .29f : -.29f) * (span - width);
                var board = origin + side * anchor + Up * y + facing * .28f;
                bool light = (b.id + use.floor) % 3 != 0;
                var trim = awnings[use.style];
                var fill = light ? mats.signFace : trim;
                int ink = light ? 0x143858 : 0xf2f4ed;
                float tall = Mathf.Min(1.13f, pitch * .4f);
                float cap = width - .92f;

                // Cabinet, vertical trade band and floor number share the
                // street material palette, independent of address count.
                g.Box(mats.charcoal, board - facing * .084f, new Vector3(width + .06f, tall + .06f, .184f), rotation);
                g.Panel(fill, board + facing * .027f, side * width, Up * tall, facing);

                var number = board - side * (.5f * width - .391f) + facing * .046f;

                g.Panel(light ? trim : mats.charcoal, number, side * .77f, Up * tall, facing);
                labels.Write(g, $"{use.floor}F", number + facing * .015f, side, Up, .62f, .44f);
                labels.Write(g, use.sign, board + side * .365f + facing * .05f, side, Up, cap, tall * .71f, ink, illuminated: !light);

                if (hangs && use.floor >= 3 && use.sign.Length <= 5)
                {
                    var place = origin - side * (.5f * span - .46f) + Up * (baseLevel + pitch * .48f);

                    ProjectingSign(g, place + facing * .94f, facing, side, trim, use.sign);
                    hangs = false;
                }

                upperSigns++;
            }
        }

        void ShopBoard(
            Geometry g, ShopUse tenant, bool first, Material color, Vector3 board,
            Vector3 n, Vector3 side, float width, bool pale, string text)
        {
            Material panel = pale ? mats.signFace : color;
            int ink = pale ? 0x143858 : 0xf2f4ed;

            g.Panel(panel, board, side * width, Up * 1.04f, n);

            if (tenant != null)
            {
                float edge = tenant.style == 6 ? .126f : .047f;
                var line = board + n * .015f - Up * (.514f - edge * .5f);

                g.Panel(pale ? color : mats.aluminium, line, side * width, Up * edge, n);

                if (tenant.sign == "편의점")
                {
                    g.Panel(mats.yellow, line + Up * .15f, side * width, Up * .084f, n);
                }

                if (!first)
                {
                    return;
                }

                groundSigns++;
            }

            bool pharmacy = tenant?.sign == "약국";
            bool convenience = tenant?.sign == "편의점";
            bool coffee = tenant?.sign == "카페" && width > 4;
            bool icon = pharmacy || convenience || coffee;
            float wide = width * .84f - (icon ? .85f : 0);
            float y = convenience ? .124f : .025f;
            var place = board + Up * y + n * .033f;

            if (icon)
            {
                var badge = place - side * (.5f * width - .65f);

                if (pharmacy)
                {
                    var cross = pale ? color : mats.signFace;

                    g.Panel(cross, badge, side * .61f, Up * .204f, n);
                    g.Panel(cross, badge + n * .006f, side * .204f, Up * .61f, n);
                }
                else if (convenience)
                {
                    labels.Write(g, "24", badge, side, Up, .77f, .55f, 0xffe1a3, illuminated: true);
                }
                else
                {
                    labels.Write(g, "CAFE", badge + side * .27f, side, Up, 1.35f, .39f, ink);
                }

                place += side * .44f;
            }

            labels.Write(g, text, place, side, Up, wide, convenience ? .56f : .67f, ink, illuminated: !pale);
        }

        void ShopWindow(
            Geometry g, ShopUse tenant, Vector3 center, Vector3 side, Vector3 n,
            float width, Material trim)
        {
            string offer = tenant.sign switch
            {
                "부동산" => "매매 전세 월세",
                "카페" => "TAKE OUT",
                "세탁" => "드라이 클리닝",
                "베이커리" => "BAKERY",
                "편의점" => "OPEN 24 H",
                "약국" => "약",
                "한식" => "점심 특선",
                _ => "",
            };

            if (offer.Length == 0)
            {
                return;
            }

            float size = width * .29f;
            var panel = center + n * .061f + side * (width * .32f);

            g.Panel(trim, panel, side * size, Up * .448f, n);
            labels.Write(g, offer, panel + n * .019f, side, Up, size * .9f, .244f);
        }
    }
}
