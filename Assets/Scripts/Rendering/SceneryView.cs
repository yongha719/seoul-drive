using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SeoulDrive
{
    // Owns the render resources for exactly one page. Road tiles own their
    // BC1 detail layer and material. Tree prototypes and other materials are shared.
    internal sealed class SceneryView
    {
        static readonly VertexAttributeDescriptor[] BaseLayout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, stream: 0),
            new VertexAttributeDescriptor(VertexAttribute.Normal, stream: 1),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, dimension: 2, stream: 2),
        };

        static readonly VertexAttributeDescriptor[] RoadLayout =
        {
            BaseLayout[0], BaseLayout[1], BaseLayout[2],
            new VertexAttributeDescriptor(VertexAttribute.Tangent, dimension: 4, stream: 3),
        };

        Mesh mesh;
        Material road;
        Texture2D wear;
        GameObject instance;
        GroveDisplay.Page grove;
        LampDisplay.Head[] heads;
        StationRoute station;
        StreetEmitter[] glow;

        internal void Display(
            SceneryPage page, byte[] data, Transform root, GroveDisplay planting,
            Surfaces surfaces, Lettering lettering,
            LampDisplay lamps, List<StationRoute> stations, StreetLighting emitters)
        {
            if (page.kind == SceneryKind.Emitters)
            {
                glow = MemoryMarshal.Cast<byte, StreetEmitter>(data.AsSpan(0, page.bytes)).ToArray();
                emitters.Add(glow);

                return;
            }

            if (page.kind == SceneryKind.Station)
            {
                station = StationRoute.Read(data, page.bytes);
                stations.Add(station);

                return;
            }

            if (page.kind == SceneryKind.Lamps)
            {
                heads = lamps.Attach(MemoryMarshal.Cast<byte, LampStamp>(data.AsSpan(0, page.bytes)));

                return;
            }

            if (page.kind == SceneryKind.Trees)
            {
                grove = planting.Attach(MemoryMarshal.Cast<byte, TreeStamp>(data.AsSpan(0, page.bytes)));

                return;
            }

            var materials = new Material[page.keys.Length];

            for (int i = 0; i < materials.Length; i++)
            {
                materials[i] = surfaces.FromKey(page.keys[i], lettering);

                if (page.wear.Bytes != 0 && materials[i] == surfaces.asphalt)
                {
                    wear = page.wear.Upload(data, page.bytes);
                    road = page.wear.CreateMaterial(surfaces.detailedRoad, wear);
                    materials[i] = road;
                }
            }

            mesh = Upload(page, data);
            instance = Geometry.Display(mesh, materials, root, page.layer, page.shadows).gameObject;
        }

        static Mesh Upload(SceneryPage page, byte[] data)
        {
            var buffers = Mesh.AllocateWritableMeshData(1);
            var buffer = buffers[0];
            var format = page.tangents ? RoadLayout : BaseLayout;
            int offset = 0;

            buffer.SetVertexBufferParams(page.count, format);

            for (int i = 0; i < format.Length; i++)
            {
                var destination = buffer.GetVertexData<byte>(i);

                NativeArray<byte>.Copy(data, offset, destination, 0, destination.Length);
                offset += destination.Length;
            }

            int indexCount = (page.bytes - page.wear.Bytes - offset) / 4;

            buffer.SetIndexBufferParams(indexCount, IndexFormat.UInt32);
            NativeArray<byte>.Copy(data, offset, buffer.GetIndexData<byte>(), 0, indexCount * 4);
            buffer.subMeshCount = page.indices.Length;

            int start = 0;
            const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds;

            for (int i = 0; i < page.indices.Length; i++)
            {
                var descriptor = new SubMeshDescriptor(start, page.indices[i])
                {
                    bounds = page.bounds,
                    firstVertex = 0,
                    vertexCount = page.count,
                };

                buffer.SetSubMesh(i, descriptor, flags);
                start += page.indices[i];
            }

            var mesh = new Mesh { name = page.name };

            Mesh.ApplyAndDisposeWritableMeshData(buffers, mesh, flags);
            mesh.bounds = page.bounds;
            mesh.UploadMeshData(true);

            return mesh;
        }

        internal void Retire(GroveDisplay planting, LampDisplay lamps, List<StationRoute> stations, StreetLighting emitters)
        {
            if (glow != null)
            {
                emitters.Remove(glow);

                return;
            }

            if (station != null)
            {
                stations.Remove(station);

                return;
            }

            if (heads != null)
            {
                lamps.Retire(heads);

                return;
            }

            if (grove != null)
            {
                planting.Retire(grove);

                return;
            }

            instance.SetActive(false);
            Object.Destroy(instance);
            Object.Destroy(mesh);

            if (road != null)
            {
                Object.Destroy(road);
                Object.Destroy(wear);
            }
        }
    }
}
