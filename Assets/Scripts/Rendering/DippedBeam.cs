using UnityEngine;

namespace SeoulDrive
{
    // Project a low, wide lobe onto the road. Its top edge rises on the
    // pavement side of a right-hand-traffic street. Coordinates are in
    // the spot light's tangent plane, from -1 to 1 in both dimensions.
    internal static class DippedBeam
    {
        internal static float Sample(float x, float y)
        {
            float lift = Mathf.SmoothStep(0, 1, (x + .035f) * 4.1f);
            float ceiling = .051f + .047f * lift;
            float cutoff = Mathf.SmoothStep(1, 0, (y - ceiling + .008f) / .024f);
            float spread = Mathf.Exp(-2.6f * x * x - 13 * y * y);
            float middle = x - .046f;
            float hot = Mathf.Exp(-15 * middle * middle - 93 * y * y);
            float foreground = Mathf.Exp(-1.9f * x * x - 7.4f * (y + .18f) * (y + .18f));
            float shape = .23f * spread + .68f * hot + .09f * foreground;

            return (cutoff * .999f + .001f) * shape;
        }

        internal static Texture2D Create()
        {
            const int side = 256;
            var tex = new Texture2D(side, side, TextureFormat.RGBA32, true, true)
            {
                name = "하향등 배광",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var pixels = new Color32[side * side];

            for (int y = 0; y < side; y++)
            {
                for (int x = 0; x < side; x++)
                {
                    float xRatio = (2f * x + 1) / side - 1;
                    float yRatio = (2f * y + 1) / side - 1;
                    byte gain = (byte)Mathf.RoundToInt(255 * Sample(xRatio, yRatio));

                    pixels[y * side + x] = new Color32(gain, gain, gain, 255);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(true, true);

            return tex;
        }
    }
}
