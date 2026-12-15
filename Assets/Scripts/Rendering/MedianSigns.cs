using UnityEngine;

namespace SeoulDrive
{
    public sealed partial class Roadside
    {
        // A064 gives the two post locations. The facing and message
        // come from the surveyed lane and sign pair. Frame heights and
        // the arm over the left queue are visual estimates.
        void MedianSigns()
        {
            foreach (var plan in ground.Guides.reversals)
            {
                var sign = System.Array.Find(ground.Road.markers, item => item.id == plan.sign);
                var p = sign.Position;
                var post = ground.At(p, .13f);
                var g = furniture.At(p);
                var arm = post + Up * 6.1f;
                var right = Vector3.right;
                var normal = Vector3.back;
                var centre = arm + normal * .16f + right * .45f;
                var turn = arm + normal * .16f + right * 3.85f;
                var end = arm + right * 4.56f;
                var plate = centre - Up * .92f;

                g.Tube(steel, post, arm + Up * .76f, .113f, 10, .088f);
                g.Tube(steel, arm, end, .075f, 9, .058f);
                g.Tube(steel, arm + Up * .66f, end - right * .29f, .03f, 6);
                g.Tube(steel, post, post + Up * .57f, .18f, 9, .145f);
                g.Tube(steel, arm + right * .45f, arm + right * .45f - Up * 1.14f, .047f, 8);

                ArrowPlate(g, centre, normal, right, false, false);
                ArrowPlate(g, turn, normal, right, false, true);
                g.Box(steel, plate, new Vector3(1.46f, .478f, .079f));
                g.Panel(mats.reflectiveWhite, plate + normal * .045f, right * 1.42f, Up * .44f, normal);
                labels.Write(g, sign.name, plate + normal * .055f, right, Up, 1.32f, .4f, 0x161d22);

                if (plan.site == 2217)
                {
                    var reverse = System.Array.Find(ground.Road.markers, item => item.id == "04-0000305505");
                    var foot = ground.At(reverse.Position, .13f);
                    var cap = foot + Up * 3.2f;

                    g.Tube(steel, foot, cap, .074f, 9, .061f);
                    ArrowPlate(g, cap - normal * .146f, -normal, -right, true, false);
                }
            }
        }

        void ArrowPlate(Geometry g, Vector3 centre, Vector3 normal, Vector3 right, bool banned, bool left)
        {
            g.Tube(steel, centre - normal * .06f, centre, .598f, 28);
            g.Disk(banned ? mats.limitRing : mats.reflectiveWhite, centre + normal * .008f, normal, .59f, 32);
            g.Disk(banned ? mats.reflectiveWhite : mats.streetName, centre + normal * .016f, normal, banned ? .476f : .545f, 32);

            var paint = banned ? dark : mats.reflectiveWhite;
            var here = centre + normal * .027f;
            var corner = here + right * .197f + Up * .073f;
            var tip = left ? here - right * .397f + Up * .226f : here - right * .197f - Up * .313f;
            var through = left ? -right : -Up;
            var transverse = left ? Up : right;
            var shoulder = tip - through * .238f;
            var previous = corner;

            g.Panel(paint, corner - Up * .206f, right * .112f, Up * .418f, normal);

            for (int i = 1; i <= 12; i++)
            {
                float angle = i * Mathf.PI / (left ? 24 : 12);
                float height = left ? .153f : .197f;
                var next = here + right * (.197f * Mathf.Cos(angle)) +
                    Up * (.073f + height * Mathf.Sin(angle));

                PaintLine(previous, next);
                previous = next;
            }

            PaintLine(previous, shoulder);
            g.Face(paint, shoulder + transverse * .181f, shoulder - transverse * .181f, tip, normal);

            if (banned)
            {
                var direction = (right - Up).normalized;
                var cross = (right + Up).normalized;

                g.Panel(mats.limitRing, here + normal * .02f, direction * 1.052f, cross * .098f, normal);
            }

            void PaintLine(Vector3 a, Vector3 b)
            {
                var stroke = (b - a).normalized;
                var lateral = Vector3.Cross(normal, stroke);

                g.Panel(paint, (a + b) * .5f, lateral * .112f, b - a + stroke * .017f, normal);
            }
        }
    }
}
