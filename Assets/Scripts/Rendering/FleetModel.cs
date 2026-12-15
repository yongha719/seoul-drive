using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace SeoulDrive
{
    // Tools/fleet.py bakes Blender split normals, pivots and two levels of detail.
    // Colors, signs and plates vary without copying any vehicle mesh.
    internal sealed class FleetModel
    {
        readonly Dictionary<string, ComponentMesh[]> groups = new Dictionary<string, ComponentMesh[]>();
        readonly Material[] finishes = new Material[7];
        readonly Material[] unlit;

        sealed class ComponentMesh
        {
            public Mesh mesh;
            public Vector3 pivot;
            public int[] finishes;
            public bool wheel;
            public bool shadow;
        }

        public FleetModel(Surfaces surfaces)
        {
            var asset = Resources.Load<TextAsset>("Models/Fleet");

            using (var stream = new MemoryStream(asset.bytes, false))
            using (var reader = new BinaryReader(stream))
            {
                string version = new string(reader.ReadChars(4));

                if (version != "SFV3")
                {
                    throw new InvalidDataException($"알 수 없는 차량 파일 버전 {version}");
                }

                int count = reader.ReadInt32();
                finishes[1] = Trim(reader, count);
                finishes[2] = surfaces.Glow(0xe5f3ff, 1.68f);
                finishes[3] = surfaces.Glow(0xee0d13, 2.8f);
                finishes[4] = surfaces.Glow(0xff1107, 6.7f);
                finishes[5] = surfaces.Glow(0xff9e08, 4.4f);
                finishes[6] = surfaces.Glow(0xe7f4ee, 1.2f);

                int groupCount = reader.ReadInt32();

                for (int i = 0; i < groupCount; i++)
                {
                    string name = reader.ReadString();
                    var parts = new ComponentMesh[reader.ReadInt32()];

                    for (int j = 0; j < parts.Length; j++)
                    {
                        parts[j] = ReadMesh(reader, count);
                    }

                    groups.Add(name, parts);
                }

                if (stream.Position != stream.Length)
                {
                    throw new InvalidDataException("차량 데이터 길이가 일치하지 않습니다.");
                }
            }

            unlit = (Material[])finishes.Clone();
            unlit[2] = surfaces.Lit(0xabb5bc, .79f, .33f);
            unlit[3] = surfaces.Lit(0x710d15, .72f, .22f);

            Resources.UnloadAsset(asset);
        }

        static Texture2D Swatches(string name, Color[] colors, bool linear)
        {
            var texture = new Texture2D(colors.Length, 1, TextureFormat.RGBA32, false, linear)
            {
                name = name,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };

            texture.SetPixels(colors);
            texture.Apply(false, true);

            return texture;
        }

        static Material Trim(BinaryReader reader, int count)
        {
            var colors = new Color[count];
            var masks = new Color[count];

            for (int i = 0; i < count; i++)
            {
                reader.ReadString();
                colors[i] = Surfaces.H(reader.ReadInt32());
                float smoothness = reader.ReadSingle();
                float metal = reader.ReadSingle();

                // HDRP mask channels are metallic, occlusion, detail, smoothness.
                masks[i] = new Color(metal, 1, 0, smoothness);
            }

            var material = new Material(Resources.Load<Material>("Window"))
            {
                name = "차량 내외장재",
            };

            material.SetColor("_BaseColor", Color.white);
            material.SetTexture("_BaseColorMap", Swatches("내외장 색상", colors, false));
            material.SetTexture("_MaskMap", Swatches("내외장 표면", masks, true));
            material.SetFloat("_SmoothnessRemapMin", 0);
            material.SetFloat("_SmoothnessRemapMax", 1);
            material.SetFloat("_MetallicRemapMin", 0);
            material.SetFloat("_MetallicRemapMax", 1);
            HDMaterial.ValidateMaterial(material);

            return material;
        }

        static Vector3 Vector(BinaryReader reader)
        {
            return new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }

        static ComponentMesh ReadMesh(BinaryReader reader, int paletteWidth)
        {
            string name = reader.ReadString();
            var pivot = Vector(reader);
            int count = reader.ReadInt32();
            var positions = new Vector3[count];
            var normals = new Vector3[count];
            var uv = new Vector2[count];

            for (int i = 0; i < count; i++)
            {
                positions[i] = Vector(reader);
                normals[i] = Vector(reader);
                uv[i] = new Vector2((reader.ReadByte() + .5f) / paletteWidth, .5f);
            }

            bool wheel = name == "RimL" || name == "RimR";
            var slots = new int[reader.ReadInt32()];
            var mesh = new Mesh
            {
                name = wheel ? "Rim" : name,
                vertices = positions,
                normals = normals,
                uv = uv,
                subMeshCount = slots.Length,
            };

            for (int i = 0; i < slots.Length; i++)
            {
                slots[i] = reader.ReadByte();
                var indices = new ushort[reader.ReadInt32()];

                for (int j = 0; j < indices.Length; j++)
                {
                    indices[j] = reader.ReadUInt16();
                }

                mesh.SetIndices(indices, MeshTopology.Triangles, i, false);
            }

            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);

            return new ComponentMesh
            {
                pivot = pivot,
                mesh = mesh,
                finishes = slots,
                wheel = wheel,
                shadow = name != "Stop" && name != "Left" && name != "Right",
            };
        }

        public void Assemble(
            Transform root,
            BodyKind kind,
            int model,
            Material paint,
            bool detail,
            bool lampsOff)
        {
            string shape = FleetStyle.Shape(kind, model);
            string group = detail ? shape : shape + "Far";

            Material[] palette = lampsOff ? unlit : finishes;

            palette[0] = paint;
            Attach(root, groups[group], palette);

            if (kind == BodyKind.Taxi)
            {
                Attach(root, groups["Taxi"], palette);
            }
        }

        static void Attach(Transform root, ComponentMesh[] parts, Material[] palette)
        {
            foreach (var part in parts)
            {
                var materials = new Material[part.finishes.Length];

                for (int i = 0; i < materials.Length; i++)
                {
                    materials[i] = palette[part.finishes[i]];
                }

                var display = Geometry.Display(part.mesh, materials, root, 0, part.shadow);
                display.transform.localPosition = part.pivot;

                if (!part.wheel)
                {
                    continue;
                }

                var rear = Geometry.Display(part.mesh, materials, root, 0, true);
                var axle = part.pivot;

                axle.z = -axle.z;
                rear.transform.localPosition = axle;
            }
        }
    }
}
