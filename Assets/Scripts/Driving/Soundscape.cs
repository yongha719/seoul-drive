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
        volatile float frontTravel, rearTravel;
        volatile float surroundingLeft;
        volatile float surroundingRight;
        TrafficVoices traffic;
        EngineBank engines;
        float interiorPhase;
        volatile int indicator;
        volatile int parkingAlert;
        ParkingTone parkingTone;
        float rpm = 800;
        float level, pedal, wind, lowPass, highPass, ticks;
        float roadMix, tireMix, leftMix, rightMix;
        float frontMix, rearMix, frontBass, rearBass;
        float sampleLength;
        int previousIndicator;
        double phase, chassis;
        uint noise = 193631;
        volatile bool offline;

        void Awake()
        {
            var speaker = GetComponent<AudioSource>();
            int hz = Mathf.Max(22050, AudioSettings.outputSampleRate);

            var loops = Resources.Load<TextAsset>("Sound/Engines");

            engines = new EngineBank(loops.bytes);
            traffic = new TrafficVoices(engines);
            Resources.UnloadAsset(loops);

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
            float insulation = inside ? .61f : 1;
            var scene = traffic.Begin();

            if (gain <= 0)
            {
                traffic.Publish();
                master = 0;
                indicator = 0;
                parkingAlert = 0;

                return;
            }

            foreach (var vehicle in sim.Traffic.Around(user.Position))
            {
                var delta = vehicle.pos - user.Position;

                if (!vehicle.visible || delta.sqrMagnitude > 30 * 30)
                {
                    continue;
                }

                float lateral = Vector2.Dot(delta, user.Right);
                float range = Mathf.Sqrt(delta.sqrMagnitude);
                float pan = Mathf.Clamp(lateral / Mathf.Max(3.7f, range), -1, 1);
                var relative = user.Forward * user.Speed - vehicle.direction * vehicle.speed;
                float closing = Vector2.Dot(relative, delta) / Mathf.Max(1, range);
                float strength = vehicle.kind switch
                {
                    BodyKind.Bus => 1.57f,
                    BodyKind.Scooter => 1.18f,
                    _ => 1,
                };

                float distance = Mathf.SmoothStep(1, 0, Mathf.InverseLerp(21, 30, range));
                float level = strength * distance / (7.5f + .157f * range * range);
                float load = Mathf.Clamp01(vehicle.acceleration / 2.6f);
                float volume = level * (.28f + relative.magnitude * .021f + vehicle.speed * .014f + load * .47f);
                float tireSound = level * (.062f + relative.magnitude * .047f + vehicle.speed * .01f);

                left += tireSound * (1 - pan * .69f);
                right += tireSound * (1 + pan * .69f);
                Passer(scene, vehicle, level * insulation, volume * insulation, pan, closing, sim.Clock);
            }

            traffic.Publish();

            float tire = Mathf.InverseLerp(5.2f, 9, Mathf.Abs(user.Cornering));
            float brake = Mathf.InverseLerp(.72f, 1, sim.Pedals.brake) * Mathf.Clamp01(user.Kph / 22);

            master = gain;
            parkingAlert = inside && user.Reverse ? sim.Rear.SoundLevel : 0;
            targetRpm = user.Rpm;
            frontTravel = user.Ride.FrontNoise;
            rearTravel = user.Ride.RearNoise;
            road = Mathf.InverseLerp(0, 83, user.Kph) * insulation;
            throttle = sim.Pedals.gas;
            friction = Mathf.Max(tire, brake);
            surroundingLeft = Mathf.Min(.38f, left) * insulation;
            surroundingRight = Mathf.Min(.38f, right) * insulation;
            indicator = sim.Indicator == 0 ? 0 : sim.Flash ? 1 : 2;
        }

        static void Passer(
            TrafficVoices.Scene scene,
            TrafficCar vehicle,
            float tire,
            float volume,
            float pan,
            float closing,
            float now)
        {
            float effort = Mathf.Clamp01((vehicle.acceleration + .25f) * .435f);
            float speed = vehicle.speed;
            float hiss = 0;
            float rpm;
            Motor source;

            switch (vehicle.kind)
            {
                case BodyKind.Bus:
                    source = Motor.Coach;
                    rpm = 655 + speed * 45 + 432 * effort;

                    if (vehicle.Boarding)
                    {
                        float front = vehicle.transit.Door(now, true) / 255f;
                        float back = vehicle.transit.Door(now, false) / 255f;
                        float motion = Mathf.Max(front * (1 - front), back * (1 - back));

                        hiss = 2.7f * tire * motion;
                    }

                    break;

                case BodyKind.Scooter:
                    source = Motor.Scooter;
                    rpm = 1470 + speed * 259 + 1580 * effort;
                    break;

                default:
                    source = vehicle.kind == BodyKind.Suv ? Motor.Van : Motor.Car;
                    rpm = 769 + speed * 51 + 948 * effort;
                    break;
            }

            float doppler = 343 / (343 - Mathf.Clamp(closing, -58, 58));
            float tone = 1 + .057f * (vehicle.patience - .5f);

            scene.Offer(vehicle.slot, source, rpm * doppler * tone, volume, pan, hiss);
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
            int proximity = parkingAlert;

            traffic.Receive(dt);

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

                frontMix += (frontTravel - frontMix) * dt * 85;
                rearMix += (rearTravel - rearMix) * dt * 85;

                float raw = Air();
                float noiseB = Air();

                lowPass += (raw - lowPass) * .074f;
                highPass += (raw - highPass) * .351f;
                wind += (raw - wind) * .017f;
                frontBass += (raw - frontBass) * (dt * 780);
                rearBass += (noiseB - rearBass) * (dt * 536);
                ticks *= 1 - dt * (light == 1 ? 127 : 187);

                phase += tau * rpm * dt / 60;
                chassis += tau * dt * (light == 1 ? 871 : 1114);

                if (phase >= tau)
                {
                    phase -= tau;
                }

                if (chassis >= tau)
                {
                    chassis -= tau;
                }

                float engine = (float)(
                    .11 * Math.Sin(phase) + .47 * Math.Sin(2 * phase) +
                    .24 * Math.Sin(4 * phase + .7) + .06 * Math.Sin(6 * phase + 1.2) +
                    .03 * Math.Sin(8 * phase)
                );
                float tread = .23f * wind + .174f * lowPass + .046f * highPass;
                float signal = ticks * ((float)Math.Sin(chassis) * .105f + raw * .26f);
                float cylinders = engines.Seat(ref interiorPhase, dt, rpm);
                float intake = engine * (.026f + .092f * pedal);

                // Recorded idle and synthesized induction share the engine
                // speed. Keep gear and pedal transitions audible under load.
                float motor = intake + cylinders * (.106f + .194f * pedal) + pedal * .03f * lowPass;
                float rubber = tireMix * (highPass - lowPass) * .138f;
                float contact = frontMix * (frontBass * .74f + lowPass * .13f) + rearMix * rearBass * .87f;
                float warning = parkingTone.Sample(proximity, dt);
                float shared = motor + tread * roadMix + rubber + signal + contact + warning;
                float passing = .93f * lowPass;

                traffic.Sample(highPass - lowPass, out float l, out float r);

                samples[i] = (shared + l + (passing + .081f * raw) * leftMix) * level;

                if (channels > 1)
                {
                    samples[i + 1] = (shared + r + (passing + .081f * noiseB) * rightMix) * level;
                }
            }
        }
    }
}
