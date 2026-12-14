using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace SeoulDrive
{
    public sealed class Surfaces
    {
        readonly Dictionary<string, Material> materialCache = new Dictionary<string, Material>();

        public readonly Font regular = Resources.Load<Font>("Type/Pretendard-Regular");
        public readonly Font bold = Resources.Load<Font>("Type/Pretendard-Bold");
        public readonly Material asphalt, paving, kerb, lawn, plaster, white, yellow, blue;
        public readonly Material post, charcoal, aluminium, rubber, leaf, bark, glass, concrete;

        public Surfaces()
        {
            asphalt = Texture("Road", H(0x62788e), .22f, "RoadNormal", .29f);
            paving = Texture("Paving", H(0xbec2c6), .19f, "PavingNormal", .5f);
            concrete = Texture("Concrete", H(0xb6b7b8), .28f);
            bark = Texture("Bark", H(0x958883), .12f);

            kerb = Lit(0xb5b2a9, .2f);
            lawn = Lit(0x48552f, .08f);
            plaster = Lit(0xd9d5cb);
            white = Lit(0xe7e4da, .32f);
            yellow = Lit(0xe6a326, .3f);
            blue = Lit(0x408bd4, .24f);
            post = Lit(0x858789, .44f, .5f);
            charcoal = Lit(0x252833, .4f, .24f);
            aluminium = Lit(0xb1b4b9, .65f, .68f);
            rubber = Lit(0x1e2023, .24f);
            glass = Lit(0x375a69, .83f, .67f);

            leaf = new Material(Resources.Load<Material>("Foliage"));
            leaf.SetTexture("_BaseColorMap", Resources.Load<Texture2D>("Surface/Leaf"));
            leaf.SetColor("_BaseColor", new Color(.83f, .96f, .70f));
            leaf.SetFloat("_Smoothness", .13f);
            leaf.SetFloat("_AlphaCutoff", .36f);
            HDMaterial.ValidateMaterial(leaf);
        }

        public static Color H(int rgb, float alpha = 1)
        {
            return new Color(
                ((rgb >> 16) & 255) / 255f,
                ((rgb >> 8) & 255) / 255f,
                (rgb & 255) / 255f,
                alpha
            );
        }

        public Material Lit(int hex, float smooth = .32f, float metal = 0)
        {
            string key = $"{hex:x6}:{smooth:F3}:{metal:F3}";

            if (!materialCache.TryGetValue(key, out var material))
            {
                material = new Material(Resources.Load<Material>("Street")) { name = key };
                material.SetColor("_BaseColor", H(hex));
                material.SetFloat("_Smoothness", smooth);
                material.SetFloat("_Metallic", metal);
                materialCache.Add(key, material);
            }

            return material;
        }

        public Material DarkGlass(int hex)
        {
            return Lit(hex, .88f, .77f);
        }

        public Material Glow(int hex, float intensity = 1)
        {
            string key = $"light-{hex:x6}-{intensity:F3}";

            if (!materialCache.TryGetValue(key, out var material))
            {
                material = new Material(Resources.Load<Material>("Display")) { name = key };
                var color = H(hex).linear * intensity;

                color.a = 1;
                material.SetColor("_UnlitColor", color.gamma);
                materialCache.Add(key, material);
            }

            return material;
        }

        public Material WithMap(Texture map, bool emissive = false, bool cutout = false, float smooth = .26f)
        {
            string source = emissive ? (cutout ? "Decal" : "Display") : (cutout ? "Lettering" : "Street");
            var mat = new Material(Resources.Load<Material>(source)) { name = map.name };

            mat.SetTexture(emissive ? "_UnlitColorMap" : "_BaseColorMap", map);

            if (!emissive)
            {
                mat.SetFloat("_Smoothness", smooth);
            }

            HDMaterial.ValidateMaterial(mat);

            return mat;
        }

        Material Texture(string path, Color tint, float gloss, string normal = null, float strength = 1)
        {
            var mat = new Material(Resources.Load<Material>(normal == null ? "Street" : "Grain"));

            mat.name = path;
            mat.SetTexture("_BaseColorMap", Resources.Load<Texture2D>($"Surface/{path}"));
            mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_Smoothness", gloss);

            if (normal != null)
            {
                mat.SetTexture("_NormalMap", Resources.Load<Texture2D>($"Surface/{normal}"));
                mat.SetFloat("_NormalScale", strength);
            }

            HDMaterial.ValidateMaterial(mat);

            return mat;
        }
    }
}
