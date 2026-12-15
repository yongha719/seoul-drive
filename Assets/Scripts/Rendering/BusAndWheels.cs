using UnityEngine;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    public sealed partial class Coachwork
    {
        // The Blender shell and axles are shared by all lines. Only text,
        // the side advertisement and the plate depend on the service.
        void CityBus(string display)
        {
            string number = TransitData.Line(variant).ToString();
            var front = new Vector3(0, 2.552f, 5.296f);
            var rear = new Vector3(0, 2.552f, -5.36f);

            labels.Write(body, number, front + right * .55f, left, up, .69f, .399f, 0x9cff6a, true, true);
            labels.Write(body, number, rear, right, up, .9f, .412f, 0xffc538, true, true);

            if (!detail)
            {
                return;
            }

            var stops = front + left * .36f;
            var backName = new Vector3(0, 1.424f, -5.376f);

            labels.Write(body, display, stops, left, up, 1.13f, .222f, 0xffc538, true, true);
            labels.Write(body, "서울 시내버스", backName, right, up, 1.087f, .199f, 0x10458e, true);

            foreach (int side in new[] { -1, 1 })
            {
                var panel = new Vector3(1.259f * side, 1.893f, -4.32f);

                labels.Write(body, number, panel, forward * side, up, .694f, .465f, 0xffc538, true, true);
            }

            labels.Write(body, "타는 곳", new Vector3(1.244f, 2.587f, 4.24f), forward, up, .5f, .105f);
            labels.Write(body, "내리는 곳", new Vector3(1.244f, 2.587f, .66f), forward, up, .62f, .105f);

            BusPoster(number);
            Plate();
        }

        void BusPoster(string number)
        {
            var center = new Vector3(-1.256f, .792f, 0);
            var shortPanel = new Vector3(1.257f, .792f, -1.113f);
            var mint = mats.Lit(0xafdeda, .41f);
            var cream = mats.Lit(0xfff6dc, .4f);
            var accent = mats.Lit(0xffb842, .41f);
            var edge = center + back * .87f + left * .002f;
            var line = center + back * 1.51f + left * .005f;
            const int ink = 0x10458e;

            body.Panel(cream, center, back * 4.243f, up * .69f, left);
            body.Quad(mint, edge + down * .345f, edge + back * 1.25f + down * .345f,
                edge + back * 1.25f + up * .345f, edge + forward * .36f + up * .345f, left);
            body.Disk(accent, center + left * .003f + forward * 1.876f + up * .072f, left, .134f);

            labels.Write(body, "서울의 오늘을 달립니다", center + left * .005f + forward * .503f,
                back, up, 2.25f, .271f, ink);
            labels.Write(body, "SEOUL CITY BUS", line + up * .165f, back, up, .879f, .105f, ink, true);
            labels.Write(body, number, line + down * .082f, back, up, .696f, .373f, ink, true);

            body.Panel(mint, shortPanel, forward * 1.937f, up * .697f, right);
            labels.Write(body, "서울  " + number, shortPanel + right * .005f, forward, up, 1.617f, .429f, ink, true);
        }
    }
}
