using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace SeoulDrive
{
    public sealed class Surfaces
    {
        readonly Dictionary<string, Material> materialCache = new Dictionary<string, Material>();

        public readonly Font regular = Resources.Load<Font>("Type/Pretendard-Regular");
        public readonly Font bold = Resources.Load<Font>("Type/Pretendard-Bold");
        public readonly Material asphalt, patch, paving, kerb, lawn, plaster, white, yellow, blue;
        public readonly Material gravel, stone;
        internal readonly NightMaterials Night = new NightMaterials();
        internal readonly Material lantern;
        internal readonly Material signFace;
        internal readonly Material guideSign, streetName, limitRing, reflectiveWhite;
        internal readonly Material detailedRoad;
        internal readonly Material slatePavers, redPavers;
        public readonly Material post, charcoal, aluminium, rubber, leaf, bark, glass, concrete;

        public Surfaces()
        {
            asphalt = Texture("Road", H(0x737982), .24f, "RoadNormal", .34f);
            detailedRoad = new Material(asphalt) { name = "Worn surface" };

            ConfigureRoadDetail(detailedRoad, Texture2D.grayTexture);
            patch = new Material(asphalt) { name = "Repaired" };

            patch.SetColor("_BaseColor", H(0x64666b));
            patch.SetFloat("_Smoothness", .29f);
            Register(patch);
            paving = Texture("Paving", H(0xbec2c6), .19f, "PavingNormal", .5f);
            slatePavers = new Material(paving) { name = "SlatePavers" };
            redPavers = new Material(paving) { name = "RedPavers" };

            slatePavers.SetColor("_BaseColor", H(0x687079));
            redPavers.SetColor("_BaseColor", H(0xa56558));
            Register(slatePavers);
            Register(redPavers);

            concrete = Texture("Concrete", H(0xb6b7b8), .28f);
            bark = Texture("Bark", H(0x958883), .12f);

            kerb = Lit(0xb5b2a9, .2f);
            lawn = Texture("Grass", H(0xb8d7a6), .13f, "GrassNormal", .33f);
            gravel = Texture("Gravel", H(0xbbbfc4), .21f);
            stone = Texture("Fieldstone", H(0xa4adbb), .18f, "FieldstoneNormal", .61f);
            plaster = Lit(0xd9d5cb);
            white = Lit(0xe7e4da, .32f);
            yellow = Lit(0xe6a326, .3f);
            blue = Lit(0x408bd4, .24f);
            post = Lit(0x858789, .44f, .5f);
            charcoal = Lit(0x252833, .4f, .24f);
            aluminium = Lit(0xb1b4b9, .65f, .68f);
            rubber = Lit(0x1e2023, .24f);
            glass = Lit(0x375a69, .83f, .67f);

            leaf = new Material(Resources.Load<Material>("Foliage")) { name = "Leaf" };
            leaf.SetTexture("_BaseColorMap", Resources.Load<Texture2D>("Surface/Crowns"));
            leaf.SetColor("_BaseColor", Color.white);
            leaf.SetFloat("_Smoothness", .13f);
            leaf.SetFloat("_AlphaCutoff", .49f);
            leaf.SetFloat("_DoubleSidedNormalMode", 2);
            HDMaterial.ValidateMaterial(leaf);
            Register(leaf);

            lantern = Panel(0xfff9eb, 210, 1);
            signFace = Panel(0xe9e1cf, 12, .25f);

            // Approximate the brighter sheeting on highway signs at night.
            guideSign = Panel(0x006649, 14, 1);
            streetName = Panel(0x10528d, 14, 1);
            limitRing = Panel(0xbf2521, 19, 1);
            reflectiveWhite = Panel(0xe7e4da, 19, 1);
        }

        internal static void ConfigureRoadDetail(Material mat, Texture2D detail)
        {
            mat.SetTexture("_DetailMap", detail);
            mat.SetFloat("_LinkDetailsWithBase", 0);
            mat.SetFloat("_UVDetail", 0);
            mat.SetVector("_UVDetailsMappingMask", new Vector4(1, 0, 0, 0));
            mat.SetFloat("_DetailNormalScale", 0);
            mat.SetFloat("_DetailAlbedoScale", .86f);
            mat.SetFloat("_DetailSmoothnessScale", .29f);
            HDMaterial.ValidateMaterial(mat);

            if (!mat.IsKeywordEnabled("_DETAIL_MAP"))
            {
                throw new InvalidOperationException("노면 셰이더 설정을 확인해 주세요.");
            }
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
            string key = FormattableString.Invariant($"{hex:x6}:{smooth:F3}:{metal:F3}");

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

        internal Material Panel(int hex, float intensity = 24, float early = .19f)
        {
            string key = FormattableString.Invariant($"board-{hex:x6}-{intensity:F2}-{early:F2}");

            if (materialCache.TryGetValue(key, out var existing))
            {
                return existing;
            }

            var material = new Material(Lit(hex)) { name = key };

            Night.Register(material, H(hex).linear, intensity, early);
            Register(material);

            return material;
        }

        internal void Register(Material material)
        {
            materialCache.Add(material.name, material);
        }

        internal Material FromKey(string key, Lettering labels)
        {
            if (materialCache.TryGetValue(key, out var known))
            {
                return known;
            }

            var parts = key.Split(':');
            var culture = CultureInfo.InvariantCulture;

            if (parts.Length != 3)
            {
                throw new InvalidDataException($"알 수 없는 지도 재질 {key}");
            }

            if (parts[0] == "ink")
            {
                return labels.Ink(Convert.ToInt32(parts[1], 16), parts[2] == "1");
            }

            if (parts[0] == "light")
            {
                return Glow(Convert.ToInt32(parts[1], 16), float.Parse(parts[2], culture));
            }

            return Lit(
                Convert.ToInt32(parts[0], 16),
                float.Parse(parts[1], culture),
                float.Parse(parts[2], culture)
            );
        }

        public Material DarkGlass(int hex)
        {
            return Lit(hex, .88f, .77f);
        }

        public Material Glow(int hex, float intensity = 1)
        {
            string key = FormattableString.Invariant($"light:{hex:x6}:{intensity:F3}");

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
            Register(mat);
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
