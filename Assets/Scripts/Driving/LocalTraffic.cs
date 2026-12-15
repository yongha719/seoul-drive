using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    // Only closed, mutually separated neighbourhood routes are eligible.
    // Do not suspend a through lane, a feeder, or a queue at a signal.
    internal sealed class LocalTraffic
    {
        const float Refresh = 25;
        const int SlotsPerStreet = 32;

        sealed class Circuit
        {
            internal int id;
            internal TrafficCar[] cars;
            internal float[] stations;
            internal float savedAt;
            internal DeliveryStop.SuspendedVisit? visit;
        }

        readonly Dictionary<int, Circuit> visited = new Dictionary<int, Circuit>();
        readonly List<Circuit> active = new List<Circuit>();
        readonly Ground ground;
        readonly BlockAtlas atlas;
        readonly TrafficDensity density;
        readonly int seed;
        readonly int first;
        Vector2 focus;
        float start;

        internal int Population => atlas.Population(density);
        internal int Active => active.Count;
        internal int Stored { get; private set; }
        internal int Current { get; private set; }
        internal int Peak { get; private set; }
        internal int Releases { get; private set; }

        internal LocalTraffic(Ground ground, BlockAtlas atlas, int seed, TrafficDensity density, int first)
        {
            this.ground = ground;
            this.atlas = atlas;
            this.seed = seed;
            this.density = density;
            this.first = first;
        }

        internal bool Contains(int id)
        {
            return visited.TryGetValue(id, out var street) && street.cars != null;
        }

        internal void Reset(List<TrafficCar> cars, Vehicle driver, float time)
        {
            active.Clear();
            visited.Clear();
            Stored = 0;
            Releases = 0;
            Current = 0;
            Peak = 0;
            start = time;
            focus = Vector2.positiveInfinity;

            cars.RemoveRange(first, cars.Count - first);
            Focus(cars, driver, time);
        }

        internal void Focus(List<TrafficCar> cars, Vehicle driver, float time)
        {
            if ((focus - driver.Position).sqrMagnitude < Refresh * Refresh)
            {
                return;
            }

            bool changed = false;

            focus = driver.Position;

            for (int i = active.Count - 1; i >= 0; i--)
            {
                var circuit = active[i];

                if (atlas.InRange(circuit.id, focus, BlockAtlas.Release))
                {
                    continue;
                }

                Store(circuit, time);
                active.RemoveAt(i);
                changed = true;
            }

            foreach (int id in atlas.Near(focus))
            {
                if (!atlas.InRange(id, focus, BlockAtlas.Approach) || Contains(id))
                {
                    continue;
                }

                Activate(id, driver, time);
                changed = true;
            }

            if (!changed)
            {
                return;
            }

            // Keep the arterial prefix unchanged. The display ID is stable
            // even if local drivers occupy a different suffix this time.
            cars.RemoveRange(first, cars.Count - first);

            foreach (var circuit in active)
            {
                cars.AddRange(circuit.cars);
            }

            Current = cars.Count - first;
            Peak = Math.Max(Peak, Current);
        }

        void Store(Circuit circuit, float time)
        {
            circuit.stations ??= new float[circuit.cars.Length];

            for (int i = 0; i < circuit.cars.Length; i++)
            {
                var car = circuit.cars[i];

                circuit.stations[i] = car.travel;
                car.visible = false;
                car.neighbors = null;
            }

            var delivery = circuit.cars[0].lane.delivery;

            if (delivery != null)
            {
                circuit.visit = new DeliveryStop.SuspendedVisit(delivery, circuit.cars, time);
            }

            Stored += circuit.cars.Length;
            circuit.savedAt = time;
            circuit.cars = null;
            Releases++;
        }

        void Activate(int id, Vehicle user, float time)
        {
            var line = atlas.Read(id);
            var path = new TrafficPath(line);
            int count = BlockLine.Demand(density, line.metres);
            var key = new DriverChoices(seed, path, 0);
            var random = new System.Random(unchecked((int)(key.Id ^ (key.Id >> 32))));
            float spacing = line.metres / count;
            float phase = (float)random.NextDouble();

            if (count > SlotsPerStreet)
            {
                throw new InvalidOperationException("동네 도로를 더 작은 순환로로 나눠 주세요.");
            }

            if (!visited.TryGetValue(id, out var circuit))
            {
                circuit = new Circuit { id = id, savedAt = start };
                visited.Add(id, circuit);
            }
            else
            {
                Stored -= count;
            }

            // No distant simulation ticks. Resolve only a delivery that
            // was in progress at release, then translate the whole queue.
            var visit = circuit.visit.GetValueOrDefault();
            float progress = circuit.visit.HasValue
                ? visit.Progress(line, circuit.stations, circuit.savedAt, time)
                : (time - circuit.savedAt) * line.Pace;
            float delta = Mathf.Repeat(progress, line.metres);
            int baseSlot = first + id * SlotsPerStreet;

            path.group = 1UL << (id % 63);
            circuit.cars = new TrafficCar[count];

            for (int i = 0; i < count; i++)
            {
                var car = Traffic.BlockDriver(path, random, density, seed, i);
                float variation = ((float)random.NextDouble() - .5f) * .36f;
                float station = circuit.stations?[i] ?? (phase + variation + i) * spacing;

                car.Restore();
                car.slot = baseSlot + i;
                car.decisions = new DriverChoices(seed, path, i);
                Traffic.PlaceBlock(ground, car, station + delta, user, time == start);
                if (circuit.visit.HasValue)
                {
                    visit.Resume(car, i);
                }

                circuit.cars[i] = car;
            }

            if (circuit.stations != null)
            {
                RestoreQueue(circuit.cars, line.metres);
            }

            active.Add(circuit);
        }

        static void RestoreQueue(TrafficCar[] cars, float length)
        {
            foreach (var car in cars)
            {
                foreach (var other in cars)
                {
                    if (car == other || car.lane.delivery?.Apart(car, other) == true)
                    {
                        continue;
                    }

                    float distance = Mathf.Repeat(other.travel - car.travel, length);
                    float gap = distance - car.halfLength - other.halfLength - car.standstillGap;

                    car.speed = Mathf.Min(car.speed, Mathf.Max(0, gap / car.headway));
                }

                car.braking = car.speed < 1;
            }
        }
    }
}
