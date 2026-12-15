using System;
using System.Threading;

namespace SeoulDrive
{
    internal sealed class TrafficVoices
    {
        internal const int Limit = 7;
        const int Fresh = 4;
        readonly Scene[] scenes = { new Scene(), new Scene(), new Scene() };
        readonly Voice[] voices = new Voice[Limit * 2];
        readonly EngineBank bank;
        int staging;
        int current = 1;
        int exchange = 2;
        int active;
        float interval;
        float glide;

        internal TrafficVoices(EngineBank bank)
        {
            this.bank = bank;
        }

        internal readonly struct Source
        {
            internal readonly Motor motor;
            internal readonly int id;
            internal readonly float rpm;
            internal readonly float volume;
            internal readonly float pan;
            internal readonly float hiss;

            internal Source(int id, Motor motor, float rpm, float volume, float pan, float hiss)
            {
                this.id = id;
                this.motor = motor;
                this.rpm = rpm;
                this.volume = volume;
                this.pan = pan;
                this.hiss = hiss;
            }

            internal float Weight => volume + hiss;
        }

        internal sealed class Scene
        {
            internal readonly Source[] near = new Source[Limit];
            internal int count;

            // Bounded insertion by perceived level. A distant coach
            // should not interrupt a motorcycle passing beside the mirror.
            internal void Offer(int id, Motor motor, float rpm, float volume, float pan, float hiss)
            {
                var candidate = new Source(id, motor, rpm, volume, pan, hiss);
                int index = count;

                while (index > 0 && candidate.Weight > near[index - 1].Weight)
                {
                    if (index < Limit)
                    {
                        near[index] = near[index - 1];
                    }

                    index--;
                }

                if (index < Limit)
                {
                    near[index] = candidate;
                    count = Math.Min(count + 1, Limit);
                }
            }
        }

        struct Voice
        {
            internal int id;
            internal Motor motor;
            internal EngineBank.Clip engine;
            internal float pitch;
            internal float volume;
            internal float pan;
            internal float hiss;
            internal float phase;
            internal Source destination;
            internal bool audible;

            internal void Move(in Source source)
            {
                destination = source;
                audible = true;
            }
        }

        // Single writer (game loop), single reader (audio). The current
        // and writable buffers remain private to their owners. Publishing
        // faster than playback drops intermediate states, never a half mix.
        internal Scene Begin()
        {
            scenes[staging].count = 0;

            return scenes[staging];
        }

        internal void Publish()
        {
            staging = Interlocked.Exchange(ref exchange, staging | Fresh) & ~Fresh;
        }

        internal void Receive(float dt)
        {
            interval = dt;
            glide = 1 - (float)Math.Exp(-dt * 64);

            if ((Volatile.Read(ref exchange) & Fresh) == 0)
            {
                return;
            }

            current = Interlocked.Exchange(ref exchange, current) & ~Fresh;
            Scene frame = scenes[current];

            int matched = 0;

            for (int i = 0; i < active; i++)
            {
                ref var line = ref voices[i];

                line.audible = false;

                for (int j = 0; j < frame.count; j++)
                {
                    ref readonly var candidate = ref frame.near[j];

                    if (candidate.id == line.id && candidate.motor == line.motor)
                    {
                        line.Move(candidate);
                        matched |= 1 << j;

                        break;
                    }
                }
            }

            for (int i = 0; i < frame.count; i++)
            {
                if ((matched & (1 << i)) == 0)
                {
                    Add(frame.near[i]);
                }
            }
        }

        void Add(in Source source)
        {
            int slot = active;

            if (slot < voices.Length)
            {
                active++;
            }
            else
            {
                float quietest = float.MaxValue;

                for (int i = 0; i < active; i++)
                {
                    if (!voices[i].audible && voices[i].volume < quietest)
                    {
                        slot = i;
                        quietest = voices[i].volume;
                    }
                }
            }

            voices[slot] = new Voice
            {
                id = source.id,
                motor = source.motor,
                engine = bank.Voice(source.motor),
                pitch = source.rpm,
                pan = source.pan,
                phase = unchecked((uint)source.id * 1327u) % 7901u,
            };
            voices[slot].Move(source);
        }

        internal void Sample(float air, out float left, out float right)
        {
            left = 0;
            right = 0;

            for (int i = active - 1; i >= 0; i--)
            {
                ref var line = ref voices[i];
                ref readonly var target = ref line.destination;

                if (line.audible)
                {
                    line.volume += (target.volume - line.volume) * glide;
                    line.pitch += (target.rpm - line.pitch) * glide;
                    line.pan += (target.pan - line.pan) * glide;
                    line.hiss += (target.hiss - line.hiss) * glide;
                }
                else
                {
                    line.volume -= line.volume * glide;
                    line.hiss -= line.hiss * glide;

                    if (line.volume + line.hiss < .000002f)
                    {
                        line = voices[--active];

                        continue;
                    }
                }

                float pressure = line.engine.Next(ref line.phase, interval, line.pitch);
                float signal = line.volume * pressure + line.hiss * air;
                float lateral = line.pan * .81f;

                left += signal * (1 - lateral);
                right += signal * (1 + lateral);
            }
        }
    }
}
