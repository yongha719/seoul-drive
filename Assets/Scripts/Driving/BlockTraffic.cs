using System;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    [Serializable]
    public sealed class BlockNetwork
    {
        public BlockLine[] routes;

        internal static BlockNetwork Read(HumpMap humps)
        {
            const string source = "Assets/Editor/GeometrySource/Blocks.json";
            var network = JsonUtility.FromJson<BlockNetwork>(File.ReadAllText(source));

            foreach (var road in network.routes)
            {
                road.Prepare(humps);
            }

            return network;
        }
    }

    // The traffic centreline is sampled at uniform arclength. Smoothing, right-side
    // offsets and checking the complete swept body are done by Tools/blocks.py.
    [Serializable]
    public sealed class BlockLine
    {
        public float metres;
        public MapPoint[] p;
        public float[] junctions;
        public LoadingBay stop;
        internal float Pace { get; private set; }
        internal ApproachPace[] humps = Array.Empty<ApproachPace>();
        float step;
        float[] speed;
        int[] signals;

        internal static int Demand(TrafficDensity density, float length)
        {
            float spacing = density switch
            {
                TrafficDensity.Light => 430,
                TrafficDensity.Busy => 124,
                _ => 211,
            };

            return Mathf.Max(1, Mathf.RoundToInt(length / spacing));
        }

        int Wrap(int i)
        {
            return i < 0 ? i + p.Length : i % p.Length;
        }

        public Vector2 At(float travel)
        {
            float along = Mathf.Repeat(travel, metres) / step;
            int i = Mathf.Min(p.Length - 1, (int)along);

            return Vector2.Lerp(p[i].Position, p[Wrap(i + 1)].Position, along - i);
        }

        public Vector2 Direction(float travel)
        {
            return (At(travel + 2) - At(travel - 2)).normalized;
        }

        public float Limit(float travel, out int indicator)
        {
            int i = Mathf.Clamp((int)(travel / step), 0, p.Length - 1);

            indicator = signals[i];

            return speed[i];
        }

        internal void Prepare(HumpMap survey = null)
        {
            stop.Validate(metres);
            step = metres / p.Length;
            speed = new float[p.Length];
            signals = new int[p.Length];

            for (int i = 0; i < p.Length; i++)
            {
                float at = step * i;
                var approach = Direction(at - 2);
                var exit = Direction(at + 2);
                float curvature = (exit - approach).magnitude / 4;

                speed[i] = Mathf.Sqrt(1.55f / Mathf.Max(curvature, .025f));

                if (curvature < .068f)
                {
                    continue;
                }

                int indicator = Vector2.Dot(Plan.Right(approach), exit) > 0 ? 1 : -1;

                for (int j = -13; j <= 2; j++)
                {
                    signals[Wrap(i + j)] = indicator;
                }
            }

            foreach (float at in junctions)
            {
                int center = Mathf.RoundToInt(at / step);

                for (int j = -5; j <= 2; j++)
                {
                    int i = Wrap(center + j);

                    speed[i] = Mathf.Min(3.8f, speed[i]);
                }
            }

            if (survey != null)
            {
                humps = ApproachPace.Scan(survey, metres, At);
            }

            foreach (var section in humps)
            {
                int first = Mathf.FloorToInt(section.start / step);
                int last = Mathf.CeilToInt(section.end / step);

                for (int j = first; j <= last; j++)
                {
                    int i = Wrap(j);

                    speed[i] = Mathf.Min(speed[i], section.pace);
                }
            }

            // Work back from each tight corner with a comfortable braking
            // distance. Extend the scan across the end of the loop as well.
            for (int j = p.Length + 24; j >= 0; j--)
            {
                int i = Wrap(j);
                float next = speed[Wrap(j + 1)];

                speed[i] = Mathf.Min(speed[i], Mathf.Sqrt(next * next + 3.2f * step));
            }

            // A distant circuit keeps the same spacing and advances by the
            // mean distance per second of a lap, including the tight corners.
            float seconds = 0;

            foreach (float limit in speed)
            {
                seconds += step / Mathf.Min(5.5f, limit);
            }

            Pace = metres / seconds;
        }
    }

    public sealed partial class TrafficPath
    {
        public readonly BlockLine block;

        internal TrafficPath(BlockLine road)
        {
            block = road;
            length = road.metres;
            axis = road.Direction(0);
            origin = road.At(0);
            right = Plan.Right(axis);
            limit = 7.2f;
            stops = Array.Empty<StopGate>();
        }
    }

    public sealed partial class Traffic
    {
        System.Random localDrivers;

        void CreateBlockTraffic(int seed)
        {
            localDrivers = new System.Random(seed ^ 0x41243b);

            foreach (var road in ground.Blocks.routes)
            {
                var path = new TrafficPath(road);
                int count = BlockLine.Demand(Density, road.metres);

                Paths.Add(path);

                for (int i = 0; i < count; i++)
                {
                    Cars.Add(BlockDriver(path, localDrivers, Density, seed, i));
                }
            }
        }

        internal static TrafficCar BlockDriver(
            TrafficPath path,
            System.Random random,
            TrafficDensity density,
            int seed,
            int ordinal)
        {
            var kind = LocalModel(density, random.Next(90));
            float pace = 4.95f + (float)random.NextDouble() * 2;
            bool delivery = ordinal == 0 && DeliveryStop.Assigned(path, seed, density);
            var car = new TrafficCar(path, delivery ? BodyKind.Suv : kind, random.Next(14), pace, random);

            if (delivery)
            {
                path.delivery = new DeliveryStop(car);
            }

            return car;
        }

        internal static void PlaceBlock(
            Ground ground, TrafficCar car, float station, Vehicle user, bool starting)
        {
            car.Locate(station);

            if (!starting)
            {
                SetBlockSpeed(car);

                return;
            }

            if ((car.pos - user.Position).sqrMagnitude < 18 * 18)
            {
                car.Locate(car.travel + 39);
            }

            for (int i = 0; i < 6 && ground.NearCrosswalk(car.pos, car.halfLength + 2.5f); i++)
            {
                car.Locate(car.travel + 3);
            }

            SetBlockSpeed(car);
        }

        static void SetBlockSpeed(TrafficCar car)
        {
            float limit = car.lane.block.Limit(car.travel, out car.indicator);

            car.speed = Mathf.Min(car.cruise, limit) * .74f;
            car.acceleration = 0;
            car.braking = false;
        }

        void MoveBackOnBlock(TrafficCar car, Vector2 user, float from)
        {
            // A negative station on a circuit wraps to its end. Search upstream
            // instead of reusing the hidden approach of a through lane.
            for (float back = 24; back < car.lane.length; back += 3)
            {
                car.Locate(from - back);

                if ((car.pos - user).sqrMagnitude < 16 * 16 || OverCrossing(car))
                {
                    continue;
                }

                bool occupied = false;

                foreach (var other in Cars)
                {
                    if (other != car && other.visible && (car.pos - other.pos).sqrMagnitude < 21 * 21)
                    {
                        occupied = true;

                        break;
                    }
                }

                if (!occupied)
                {
                    return;
                }
            }
        }

        static void PlanBlock(TrafficCar car, Vehicle driver, float time)
        {
            BlockLine road = car.lane.block;
            float limit = Mathf.Min(car.cruise, road.Limit(car.travel, out car.indicator));
            float stop = car.lane.delivery?.Observe(car, driver, time, ref limit) ?? float.PositiveInfinity;
            float gap = 50;
            float leader = limit;

            car.aheadCar = null;

            foreach (var other in car.neighbors)
            {
                if (car == other || !other.visible || car.lane != other.lane ||
                    car.lane.delivery?.Apart(car, other) == true)
                {
                    continue;
                }

                float ahead = Mathf.Repeat(other.travel - car.travel, road.metres);
                float distance = ahead - other.halfLength - car.halfLength;

                if (distance < gap)
                {
                    gap = distance;
                    leader = other.speed;
                    car.aheadCar = other;
                }
            }

            if (stop + car.standstillGap < gap)
            {
                gap = stop + car.standstillGap;
                car.aheadCar = null;
                leader = 0;
            }

            if ((driver.Position - car.pos).sqrMagnitude < 43 * 43)
            {
                YieldOnBlock(car, driver, ref limit, ref gap, ref leader);
            }

            float ratio = car.speed / limit;
            float effort = car.pullAway * .83f;
            float acceleration = effort * (1 - ratio * ratio * ratio * ratio);

            if (gap < 35)
            {
                float change = car.speed * (car.speed - leader) / 4.2f;
                float target = car.standstillGap + Mathf.Max(0, car.speed * car.headway + change);
                float demand = target / Mathf.Max(.1f, gap);

                acceleration -= effort * demand * demand;
            }

            if (car.WaitingToStart(time, gap, leader, false))
            {
                acceleration = Mathf.Min(acceleration, -car.speed * 5);
            }

            if (stop <= .1f)
            {
                acceleration = Mathf.Min(acceleration, -2.6f);
            }

            car.clearRoad = gap;
            car.lastLeadSpeed = leader;
            car.targetAcceleration = Mathf.Clamp(acceleration, -7.6f, effort);
        }

        static void YieldOnBlock(TrafficCar car, Vehicle driver, ref float limit, ref float gap, ref float leader)
        {
            var road = car.lane.block;
            float horizon = Mathf.Min(gap + 6, 31);
            float arrivalRate = Mathf.Max(2, car.speed);
            Vector2 velocity = driver.Forward * driver.Speed;

            // An approaching driver in a narrow two-way lane can pass. At blind
            // corners inspect the curved path rather than the current tangent.
            for (float step = 1; step <= horizon; step += 1.5f)
            {
                Vector2 point = road.At(car.travel + step);
                Vector2 axis = road.Direction(car.travel + step);
                car.lane.delivery?.Pose(car, car.travel + step, ref point, ref axis);

                float time = Mathf.Clamp((step - car.halfLength) / arrivalRate, 0, 2.2f);
                float alignment = Vector2.Dot(axis, driver.Forward);
                float side = Mathf.Abs(Vector2.Dot(axis, driver.Right));
                float length = Vehicle.HalfLength * Mathf.Abs(alignment) + side * Vehicle.Width * .5f;
                float width = Vehicle.Width * .5f * Mathf.Abs(alignment) + side * Vehicle.HalfLength;
                float tolerance = width + car.halfWidth + .22f;
                Vector2 delta = driver.Position - point;
                Vector2 projected = delta + velocity * time;
                float longitudinal = Vector2.Dot(delta, axis);
                float lateral = Mathf.Abs(Plan.Cross(delta, axis));
                bool crossing = Mathf.Abs(alignment) < .72f &&
                    Mathf.Abs(Vector2.Dot(projected, axis)) <= length + 1 &&
                    Mathf.Abs(Plan.Cross(projected, axis)) < tolerance;

                if (longitudinal > length + .9f || longitudinal < -length)
                {
                    if (!crossing)
                    {
                        continue;
                    }
                }

                if (!crossing && lateral >= tolerance)
                {
                    if (lateral < tolerance + 1 && alignment < -.6f)
                    {
                        // Ease off on the approach. An oncoming car first
                        // seen at the horizon is still a few seconds away.
                        float margin = Mathf.Max(0, step - 6.2f);
                        float pace = Mathf.Sqrt(3.4f * 3.4f + 2.8f * margin);

                        limit = Mathf.Min(limit, pace);
                    }

                    continue;
                }

                float distance = step + longitudinal - car.halfLength - length;

                if (step + longitudinal < .05f || distance >= gap)
                {
                    continue;
                }

                gap = distance;
                car.aheadCar = null;
                leader = Mathf.Max(0, alignment * driver.Speed);

                return;
            }
        }
    }
}
