using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SeoulDrive.EditorTools
{
    // The branch mesh samples only the left half of the source. Pack that
    // rectangle four times to preserve per-spray colour in one submesh.
    internal static class LeafBake
    {
        internal const string PathName = "Assets/Resources/Surface/Crowns.png";
        const string Source = "Assets/Resources/Surface/Leaf.png";

        internal static void Prepare()
        {
            if (!File.Exists(PathName) ||
                File.GetLastWriteTimeUtc(PathName) < File.GetLastWriteTimeUtc(Source))
            {
                Write();
            }
        }

        [MenuItem("Seoul Drive/Pack canopy textures")]
        static void Write()
        {
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);

            try
            {
                if (!source.LoadImage(File.ReadAllBytes(Source)) || source.width % 2 != 0)
                {
                    throw new InvalidDataException("가로수 텍스처를 읽을 수 없습니다.");
                }

                var pixels = source.GetPixels32();
                int step = source.width / 2;
                int width = step * Planting.Tints.Length;
                var packed = new Color32[width * source.height];

                for (int i = 0; i < Planting.Tints.Length; i++)
                {
                    var colour = Surfaces.H(Planting.Tints[i]).linear;
                    byte[] red = Channel(colour.r);
                    byte[] green = Channel(colour.g);
                    byte[] blue = Channel(colour.b);

                    for (int y = 0; y < source.height; y++)
                    {
                        int input = y * source.width;
                        int output = y * width + i * step;

                        for (int x = 0; x < step; x++)
                        {
                            var pixel = pixels[input + x];

                            packed[output + x] = new Color32(
                                red[pixel.r], green[pixel.g], blue[pixel.b], pixel.a
                            );
                        }
                    }
                }

                Save(packed, width, source.height);
            }
            finally
            {
                Object.DestroyImmediate(source);
            }
        }

        static byte[] Channel(float linear)
        {
            var bytes = new byte[256];

            for (int i = 0; i < bytes.Length; i++)
            {
                float value = Mathf.GammaToLinearSpace(i / 255f) * linear;

                bytes[i] = (byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(value) * 255);
            }

            return bytes;
        }

        static void Save(Color32[] pixels, int width, int height)
        {
            var atlas = new Texture2D(width, height, TextureFormat.RGBA32, false);

            try
            {
                atlas.SetPixels32(pixels);
                atlas.Apply(false);
                File.WriteAllBytes(PathName, atlas.EncodeToPNG());
                AssetDatabase.ImportAsset(PathName, ImportAssetOptions.ForceSynchronousImport);
            }
            finally
            {
                Object.DestroyImmediate(atlas);
            }
        }
    }
}
