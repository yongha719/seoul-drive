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
        readonly Transform door;
        readonly WheelHub[] rims;
        readonly float[] rise;
        readonly SlidingDoor entry;
        readonly SlidingDoor exit;
        readonly FreightDoors cargo;
        readonly CourierPose rider;
        readonly BodyKind kind;
        readonly float frequency;
        readonly float radius;
        readonly MeshRenderer vacant;
        readonly MeshRenderer booked;
        readonly FinishSlot shell;
        readonly FinishSlot passengerDoor;
        TaxiMeter meter;
        Mesh plate;
        int registration = int.MinValue;
        float lastPose = float.NegativeInfinity;
        float heave, heaveRate;
        Vector2 attitude;
        Vector2 angularRate;
        bool shown;

        // Fleet export orders material channels. Paint is channel zero.
        sealed class FinishSlot
        {
            readonly MeshRenderer renderer;
            readonly Material[] materials;

            internal FinishSlot(Transform part)
            {
                renderer = part.GetComponent<MeshRenderer>();
                materials = renderer.sharedMaterials;
            }

            internal void Paint(Material color)
            {
                if (materials[0] != color)
                {
                    materials[0] = color;
                    renderer.sharedMaterials = materials;
                }
            }
        }

        sealed class FreightDoors
        {
            readonly Transform left;
            readonly Transform right;
            readonly FinishSlot rightPanel;
            readonly FinishSlot leftPanel;
            readonly MeshRenderer boxes;

            internal FreightDoors(Transform root)
            {
                left = root.Find("CargoL");
                right = root.Find("CargoR");
                boxes = root.Find("LoadSpace").GetComponent<MeshRenderer>();
                leftPanel = new FinishSlot(left);
                rightPanel = new FinishSlot(right);
            }

            internal void Paint(Material color)
            {
                leftPanel.Paint(color);
                rightPanel.Paint(color);
            }

            internal void Set(byte first, byte second)
            {
                if (first == 0 && second == 0 && !boxes.enabled)
                {
                    return;
                }

                left.localRotation = Quaternion.Euler(0, 103f * first / 255, 0);
                right.localRotation = Quaternion.Euler(0, -103f * second / 255, 0);
                boxes.enabled = first != 0 || second != 0;
            }
        }

        readonly struct SlidingDoor
        {
            readonly Transform forward;
            readonly Transform rear;
            readonly Vector3 a;
            readonly Vector3 b;

            internal SlidingDoor(Transform root, string name)
            {
                forward = root.Find(name + "Front");
                rear = root.Find(name + "Rear");
                a = forward.localPosition;
                b = rear.localPosition;
            }

            internal void Set(byte amount)
            {
                if (forward == null)
                {
                    return;
                }

                float fraction = amount / 255f;
                float extension = Mathf.InverseLerp(0, .25f, fraction);
                float slide = Mathf.InverseLerp(.18f, 1, fraction);
                var outward = Vector3.right * (.093f * extension);
                var split = Vector3.forward * (.584f * slide);

                forward.localPosition = a + outward + split;
                rear.localPosition = b + outward - split;
            }
        }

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

            door = root.Find("RearDoor");

            if (kind == BodyKind.Scooter)
            {
                rider = new CourierPose(root);
            }

            if (kind == BodyKind.Sedan || kind == BodyKind.Suv)
            {
                shell = new FinishSlot(root.Find("Shell"));

                if (door != null)
                {
                    passengerDoor = new FinishSlot(door);
                }
                else if (root.Find("CargoL") != null)
                {
                    cargo = new FreightDoors(root);
                }
            }

            if (kind == BodyKind.Taxi && door != null)
            {
                vacant = root.Find("Vacant").GetComponent<MeshRenderer>();
                booked = root.Find("Booked").GetComponent<MeshRenderer>();
            }

            if (kind == BodyKind.Bus && root.Find("EntryFront") != null)
            {
                entry = new SlidingDoor(root, "Entry");
                exit = new SlidingDoor(root, "Exit");
            }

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
            rise = new float[rims.Length];
        }

        internal void Identify(int slot, Material color, PlatePrinter printer)
        {
            if (shell != null)
            {
                shell.Paint(color);
                passengerDoor?.Paint(color);
                cargo?.Paint(color);
            }

            if (printer != null && slot != registration)
            {
                plate = printer.Print(plate, root, kind, slot);
                registration = slot;
            }
        }

        internal void Meter(TaxiMeter state)
        {
            if (vacant == null || state == meter)
            {
                return;
            }

            meter = state;
            vacant.enabled = state == TaxiMeter.Vacant;
            booked.enabled = state == TaxiMeter.Booked;
        }

        internal void Release()
        {
            if (plate != null)
            {
                Object.Destroy(plate);
            }

            Object.Destroy(root.gameObject);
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

        // Nearby cars ride on their mesh axle positions. Fit a local plane
        // through the moving contacts; each wheel still follows its own height.
        Vector3 SurfaceMotion(Ground ground, Vector2 position, Vector2 forward)
        {
            var right = Plan.Right(forward);
            float total = 0;
            float lateral = 0;
            float longitudinal = 0;
            float track = 0;
            float axles = 0;

            for (int i = 0; i < rims.Length; i++)
            {
                var mount = rims[i].mount;
                var contact = position + right * mount.x + forward * mount.z;
                float height = ground.Rise(contact);

                rise[i] = height;
                total += height;
                lateral += height * mount.x;
                longitudinal += height * mount.z;
                track += mount.x * mount.x;
                axles += mount.z * mount.z;
            }

            if (total <= 0)
            {
                return Vector3.zero;
            }

            return new Vector3(
                -Mathf.Rad2Deg * longitudinal / Mathf.Max(.1f, axles),
                total / rims.Length,
                Mathf.Rad2Deg * lateral / Mathf.Max(.1f, track)
            );
        }

        void UpdateSuspension(float time, float acceleration, float bank, Vector3 groundMotion)
        {
            bool coach = kind == BodyKind.Bus;
            float pitch = Mathf.Clamp(-acceleration * (coach ? .067f : .157f), -.9f, 1.13f);
            float roll = Mathf.Clamp(bank * (kind == BodyKind.Suv ? .34f : .25f), -2.3f, 2.3f);

            if (kind == BodyKind.Scooter)
            {
                roll = Mathf.Clamp(-Mathf.Atan2(bank, 9.81f) * Mathf.Rad2Deg, -26, 26);
            }

            Vector2 target = new Vector2(pitch + groundMotion.x, roll + groundMotion.z);
            float dt = time - lastPose;

            lastPose = time;

            if (dt < 0 || dt > .16f)
            {
                heave = groundMotion.y;
                heaveRate = 0;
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

                float spring = (groundMotion.y - heave) * (omega * omega) - heaveRate * damping;

                heaveRate += spring * step;
                heave += heaveRate * step;
                angularRate += force * step;
                attitude += angularRate * step;
                dt -= step;
            }
        }

        public void Pose(
            Ground ground, Vector2 position, Vector2 forward, bool braking, int indicator,
            float travel, float acceleration, float bank, float steer, float time,
            float open = 0, byte boarding = 0, byte alighting = 0, Vector3? driverRide = null)
        {
            var surface = SurfaceMotion(ground, position, forward);

            UpdateSuspension(time, acceleration, bank, driverRide.HasValue ? Vector3.zero : surface);

            var body = driverRide.GetValueOrDefault();
            var road = ground.Orientation(position, forward);
            var orientation = road * Quaternion.Euler(attitude.x + body.x, 0, attitude.y + body.z);

            root.SetPositionAndRotation(ground.At(position, .008f + heave + body.y), orientation);
            brake.enabled = braking;
            left.enabled = indicator == -1 || indicator == 2;
            right.enabled = indicator == 1 || indicator == 2;

            if (door != null)
            {
                door.localRotation = Quaternion.Euler(0, -56f * open, 0);
            }

            if (kind == BodyKind.Bus)
            {
                entry.Set(boarding);
                exit.Set(alighting);
            }
            else if (cargo != null)
            {
                cargo.Set(boarding, alighting);
            }
            else if (rider != null)
            {
                rider.Set(boarding / 255f, steer, alighting / 127f - 1, acceleration);
            }

            float spin = travel / radius * Mathf.Rad2Deg;
            float tangent = Mathf.Tan(steer * Mathf.Deg2Rad);

            for (int i = 0; i < rims.Length; i++)
            {
                var wheel = rims[i];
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
                var hub = ground.At(contact, .003f + rise[i]) + road * camber * (Vector3.up * radius);
                var rotation = road * camber * Quaternion.Euler(0, yaw, 0) * Quaternion.Euler(spin, 0, 0);

                wheel.rim.SetPositionAndRotation(hub, rotation);
            }
        }
    }

    public sealed class RoadFleet
    {
        const int RetainedPerType = 12;
        readonly Dictionary<int, Stack<CarBody>> parked = new Dictionary<int, Stack<CarBody>>();
        readonly Dictionary<int, Instance> visible = new Dictionary<int, Instance>();
        readonly List<int> released = new List<int>();
        int generation;

        public int ActiveCount => visible.Count;
        public int Created { get; private set; }
        public int Reused { get; private set; }

        sealed class Instance
        {
            public CarBody car;
            public int key;
            public int frame;
            public ParkingSession session;
        }

        readonly Dictionary<int, GameObject> masters = new Dictionary<int, GameObject>();
        readonly Transform library;
        readonly Transform root;
        readonly Ground ground;
        readonly Surfaces mats;
        readonly Lettering lettering;
        readonly FleetModel models;
        readonly PlatePrinter printer;
        readonly Material[] paints;
        readonly CarBody player;
        internal CarBody Player => player;
        internal Transform Body(int slot) => visible[slot].car.root;

        public RoadFleet(Ground ground, Surfaces mats, Lettering lettering, Transform world)
        {
            this.ground = ground;
            this.mats = mats;
            this.lettering = lettering;
            models = new FleetModel(mats);
            printer = new PlatePrinter(lettering);
            paints = new Material[Coachwork.Colors.Length];

            for (int i = 0; i < paints.Length; i++)
            {
                paints[i] = mats.Lit(Coachwork.Colors[i], .79f, .29f);
            }

            root = new GameObject("주변 차량").transform;
            library = new GameObject("차종").transform;
            ResetCars();
            player = Create(BodyKind.Sedan, 0, true);
            player.Identify(-1, paints[0], printer);

            foreach (var part in player.root.GetComponentsInChildren<Transform>(true))
            {
                part.gameObject.layer = DriverView.OwnBody;
            }

            root.SetParent(world, false);
            library.SetParent(root, false);
        }

        public void ResetCars()
        {
            foreach (var actor in visible.Values)
            {
                Park(actor);
            }

            visible.Clear();
        }

        void Park(Instance actor)
        {
            var pool = parked[actor.key];

            actor.car.Show(false);

            if (pool.Count < RetainedPerType)
            {
                pool.Push(actor.car);
            }
            else
            {
                actor.car.Release();
            }
        }

        static int ModelKey(BodyKind kind, int variant, bool detailed, bool stationary)
        {
            int model = (int)kind * 512 + variant * 2 + (detailed ? 1 : 0);

            return stationary ? model | (1 << 20) : model;
        }

        CarBody Rent(BodyKind kind, int variant, int key, bool detailed, bool stationary)
        {
            if (!parked.TryGetValue(key, out var pool))
            {
                pool = new Stack<CarBody>();
                parked.Add(key, pool);
            }

            if (pool.Count > 0)
            {
                Reused++;

                return pool.Pop();
            }

            Created++;

            return Create(kind, variant, detailed, stationary);
        }

        CarBody Create(BodyKind kind, int variant, bool detailed, bool stationary = false)
        {
            int key = ModelKey(kind, variant, detailed, stationary);

            if (!masters.TryGetValue(key, out var template))
            {
                int appearance = variant;
                string display = null;

                if (kind == BodyKind.Bus && detailed)
                {
                    var trip = ground.Transit.trips[variant];

                    appearance = TransitData.Variant(trip.number);
                    display = trip.via;
                }

                var design = new Coachwork(mats, lettering, kind, appearance, detailed);

                template = design.Make(library, models, display, stationary);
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

        void Present(in TrafficPose pose, Vector2 eye, float time, ParkingSession session = null)
        {
            float distance = (pose.position - eye).sqrMagnitude;
            bool exists = visible.TryGetValue(pose.slot, out var actor);
            bool wasDetailed = exists && (actor.key & 1) == 1;
            float cutoff = wasDetailed ? 88 : 76;
            bool detailed = distance < cutoff * cutoff;
            // At distance only the route number is legible. The detailed
            // board follows the same trip even past a right or left turn.
            int variant = pose.kind == BodyKind.Bus && detailed
                ? pose.sign
                : FleetStyle.Model(pose.kind, pose.slot, pose.color);

            if (pose.Freight)
            {
                variant = 2;
            }

            bool stationary = session != null;
            int key = ModelKey(pose.kind, variant, detailed, stationary);

            if (stationary && exists && actor.key == key && actor.session == session)
            {
                actor.frame = generation;

                return;
            }

            if (!exists || actor.key != key || actor.session != session)
            {
                if (exists)
                {
                    Park(actor);
                }
                else
                {
                    actor = new Instance();
                    visible.Add(pose.slot, actor);
                }

                actor.key = key;
                actor.session = session;
                int paint = FleetStyle.Paint(pose.kind, variant, pose.color);

                actor.car = Rent(pose.kind, variant, key, detailed, stationary);
                actor.car.Identify(pose.slot, paints[paint], detailed ? printer : null);
                actor.car.Show(true);
            }

            if (pose.kind == BodyKind.Taxi && detailed)
            {
                actor.car.Meter(pose.Meter);
            }

            actor.frame = generation;
            actor.car.Pose(
                ground, pose.position, pose.forward, pose.brake, pose.flashing, pose.travel,
                pose.acceleration, pose.corner, pose.steer, time, pose.door, pose.entry, pose.exit
            );
        }

        public void UpdateAt(ScenePose frame, Vector2 eye, bool showPlayer)
        {
            var vehicle = frame.Driver;

            player.Show(showPlayer);

            if (showPlayer)
            {
                player.Pose(ground, vehicle.Position, vehicle.Forward, vehicle.BrakeLights,
                    vehicle.Flash ? vehicle.Indicator : 0, vehicle.Rolling, vehicle.Acceleration, vehicle.Cornering,
                    vehicle.WheelAngle / Vehicle.SteeringRatio, vehicle.Clock,
                    driverRide: new Vector3(vehicle.Pitch, vehicle.Lift, vehicle.Roll));
            }

            generation++;

            foreach (var pose in frame.Cars)
            {
                Present(pose, eye, vehicle.Clock);
            }

            var session = frame.Parking;

            if (session != null)
            {
                const float reach = ParkingSpaces.Range * ParkingSpaces.Range;

                foreach (var space in session.Map.Visible(eye))
                {
                    if ((space.Point - eye).sqrMagnitude <= reach && session.Occupied(space, out var pose))
                    {
                        Present(pose, eye, vehicle.Clock, session);
                    }
                }
            }

            released.Clear();

            foreach (var item in visible)
            {
                if (item.Value.frame != generation)
                {
                    Park(item.Value);
                    released.Add(item.Key);
                }
            }

            foreach (int slot in released)
            {
                visible.Remove(slot);
            }
        }
    }
}
