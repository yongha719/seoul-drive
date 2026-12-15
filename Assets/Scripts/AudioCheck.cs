using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class DriveApp
    {
        // Run the same mixer as the hardware path, with deterministic
        // 60 Hz control changes and 48 kHz stereo sample timing.
        IEnumerator CapturePassBy()
        {
            const int rate = 48000;
            const int seconds = 12;
            var buffer = new float[2 * rate / 60];
            var bytes = new byte[buffer.Length * sizeof(float)];
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Checks"));
            double energy = 0;
            double stereo = 0;
            float peak = 0;
            int clips = 0;

            audioScene.BeginCapture();
            sim.StartRecorded(Route.BlindSpot, TrafficDensity.Normal, 0, 3157);

            using var sound = File.Create(Path.Combine(folder, "pass-by.f32"));

            for (int frame = 0; frame < seconds * 60; frame++)
            {
                float now = frame / 60f;
                var pedals = new Controls
                {
                    gas = now < .7f ? 0 : now < 5.65f ? .466f : 0,
                    brake = now < .7f ? 1 : now < 7 ? 0 : .45f,
                };

                sim.Step(pedals, 900);
                sim.Step(pedals, 900);
                audioScene.SetState(sim, .87f, true);
                audioScene.Synthesize(buffer, 2);

                for (int i = 0; i < buffer.Length; i += 2)
                {
                    float left = buffer[i];
                    float right = buffer[i + 1];
                    float pair = Mathf.Max(Mathf.Abs(left), Mathf.Abs(right));

                    peak = Mathf.Max(peak, pair);
                    energy += left * left + right * right;
                    stereo += (left - right) * (left - right);
                    clips += pair >= 1 ? 1 : 0;
                }

                Buffer.BlockCopy(buffer, 0, bytes, 0, bytes.Length);
                sound.Write(bytes, 0, bytes.Length);

                if (frame % 60 == 0)
                {
                    yield return null;
                }
            }

            double rms = Math.Sqrt(energy / (seconds * rate * 2));
            double separation = Math.Sqrt(stereo / (seconds * rate));

            Debug.Log($"Seoul Drive pass-by peak {peak:F3}, RMS {rms:F4}, L-R {separation:F4}, " +
                $"clipped pairs {clips}, duration {sim.Duration:F2}s");

            if (clips != 0 || !(rms > .006 && rms < .26 && separation > .0005) || sim.Duration < seconds - .02f)
            {
                throw new InvalidOperationException("Check engine levels and directional traffic audio");
            }
        }
    }
}
