using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SeoulDrive
{
    public enum CitySky
    {
        Automatic, Day, Sunset, Evening, Predawn,
    }

    public sealed class Daylight
    {
        public Camera Eye { get; }
        internal float ShadowDistance => shadows.maxShadowDistance.value;

        internal Vector3 GroundShadow
        {
            get
            {
                Vector3 light = sun.transform.forward;

                return light / Mathf.Max(-light.y, .1f);
            }
        }

        public HDAdditionalCameraData Lens { get; }
        readonly VolumeProfile settings;
        readonly Exposure exposure;
        readonly ScreenSpaceReflection reflections;
        readonly ScreenSpaceAmbientOcclusion occlusion;
        readonly HDShadowSettings shadows;
        readonly HDRISky sky;
        readonly Fog haze;
        readonly Light sun;
        internal CitySky Sky { get; private set; }
        internal bool Night => Sky == CitySky.Predawn || Sky == CitySky.Evening;
        float baseline = 13.6f;
        float adjustment;

        public Daylight()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 120;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            var eye = new GameObject("운전자", typeof(Camera), typeof(AudioListener));
            var volume = new GameObject("서울 · 시간대").AddComponent<Volume>();

            Eye = eye.GetComponent<Camera>();
            Eye.tag = "MainCamera";
            Eye.nearClipPlane = .045f;
            Eye.farClipPlane = 1260;
            Eye.fieldOfView = 57;
            Eye.allowHDR = true;
            Lens = Eye.GetComponent<HDAdditionalCameraData>() ?? eye.AddComponent<HDAdditionalCameraData>();
            Lens.clearColorMode = HDAdditionalCameraData.ClearColorMode.Sky;
            Lens.volumeLayerMask = 1;
            Lens.antialiasing = HDAdditionalCameraData.AntialiasingMode.TemporalAntialiasing;

            volume.isGlobal = true;
            volume.priority = 100;
            settings = ScriptableObject.CreateInstance<VolumeProfile>();
            volume.sharedProfile = settings;

            sky = settings.Add<HDRISky>();
            haze = settings.Add<Fog>();
            sun = ConfigureSun();
            ConfigureSky();

            exposure = settings.Add<Exposure>();
            exposure.mode.Override(ExposureMode.Fixed);
            exposure.fixedExposure.Override(13.6f);

            var tonemapping = settings.Add<Tonemapping>();
            var grading = settings.Add<ColorAdjustments>();
            var bloom = settings.Add<Bloom>();
            var motion = settings.Add<MotionBlur>();

            // Keep the driver's view legible during a shoulder check or a tight turn.
            motion.intensity.Override(0);
            tonemapping.mode.Override(TonemappingMode.ACES);
            grading.saturation.Override(-4f);
            grading.contrast.Override(3f);
            bloom.intensity.Override(.095f);
            bloom.threshold.Override(1.12f);

            reflections = settings.Add<ScreenSpaceReflection>();
            reflections.enabled.Override(true);
            reflections.enabledTransparent.Override(false);
            reflections.reflectSky.Override(true);
            occlusion = settings.Add<ScreenSpaceAmbientOcclusion>();
            occlusion.intensity.Override(1.25f);
            occlusion.radius.Override(1.15f);
            shadows = settings.Add<HDShadowSettings>();
            shadows.maxShadowDistance.Override(240);
            shadows.cascadeShadowSplitCount.Override(4);
            SetHour(TrafficDensity.Normal);
        }

        void ConfigureSky()
        {
            var environment = settings.Add<VisualEnvironment>();

            environment.skyType.Override((int)SkyType.HDRI);
            environment.skyAmbientMode.Override(SkyAmbientMode.Dynamic);
            sky.skyIntensityMode.Override(SkyIntensityMode.Exposure);
            haze.enabled.Override(true);
            haze.enableVolumetricFog.Override(false);
            haze.baseHeight.Override(42);
            haze.maximumHeight.Override(260);
            haze.meanFreePath.Override(910);
            haze.maxFogDistance.Override(1650);
            haze.mipFogNear.Override(90);
            haze.mipFogFar.Override(880);
        }

        static Light ConfigureSun()
        {
            var sun = new GameObject("햇빛").AddComponent<Light>();

            sun.type = LightType.Directional;
            sun.color = new Color(1f, .974f, .934f);
            sun.transform.rotation = Quaternion.Euler(57, -29, 0);
            sun.shadows = LightShadows.Soft;

            var hd = sun.GetComponent<HDAdditionalLightData>() ?? sun.gameObject.AddComponent<HDAdditionalLightData>();

            sun.lightUnit = LightUnit.Lux;
            sun.intensity = 72500;
            hd.SetShadowResolutionOverride(true);
            hd.SetShadowResolution(3072);
            RenderSettings.sun = sun;

            return sun;
        }

        internal static CitySky Select(TrafficDensity density, CitySky choice)
        {
            if (choice >= CitySky.Day && choice <= CitySky.Predawn)
            {
                return choice;
            }

            return density switch
            {
                TrafficDensity.Light => CitySky.Predawn,
                TrafficDensity.Busy => CitySky.Evening,
                _ => CitySky.Day,
            };
        }

        public void SetHour(TrafficDensity density, CitySky choice = CitySky.Automatic)
        {
            var selected = Select(density, choice);

            if (selected == Sky)
            {
                return;
            }

            Sky = selected;

            // Typical visibility for the November travel windows. At night
            // a weak sky fill replaces direct sunlight. The lamp geometry
            // provides the light that actually falls on the road.
            switch (selected)
            {
                case CitySky.Predawn:
                    Illuminate("Dawn", 5.32f, 3.18f, 21, 206, 7.2f, 560, new Color(.48f, .62f, .96f));
                    break;

                case CitySky.Evening:
                    Illuminate("Evening", 4.58f, 2.31f, 23, -4, 6.8f, 635, new Color(.43f, .56f, 1));
                    break;

                case CitySky.Sunset:
                    Illuminate("Dusk", 12.54f, 12.96f, 12, -4, 20500, 825, new Color(1f, .74f, .493f));
                    break;

                default:
                    Illuminate("Day", 13.5f, 15, 37, 218, 61800, 940, new Color(1f, .945f, .867f));
                    break;
            }
        }

        void Illuminate(
            string texture, float stops, float skyExposure, float altitude,
            float yaw, float lux, float range, Color sunlight)
        {
            baseline = stops;
            sun.color = sunlight;
            sun.intensity = lux;
            sun.transform.rotation = Quaternion.Euler(altitude, yaw, 0);
            sky.hdriSky.Override(Resources.Load<Cubemap>("Surface/" + texture));
            sky.rotation.Override(Mathf.Repeat(yaw + 193, 360));
            sky.exposure.Override(skyExposure);
            haze.meanFreePath.Override(range);
            AdjustExposure(adjustment);
        }

        public void Quality(bool high)
        {
            reflections.enabled.Override(high);
            occlusion.intensity.Override(high ? 1.25f : .6f);
            shadows.maxShadowDistance.Override(high ? 240 : 140);
            Application.targetFrameRate = high ? 120 : 60;
        }

        public void AdjustExposure(float stops)
        {
            adjustment = stops;
            exposure.fixedExposure.Override(baseline - stops);
        }
    }
}
