using System;
using UnityEngine;

namespace SeoulDrive.EditorTools
{
    internal static partial class CorridorChecks
    {
        static void TestRiderTraffic(Ground ground, Action<bool, string> expect)
        {
            int Riders(TrafficDensity density)
            {
                var network = new Junctions(ground.Road);
                var traffic = new Traffic(ground, network, 3911, density);
                var viewer = new Vehicle();
                int district = 0;
                int boulevard = 0;
                int local = 0;
                int offRoute = 0;
                int services = 0;

                viewer.Place(new Vector2(40, 1327), 0);
                traffic.Reset(viewer, 4);

                foreach (var car in traffic.Cars)
                {
                    if (car.kind != BodyKind.Scooter)
                    {
                        continue;
                    }

                    if (car.service != null || car.transit != null || car.assigned)
                    {
                        services++;
                    }

                    var lane = car.initial;

                    if (lane.block != null)
                    {
                        local++;

                        continue;
                    }

                    district++;

                    if (lane.main)
                    {
                        boulevard++;
                    }

                    if (lane.guide.median || lane.main && lane.mainIndex < 4)
                    {
                        offRoute++;
                    }
                }

                string sample = $"Couriers {density}, district {district}, Teheran {boulevard}, streets {local}";

                expect(offRoute == 0 && services == 0, sample + ", only mixed curbside lanes");

                if (density == TrafficDensity.Busy)
                {
                    expect(boulevard >= 3 && local >= 4 && district < traffic.Cars.Count / 20,
                        sample + ", ordinary evening traffic");
                }

                return district;
            }

            int morning = Riders(TrafficDensity.Light);
            int rush = Riders(TrafficDensity.Normal);
            int dinner = Riders(TrafficDensity.Busy);

            expect(morning < rush && rush < dinner, $"Courier shifts {morning}/{rush}/{dinner}");
        }
    }
}
