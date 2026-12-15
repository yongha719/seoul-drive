using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Skyline
    {
        // The passage and the pedestrian path share the exact wall midpoint.
        // Leave an actual hole in the facade and close the recess behind it.
        void OpenLobby(Building building, Geometry body, Vector3 header, Vector3 normal, float span, float bottom)
        {
            const float halfDoor = 1.19f;
            const float doorHeight = 2.74f;
            var side = Vector3.Cross(normal, Up);
            var floor = Plan.InSpace(header.Xz(), ground.Height(header.Xz()) + BuildingLevels.Paving + .03f);
            var lintel = floor + Up * doorHeight;
            var recessed = floor - normal * 1.12f;
            var accent = building.built >= 2010 || building.id % 2 == 0 ? mats.aluminium : mats.post;
            var rotation = Quaternion.LookRotation(normal);
            var detail = shops.At(header.Xz());
            var glass = interiors[building.id % 2 == 0 ? 3 : 7];
            float wall = header.y - lintel.y;
            float bay = span * .5f - halfDoor;
            int panes = Mathf.Max(1, Mathf.RoundToInt(bay / 2.72f));
            float panel = bay / panes;

            body.Panel(mats.charcoal, (header + lintel) * .5f, side * span, Up * wall, normal);
            body.Panel(mats.rubber, recessed + Up * (doorHeight * .5f), side * (2 * halfDoor), Up * doorHeight, normal);
            body.Panel(mats.concrete, floor - normal * .5f, side * 2.4f, normal * 1.2f, Up);
            body.Panel(mats.charcoal, lintel - normal * .55f, side * 2.4f, normal * 1.14f, -Up);

            for (int sign = -1; sign <= 1; sign += 2)
            {
                var across = side * sign;
                var jamb = floor + across * halfDoor;
                var mid = jamb + Up * (doorHeight * .5f);
                var light = mats.Glow(0xeee6c9);

                body.Panel(accent, mid - normal * .55f, normal * 1.16f, Up * doorHeight, -across);
                detail.Box(accent, mid + normal * .075f, new Vector3(.136f, doorHeight, .22f), rotation);
                detail.Panel(light, mid - normal * .68f - across * .009f,
                    normal * .037f, Up * (doorHeight - .23f), -across);

                // One stationary glass leaf on each side of the open entrance.
                detail.Panel(mats.glass, mid + across * .52f + normal * .107f,
                    side * .93f, Up * (doorHeight - .18f), normal);
                detail.Panel(mats.aluminium, mid + across * .52f + normal * .119f,
                    side * .93f, Up * .068f, normal);

                for (int i = 0; i < panes; i++)
                {
                    var center = jamb + across * ((i + .5f) * panel);
                    var left = center - side * (.5f * panel);
                    var right = center + side * (.5f * panel);
                    float sill = Mathf.Max(ground.Height(left.Xz()), ground.Height(right.Xz())) + .25f;
                    float top = Mathf.Max(lintel.y, sill + 1.61f);
                    float elevation = Mathf.Min(header.y, top);
                    var window = Plan.InSpace(center.Xz(), (sill + elevation) * .5f);

                    body.Panel(mats.charcoal, Plan.InSpace(center.Xz(), (bottom + header.y) * .5f),
                        side * panel, Up * (header.y - bottom), normal);
                    detail.Panel(glass, window + normal * .042f, side * (panel - .11f), Up * (elevation - sill), normal);
                    detail.Box(accent, window + normal * .082f + across * (.5f * panel - .05f),
                        new Vector3(.109f, elevation - sill, .115f), rotation);
                }
            }

            var canopy = lintel + normal * .61f + Up * .139f;

            detail.Box(accent, canopy, new Vector3(4.38f, .277f, 1.42f), rotation);
            detail.Box(mats.Glow(0xffe5b8), canopy + normal * .49f - Up * .146f,
                new Vector3(4.08f, .024f, .049f), rotation);

            if (wall > .8f && !string.IsNullOrWhiteSpace(building.name))
            {
                float width = Mathf.Min(span - .48f, Mathf.Max(2.4f, building.name.Length * .58f));
                var sign = lintel + Up * Mathf.Min(.63f, wall * .63f) + normal * .025f;

                labels.Write(detail, building.name, sign, side, Up, width, .331f);
            }
        }
    }
}
