using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Roadside
    {
        void TaxiRanks()
        {
            foreach (var rank in ground.Guides.serviceAreas)
            {
                if (string.IsNullOrEmpty(rank.rank))
                {
                    continue;
                }

                var forward = Plan.InSpace(rank.Along);
                var right = Plan.InSpace(Plan.Right(rank.Along));
                var origin = ground.At(rank.RankCenter, .14f);

                if (rank.shelter)
                {
                    CabShelter(origin, forward, right);
                }
                else
                {
                    TaxiPost(origin, forward, right);
                }
            }
        }

        void TaxiPost(Vector3 foot, Vector3 forward, Vector3 right)
        {
            var batch = furniture.At(foot.Xz());
            var close = details.At(foot.Xz());
            var gold = mats.Lit(0xf9ac26);
            var turn = Quaternion.LookRotation(forward);
            var top = foot + Up * 3.2f;

            batch.Box(dark, foot + Up * 1.54f, new Vector3(.41f, 3.34f, .23f), turn);
            batch.Box(steel, foot + Up * .09f, new Vector3(.47f, .19f, .33f), turn);
            batch.Box(steel, top, new Vector3(.43f, .044f, .25f), turn);

            for (int side = -1; side <= 1; side += 2)
            {
                var face = forward * -side;
                var across = right * side;
                var panel = foot + face * .117f + Up * 1.74f;
                var emblem = panel + Up * 1.184f;

                batch.Panel(gold, panel, across * .326f, Up * 1.92f, face);
                batch.Disk(gold, emblem, face, .136f, 24);
                batch.Disk(dark, emblem + face * .003f, face, .108f, 20);
                batch.Panel(gold, emblem + face * .006f, across * .149f, Up * .049f, face);
                batch.Panel(gold, emblem + face * .006f + Up * .036f, across * .112f, Up * .03f, face);

                const string title = "택시타는곳";

                for (int i = 0; i < title.Length; i++)
                {
                    float row = .826f - i * .227f - (i >= 2 ? .034f : 0) - (i == 4 ? .04f : 0);
                    var label = panel + Up * row + face * .003f;

                    labels.Write(batch, title[i].ToString(), label, across, Up, .26f, .244f, 0x2a2825);
                }

                for (int row = 0; row < 7; row++)
                {
                    for (int i = row % 2; i < 6; i += 2)
                    {
                        var check = panel + across * ((i - 2.5f) * .054f) + face * .003f;

                        close.Panel(dark, check - Up * (.345f + row * .054f),
                            across * .054f, Up * .054f, face);
                    }
                }

                var baseLabel = panel + face * .003f - Up * .76f;

                labels.Write(batch, "TAXI", baseLabel, across, Up, .278f, .103f, 0x2a2825, true);
                labels.Write(batch, "STOP", baseLabel - Up * .107f, across, Up, .278f, .103f, 0x2a2825, true);
            }
        }

        void CabShelter(Vector3 foot, Vector3 forward, Vector3 right)
        {
            var batch = furniture.At(foot.Xz());
            var close = details.At(foot.Xz());
            var turn = Quaternion.LookRotation(forward);
            var bronze = mats.Lit(0xdd7225, .29f, .12f);
            var roof = foot + Up * 2.59f;
            var back = foot + right * .77f;
            var seat = back - right * .28f + Up * .468f - forward * .346f;

            batch.Box(dark, roof, new Vector3(1.756f, .151f, 3.35f), turn);
            batch.Box(mats.aluminium, roof - Up * .084f, new Vector3(1.67f, .041f, 3.27f), turn);
            batch.Box(mats.glass, back + Up * 1.39f, new Vector3(.054f, 2.2f, 3.12f), turn);
            batch.Box(steel, back + Up * .283f, new Vector3(.09f, .085f, 3.19f), turn);
            batch.Box(bronze, back + Up * 1.29f, new Vector3(.069f, .058f, 3.17f), turn);
            batch.Box(dark, seat, new Vector3(.52f, .11f, 2.17f), turn);

            for (int i = -1; i <= 1; i++)
            {
                var post = back + forward * (i * 1.561f);

                batch.Beam(dark, ground.At(post.Xz(), -.045f), post + Up * 2.61f, .132f, .13f);

                var beam = post + Up * 2.46f;

                close.Beam(steel, beam, beam - right * 1.58f, .063f, .08f);

                var spot = seat + forward * (i * .926f);

                close.Beam(steel, ground.At(spot.Xz(), .1f), spot, .09f, .126f);
            }

            for (int slat = -2; slat <= 2; slat++)
            {
                var wood = seat + Up * .071f + right * (.097f * slat);

                close.Box(mats.Lit(0x956a42), wood, new Vector3(.084f, .054f, 2.21f), turn);
            }

            var pylon = foot + forward * 1.52f - right * .663f;
            var sign = pylon + Up * 2.97f;
            var card = foot + forward * 1.51f + Up * 1.356f + right * .033f;

            batch.Box(dark, pylon + Up * 1.595f, new Vector3(.34f, 3.43f, .294f), turn);
            batch.Box(bronze, pylon + Up * 1.392f, new Vector3(.348f, 1.82f, .309f), turn);
            batch.Box(steel, sign, new Vector3(.348f, .568f, .31f), turn);
            batch.Box(dark, card, new Vector3(1.117f, 2.17f, .135f), turn);

            for (int side = -1; side <= 1; side += 2)
            {
                var face = forward * -side;
                var across = right * side;
                var panel = card + face * .072f;
                var icon = sign + face * .162f;

                labels.Write(batch, "TAXI", icon, across, Up, .307f, .143f, 0xffde88, true);
                batch.Panel(mats.Lit(0xf6edd8), panel, across * 1.016f, Up * 2.048f, face);
                batch.Disk(bronze, panel + Up * .392f + face * .005f, face, .347f, 28);
                labels.Write(batch, "서울", panel + Up * .392f + face * .009f, across, Up, .51f, .245f);
                labels.Write(batch, "택시 타는 곳", panel - Up * .26f + face * .008f,
                    across, Up, .927f, .204f, 0x233642, true);
                labels.Write(batch, "SEOUL TAXI", panel - Up * .492f + face * .008f,
                    across, Up, .777f, .109f, 0x233642, true);
            }

            var fascia = roof - right * .889f;

            labels.Write(batch, "택시 승차대   TAXI", fascia, -forward, Up, 1.91f, .137f, 0xffe599);
        }
    }
}
