using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Roadside
    {
        void Transit()
        {
            foreach (var station in ground.Transit.stops)
            {
                Shelter(station.Shelter, station.Forward, station.name, station);
            }

            foreach (var fixture in kerbs.landmarks)
            {
                var item = fixture.item;

                if (item.kind == "bus_stop")
                {
                    Shelter(fixture.position, fixture.forward, item.name);
                }
                else
                {
                    Subway(fixture);
                }
            }
        }

        void Shelter(Vector2 p, Vector2 dir, string name, BusStation service = null)
        {
            var g = furniture.At(p);
            Vector3 center = ground.At(p, .14f);
            Vector3 along = Plan.InSpace(dir);
            Vector3 outer = Plan.InSpace(Plan.Right(dir));
            Quaternion rot = Quaternion.LookRotation(along);
            Material trim = service != null && service.Median ? dark : signBlue;
            Vector3 top = center + Up * 2.78f;
            Vector3 band = center + Up * 2.49f - outer * .96f;
            Vector3 back = center + outer * .75f;
            Vector3 seat = center + outer * .355f + Up * .477f - along * .54f;

            Stops.Add((p, dir));
            g.Box(steel, top, new Vector3(1.96f, .13f, 6.55f), rot);
            g.Box(mats.aluminium, top - Up * .08f, new Vector3(1.84f, .04f, 6.44f), rot);
            g.Box(trim, band, new Vector3(.12f, .48f, 6.53f), rot);
            g.Box(signBlue, top + Up * .065f, new Vector3(1.93f, .047f, 6.49f), rot);
            g.Box(mats.glass, back + Up * 1.46f, new Vector3(.09f, 2.18f, 5.76f), rot);
            g.Box(trim, back + Up * 1.32f, new Vector3(.131f, .1f, 5.76f), rot);

            labels.Write(g, name, band - outer * .074f, -along, Up, 5.67f, .338f);

            for (int i = -1; i <= 1; i++)
            {
                var foot = back - outer * .11f + along * (i * 2.85f);
                var high = foot + Up * 2.71f;
                var low = ground.At(foot.Xz(), .062f);

                g.Tube(steel, low, high, .073f, 8);
                g.Tube(dark, low, low + Up * .25f, .114f, 8);
                g.Beam(steel, high - Up * .58f, high - outer * 1.38f, .097f, .086f);
            }

            for (int i = -1; i <= 1; i++)
            {
                var slab = seat + along * (i * 1.28f);

                g.Box(mats.Lit(0xa38665), slab, new Vector3(.52f, .076f, 1.246f), rot);
                g.Box(dark, slab - Up * .071f, new Vector3(.39f, .07f, 1.185f), rot);
                g.Beam(steel, ground.At(slab.Xz(), .09f), slab, .16f, .11f);
            }

            Vector2 post = service == null ? p - dir * BusStation.SignBehind : service.SignPost;

            StopSign(g, ground.At(post, .14f), along, outer, service);
        }

        void StopSign(Geometry g, Vector3 post, Vector3 along, Vector3 outer, BusStation station)
        {
            float width = station?.BoardWidth ?? .56f;
            float height = station == null ? .49f : 1.86f;
            Vector3 center = post + Up * (3.46f - height * .5f);
            Vector3 header = post + Up * 3.224f;
            Quaternion rot = Quaternion.LookRotation(along);

            g.Tube(mats.post, post - Up * .083f, center, .058f, 8);
            g.Tube(dark, post, post + Up * .37f, .086f, 8);
            g.Box(dark, center, new Vector3(width, height, .14f), rot);
            g.Box(signBlue, header, new Vector3(width + .007f, .478f, .154f), rot);

            for (int side = -1; side <= 1; side += 2)
            {
                var across = outer * side;
                var face = center - along * (.081f * side);
                var legend = header - along * (.09f * side);

                labels.Write(g, "BUS", legend, across, Up, width * .81f, .294f);

                if (station == null)
                {
                    continue;
                }

                labels.Write(g, station.id.ToString(), face + Up * .337f,
                    across, Up, width * .85f, .198f, 0xffdf86);

                float size = station.lines.Length >= 5 ? .17f : .208f;

                for (int index = 0; index < station.lines.Length; index++)
                {
                    var offset = station.LabelOffset(index);
                    var row = face + Up * offset.y + across * offset.x;

                    labels.Write(g, station.lines[index].number.ToString(), row, across, Up, .378f, size);
                }
            }
        }

        void Subway(KerbPlan.Fixture fixture)
        {
            var marker = fixture.item;
            var p = fixture.position;
            var g = furniture.At(p);
            var along = Plan.InSpace(fixture.forward);
            var right = Plan.InSpace(Plan.Right(fixture.forward));
            var foot = ground.At(p, .1f);
            var rot = Quaternion.LookRotation(along);
            var center = foot + Up * 3.45f;

            g.Box(dark, foot + Up * 1.32f, new Vector3(.43f, 2.72f, .29f), rot);
            g.Box(steel, foot + Up * .19f, new Vector3(.52f, .52f, .38f), rot);
            g.Box(mats.charcoal, center, new Vector3(.965f, 2.64f, .391f), rot);
            g.Box(mats.yellow, center - Up * 1.217f, new Vector3(.976f, .137f, .41f), rot);

            for (int side = -1; side <= 1; side += 2)
            {
                var across = right * side;
                var normal = -along * side;
                var face = center + normal * .207f;
                var lines = marker.lines;

                for (int i = 0; i < lines.Length; i++)
                {
                    var tag = face + Up * .956f + across * ((i - .5f * (lines.Length - 1)) * .453f);
                    int tint = lines[i] switch
                    {
                        "2" => 0x009b46,
                        "9" => 0xa28c53,
                        "신분당" => 0xc02a3d,
                        _ => 0xe3a51c,
                    };

                    g.Disk(mats.Lit(tint), tag, normal, .209f);
                    labels.Write(g, lines[i], tag + normal * .006f, across, Up,
                        .375f, lines[i].Length > 1 ? .145f : .355f);
                }

                labels.Write(g, marker.station + "역", face + Up * .443f, across, Up, .89f, .254f);
                labels.Write(g, marker.name, face - Up * .219f, across, Up, .813f, .87f, 0xffcf48);
                labels.Write(g, "출구", face - Up * .818f, across, Up, .558f, .286f);
            }

            if (fixture.stairs > 0)
            {
                StairRails(fixture);
                Stairwell(new StationStair(ground, fixture));
            }
        }

        void StairRails(KerbPlan.Fixture fixture)
        {
            var g = details.At(fixture.position);
            var right = Plan.Right(fixture.forward);
            var start = fixture.position + fixture.forward * .57f;
            var end = fixture.position + fixture.forward * fixture.stairs;

            for (int i = 0; i < 2; i++)
            {
                var edge = right * (.34f + i * 2.4f);
                var a = ground.At(start + edge, .12f);
                var b = ground.At(end + edge, .12f);

                g.Beam(mats.concrete, a + Up * .15f, b + Up * .15f, .25f, .33f);
                g.Beam(mats.glass, a + Up * .674f, b + Up * .674f, .1f, .73f);
                g.Beam(mats.aluminium, a + Up * 1.08f, b + Up * 1.08f, .227f, .118f);

                for (int j = 0; j <= 4; j++)
                {
                    var post = Vector3.Lerp(a, b, j / 4f);

                    g.Tube(steel, post + Up * .26f, post + Up * 1.08f, .059f, 6);
                }
            }
        }
    }
}
