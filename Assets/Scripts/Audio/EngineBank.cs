using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace SeoulDrive
{
    internal enum Motor
    {
        Interior, Car, Van, Coach, Scooter,
    }

    internal sealed class EngineBank
    {
        // Values are kept in memory for both the live and offline mixers.
        // No file access or Unity API calls occur on the audio thread.
        const int Rate = 16000;
        readonly Clip[] clips;

        internal readonly struct Clip
        {
            readonly float[] samples;
            readonly float ratePerRpm;

            internal Clip(float[] data, float rpm)
            {
                samples = data;
                ratePerRpm = Rate / rpm;
                samples[samples.Length - 1] = samples[0];
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            internal float Next(ref float position, float dt, float rpm)
            {
                position += rpm * ratePerRpm * dt;

                if (position >= samples.Length - 1)
                {
                    position -= samples.Length - 1;
                }

                int index = (int)position;
                float x = samples[index];

                return x + (samples[index + 1] - x) * (position - index);
            }
        }

        internal EngineBank(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes, false);
            using var reader = new BinaryReader(stream);

            if (new string(reader.ReadChars(4)) != "SDV1" ||
                reader.ReadInt32() != Rate || reader.ReadInt32() != 4)
            {
                throw new InvalidDataException("Unknown engine sample bank");
            }

            clips = new[]
            {
                Read(reader, "Seat"),
                Read(reader, "Auto"),
                Read(reader, "Van "),
                Read(reader, "City"),
                SingleCylinder(),
            };

            if (stream.Position != stream.Length)
            {
                throw new InvalidDataException("Trailing engine sample data");
            }
        }

        static Clip Read(BinaryReader reader, string expected)
        {
            string name = new string(reader.ReadChars(4));
            float rpm = reader.ReadSingle();
            int count = reader.ReadInt32();

            if (name != expected || !(rpm > 500 && rpm < 1050) ||
                count < 2 * Rate || count > Rate * 4)
            {
                throw new InvalidDataException($"Invalid engine loop {name}");
            }

            var data = new float[count + 1];

            for (int i = 0; i < count; i++)
            {
                data[i] = reader.ReadInt16() / 32768f;
            }

            return new Clip(data, rpm);
        }

        // Eight exhaust pulses per half-second at 1920 rpm. The scooter has
        // a separate synthetic voice, with little low-end compared to a bus.
        static Clip SingleCylinder()
        {
            const int count = Rate / 2;
            var data = new float[count + 1];

            for (int i = 0; i < count; i++)
            {
                double lap = i * (Math.PI * 2 / count);
                double cycle = 8 * lap + .016 * Math.Sin(3 * lap);
                double tail = cycle - Math.Floor(cycle / (2 * Math.PI)) * (2 * Math.PI);
                double pulse = Math.Exp(-tail * .95);
                double muffler = Math.Sin(4 * cycle) + .44 * Math.Sin(6 * cycle) +
                    .67 * Math.Sin(3 * cycle + .8);

                data[i] = (float)(muffler * .156 + pulse *
                    (.37 * Math.Sin(10 * tail) + .16 * Math.Sin(19 * tail)));
            }

            return new Clip(data, 1920);
        }

        internal Clip Voice(Motor motor) => clips[(int)motor];

        internal float Seat(ref float phase, float dt, float rpm)
        {
            return clips[0].Next(ref phase, dt, rpm);
        }
    }
}
