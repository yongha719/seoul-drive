using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SeoulDrive
{
    public sealed class Daylight
    {
        public Camera Eye { get; }
        public HDAdditionalCameraData Lens { get; }
        readonly VolumeProfile settings;
        readonly Exposure exposure;
        readonly ScreenSpaceReflection reflections;
        readonly ScreenSpaceAmbientOcclusion occlusion;
        readonly HDShadowSettings shadows;

        public Daylight()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 120;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            var eye = new GameObject("운전자", typeof(Camera), typeof(AudioListener));
            var volume = new GameObject("서울 · 오후").AddComponent<Volume>();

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

            ConfigureSky();
            ConfigureSun();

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
        }

        void ConfigureSky()
        {
            var environment = settings.Add<VisualEnvironment>();
            var sky = settings.Add<HDRISky>();
            var haze = settings.Add<Fog>();

            environment.skyType.Override((int)SkyType.HDRI);
            environment.skyAmbientMode.Override(SkyAmbientMode.Dynamic);
            sky.hdriSky.Override(Resources.Load<Cubemap>("Surface/Day"));
            sky.skyIntensityMode.Override(SkyIntensityMode.Exposure);
            sky.exposure.Override(15.05f);
            sky.rotation.Override(164);
            haze.enabled.Override(true);
            haze.enableVolumetricFog.Override(false);
            haze.baseHeight.Override(42);
            haze.maximumHeight.Override(260);
            haze.meanFreePath.Override(910);
            haze.maxFogDistance.Override(1650);
            haze.mipFogNear.Override(90);
            haze.mipFogFar.Override(880);
        }

        static void ConfigureSun()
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
            exposure.fixedExposure.Override(13.6f - stops);
        }
    }
}
