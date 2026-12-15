using System;
using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    // Centre of the landing at the top of a stair. Axis points out to the street.
    // A route's arclength is negative on the steps, positive on the pavement.
    internal readonly struct StationStair
    {
        internal const float HalfWidth = 1.13f;
        internal const float Tread = .302f;
        internal const float Rise = .16f;
        internal const int Count = 19;
        internal const float Length = Count * Tread;

        internal readonly Vector2 top;
        internal readonly Vector2 axis;
        internal readonly float level;
        internal Vector2 Bottom => top - axis * Length;

        internal StationStair(Ground ground, KerbPlan.Fixture fixture)
        {
            axis = -fixture.forward;
            top = fixture.position - axis * .61f - Plan.Right(axis) * 1.54f;
            level = ground.Height(top) + BuildingLevels.Paving;
        }

        internal static float Height(float along)
        {
            return -Mathf.Clamp(Mathf.CeilToInt(-along / Tread), 0, Count) * Rise;
        }
    }

    // One baked route, used in both directions. A time profile contains the
    // early, morning and evening rate of passengers per hour at this gate.
    internal sealed class StationRoute
    {
        readonly Vector2[] center;
        readonly float pitch;
        readonly Vector3 on;
        readonly Vector3 off;
        internal readonly int key;
        internal readonly float level;

        internal float Length => pitch * (center.Length - 1);
        internal Vector2 Top => center[0];
        internal Vector2 Door => center[center.Length - 1];

        internal StationRoute(
            Vector2[] center, float pitch, int key, float level,
            Vector3 on, Vector3 off)
        {
            this.center = center;
            this.pitch = pitch;
            this.key = key;
            this.level = level;
            this.on = on;
            this.off = off;
        }

        internal float Rate(TrafficDensity density, bool outbound)
        {
            var hours = outbound ? off : on;

            return density switch
            {
                TrafficDensity.Light => hours.x,
                TrafficDensity.Busy => hours.z,
                _ => hours.y,
            };
        }

        Vector2 At(float distance)
        {
            float part = distance / pitch;
            int index = Mathf.Clamp(Mathf.FloorToInt(part), 0, center.Length - 2);

            return Vector2.LerpUnclamped(center[index], center[index + 1], part - index);
        }

        internal Vector2 Forward(float distance)
        {
            return (At(distance + .39f) - At(distance - .39f)).normalized;
        }

        internal Vector2 Position(float distance, float lateral)
        {
            return At(distance) + Plan.Right(Forward(distance)) * lateral;
        }

        internal void Write(BinaryWriter writer)
        {
            writer.Write(key);
            writer.Write(level);
            writer.Write(pitch);
            writer.Write(on.x);
            writer.Write(on.y);
            writer.Write(on.z);
            writer.Write(off.x);
            writer.Write(off.y);
            writer.Write(off.z);
            writer.Write(center.Length);

            foreach (var point in center)
            {
                writer.Write(point.x);
                writer.Write(point.y);
            }
        }

        internal static StationRoute Read(byte[] data, int count)
        {
            using var stream = new MemoryStream(data, 0, count, false);
            using var reader = new BinaryReader(stream);
            var path = new StationRoute(reader);

            if (stream.Position != stream.Length)
            {
                throw new InvalidDataException("Unexpected station track size");
            }

            return path;
        }

        StationRoute(BinaryReader reader)
        {
            key = reader.ReadInt32();
            level = reader.ReadSingle();
            pitch = reader.ReadSingle();
            on = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            off = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

            int count = reader.ReadInt32();
            float load = on.sqrMagnitude + off.sqrMagnitude;

            if (count < 3 || count > 512 || !(pitch > .1f && pitch < .55f) ||
                !(level > -500 && level < 2000) || !(load > 0 && load < 1e9f))
            {
                throw new InvalidDataException("Invalid station path header");
            }

            center = new Vector2[count];

            for (int i = 0; i < count; i++)
            {
                center[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());

                if (!(center[i].sqrMagnitude < 1e10f))
                {
                    throw new InvalidDataException("Invalid station footway");
                }

                if (i > 0 && (center[i] - center[i - 1]).sqrMagnitude > pitch * pitch * 1.02f)
                {
                    throw new InvalidDataException("Missing station path segment");
                }
            }
        }
    }
}
