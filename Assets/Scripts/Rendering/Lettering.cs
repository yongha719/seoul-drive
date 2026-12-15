using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeoulDrive
{
    public sealed class Lettering
    {
        [Serializable]
        sealed class Layout
        {
            public int columns = 32;
            public string chars = "";
            public float[] advances = null;
        }

        readonly Layout layout;
        readonly Dictionary<char, int> lookup = new Dictionary<char, int>();
        readonly Dictionary<int, Material> colors = new Dictionary<int, Material>();
        readonly Surfaces surfaces;
        readonly Texture2D atlas;
        readonly float cell;

        public Lettering(Surfaces surfaces)
        {
            this.surfaces = surfaces;
            layout = JsonUtility.FromJson<Layout>(Resources.Load<TextAsset>("Type/Atlas").text);
            atlas = Resources.Load<Texture2D>("Type/Glyphs");
            atlas.anisoLevel = 12;
            cell = 1f / layout.columns;

            for (int i = 0; i < layout.chars.Length; i++)
            {
                lookup[layout.chars[i]] = i;
            }
        }

        internal Material Ink(int hex, bool illuminated)
        {
            int key = illuminated ? hex | 0x1000000 : hex;

            if (!colors.TryGetValue(key, out var mat))
            {
                mat = surfaces.WithMap(atlas, emissive: illuminated, cutout: true, smooth: .13f);
                mat.SetColor(illuminated ? "_UnlitColor" : "_BaseColor", Surfaces.H(hex));
                mat.name = $"ink:{hex:x6}:{(illuminated ? 1 : 0)}";
                mat.SetFloat("_AlphaCutoff", .35f);
                colors.Add(key, mat);
            }

            return mat;
        }

        public void Write(
            Geometry geometry, string text, Vector3 center, Vector3 across, Vector3 up,
            float width, float height, int color = 0xf2f4ed, bool stretch = false, bool illuminated = false)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            Material mat = Ink(color, illuminated);
            float advance = 0;

            foreach (char ch in text)
            {
                advance += lookup.TryGetValue(ch, out int index) ? layout.advances[index] : .5f;
            }

            float scale = stretch ? width / advance : Mathf.Min(width / advance, height);
            float x = -.5f * scale * advance;
            var normal = Vector3.Cross(up, across).normalized;
            Vector3 halfRight = across * (scale * .5f);
            Vector3 halfUp = up * (height * .5f);

            foreach (char ch in text)
            {
                if (!lookup.TryGetValue(ch, out int index))
                {
                    x += .5f * scale;

                    continue;
                }

                float step = layout.advances[index] * scale;

                if (ch != ' ')
                {
                    Vector3 p = center + across * (x + step * .5f);
                    float u = (index % layout.columns) * cell;
                    float v = 1 - (index / layout.columns + 1) * cell;

                    geometry.QuadUv(
                        mat,
                        p - halfRight - halfUp, p + halfRight - halfUp,
                        p + halfRight + halfUp, p - halfRight + halfUp,
                        normal,
                        new Vector2(u, v), new Vector2(u + cell, v),
                        new Vector2(u + cell, v + cell), new Vector2(u, v + cell)
                    );
                }

                x += step;
            }
        }
    }
}
