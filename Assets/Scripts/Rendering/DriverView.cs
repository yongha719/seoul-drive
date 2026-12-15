using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SeoulDrive
{
    public enum View
    {
        Cabin, Windshield, Chase, Hood,
    }

    public sealed class DriverView
    {
        public const int Inside = 8;
        public const int OwnBody = 11;
        public View Mode { get; set; }
        public int FieldOfView { get; set; } = 57;
        public float SeatHeight { get; set; }
        public float SeatBack { get; set; }
        public float Motion { get; set; } = 1;
        public float Look { get; set; }
        public bool Mirrors { get; set; } = true;
        public bool Exterior => Mode == View.Chase;

        readonly Camera eye;
        readonly Ground ground;
        readonly Transform car;
        readonly Cockpit cockpit;
        readonly RearView[] rear;
        ReverseDisplay backup;

        internal bool RearCamera => backup != null && backup.View.Lens.enabled;
        float pitch, roll, headYaw, pitchSpeed, rollSpeed;
        int update;

        internal DriverView(
            Daylight light, Ground ground, Surfaces mats, Lettering lettering, ChartDisplay navigation)
        {
            eye = light.Eye;
            this.ground = ground;
            car = new GameObject("승용차").transform;
            rear = new[]
            {
                new RearView(car, 0, 640, 180, 21),
                new RearView(car, -1, 352, 184, 30),
                new RearView(car, 1, 352, 184, 30),
            };
            cockpit = new Cockpit(car, mats, lettering, rear, navigation);
        }

        public void HideInterior()
        {
            backup?.Show(false, 0);
            car.gameObject.SetActive(false);
            eye.cullingMask &= ~(1 << OwnBody);

            foreach (var mirror in rear)
            {
                mirror.Lens.enabled = false;
            }
        }

        public void Pose(DriverPose driver, float dt, bool immediate = false)
        {
            eye.cullingMask = Exterior ? eye.cullingMask | 1 << OwnBody : eye.cullingMask & ~(1 << OwnBody);

            Vector3 pos = ground.At(driver.Position, driver.Lift * Motion);
            var road = ground.Orientation(driver.Position, driver.Forward);
            float yaw = Look + Mathf.Clamp(driver.Cornering * .62f, -4.3f, 4.3f) * Motion;
            float heave = Mathf.Min(.004f, Mathf.Abs(driver.Speed) * .00027f);
            float ripple = Mathf.PerlinNoise(driver.Odometer * .85f, 11) - .5f;
            float bounce = (ripple + Mathf.Sin(driver.Odometer * 1.85f) * .16f) * heave * Motion;

            if (immediate)
            {
                pitch = 0;
                roll = 0;
                headYaw = yaw;
                pitchSpeed = 0;
                rollSpeed = 0;
                update = 0;
            }
            else if (dt > 0)
            {
                pitch = Mathf.SmoothDamp(pitch, -driver.Acceleration * .205f, ref pitchSpeed, .127f, 42, dt);
                roll = Mathf.SmoothDamp(roll, driver.Cornering * .206f, ref rollSpeed, .148f, 32, dt);
                headYaw = Mathf.Lerp(headYaw, yaw, 1 - Mathf.Exp(-dt * 16));
            }

            float nose = (pitch + driver.Pitch) * Motion;
            float bank = (roll + driver.Roll) * Motion;
            Quaternion body = road * Quaternion.Euler(nose, 0, bank);
            Vector3 seat = new Vector3(Vehicle.SeatSide, 1.235f + SeatHeight, Vehicle.SeatStation - SeatBack);
            Vector3 sway = new Vector3(
                -driver.Cornering * .004f, bounce, -driver.Acceleration * .005f
            ) * Motion;
            bool inside = Mode == View.Cabin || Mode == View.Hood;

            if (car.gameObject.activeSelf != inside)
            {
                car.gameObject.SetActive(inside);
            }

            car.SetPositionAndRotation(pos, body);

            if (inside)
            {
                cockpit.UpdateAt(driver, Mode == View.Cabin);
            }

            bool reversing = Mode == View.Cabin && driver.Reverse;

            if (reversing && backup == null)
            {
                backup = cockpit.InstallCamera(car);
            }

            backup?.Show(reversing, driver.WheelAngle, driver.Rear);

            for (int i = 0; i < rear.Length; i++)
            {
                var mirror = rear[i];
                bool visible = Mirrors && Mode == View.Cabin;

                mirror.Show(visible);
                mirror.Lens.enabled = visible && (immediate || update % 3 == i);
            }

            update++;

            switch (Mode)
            {
                case View.Chase:
                    seat = new Vector3(0, 3.235f, -7.494f);

                    eye.fieldOfView = 51;
                    eye.transform.SetPositionAndRotation(pos + road * seat, road * Quaternion.Euler(12, headYaw, 0));
                    break;

                case View.Hood:
                    seat = new Vector3(-.204f, 1.147f, .848f);

                    eye.fieldOfView = FieldOfView;
                    eye.transform.SetPositionAndRotation(pos + body * (seat + sway),
                        body * Quaternion.Euler(4.5f, headYaw, 0));
                    break;

                default:
                    float headPitch = Mode == View.Cabin ? 6.25f : 2.72f;
                    float lean = Mathf.Clamp(headYaw * .0017f, -.104f, .104f);
                    var head = body * Quaternion.Euler(
                        headPitch + (pitch * .31f - driver.Pitch * .32f) * Motion,
                        headYaw,
                        -bank * .24f
                    );

                    eye.fieldOfView = FieldOfView;
                    eye.transform.SetPositionAndRotation(pos + body * (seat + sway + Vector3.right * lean), head);
                    break;
            }
        }

        internal void SubmitMirrorTrees(GroveDisplay trees)
        {
            if (RearCamera)
            {
                trees.DrawMirror(backup.View.Lens);
            }

            foreach (var mirror in rear)
            {
                if (mirror.Lens.enabled)
                {
                    trees.DrawMirror(mirror.Lens);
                }
            }
        }

        public void RenderMirrors()
        {
            if (RearCamera)
            {
                backup.View.Lens.Render();
            }

            if (!Mirrors || Mode != View.Cabin)
            {
                return;
            }

            foreach (var view in rear)
            {
                view.Lens.Render();
            }
        }

        public void RenderScheduledMirror()
        {
            if (RearCamera)
            {
                backup.View.Lens.Render();
            }

            foreach (var view in rear)
            {
                if (view.Lens.enabled)
                {
                    view.Lens.Render();
                }
            }
        }

        public void Dispose()
        {
            backup?.View.Release();

            foreach (var view in rear)
            {
                view.Release();
            }
        }
    }

    public sealed class RearView
    {
        public readonly Camera Lens;
        public readonly RenderTexture Texture;
        public readonly int Side;
        public Material Face { get; set; }

        bool showing = true;

        internal void Release()
        {
            if (Lens)
            {
                Lens.enabled = false;
                Lens.targetTexture = null;
            }

            if (Texture)
            {
                Texture.Release();
            }
        }

        public void Show(bool visible)
        {
            if (showing == visible)
            {
                return;
            }

            showing = visible;
            Face.SetTexture("_UnlitColorMap", visible ? (UnityEngine.Texture)Texture : Texture2D.blackTexture);
        }

        public RearView(Transform parent, int side, int width, int height, float fov)
        {
            Side = side;
            Texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                name = $"후방 {side}",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            Texture.Create();

            var camera = new GameObject(Texture.name);
            var t = camera.transform;

            t.SetParent(parent, false);
            t.localPosition = side == 0 ? new Vector3(0, 1.323f, -.95f) : new Vector3(side * 1.055f, 1.037f, .63f);
            t.localRotation = Quaternion.Euler(side == 0 ? 2 : 6, 180 - side * 15f, 0);
            Lens = camera.AddComponent<Camera>();
            Lens.fieldOfView = fov;
            Lens.targetTexture = Texture;
            Lens.nearClipPlane = .085f;
            Lens.farClipPlane = 260;
            Lens.cullingMask = ~(1 << DriverView.Inside | 1 << 5);

            if (side == 0)
            {
                Lens.cullingMask &= ~(1 << DriverView.OwnBody);
            }

            Lens.depth = -5;
            Lens.enabled = false;

            var hd = camera.GetComponent<HDAdditionalCameraData>() ?? camera.AddComponent<HDAdditionalCameraData>();

            hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Sky;
            hd.volumeLayerMask = 1;
            hd.customRenderingSettings = true;
            hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.FastApproximateAntialiasing;

            foreach (var option in new[]
            {
                FrameSettingsField.ShadowMaps, FrameSettingsField.MotionVectors, FrameSettingsField.SSAO,
                FrameSettingsField.SSR, FrameSettingsField.Bloom,
            })
            {
                hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)option] = true;
                hd.renderingPathCustomFrameSettings.SetEnabled(option, false);
            }
        }
    }
}
