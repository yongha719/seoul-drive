using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SeoulDrive
{
    // Positions are streamed as plain records. Only nearby sources own
    // HDRP lights. The main camera, chase camera and mirrors share them.
    internal sealed class CityLights
    {
        const int Poles = 48;
        const int Windows = 24;
        const int Vehicles = 14;
        internal const int MaxStatic = Poles + Windows;
        internal const int LowStatic = 24 + 10;
        internal const int MaxMoving = Vehicles * 2;
        internal const int LowMoving = 6 * 2;

        readonly struct Candidate<T> : IComparable<Candidate<T>>
        {
            internal readonly T value;
            internal readonly float distance;

            internal Candidate(T item, float distance)
            {
                value = item;
                this.distance = distance;
            }

            public int CompareTo(Candidate<T> other)
            {
                return distance.CompareTo(other.distance);
            }
        }

        // Reuse native lights as objects leave the viewing area. The two
        // moving shadow maps are reserved for the player's own headlights.
        sealed class Spots
        {
            readonly Transform root;
            readonly Light[] lights;
            readonly float angle;
            readonly float range;
            readonly Texture cookie;
            readonly bool castShadows;
            int count;

            internal int Used => count;

            internal Spots(
                Transform root, int capacity, float angle, float range,
                Texture cookie = null, bool castShadows = false)
            {
                this.root = root;
                this.angle = angle;
                this.range = range;
                this.cookie = cookie;
                this.castShadows = castShadows;
                lights = new Light[capacity];
            }

            Light Create()
            {
                var item = new GameObject("근거리 조명");

                item.transform.SetParent(root, false);

                var light = item.AddComponent<Light>();

                light.type = LightType.Spot;
                light.lightUnit = LightUnit.Candela;
                light.spotAngle = angle;
                light.innerSpotAngle = cookie == null ? angle * .47f : angle * .86f;
                light.range = range;
                light.shadowNearPlane = .18f;
                light.shadows = LightShadows.None;

                var data = item.GetComponent<HDAdditionalLightData>() ?? item.AddComponent<HDAdditionalLightData>();

                data.volumetricDimmer = 0;

                if (cookie != null)
                {
                    data.SetCookie(cookie);
                }

                if (castShadows)
                {
                    data.SetShadowResolutionOverride(true);
                    data.SetShadowResolution(1024);
                    data.shadowFadeDistance = 76;
                }

                return light;
            }

            internal void Begin()
            {
                count = 0;
            }

            internal void Aim(
                Vector3 at, Quaternion rotation, Color color,
                float intensity, bool shadows = false, bool alley = false)
            {
                if (intensity <= .01f)
                {
                    return;
                }

                var lamp = lights[count] ??= Create();
                var transform = lamp.transform;
                var mode = shadows ? LightShadows.Soft : LightShadows.None;

                if (transform.position != at || transform.rotation != rotation)
                {
                    transform.SetPositionAndRotation(at, rotation);
                }

                // Reuse a slot when a side-street lantern replaces a tall
                // mast. Reset all three optical settings on the way back.
                float reach = alley ? 22 : range;

                if (lamp.range != reach)
                {
                    lamp.spotAngle = alley ? 145 : angle;
                    lamp.innerSpotAngle = alley ? 102 : angle * .47f;
                    lamp.range = reach;
                }

                if (lamp.color != color)
                {
                    lamp.color = color;
                }

                if (Mathf.Abs(lamp.intensity - intensity) > .01f)
                {
                    lamp.intensity = intensity;
                }

                if (lamp.shadows != mode)
                {
                    lamp.shadows = mode;
                }

                if (!lamp.enabled)
                {
                    lamp.enabled = true;
                }

                count++;
            }

            internal void Sample(Dictionary<Vector3, float> values)
            {
                for (int i = 0; i < count; i++)
                {
                    var light = lights[i];
                    float rated = light.range == 22 ? 1300 : light.range < 12 ? 560 : 9300;

                    values[light.transform.position] = light.intensity / rated;
                }
            }

            internal void End()
            {
                for (int i = count; i < lights.Length; i++)
                {
                    if (lights[i] == null || !lights[i].enabled)
                    {
                        break;
                    }

                    lights[i].enabled = false;
                }
            }
        }

        readonly Spots poles;
        readonly Spots shops;
        readonly Spots headlights;
        readonly Spots following;
        readonly Spots rear;
        readonly RoadFleet fleet;
        readonly Ground ground;
        readonly StreetLighting groups;
        readonly List<Candidate<StreetEmitter>> lanterns = new List<Candidate<StreetEmitter>>(128);
        readonly List<Candidate<StreetEmitter>> shopfronts = new List<Candidate<StreetEmitter>>(96);
        readonly List<Candidate<TrafficPose>> cars = new List<Candidate<TrafficPose>>(96);
        readonly Color led = new Color(.90f, .94f, 1);
        readonly Color brake = new Color(1, .085f, .035f);
        readonly Color street = new Color(1, .904f, .765f);
        readonly Color warm = new Color(1, .72f, .46f);

        Vector2 litFrom;
        int streetVersion = -1;
        CitySky sky;
        bool highQuality;

        internal int FixedUpdates { get; private set; }
        internal int Available { get; private set; }
        internal int AlleyCount { get; private set; }
        internal int FixedCount => poles.Used + shops.Used;
        internal int DriverCount => headlights.Used;
        internal int TrafficCount { get; private set; }

        internal CityLights(
            Transform parent, RoadFleet fleet, Ground ground, StreetLighting groups)
        {
            this.fleet = fleet;
            this.ground = ground;
            this.groups = groups;

            var root = new GameObject("시내 조명").transform;
            var cookie = DippedBeam.Create();

            root.SetParent(parent, false);
            poles = new Spots(root, Poles, 124, 37);
            shops = new Spots(root, Windows, 124, 10.5f);
            headlights = new Spots(root, 2, 64, 78, cookie, true);
            following = new Spots(root, Vehicles, 70, 33, cookie);
            rear = new Spots(root, Vehicles + 1, 117, 5.4f);
        }

        internal void UpdateAt(
            Daylight day, bool high, Vector2 eye, ScenePose frame, bool player)
        {
            StreetView(day, high, eye);
            headlights.Begin();
            following.Begin();
            rear.Begin();
            TrafficCount = 0;

            if (day.Night)
            {
                Traffic(eye, high, frame.Cars);
                TrafficCount = following.Used + rear.Used;

                if (player)
                {
                    Driver(frame.Driver, high);
                }
            }

            headlights.End();
            following.End();
            rear.End();
        }

        internal void SampleFixed(Dictionary<Vector3, float> values)
        {
            poles.Sample(values);
            shops.Sample(values);
        }

        internal void StreetView(Daylight day, bool high, Vector2 eye)
        {
            const float interval = .34f;

            // Parked at a red light, only the traffic and driver's lamps
            // have to move. Motion, a page swap or options invalidate this.
            if (highQuality == high && day.Sky == sky && groups.Version == streetVersion &&
                (eye - litFrom).sqrMagnitude < interval * interval)
            {
                return;
            }

            highQuality = high;
            sky = day.Sky;
            streetVersion = groups.Version;
            litFrom = eye;
            FixedUpdates++;

            poles.Begin();
            shops.Begin();
            AlleyCount = 0;
            Available = 0;

            if (day.Night)
            {
                Streets(eye, high, day.Sky == CitySky.Predawn);
            }

            poles.End();
            shops.End();
        }

        static float Fade(float distance, float range)
        {
            return Mathf.SmoothStep(1, 0, Mathf.InverseLerp(range * .69f, range, distance));
        }

        static float Radius<T>(List<Candidate<T>> candidates, int budget, float maximum)
        {
            if (candidates.Count <= budget)
            {
                return maximum;
            }

            candidates.Sort();

            return Mathf.Sqrt(candidates[budget].distance);
        }

        void Streets(Vector2 eye, bool high, bool dawn)
        {
            const float poleRadius = 161;
            const float shopRadius = 74;
            int limit = high ? Poles : 24;
            int shopsLimit = high ? Windows : 10;

            lanterns.Clear();
            shopfronts.Clear();

            foreach (var block in groups)
            {
                Available += block.Length;

                foreach (var source in block)
                {
                    float distance = (source.position.Xz() - eye).sqrMagnitude;

                    if (source.IsShop)
                    {
                        if (distance < shopRadius * shopRadius && (!dawn || source.NightShop))
                        {
                            shopfronts.Add(new Candidate<StreetEmitter>(source, distance));
                        }
                    }
                    else
                    {
                        // Shorter poles light a smaller area. Their distance is
                        // compared in units of influence, including the fade.
                        float priority = source.Alley ? distance * 2.83f : distance;

                        if (priority < poleRadius * poleRadius)
                        {
                            lanterns.Add(new Candidate<StreetEmitter>(source, priority));
                        }
                    }
                }
            }

            float far = Radius(lanterns, limit, poleRadius);

            for (int i = 0; i < Math.Min(limit, lanterns.Count); i++)
            {
                var lamp = lanterns[i].value;
                float weight = Fade(Mathf.Sqrt(lanterns[i].distance), far);
                var aim = Quaternion.LookRotation(Vector3.down + lamp.facing * .22f, lamp.facing);
                float power = lamp.Alley ? 1300 : lamp.Median ? 9300 : 7550;
                Color tint = lamp.Median || lamp.Alley ? led : street;
                int previous = poles.Used;

                poles.Aim(lamp.position, aim, tint, power * weight, alley: lamp.Alley);

                if (lamp.Alley)
                {
                    AlleyCount += poles.Used - previous;
                }
            }

            far = Radius(shopfronts, shopsLimit, shopRadius);

            for (int i = 0; i < Math.Min(shopsLimit, shopfronts.Count); i++)
            {
                var store = shopfronts[i].value;
                float weight = Fade(Mathf.Sqrt(shopfronts[i].distance), far);
                var aim = Quaternion.LookRotation(store.facing - Vector3.up * .83f);
                float power = store.NightShop ? 560 : 415;

                shops.Aim(store.position, aim, store.Warm ? warm : led, power * weight);
            }
        }

        void Traffic(Vector2 eye, bool high, List<TrafficPose> poses)
        {
            const float reach = 46;
            int budget = high ? Vehicles : 6;

            cars.Clear();

            foreach (var car in poses)
            {
                float distance = (car.position - eye).sqrMagnitude;

                if (distance < reach * reach)
                {
                    cars.Add(new Candidate<TrafficPose>(car, distance));
                }
            }

            float far = Radius(cars, budget, reach);

            for (int i = 0; i < Math.Min(budget, cars.Count); i++)
            {
                var car = cars[i].value;
                var body = fleet.Body(car.slot);
                bool coach = car.kind == BodyKind.Bus;
                bool scooter = car.kind == BodyKind.Scooter;
                float weight = Fade(Mathf.Sqrt(cars[i].distance), far);
                float extent = coach ? 5.38f : scooter ? 1 : 2.46f;
                var front = body.TransformPoint(0, coach ? .93f : .69f, extent);
                var direction = body.rotation * Quaternion.Euler(4.15f, .9f, 0);
                float intensity = scooter ? 3900 : 6500;

                if (!car.Unloading)
                {
                    following.Aim(front, direction, car.slot % 5 == 1 ? street : led, intensity * weight);
                }

                if (car.brake || car.flashing != 0)
                {
                    int side = car.flashing == 2 ? 0 : car.flashing;
                    var tail = body.TransformPoint(side * .62f, coach ? .98f : .72f, -extent);
                    var turn = body.rotation * Quaternion.Euler(24, 180 - side * 16, 0);
                    var tint = car.flashing != 0 ? new Color(1, .47f, .065f) : brake;

                    rear.Aim(tail, turn, tint, (coach ? 19 : 11) * weight);
                }
            }
        }

        void Driver(DriverPose driver, bool high)
        {
            var groundRotation = ground.Orientation(driver.Position, driver.Forward);
            var body = groundRotation * Quaternion.Euler(driver.Pitch, 0, driver.Roll);
            var center = ground.At(driver.Position, driver.Lift);

            for (int side = -1; side <= 1; side += 2)
            {
                var lens = center + body * new Vector3(.738f * side, .687f, 2.39f);
                var aim = body * Quaternion.Euler(3.74f, side * 1.6f + .63f, 0);

                headlights.Aim(lens, aim, led, 17100, high);
            }

            if (driver.BrakeLights || driver.Reverse)
            {
                var tail = center + body * new Vector3(0, .745f, -2.45f);
                var direction = body * Quaternion.Euler(23, 180, 0);

                rear.Aim(tail, direction, driver.Reverse ? led : brake, driver.Reverse ? 89 : 14);
            }
        }
    }
}
