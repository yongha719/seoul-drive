using UnityEngine;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    public sealed partial class Coachwork
    {
        internal static readonly int[] Colors =
        {
            0xe4e5e4, 0x272a30, 0xc4c7cd, 0xe7e9e7, 0x595d63, 0x25405c, 0x383b42,
            0xe2e3df, 0x8c3037, 0xa1a8ad, 0x252729, 0x485555, 0xedeae3, 0x92867d,
        };

        readonly Surfaces mats;
        readonly Lettering labels;
        readonly Geometry body = new Geometry();
        readonly BodyKind kind;
        readonly int variant;
        readonly bool detail;
        readonly Material finish, black;
        readonly bool suv, taxi, bus;
        readonly Transform root;

        public Coachwork(Surfaces surfaces, Lettering lettering, BodyKind model, int color, bool detailed)
        {
            mats = surfaces;
            labels = lettering;
            kind = model;
            variant = color;
            detail = detailed;
            bus = kind == BodyKind.Bus;
            taxi = kind == BodyKind.Taxi;
            suv = kind == BodyKind.Suv;
            int paint = Colors[color % Colors.Length];

            if (bus)
            {
                paint = 0x2262b4;
            }
            else if (taxi)
            {
                paint = color switch
                {
                    1 => 0xd7dbdc,
                    2 => 0xeeeae6,
                    _ => 0xf28131,
                };
            }

            finish = kind == BodyKind.Scooter
                ? mats.Lit(Jackets[variant], .27f, .02f)
                : mats.Lit(paint, .79f, .29f);
            black = mats.Lit(0x101417, .39f);
            root = new GameObject($"{kind} {color}").transform;
            root.gameObject.SetActive(false);
        }

        internal GameObject Make(
            Transform library,
            FleetModel fleet,
            string busDisplay,
            bool unlit = false)
        {
            root.SetParent(library, false);

            fleet.Assemble(root, kind, variant, finish, detail, unlit);

            if (bus)
            {
                CityBus(busDisplay);
                body.Finish("Service", root, false);
            }
            else if (detail)
            {
                if (kind == BodyKind.Scooter)
                {
                    ParcelBox();
                }
                else
                {
                    Plate();

                    if (taxi)
                    {
                        TaxiLettering();
                    }
                    else if (suv && variant == 2)
                    {
                        VanLettering();
                    }
                }

                body.Finish("Registration", root, false);
            }

            return root.gameObject;
        }

        static readonly int[] Jackets = { 0xc85832, 0x313942, 0x455b80, 0x2e6d64 };

        void ParcelBox()
        {
            for (int side = -1; side <= 1; side += 2)
            {
                var panel = new Vector3(.336f * side, 1.131f, -.683f);

                labels.Write(body, "QUICK", panel, forward * side, up, .296f, .086f, 0x164051, true);
            }

            var back = new Vector3(0, 1.126f, -.985f);

            labels.Write(body, "서울", back, right, up, .259f, .093f, 0xffffff, true);
        }

        void VanLettering()
        {
            for (int side = -1; side <= 1; side += 2)
            {
                var centre = new Vector3(side * .862f, 1.358f, -.716f);
                var lateral = forward * side;
                var normal = right * side;
                var slope = (up - normal * .055f).normalized;

                body.Panel(mats.Lit(0x153658), centre, lateral * .822f, slope * .266f, normal);
                body.Panel(mats.Lit(0xeba32c), centre - slope * .114f + normal * .002f,
                    lateral * .827f, slope * .04f, normal);
                labels.Write(body, "서울 배송", centre + normal * .005f + up * .019f,
                    lateral, slope, .641f, .182f, 0xffffff, true);
            }
        }

        void TaxiLettering()
        {
            var display = new Vector3(.282f, 1.058f, 1.011f);
            var along = (up - forward * 1.59f).normalized;
            var normal = Vector3.Cross(along, left);

            body.Panel(black, display, left * .295f, along * .141f, normal);
            MeterLegend(display + normal * .005f, along, "Vacant", "빈차", 0xff2820);
            MeterLegend(display + normal * .005f, along, "Booked", "예약", 0x1dff61);

            foreach (int side in new[] { -1, 1 })
            {
                var center = up * 1.516f + forward * (-.091f + side * .091f);
                var slope = (up - forward * (.172f * side)).normalized;
                var title = variant % 2 == 0 ? "택시" : "TAXI";

                labels.Write(body, title, center, left * side, slope, .275f, .109f, 0x124161, true);

                var across = forward * side;
                var point = new Vector3(.904f * side, .597f, .402f);

                labels.Write(body, "서울 택시", point, across, up, .549f, .118f, 0x143858, true);
            }
        }

        void MeterLegend(Vector3 point, Vector3 slope, string shape, string label, int color)
        {
            var display = new Geometry();

            labels.Write(display, label, point, left, slope, .227f, .124f, color, true, true);
            display.Finish(shape, root, false).enabled = false;
        }

        void Plate()
        {
            var material = taxi || bus ? mats.yellow : mats.white;

            foreach (int sign in new[] { -1, 1 })
            {
                Vector3 outwards = forward * sign;
                Vector3 p = FleetStyle.PlateCentre(kind, sign);

                body.Box(black, p, new Vector3(.556f, .144f, .028f));
                body.Box(material, p + outwards * .015f, new Vector3(.529f, .118f, .012f));
            }
        }
    }
}
