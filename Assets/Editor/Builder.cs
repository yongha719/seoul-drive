using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace SeoulDrive.EditorTools
{
    public static class Builder
    {
        [MenuItem("Seoul Drive/Bake scenery")]
        public static void Bake()
        {
            RouteBake.Write(DistrictNetwork.Load());
            SceneryBake.Run();
        }

        [MenuItem("Seoul Drive/Measure simulation")]
        public static void TimingTest()
        {
            TimingAudit.Run();
        }

        public static void FlowTest()
        {
            FlowAudit.Run(450, new[] { 3157 }, "flow");
        }

        public static void FlowStudy()
        {
            FlowAudit.Run(900, new[] { 3157, 7213, 1151 }, "flow-study");
        }

        const string ScenePath = "Assets/Teheran.unity";
        const string PipelinePath = "Assets/Rendering/SeoulHD.asset";

        [MenuItem("Seoul Drive/Test simulation")]
        public static void Test()
        {
            Checks.Run();
        }

        [MenuItem("Seoul Drive/Test driving routes")]
        public static void RouteTest()
        {
            RoutePilot.Run();
            RoutePilot.TestFreeDrive();
        }

        [MenuItem("Seoul Drive/Test incidents on the full route")]
        public static void MixedTest()
        {
            RoutePilot.Mixed();
        }

        public static void MergeTest()
        {
            RoutePilot.Mixed(true);
        }

        [MenuItem("Seoul Drive/Test traffic")]
        public static void TrafficTest()
        {
            TrafficAudit.Run();
        }

        [MenuItem("Seoul Drive/Test traffic densities")]
        public static void DensityTest()
        {
            TrafficAudit.RunDensities();
        }

        [MenuItem("Seoul Drive/Test free departures")]
        public static void AmbientTest()
        {
            TrafficAudit.Departures();
        }

        public static void ExtendedTest()
        {
            SweepChecks.Run();
            TrafficSweep.Run(TrafficSweep.Group.All, "unity");
        }

        public static void JunctionTest()
        {
            TrafficAudit.JunctionTest();
        }

        public static void QueueTest()
        {
            TrafficAudit.QueueTest();
        }

        [MenuItem("Seoul Drive/Prepare project")]
        public static void Prepare()
        {
            ConfigurePlayer();
            ConfigurePipeline();
            LeafBake.Prepare();
            CreateMaterial("Street", "HDRP/Lit");
            CreateMaterial("Window", "HDRP/Lit");
            CreateMaterial("ShopGlass", "HDRP/Lit");
            CreateMaterial("Grain", "HDRP/Lit", normal: true);
            CreateMaterial("RoadDetail", "HDRP/Lit", normal: true);
            CreateMaterial("Foliage", "HDRP/Lit", cutout: true);
            CreateMaterial("Display", "HDRP/Unlit");
            CreateMaterial("Decal", "HDRP/Unlit", cutout: true);
            CreateMaterial("Lettering", "HDRP/Lit", cutout: true);
            EnsureScene();
            AssetDatabase.SaveAssets();

            Debug.Log("Seoul Drive project prepared");
        }

        static void ConfigurePlayer()
        {
            var target = BuildTarget.StandaloneWindows64;

            PlayerSettings.companyName = "SeoulDrive";
            PlayerSettings.productName = "Seoul Drive";
            PlayerSettings.bundleVersion = "0.2.0";
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.defaultIsNativeResolution = true;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.allowFullscreenSwitch = true;
            PlayerSettings.runInBackground = false;
            PlayerSettings.usePlayerLog = true;
            PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
            PlayerSettings.SetGraphicsAPIs(target, new[] { GraphicsDeviceType.Direct3D11 });
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            ConfigureIcon();
        }

        static void ConfigureIcon()
        {
            const string path = "Assets/Rendering/SeoulDrive.png";
            const int size = 512;

            if (!File.Exists(path))
            {
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
                var lower = new Color32(65, 205, 183, 255);
                var upper = new Color32(125, 249, 209, 255);
                var asphalt = new Color32(8, 25, 38, 255);

                for (int y = 0; y < size; y++)
                {
                    float v = (y + .5f) / size;

                    for (int x = 0; x < size; x++)
                    {
                        float u = Mathf.Abs((x + .5f) / size - .5f);
                        float rx = Mathf.Max(0, u - .262f);
                        float ry = Mathf.Max(0, Mathf.Abs(v - .5f) - .262f);
                        float edge = Mathf.Sqrt(rx * rx + ry * ry);
                        float margin = Mathf.Max(.186f - v, v - .814f);
                        float side = Mathf.Abs(u - (.403f - .298f * v)) - (.053f - .02f * v);
                        float stripe = Mathf.Max(u - (.048f - .025f * v), .073f - Mathf.Abs(v - .51f));
                        float marking = Mathf.Max(margin, Mathf.Min(stripe, side));
                        var color = Color.Lerp(lower, upper, v);

                        color = Color.Lerp(color, asphalt, Mathf.Clamp01(.5f - marking * size));
                        color.a = Mathf.Clamp01(.5f + (.222f - edge) * size);
                        texture.SetPixel(x, y, color);
                    }
                }

                Directory.CreateDirectory("Assets/Rendering");
                File.WriteAllBytes(path, texture.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(texture);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            }

            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(path);

            foreach (var target in new[] { NamedBuildTarget.Unknown, NamedBuildTarget.Standalone })
            {
                int count = PlayerSettings.GetIconSizes(target, IconKind.Application).Length;

                if (count > 0)
                {
                    var icons = new Texture2D[count];

                    Array.Fill(icons, icon);
                    PlayerSettings.SetIcons(target, icons, IconKind.Application);
                }
            }
        }

        static void ConfigurePipeline()
        {
            Directory.CreateDirectory("Assets/Rendering");

            var pipeline = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(PipelinePath);

            if (!pipeline)
            {
                pipeline = ScriptableObject.CreateInstance<HDRenderPipelineAsset>();
                AssetDatabase.CreateAsset(pipeline, PipelinePath);
            }

            var rendering = pipeline.currentPlatformRenderPipelineSettings;

            rendering.supportedLitShaderMode = RenderPipelineSettings.SupportedLitShaderMode.DeferredOnly;
            rendering.supportShadowMask = false;
            rendering.supportSSR = true;
            rendering.supportSSRTransparent = false;
            rendering.supportSSAO = true;
            rendering.supportSSGI = false;
            rendering.supportSubsurfaceScattering = false;
            rendering.supportVolumetrics = false;
            rendering.supportVolumetricClouds = false;
            rendering.supportWater = false;
            rendering.supportMotionVectors = true;
            rendering.supportDecals = false;
            rendering.supportDistortion = false;
            rendering.supportTransparentDepthPrepass = false;
            rendering.supportTransparentDepthPostpass = false;
            rendering.supportRayTracing = false;
            rendering.supportCustomPass = false;
            rendering.supportLightLayers = false;

            pipeline.currentPlatformRenderPipelineSettings = rendering;
            GraphicsSettings.defaultRenderPipeline = pipeline;
            QualitySettings.renderPipeline = null;
            QualitySettings.vSyncCount = 0;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            EditorUtility.SetDirty(pipeline);
        }

        static void CreateMaterial(string name, string shaderName, bool normal = false, bool cutout = false)
        {
            var path = $"Assets/Resources/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);

            if (!material)
            {
                var shader = Shader.Find(shaderName);

                if (!shader)
                {
                    throw new InvalidOperationException($"Shader not installed: {shaderName}");
                }

                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }

            if (normal)
            {
                var texture = Resources.Load<Texture2D>("Surface/AsphaltNormal");

                material.SetTexture("_NormalMap", texture);
            }

            if (name == "RoadDetail")
            {
                // Keep the HDRP variant that the streamed street tiles use.
                Surfaces.ConfigureRoadDetail(material, Resources.Load<Texture2D>("Surface/RoadNormal"));
            }

            if (name == "Window")
            {
                material.SetTexture("_BaseColorMap", Resources.Load<Texture2D>("Facades/Pane0"));
                material.SetTexture("_MaskMap", Resources.Load<Texture2D>("Facades/Mask0"));
                material.SetTexture("_EmissiveColorMap", Resources.Load<Texture2D>("Facades/Rooms0"));
            }

            if (name == "ShopGlass")
            {
                // Keep the emissive map variant for the generated shop windows.
                var lobby = Resources.Load<Texture2D>("Facades/Lobby0");

                material.SetTexture("_BaseColorMap", lobby);
                material.SetTexture("_EmissiveColorMap", lobby);
            }

            if (cutout)
            {
                material.SetFloat("_AlphaCutoffEnable", 1);
                material.SetFloat("_AlphaCutoff", 0.42f);
                material.SetFloat("_DoubleSidedEnable", 1);
            }

            material.enableInstancing = true;
            HDMaterial.ValidateMaterial(material);
            EditorUtility.SetDirty(material);
        }

        static void EnsureScene()
        {
            if (!File.Exists(ScenePath))
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

                scene.name = "Teheran";
                EditorSceneManager.SaveScene(scene, ScenePath);
            }

            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        [MenuItem("Seoul Drive/Build Windows")]
        public static void Build()
        {
            BuildPlayer("Build");
        }

        // Keep the open player and its streaming files intact while
        // checking a new candidate from the same Unity project.
        public static void Playtest()
        {
            BuildPlayer("Playtest");
        }

        static void BuildPlayer(string directory)
        {
            Prepare();
            Bake();

            using (var atlas = ChartAtlas.Open(ChartAtlas.Source))
            {
                ChartChecks.ValidateSource(atlas);
            }

            Directory.CreateDirectory(directory);

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = Path.Combine(directory, "SeoulDrive.exe"),
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.StrictMode,
            };
            var report = BuildPipeline.BuildPlayer(options);

            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new InvalidOperationException($"Build failed with {report.summary.totalErrors} errors.");
            }

            string assets = Path.Combine(directory, "SeoulDrive_Data/StreamingAssets");

            SceneryBake.Install(Path.Combine(assets, SceneryCatalog.FileName));
            File.Copy(SurfaceBake.Output, Path.Combine(assets, SurfaceTiles.FileName), true);
            File.Copy(RouteBake.Output, Path.Combine(assets, RouteAtlas.FileName), true);
            File.Copy(ChartAtlas.Source, Path.Combine(assets, ChartAtlas.FileName), true);
            File.Copy(BlockBake.Output, Path.Combine(assets, BlockAtlas.FileName), true);
            File.Copy(MarkingBake.Output, Path.Combine(assets, RoadMarkings.FileName), true);

            File.Copy("Docs/Credits.txt", Path.Combine(directory, "Credits.txt"), true);
            File.Copy("Docs/Pretendard-OFL.txt", Path.Combine(directory, "Pretendard-OFL.txt"), true);

            Debug.Log($"Seoul Drive built: {report.summary.totalSize:N0} bytes plus scenery, physics and routing tiles");
        }
    }

    public sealed class SurfaceImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            var importer = (TextureImporter)assetImporter;

            if (assetPath == "Assets/Resources/Models/StreetLife.png")
            {
                importer.maxTextureSize = 4096;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = true;
                importer.mipMapsPreserveCoverage = true;
                importer.alphaTestReferenceValue = .42f;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.anisoLevel = 4;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;

                return;
            }

            if (assetPath.StartsWith("Assets/Resources/Route/", StringComparison.Ordinal))
            {
                importer.maxTextureSize = 4096;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.anisoLevel = 4;

                return;
            }

            if (assetPath.StartsWith("Assets/Resources/Facades/", StringComparison.Ordinal))
            {
                importer.sRGBTexture = !assetPath.Contains("/Mask");
                importer.anisoLevel = 4;
                importer.maxTextureSize = 1024;

                return;
            }

            if (assetPath == "Assets/Resources/Type/Glyphs.png")
            {
                importer.alphaIsTransparency = true;
                importer.mipMapsPreserveCoverage = true;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.mipmapEnabled = true;
                importer.anisoLevel = 12;

                return;
            }

            if (!assetPath.StartsWith("Assets/Resources/Surface/", StringComparison.Ordinal))
            {
                return;
            }

            importer.mipmapEnabled = true;
            importer.anisoLevel = 8;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.alphaIsTransparency = assetPath.EndsWith("/Leaf.png", StringComparison.Ordinal) ||
                assetPath == LeafBake.PathName;

            if (assetPath.EndsWith("Normal.jpg", StringComparison.Ordinal))
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.sRGBTexture = false;
            }

            if (assetPath.EndsWith(".hdr", StringComparison.Ordinal))
            {
                importer.textureShape = TextureImporterShape.TextureCube;
                importer.generateCubemap = TextureImporterGenerateCubemap.Cylindrical;
                importer.maxTextureSize = 2048;
                importer.sRGBTexture = false;
            }
        }
    }
}
