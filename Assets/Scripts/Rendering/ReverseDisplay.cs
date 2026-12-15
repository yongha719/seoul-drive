using UnityEngine;
using static UnityEngine.Vector3;

namespace SeoulDrive
{
    // This screen and its texture are created on the first shift into R.
    // The camera inherits the same chassis motion as the mirrors, including
    // when stepping backwards in a review.
    internal sealed class ReverseDisplay
    {
        const int Pixels = 768;
        const int Rows = 344;
        const float Width = .388f;
        const float Height = Width * Rows / Pixels;
        const float Half = Vehicle.Width * .5f;
        static readonly Vector3 Center = new Vector3(.125f, .844f, .631f);

        internal readonly RearView View;
        readonly Transform camera;
        readonly MeshRenderer picture;
        readonly Geometry overlay = new Geometry();
        readonly MeshRenderer guides;
        readonly Mesh track;
        readonly Material yellow;
        readonly Material red;
        readonly Material white;
        readonly float projection;

        float lastAngle = float.NegativeInfinity;
        int lastPattern;

        internal ReverseDisplay(Transform body, Transform cabin, Surfaces mats, Lettering letters)
        {
            View = new RearView(body, 0, Pixels, Rows, 86);
            View.Texture.name = "후진 화면";
            View.Lens.name = "후진 카메라";
            View.Lens.farClipPlane = 80;
            View.Lens.aspect = Pixels / (float)Rows;
            camera = View.Lens.transform;
            camera.localPosition = new Vector3(0, .846f, -Vehicle.HalfLength + .035f);
            camera.localRotation = Quaternion.Euler(39, 180, 0);
            projection = .5f * Height / Mathf.Tan(View.Lens.fieldOfView * .5f * Mathf.Deg2Rad);
            View.Face = mats.WithMap(View.Texture, emissive: true);

            var layer = new Geometry();
            var badge = Center + left * .17f + up * .066f + back * .001f;

            // Reverse the horizontal texture coordinate just like a mirror.
            layer.Panel(View.Face, Center, left * Width, up * Height, back);
            layer.Panel(mats.Glow(0x0b1421), badge, right * .031f, up * .027f, back);
            letters.Write(layer, "R", badge + back * .001f, right, up, .023f, .021f, 0xf3f8ff, illuminated: true);

            picture = layer.Finish("후진 화면", cabin, false, layer: DriverView.Inside);
            yellow = mats.Glow(0xffd548);
            red = mats.Glow(0xff3935, 1.18f);
            white = mats.Glow(0xe4f1fa, .72f);
            track = new Mesh { name = "후방 범퍼 예상 궤적" };

            track.MarkDynamic();
            guides = Geometry.Display(track, new[] { white, red, yellow }, cabin, DriverView.Inside, false);
        }

        internal void Show(bool active, float angle, RearClearance rear = default)
        {
            if (View.Lens.enabled != active)
            {
                View.Lens.enabled = active;
                picture.enabled = active;
                guides.enabled = active;
            }

            if (!active || (lastPattern == rear.Pattern && Mathf.Abs(lastAngle - angle) < .35f))
            {
                return;
            }

            lastAngle = angle;
            lastPattern = rear.Pattern;

            overlay.ClearVertices();
            PaintGuides(angle);
            PaintAlert(-1, rear.Left);
            PaintAlert(0, rear.Middle);
            PaintAlert(1, rear.Right);
            overlay.WriteMesh(track, false);
        }

        void PaintAlert(int column, float gap)
        {
            int count = RearClearance.Level(gap);
            var top = Center + right * (.045f * column) + up * .078f + back * .003f;

            for (int i = 0; i < count; i++)
            {
                var material = count >= 3 ? red : count == 2 ? yellow : white;
                var position = top + down * (.008f * i);
                var side = right * (.018f - .002f * i);

                Bar(material, position - side, position + side, .0056f);
            }
        }

        void PaintGuides(float angle)
        {
            // The static short bars show range with respect to the bumper,
            // while the yellow edges change with the actual steering angle.
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * (Half + .14f);

                Bar(white, At(0, .43f, x), At(0, 3.45f, x), .00135f);
                Bar(white, At(0, 1, x), At(0, 1, x + side * .17f), .002f);
                Bar(white, At(0, 2, x), At(0, 2, x + side * .23f), .002f);
            }

            Bar(red, At(0, .43f, -Half - .14f), At(0, .43f, Half + .14f), .003f);

            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * Half;
                var previous = At(angle, .43f, x);

                for (int i = 1; i <= 24; i++)
                {
                    var next = At(angle, .43f + 3.02f * i / 24, x);

                    Bar(yellow, previous, next, .00285f);
                    previous = next;
                }

                Bar(yellow, previous, At(angle, 3.45f, x * .58f), .0025f);
                Bar(yellow, At(angle, 1.6f, x), At(angle, 1.6f, x * .79f), .00235f);
            }
        }

        Vector3 At(float angle, float distance, float side)
        {
            var bumper = Vehicle.RearCorner(angle, distance, side);
            var offset = Plan.InSpace(bumper) - camera.localPosition;
            var point = Quaternion.Inverse(camera.localRotation) * offset;

            // Flat pavement in vehicle coordinates. The actual scene can be
            // graded or banked. These marks deliberately stay on the screen.
            return Center + new Vector3(-point.x, point.y, 0) * (projection / point.z);
        }

        void Bar(Material material, Vector3 start, Vector3 finish, float thickness)
        {
            var normal = Cross(finish - start, back).normalized * (.5f * thickness);
            var inset = back * (material == yellow ? .0024f : .0012f);

            start += inset;
            finish += inset;
            overlay.Quad(material, start + normal, start - normal, finish - normal, finish + normal, back);
        }
    }
}
