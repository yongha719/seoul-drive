using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace SeoulDrive
{
    // The compressed street page ends with a complete BC1 mip chain.
    // A zero width is the sole marker for pages that need no local texture.
    internal readonly struct SurfaceWear
    {
        internal const int Cell = 125;
        internal const float RoadRepeat = 2.45f;
        const float Pitch = Cell / 800f;
        readonly ushort width, height;
        readonly float x, z;

        internal readonly int Bytes;
        internal Rect Region => new Rect(x, z, width * Pitch, height * Pitch);

        internal SurfaceWear(ushort width, ushort height, float x, float z)
        {
            if (width < 32 || width > 896 || width % 32 != 0 ||
                height < 32 || height > 896 || height % 32 != 0 ||
                !(Mathf.Abs(x) < 1e6f && Mathf.Abs(z) < 1e6f))
            {
                throw new InvalidDataException("잘못된 노면 크기 또는 위치");
            }

            this.width = width;
            this.height = height;
            this.x = x;
            this.z = z;
            Bytes = ChainLength(width, height);
        }

        static int ChainLength(int w, int h)
        {
            int size = 0;

            while (true)
            {
                int across = (w + 3) / 4;
                int down = (h + 3) / 4;

                size += across * down * 8;

                if (w == 1 && h == 1)
                {
                    return size;
                }

                w = Math.Max(1, w / 2);
                h = Math.Max(1, h / 2);
            }
        }

        internal void Write(BinaryWriter stream)
        {
            stream.Write(width);

            if (width != 0)
            {
                stream.Write(height);
                stream.Write(x);
                stream.Write(z);
            }
        }

        internal static SurfaceWear Read(BinaryReader stream)
        {
            ushort w = stream.ReadUInt16();

            if (w == 0)
            {
                return default;
            }

            return new SurfaceWear(w, stream.ReadUInt16(), stream.ReadSingle(), stream.ReadSingle());
        }

        internal Texture2D Upload(byte[] data, int end)
        {
            if (end < Bytes || end > data.Length)
            {
                throw new InvalidDataException("노면 텍스처 범위가 맞지 않습니다.");
            }

            var texture = new Texture2D(width, height, TextureFormat.DXT1, true, true)
            {
                name = "차도 마모",
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
                wrapMode = TextureWrapMode.Clamp,
            };
            var pin = GCHandle.Alloc(data, GCHandleType.Pinned);

            try
            {
                var begin = IntPtr.Add(pin.AddrOfPinnedObject(), end - Bytes);

                texture.LoadRawTextureData(begin, Bytes);
                texture.Apply(false, true);
            }
            finally
            {
                pin.Free();
            }

            return texture;
        }

        internal Material CreateMaterial(Material template, Texture2D texture)
        {
            Rect region = Region;
            var scale = new Vector2(RoadRepeat / region.width, RoadRepeat / region.height);
            var offset = new Vector2(-x / region.width, -z / region.height);
            var road = new Material(template) { name = "차도" };

            road.SetTexture("_DetailMap", texture);
            road.SetTextureScale("_DetailMap", scale);
            road.SetTextureOffset("_DetailMap", offset);

            return road;
        }
    }
}
