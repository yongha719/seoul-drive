using UnityEngine;

namespace SeoulDrive
{
    // Appearance is a pure function of the recorded actor. No additional
    // random draws, no per-paint pool, and no LOD-dependent licence numbers.
    internal static class FleetStyle
    {
        internal static int Model(BodyKind kind, int slot, int color)
        {
            if (kind == BodyKind.Scooter)
            {
                return color % 4;
            }

            if (kind == BodyKind.Taxi)
            {
                return (color % 7) switch
                {
                    3 or 4 => 1,
                    5 or 6 => 2,
                    _ => 0,
                };
            }

            if (kind != BodyKind.Sedan && kind != BodyKind.Suv)
            {
                return color;
            }

            uint bits = unchecked((uint)(slot + 1) * 0x9e3779b9u);
            int roll = (int)((bits ^ (bits >> 16)) % 100);

            if (kind == BodyKind.Suv && roll < 14)
            {
                return 2;
            }

            return roll < (kind == BodyKind.Suv ? 54 : 35) ? 1 : 0;
        }

        internal static string Shape(BodyKind kind, int model)
        {
            return kind switch
            {
                BodyKind.Bus => "Coach",
                BodyKind.Scooter => "Scooter",
                BodyKind.Suv => model == 2 ? "Courier" : model == 1 ? "Cross" : "Suv",
                BodyKind.Sedan when model == 1 => "Liftback",
                _ => "Sedan",
            };
        }

        internal static int Paint(BodyKind kind, int model, int color)
        {
            if (kind == BodyKind.Suv && model == 2)
            {
                return (color % 5) switch
                {
                    1 => 2,
                    2 => 4,
                    _ => 0,
                };
            }

            return color % Coachwork.Colors.Length;
        }

        internal static string Registration(BodyKind kind, int slot)
        {
            // The local fleet has fewer than 9000 actors. These fictional
            // serials are a permutation within that range, including the player.
            int index = slot + 1;
            int serial = 1000 + (int)((5531L * index + 1537) % 9000);

            return kind switch
            {
                BodyKind.Scooter => $"가 {serial}",
                BodyKind.Bus => $"서울 {70 + index % 10}아 {serial}",
                BodyKind.Taxi => $"서울 {31 + index % 7}아 {serial}",
                _ => $"{101 + index % 141}가 {serial}",
            };
        }

        internal static Vector3 PlateCentre(BodyKind kind, int sign)
        {
            float y = kind == BodyKind.Bus ? .587f : kind == BodyKind.Suv ? .536f : .459f;
            float z = kind == BodyKind.Bus ? 5.356f : kind == BodyKind.Suv ? 2.423f : 2.383f;

            return new Vector3(0, y, z * sign);
        }
    }

    // Only the small front/back glyph mesh is unique to a rented body.
    // One shared scratch buffer is enough for all assignments this frame.
    internal sealed class PlatePrinter
    {
        readonly Lettering labels;
        readonly Geometry geometry = new Geometry();
        readonly Material[] ink;
        const int Color = 0x14252c;

        internal PlatePrinter(Lettering labels)
        {
            this.labels = labels;
            ink = new[] { labels.Ink(Color, false) };
        }

        internal Mesh Print(Mesh mesh, Transform root, BodyKind kind, int slot)
        {
            string number = FleetStyle.Registration(kind, slot);

            geometry.ClearVertices();

            if (kind == BodyKind.Scooter)
            {
                var location = new Vector3(0, .522f, -1.03f);

                labels.Write(geometry, number, location, Vector3.right,
                    Vector3.up, .204f, .076f, Color, true);
            }

            for (int sign = -1; sign <= 1 && kind != BodyKind.Scooter; sign += 2)
            {
                var centre = FleetStyle.PlateCentre(kind, sign) + Vector3.forward * (.023f * sign);

                labels.Write(
                    geometry, number, centre, Vector3.left * sign,
                    Vector3.up, .456f, .102f, Color, true
                );
            }

            if (mesh == null)
            {
                mesh = geometry.MakeMesh("Number", false);
                Geometry.Display(mesh, ink, root, 0, false);
            }
            else
            {
                geometry.WriteMesh(mesh, false);
            }

            return mesh;
        }
    }
}
