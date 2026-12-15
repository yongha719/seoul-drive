using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace SeoulDrive
{
    // Each material is shared by all copies of its mesh. A lighting change
    // updates the palette, never every individual pane or sign in the city.
    internal sealed class NightMaterials
    {
        readonly struct Entry
        {
            readonly Material material;
            readonly Vector4 light;
            readonly float early;

            internal Entry(Material material, Color color, float intensity, float early)
            {
                this.material = material;
                this.early = early;
                light = new Vector4(color.r, color.g, color.b, 0) * intensity;
            }

            internal void Set(CitySky sky)
            {
                float amount = sky switch
                {
                    CitySky.Evening => 1,
                    CitySky.Predawn => early,
                    _ => 0,
                };

                material.SetVector("_EmissiveColor", light * amount);
            }
        }

        readonly List<Entry> entries = new List<Entry>();
        CitySky current = CitySky.Day;

        internal void Register(Material material, Color tint, float strength, float early, Texture2D map = null)
        {
            var item = new Entry(material, tint, strength, early);

            if (map != null)
            {
                material.SetTexture("_EmissiveColorMap", map);
                material.SetFloat("_UVEmissive", 0);
            }

            item.Set(current);
            HDMaterial.ValidateMaterial(material);
            entries.Add(item);
        }

        internal void Change(CitySky sky)
        {
            if (sky == current)
            {
                return;
            }

            current = sky;

            foreach (var item in entries)
            {
                item.Set(current);
            }
        }
    }
}
