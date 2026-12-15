using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Traffic
    {
        // Replace part of the mixed stream, without adding vehicles to
        // the detector demand or drawing from another driver's generator.
        // These are scenario shares, not counts from D-42.
        bool DeliveryRide(TrafficPath path, int number)
        {
            var lane = path.guide;

            if (lane.median || lane.eastFeed > 0 || lane.westFeed > 0 ||
                !string.IsNullOrEmpty(lane.mergeInto))
            {
                return false;
            }

            if (path.main ? lane.rank < 3 : !string.IsNullOrEmpty(lane.curbSide))
            {
                return false;
            }

            float share = Density switch
            {
                TrafficDensity.Light => .005f,
                TrafficDensity.Normal => .027f,
                _ => .078f,
            };

            var driver = new DriverChoices(populationSeed, path, number);

            return driver.FleetSample < share;
        }

        static BodyKind LocalModel(TrafficDensity density, int sample)
        {
            int riders = density switch
            {
                TrafficDensity.Light => 1,
                TrafficDensity.Normal => 4,
                _ => 9,
            };

            if (sample < riders)
            {
                return BodyKind.Scooter;
            }

            return sample switch
            {
                >= 12 and < 18 => BodyKind.Taxi,
                >= 18 and < 42 => BodyKind.Suv,
                _ => BodyKind.Sedan,
            };
        }
    }
}
