using System.IO;
using UnityEngine;

namespace SeoulDrive
{
    // Shared by all instances. Each distance mesh uses the same rest frame
    // and the same compact bone order as the editable StreetLife.blend.
    internal sealed class Clothing
    {
        internal const int Styles = 12;
        internal const int Joints = 16;
        internal readonly Vector3[] anchors = new Vector3[Joints];
        internal readonly Mesh near;
        internal readonly Mesh far;
        internal readonly Material textile;
        internal readonly int style;

        internal static Clothing[] Load(Surfaces surfaces)
        {
            var source = Resources.Load<TextAsset>("Models/People");
            var atlas = Resources.Load<Texture2D>("Models/StreetLife");
            var cloth = surfaces.WithMap(atlas, cutout: true, smooth: .16f);
            var models = new Clothing[Styles];

            using (var stream = new MemoryStream(source.bytes, false))
            using (var input = new BinaryReader(stream))
            {
                if (input.ReadInt32() != 0x31504653 || input.ReadInt32() != Styles ||
                    input.ReadInt32() != Joints || input.ReadInt32() != 2)
                {
                    throw new InvalidDataException("SFP1 commuter library required.");
                }

                for (int style = 0; style < models.Length; style++)
                {
                    models[style] = new Clothing(style, cloth, input);
                }

                if (stream.Position != stream.Length)
                {
                    throw new InvalidDataException("Unexpected data after last commuter.");
                }
            }

            Resources.UnloadAsset(source);

            return models;
        }

        Clothing(int style, Material textile, BinaryReader input)
        {
            this.style = style;
            this.textile = textile;
            var bind = new Matrix4x4[Joints];

            for (int i = 0; i < Joints; i++)
            {
                anchors[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                bind[i] = Matrix4x4.Translate(-anchors[i]);
            }

            near = ReadMesh(input, bind, $"승객 {style + 1}");
            far = ReadMesh(input, bind, $"승객 {style + 1} 원경");
        }

        static Vector3 ReadVector(BinaryReader input, float unit)
        {
            return new Vector3(
                input.ReadInt16() / unit,
                input.ReadInt16() / unit,
                input.ReadInt16() / unit
            );
        }

        static Mesh ReadMesh(BinaryReader input, Matrix4x4[] bind, string name)
        {
            int count = input.ReadInt32();
            int triangles = input.ReadInt32();

            if (count <= 0 || count >= 65536 || triangles <= 0 || triangles > 25000)
            {
                throw new InvalidDataException("Invalid wardrobe mesh size.");
            }

            var points = new Vector3[count];
            var normals = new Vector3[count];
            var uv = new Vector2[count];
            var skin = new BoneWeight[count];
            var index = new int[triangles * 3];

            for (int i = 0; i < count; i++)
            {
                points[i] = ReadVector(input, 12000);
                normals[i] = ReadVector(input, 32767);
                uv[i] = new Vector2(input.ReadUInt16() / 65535f, input.ReadUInt16() / 65535f);
                skin[i] = new BoneWeight
                {
                    boneIndex0 = input.ReadByte(),
                    boneIndex1 = input.ReadByte(),
                    boneIndex2 = input.ReadByte(),
                    boneIndex3 = input.ReadByte(),
                    weight0 = input.ReadByte() / 255f,
                    weight1 = input.ReadByte() / 255f,
                    weight2 = input.ReadByte() / 255f,
                    weight3 = input.ReadByte() / 255f,
                };
            }

            for (int i = 0; i < index.Length; i++)
            {
                index[i] = input.ReadUInt16();
            }

            var mesh = new Mesh
            {
                name = name,
                vertices = points,
                normals = normals,
                uv = uv,
                bindposes = bind,
                boneWeights = skin,
                triangles = index,
            };

            mesh.RecalculateTangents();
            mesh.UploadMeshData(true);

            return mesh;
        }
    }
}
