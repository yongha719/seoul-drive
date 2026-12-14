using System;
using UnityEngine;

namespace SeoulDrive
{
    [RequireComponent(typeof(AudioSource))]
    public sealed class Soundscape : MonoBehaviour
    {
        volatile float master;
        volatile float targetRpm;
        volatile float throttle;
        volatile float road;
        volatile float friction;
        volatile float surroundingLeft;
        volatile float surroundingRight;
        volatile float neighborPitch;
        volatile int indicator;
        float rpm = 800;
        float level, pedal, wind, lowPass, highPass, ticks;
        float roadMix, tireMix, leftMix, rightMix, otherFrequency;
        float sampleLength;
        int previousIndicator;
        double phase, chassis, neighbor;
        uint noise = 193631;
        volatile bool offline;

        void Awake()
        {
            var speaker = GetComponent<AudioSource>();
            int hz = Mathf.Max(22050, AudioSettings.outputSampleRate);

            sampleLength = 1f / hz;
            speaker.loop = true;
            speaker.spatialBlend = 0;
            speaker.playOnAwake = false;
            speaker.clip = AudioClip.Create("서울 주행음", hz, 2, hz, false);
            speaker.Play();
        }

        public void SetState(Practice sim, float gain, bool inside)
        {
            var user = sim.User;
            float left = .017f;
            float right = .017f;
            float most = 0;
            float frequency = 65;

            if (gain <= 0)
            {
                master = 0;
                indicator = 0;

                return;
            }

            foreach (var vehicle in sim.Traffic.Cars)
            {
                var delta = vehicle.pos - user.Position;

                if (!vehicle.visible || delta.sqrMagnitude > 30 * 30)
                {
                    continue;
                }

                float pan = Mathf.Clamp(Vector2.Dot(delta, user.Right) / 6, -1, 1);
                Vector2 relative = user.Forward * user.Speed - vehicle.direction * vehicle.speed;
                float closing = Vector2.Dot(relative, delta.normalized);
                float strength = (vehicle.kind == BodyKind.Bus ? 1.5f : 1) / (7.5f + .15f * delta.sqrMagnitude);
                float volume = strength * (.19f + relative.magnitude * .044f + vehicle.speed * .01f);

                left += volume * (1 - pan * .69f);
                right += volume * (1 + pan * .69f);

                if (volume > most)
                {
                    most = volume;
                    float engine = vehicle.kind == BodyKind.Scooter ? 84 + vehicle.speed * 7.4f : 45 + vehicle.speed * 3;

                    frequency = engine * 343 / (343 - closing);
                }
            }

            float insulation = inside ? .64f : 1;
            float tire = Mathf.InverseLerp(5.2f, 9, Mathf.Abs(user.Cornering));
            float brake = Mathf.InverseLerp(.72f, 1, sim.Pedals.brake) * Mathf.Clamp01(user.Kph / 22);

            master = gain;
            targetRpm = user.Rpm;
            road = Mathf.InverseLerp(0, 83, user.Kph) * insulation;
            throttle = sim.Pedals.gas;
            friction = Mathf.Max(tire, brake);
            surroundingLeft = Mathf.Min(.38f, left) * insulation;
            surroundingRight = Mathf.Min(.38f, right) * insulation;
            neighborPitch = frequency;
            indicator = sim.Indicator == 0 ? 0 : sim.Flash ? 1 : 2;
        }

        float Air()
        {
            noise ^= noise << 13;
            noise ^= noise >> 17;
            noise ^= noise << 5;

            return noise * (2f / uint.MaxValue) - 1;
        }

        // Audio thread. No calls into Unity objects or allocations in the synthesis loop.
        void OnAudioFilterRead(float[] samples, int channels)
        {
            if (offline)
            {
                Array.Clear(samples, 0, samples.Length);

                return;
            }

            Synthesize(samples, channels);
        }

        internal void BeginCapture()
        {
            offline = true;
            GetComponent<AudioSource>().Stop();
            sampleLength = 1f / 48000;
        }

        internal void Synthesize(float[] samples, int channels)
        {
            const double tau = Math.PI * 2;
            float dt = sampleLength;
            float hz = dt * 42;
            int light = indicator;

            if (light != previousIndicator && light != 0)
            {
                ticks = 1;
            }

            previousIndicator = light;

            if (master < .0001f && level < .0001f)
            {
                Array.Clear(samples, 0, samples.Length);

                return;
            }

            for (int i = 0; i < samples.Length; i += channels)
            {
                rpm += (targetRpm - rpm) * hz;
                pedal += (throttle - pedal) * dt * 14;
                level += (master - level) * hz;
                tireMix += (friction - tireMix) * hz;
                roadMix += (road - roadMix) * hz;
                leftMix += (surroundingLeft - leftMix) * hz;
                rightMix += (surroundingRight - rightMix) * hz;
                otherFrequency += (neighborPitch - otherFrequency) * dt * 16;

                float raw = Air();
                float noiseB = Air();

                lowPass += (raw - lowPass) * .074f;
                highPass += (raw - highPass) * .351f;
                wind += (raw - wind) * .017f;
                ticks *= 1 - dt * (light == 1 ? 127 : 187);

                phase += tau * rpm * dt / 60;
                chassis += tau * dt * (light == 1 ? 871 : 1114);
                neighbor += tau * otherFrequency * dt;

                if (phase >= tau)
                {
                    phase -= tau;
                }

                if (chassis >= tau)
                {
                    chassis -= tau;
                }

                if (neighbor >= tau)
                {
                    neighbor -= tau;
                }

                float engine = (float)(
                    .11 * Math.Sin(phase) + .47 * Math.Sin(2 * phase) +
                    .24 * Math.Sin(4 * phase + .7) + .06 * Math.Sin(6 * phase + 1.2) +
                    .03 * Math.Sin(8 * phase)
                );
                float tread = .23f * wind + .174f * lowPass + .046f * highPass;
                float signal = ticks * ((float)Math.Sin(chassis) * .105f + raw * .26f);
                float motor = (engine + .46f * lowPass) * (.056f + pedal * .157f);
                float rubber = tireMix * (highPass - lowPass) * .138f;
                float shared = motor + tread * roadMix + rubber + signal;
                float passing = .198f * (float)Math.Sin(neighbor) + .93f * lowPass;

                samples[i] = (shared + (passing + .081f * raw) * leftMix) * level;

                if (channels > 1)
                {
                    samples[i + 1] = (shared + (passing + .081f * noiseB) * rightMix) * level;
                }
            }
        }
    }
}
