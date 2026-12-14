using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed class CarBody
    {
        public readonly Transform root;
        readonly MeshRenderer brake;
        readonly MeshRenderer left;
        readonly MeshRenderer right;
        readonly WheelHub[] rims;
        readonly BodyKind kind;
        readonly float frequency;
        readonly float radius;
        float lastPose = float.NegativeInfinity;
        Vector2 attitude;
        Vector2 angularRate;
        bool shown;

        readonly struct WheelHub
        {
            public readonly Transform rim;
            public readonly Vector3 mount;

            public WheelHub(Transform part)
            {
                rim = part;
                mount = part.localPosition;
            }
        }

        public CarBody(GameObject master, Transform parent, float radius, BodyKind kind)
        {
            this.radius = radius;
            this.kind = kind;
            frequency = kind switch
            {
                BodyKind.Bus => 1.06f,
                BodyKind.Suv => 1.27f,
                BodyKind.Scooter => 1.9f,
                _ => 1.54f,
            };

            root = Object.Instantiate(master, parent).transform;
            brake = root.Find("Stop").GetComponent<MeshRenderer>();
            left = root.Find("Left").GetComponent<MeshRenderer>();
            right = root.Find("Right").GetComponent<MeshRenderer>();

            var wheels = new List<WheelHub>();

            foreach (Transform t in root)
            {
                if (t.name == "Rim")
                {
                    wheels.Add(new WheelHub(t));
                }

                t.GetComponent<MeshRenderer>().motionVectorGenerationMode = MotionVectorGenerationMode.Object;
            }

            rims = wheels.ToArray();
        }

        public void Show(bool visible)
        {
            if (shown != visible)
            {
                shown = visible;
                lastPose = float.NegativeInfinity;
                root.gameObject.SetActive(visible);
            }
        }

        void UpdateSuspension(float time, float acceleration, float bank)
        {
            bool coach = kind == BodyKind.Bus;
            float pitch = Mathf.Clamp(-acceleration * (coach ? .067f : .157f), -.9f, 1.13f);
            float roll = Mathf.Clamp(bank * (kind == BodyKind.Suv ? .34f : .25f), -2.3f, 2.3f);

            if (kind == BodyKind.Scooter)
            {
                roll = Mathf.Clamp(-Mathf.Atan2(bank, 9.81f) * Mathf.Rad2Deg, -26, 26);
            }

            Vector2 target = new Vector2(pitch, roll);
            float dt = time - lastPose;

            lastPose = time;

            if (dt < 0 || dt > .16f)
            {
                attitude = target;
                angularRate = Vector2.zero;

                return;
            }

            // Body motion follows sprung load, not the wheel transform.
            // Integrate on simulation time so pausing and slow replay preserve the pose.
            float omega = 2 * Mathf.PI * frequency;
            float damping = 2 * .66f * omega;

            while (dt > .000001f)
            {
                float step = Mathf.Min(Practice.StepSeconds, dt);
                Vector2 force = (target - attitude) * (omega * omega) - angularRate * damping;

                angularRate += force * step;
                attitude += angularRate * step;
                dt -= step;
            }
        }

        public void Pose(
            Ground ground, Vector2 position, Vector2 forward, bool braking, int indicator,
            float travel, float acceleration, float bank, float steer, float time)
        {
            UpdateSuspension(time, acceleration, bank);

            var road = ground.Orientation(position, forward);
            var orientation = road * Quaternion.Euler(attitude.x, 0, attitude.y);

            root.SetPositionAndRotation(ground.At(position, .008f), orientation);
            brake.enabled = braking;
            left.enabled = indicator == -1 || indicator == 2;
            right.enabled = indicator == 1 || indicator == 2;

            float spin = travel / radius * Mathf.Rad2Deg;
            float tangent = Mathf.Tan(steer * Mathf.Deg2Rad);

            foreach (var wheel in rims)
            {
                Vector3 mount = wheel.mount;
                float yaw = 0;

                if (mount.z > 0)
                {
                    float axleDistance = 2 * mount.z;
                    float effective = 1 - tangent * mount.x / axleDistance;

                    yaw = Mathf.Atan2(tangent, effective) * Mathf.Rad2Deg;
                }

                var camber = kind == BodyKind.Scooter ? Quaternion.Euler(0, 0, attitude.y) : Quaternion.identity;
                var contact = position + Plan.Right(forward) * mount.x + forward * mount.z;
                var hub = ground.At(contact, .003f) + road * camber * (Vector3.up * radius);
                var rotation = road * camber * Quaternion.Euler(0, yaw, 0) * Quaternion.Euler(spin, 0, 0);

                wheel.rim.SetPositionAndRotation(hub, rotation);
            }
        }
    }

    public sealed class RoadFleet
    {
        const float Visibility = 365;
        readonly Dictionary<int, GameObject> masters = new Dictionary<int, GameObject>();
        readonly Transform library;
        readonly Transform root;
        readonly Ground ground;
        readonly Surfaces mats;
        readonly Lettering lettering;
        readonly Practice sim;
        CarBody[] far;
        CarBody[] near;
        readonly CarBody player;
        internal CarBody Player => player;

        public RoadFleet(Ground ground, Surfaces mats, Lettering lettering, Practice sim, Transform world)
        {
            this.ground = ground;
            this.mats = mats;
            this.lettering = lettering;
            this.sim = sim;
            root = new GameObject("주변 차량").transform;
            library = new GameObject("차종").transform;
            ResetCars();
            player = Create(BodyKind.Sedan, 0, true);

            foreach (var part in player.root.GetComponentsInChildren<Transform>(true))
            {
                part.gameObject.layer = DriverView.OwnBody;
            }

            root.SetParent(world, false);
            library.SetParent(root, false);
        }

        public void ResetCars()
        {
            if (near != null)
            {
                foreach (var car in near)
                {
                    if (car != null)
                    {
                        Object.Destroy(car.root.gameObject);
                    }
                }

                foreach (var car in far)
                {
                    if (car != null)
                    {
                        Object.Destroy(car.root.gameObject);
                    }
                }
            }

            near = new CarBody[sim.Traffic.Cars.Count];
            far = new CarBody[near.Length];
        }

        CarBody Create(BodyKind kind, int variant, bool detailed)
        {
            if (kind == BodyKind.Bus || kind == BodyKind.Taxi)
            {
                variant %= 2;
            }

            int key = (int)kind * 100 + variant * 2 + (detailed ? 1 : 0);

            if (!masters.TryGetValue(key, out var template))
            {
                template = new Coachwork(mats, lettering, kind, variant, detailed).Make(library);
                masters.Add(key, template);
            }

            float radius = kind switch
            {
                BodyKind.Bus => .496f,
                BodyKind.Suv => .365f,
                BodyKind.Scooter => .291f,
                _ => .335f,
            };

            return new CarBody(template, root, radius, kind);
        }

        public void UpdateAt(ScenePose frame, Vector2 eye, bool showPlayer)
        {
            var vehicle = frame.Driver;

            player.Show(showPlayer);

            if (showPlayer)
            {
                player.Pose(ground, vehicle.Position, vehicle.Forward, vehicle.BrakeLights,
                    vehicle.Flash ? vehicle.Indicator : 0, vehicle.Rolling, vehicle.Acceleration, vehicle.Cornering,
                    vehicle.WheelAngle / Vehicle.SteeringRatio, vehicle.Clock);
            }

            for (int i = 0; i < near.Length; i++)
            {
                var car = sim.Traffic.Cars[i];
                var pose = frame.Cars[i];
                float distance = (pose.position - eye).sqrMagnitude;
                bool visible = pose.visible && distance < Visibility * Visibility;
                bool detailed = distance < 95 * 95;

                near[i]?.Show(visible && detailed);
                far[i]?.Show(visible && !detailed);

                if (!visible)
                {
                    continue;
                }

                var models = detailed ? near : far;

                if (models[i] == null)
                {
                    models[i] = Create(car.kind, car.color, detailed);
                    models[i].Show(true);
                }

                models[i].Pose(ground, pose.position, pose.forward, pose.brake,
                    pose.flashing, pose.travel, pose.acceleration, pose.corner, pose.steer, vehicle.Clock);
            }
        }
    }
}
