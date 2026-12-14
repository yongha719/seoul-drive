using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        // Optional offline capture in validation mode only. Advance the same simulation
        // four ticks per video frame and synthesize exactly 1/30 second of stereo audio.
        bool preview;
        int frameIndex;
        string previewFolder;
        Texture2D framePixels;
        readonly float[] audioSamples = new float[2 * 48000 / 30];
        readonly byte[] audioBytes = new byte[2 * 48000 / 30 * sizeof(float)];

        IEnumerator CapturePreview()
        {
            string artifacts = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Artifacts"));

            previewFolder = Path.Combine(artifacts, "Preview");
            Directory.CreateDirectory(previewFolder);
            // In an offscreen capture the HUD is part of the color target, not an
            // overlay. Spatial antialiasing keeps text legible during the turn.
            daylight.Lens.antialiasing = HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            daylight.Eye.targetTexture = new RenderTexture(Screen.width, Screen.height, 24);
            daylight.Eye.targetTexture.Create();
            framePixels = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            audioScene.BeginCapture();
            SetPage(Page.Driving);
            options.gauges = true;
            view.Mode = View.Cabin;

            using (var sound = File.Create(Path.Combine(previewFolder, "sound.f32")))
            {
                using (var recorded = new BinaryReader(File.OpenRead(Path.Combine(artifacts, "turn-controls.bin"))))
                {
                    yield return CaptureLoop(recorded, sound);
                }

                foreach (var drill in new[] { Route.Merge, Route.Emergency, Route.Crosswalk, Route.BlindSpot })
                {
                    yield return CaptureDrill(drill, sound);
                }
            }

            Destroy(framePixels);
            File.WriteAllText(Path.Combine(previewFolder, "frames.txt"), frameIndex.ToString());
            Debug.Log($"Seoul Drive video ready {frameIndex} frames at 30 fps");
            Application.Quit();
        }

        IEnumerator CaptureLoop(BinaryReader recorded, Stream sound)
        {
            int turn = recorded.ReadInt32() / 4;
            int approach = turn - 182;

            if (turn < 540 || turn > 30 * 270)
            {
                throw new InvalidDataException("Generate turn-controls.bin using RouteTest first.");
            }

            for (int i = 0; i < turn + 142; i++)
            {
                bool street = i >= 312 && i < 500;
                bool junction = i >= approach;

                for (int j = 0; j < 4; j++)
                {
                    var control = new Controls
                    {
                        steer = recorded.ReadSingle(),
                        gas = recorded.ReadSingle(),
                        brake = recorded.ReadSingle(),
                    };
                    int indicator = recorded.ReadInt32();

                    if (indicator != sim.Indicator)
                    {
                        sim.Signal(indicator);
                    }

                    Simulate(control, 900, Practice.StepSeconds);
                }

                if (sim.Done)
                {
                    throw new InvalidOperationException($"Route playback ended unexpectedly at {sim.Duration:F1}s.");
                }

                if (street || junction)
                {
                    if (i == 312 || i == approach)
                    {
                        options.gauges = junction;
                        yield return PrepareShot();
                    }

                    int fade = street ? Math.Min(i - 312, 499 - i) : Math.Min(i - approach, turn + 141 - i);

                    CaptureFrame(sound, fade);
                    yield return null;
                }
                else if (i % 160 == 0)
                {
                    yield return null;
                }
            }

            if (sim.Nav.Leg != 1 || sim.Reds != 0)
            {
                throw new InvalidOperationException("Recorded turn was not reproduced.");
            }

            Debug.Log($"Seoul Drive video loop through frame {frameIndex}");
        }

        IEnumerator CaptureDrill(Route route, Stream sound)
        {
            LoadCourse(route);
            SetPage(Page.Driving);
            options.gauges = true;
            int skip = route == Route.BlindSpot ? 37 : 78;
            int end = route == Route.BlindSpot ? 432 : 286;

            if (route == Route.Crosswalk)
            {
                // The bus approach starts well before the other exercises.
                // Use the measured crosswalk station instead of the replay tape's local time.
                while (sim.User.Nose.y < sim.Hazard.Person.y - 85 && !sim.Done && sim.Duration < 30)
                {
                    Simulate(BrakeCheckInput(), 900, Practice.StepSeconds);
                }

                skip = 0;
                end = 243;
            }

            for (int i = 0; i < end; i++)
            {
                if (i == 60 && route == Route.BlindSpot)
                {
                    sim.Signal(-1);
                }

                for (int step = 0; step < 4 && !sim.Done; step++)
                {
                    var sample = route == Route.BlindSpot ? PassingCheckInput(sim, 8.5f) : BrakeCheckInput();

                    Simulate(sample, 900, Practice.StepSeconds);
                }

                if (sim.Done && sim.Result != RunEnd.Exercise)
                {
                    throw new InvalidOperationException($"Preview {route} stopped at {sim.Duration:F1}s with {sim.Result}");
                }

                if (i < skip)
                {
                    continue;
                }

                if (i == skip)
                {
                    yield return PrepareShot();
                }

                if (route == Route.BlindSpot && !sim.Done)
                {
                    float relative = sim.Hazard.Actor.pos.y - sim.User.Position.y;
                    float glance = Mathf.InverseLerp(-4.1f, -.84f, relative) * Mathf.InverseLerp(6.2f, 2.1f, relative);

                    view.Look = -Mathf.SmoothStep(0, 68, glance);
                }

                CaptureFrame(sound, Math.Min(i - skip, end - i - 1));
                yield return null;
            }

            if (sim.Hazard.Onset < 0)
            {
                throw new InvalidOperationException($"Preview {route} did not encounter its target.");
            }

            var incident = sim.Hazard;
            string info = route == Route.BlindSpot
                ? $"merge gap {incident.GapAtChange:F2}"
                : $"reaction {incident.Reaction:F2}, gap {incident.ClosestGap:F2}";

            Debug.Log($"Seoul Drive video {route} through frame {frameIndex}, {info}");
        }

        Controls BrakeCheckInput()
        {
            float gas = Mathf.Clamp(.1f + (12.7f - sim.User.Speed) * .33f, 0, .71f);
            var hazard = sim.Hazard;

            bool waiting = hazard.Kind == Incident.Crossing
                ? hazard.BusClearDelay < 0 || hazard.Elapsed - hazard.BusClearDelay < .68f
                : hazard.Elapsed < .91f;

            if (!hazard.Active || waiting)
            {
                return new Controls { gas = gas };
            }

            if (hazard.Kind == Incident.CutIn)
            {
                return new Controls { brake = hazard.Elapsed < 2.44f ? .31f : 0 };
            }

            return new Controls { brake = hazard.Kind == Incident.Crossing ? .94f : .86f };
        }

        IEnumerator PrepareShot()
        {
            RenderTraffic(0, true);
            view.RenderMirrors();
            ui.Refresh();
            Canvas.ForceUpdateCanvases();

            for (int i = 0; i < 10; i++)
            {
                daylight.Eye.Render();
                yield return null;
            }
        }

        void CaptureFrame(Stream sound, int fade)
        {
            RenderTraffic(1f / 30);
            view.RenderMirrors();
            ui.Refresh();
            Canvas.ForceUpdateCanvases();
            daylight.Eye.Render();

            RenderTexture previous = RenderTexture.active;

            RenderTexture.active = daylight.Eye.targetTexture;
            framePixels.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
            RenderTexture.active = previous;

            File.WriteAllBytes(Path.Combine(previewFolder, $"{frameIndex:D5}.jpg"), framePixels.EncodeToJPG(96));
            audioScene.SetState(sim, sim.Done ? 0 : .86f, true);
            audioScene.Synthesize(audioSamples, 2);
            float level = Mathf.Clamp01(fade / 3f);

            for (int i = 0; i < audioSamples.Length; i++)
            {
                audioSamples[i] *= level;
            }

            Buffer.BlockCopy(audioSamples, 0, audioBytes, 0, audioBytes.Length);
            sound.Write(audioBytes, 0, audioBytes.Length);
            frameIndex++;
        }
    }
}
