using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Roadside
    {
        void Stairwell(StationStair stair)
        {
            var g = details.At(stair.top);
            var axis = Plan.InSpace(stair.axis);
            var across = Plan.InSpace(Plan.Right(stair.axis));
            var a = Plan.InSpace(stair.top, stair.level);
            var pitch = axis * StationStair.Tread;
            var edge = across * StationStair.HalfWidth;
            var orientation = Quaternion.LookRotation(axis);
            var lower = a - axis * StationStair.Length - Up * (StationStair.Count * StationStair.Rise);
            var riser = Up * StationStair.Rise;
            var light = mats.Glow(0xfef2ce);
            var tile = mats.Lit(0x727574, .27f);
            var step = mats.Lit(0x575955, .36f);
            var trim = mats.Lit(0xadaba4, .47f, .34f);

            for (int i = 0; i < StationStair.Count; i++)
            {
                var at = a - (pitch + riser) * i;
                var below = at - riser;
                var floor = below - pitch;
                var face = i == 0 ? mats.yellow : trim;

                g.Quad(tile, at - edge, at + edge, below + edge, below - edge, -axis);
                g.Quad(step, below - edge, below + edge, floor + edge, floor - edge, Up);
                g.Panel(face, floor + axis * .037f + Up * .005f, edge * 1.97f, axis * .05f, Up);
            }

            g.Panel(dark, lower + Up * 1.9f, edge * 2.01f, Up * 3.82f, axis);

            for (int side = -1; side <= 1; side += 2)
            {
                var start = a + edge * side;
                var end = lower + edge * side;
                var bottom = ground.At(end.Xz(), .178f);
                var guardStart = start - across * (.134f * side) + Up * .807f;
                var guardEnd = end - across * (.134f * side) + Up * .807f;

                g.Quad(tile, start + Up * .036f, bottom, end - Up * .14f,
                    start - Up * .27f, -across * side);
                g.Tube(mats.aluminium, guardStart, guardEnd, .035f, 8);
                g.Tube(steel, guardStart, guardStart + across * (.145f * side), .028f, 6);
                g.Tube(steel, guardEnd, guardEnd + across * (.145f * side), .028f, 6);

                for (int k = 1; k <= 4; k++)
                {
                    var lamp = Vector3.Lerp(guardStart, guardEnd, k * .211f) - Up * .31f;

                    g.Panel(light, lamp + across * (.119f * side), axis * .242f, Up * .058f, -across * side);
                }
            }

            var warning = a + axis * .357f;
            var front = ground.At(warning.Xz(), .158f);

            g.Box(mats.yellow, front, new Vector3(2.08f, .046f, .32f), orientation);

            for (int i = -11; i <= 11; i++)
            {
                g.Box(mats.yellow, front + across * (.086f * i) + Up * .026f,
                    new Vector3(.034f, .014f, .265f), orientation);
            }
        }
    }
}
