using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    // Offline validation only. The saved data never places cars on the road.
    // Every sample must go through Practice.Step, including time spent in a queue.
    internal sealed class DriveRecording
    {
        const uint Signature = 0x01544453;
        const int MaxTicks = 120 * 1800;
        readonly List<(Controls controls, int signal)> samples = new List<(Controls, int)>();

        internal Route Course { get; private set; }
        internal TrafficDensity Density { get; private set; }
        internal int Departure { get; private set; }
        internal int Seed { get; private set; }
        internal int FirstTurn { get; private set; }
        internal int Count => samples.Count;
        Vector2 end;
        int leg;
        float distance;
        RunEnd result;

        internal void Record(Practice drive, Controls controls)
        {
            if (drive.Nav.Leg == 1 && FirstTurn == 0)
            {
                FirstTurn = Count;
            }

            samples.Add((controls, drive.Indicator));
        }

        internal void Save(string file, Practice drive, int seed)
        {
            using var writer = new BinaryWriter(File.Create(file));

            writer.Write(Signature);
            writer.Write((int)drive.Nav.Route);
            writer.Write((int)drive.Traffic.Density);
            writer.Write(drive.DepartureIndex);
            writer.Write(seed);
            writer.Write(FirstTurn);
            writer.Write(drive.User.Position.x);
            writer.Write(drive.User.Position.y);
            writer.Write(drive.User.Odometer);
            writer.Write(drive.Nav.Leg);
            writer.Write((int)drive.Result);
            writer.Write(Count);

            foreach (var sample in samples)
            {
                writer.Write(sample.controls.steer);
                writer.Write(sample.controls.gas);
                writer.Write(sample.controls.brake);
                writer.Write(sample.controls.handbrake);
                writer.Write((sbyte)sample.signal);
            }
        }

        internal static DriveRecording Load(string file)
        {
            using var reader = new BinaryReader(File.OpenRead(file));

            if (reader.ReadUInt32() != Signature)
            {
                throw new InvalidDataException("입력 기록 버전이 다릅니다. RouteTest를 다시 실행해 주세요.");
            }

            var source = new DriveRecording
            {
                Course = (Route)reader.ReadInt32(),
                Density = (TrafficDensity)reader.ReadInt32(),
                Departure = reader.ReadInt32(),
                Seed = reader.ReadInt32(),
                FirstTurn = reader.ReadInt32(),
                end = new Vector2(reader.ReadSingle(), reader.ReadSingle()),
                distance = reader.ReadSingle(),
                leg = reader.ReadInt32(),
                result = (RunEnd)reader.ReadInt32(),
            };
            int count = reader.ReadInt32();

            if (count < 1 || count > MaxTicks || source.FirstTurn < 0 || source.FirstTurn >= count ||
                reader.BaseStream.Length - reader.BaseStream.Position != count * 14L ||
                !Enum.IsDefined(typeof(Route), source.Course) ||
                !Enum.IsDefined(typeof(TrafficDensity), source.Density))
            {
                throw new InvalidDataException("주행 기록 형식이 올바르지 않습니다.");
            }

            source.samples.Capacity = count;

            for (int i = 0; i < count; i++)
            {
                var input = new Controls
                {
                    steer = reader.ReadSingle(),
                    gas = reader.ReadSingle(),
                    brake = reader.ReadSingle(),
                    handbrake = reader.ReadBoolean(),
                };
                int signal = reader.ReadSByte();

                if (!(Mathf.Abs(input.steer) <= 1 && input.gas >= 0 && input.gas <= 1 &&
                    input.brake >= 0 && input.brake <= 1 && signal >= -1 && signal <= 2))
                {
                    throw new InvalidDataException($"잘못된 주행 입력 {i}");
                }

                source.samples.Add((input, signal));
            }

            return source;
        }

        internal Controls Read(Practice drive, int tick)
        {
            var sample = samples[tick];

            if (drive.Indicator != sample.signal)
            {
                drive.Signal(sample.signal);
            }

            return sample.controls;
        }

        internal void Verify(Practice drive)
        {
            float error = Vector2.Distance(drive.User.Position, end);
            float delta = Mathf.Abs(distance - drive.User.Odometer);

            if (drive.Result != result || drive.Reds != 0 || drive.Nav.Leg != leg ||
                !(error < .12f && delta < .12f))
            {
                throw new InvalidOperationException(
                    $"Drive {Course} {Density} diverged at {drive.Duration:F2}s, " +
                    $"outcome {drive.Result}/{result}, red {drive.Reds}, " +
                    $"leg {drive.Nav.Leg}/{leg}, position error {error:F3}m, distance error {delta:F3}m"
                );
            }
        }
    }
}
