﻿using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Chisel.Core;

namespace Chisel.Editors
{
    // Lines drawn as quads that the line shaders turn to face the camera. Every line drawn adds four corners to one native
    // list, in the order drawn; End cuts that list into meshes of at most MaxVertexCount corners
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class LineMeshManager
    {
        // a multiple of four, so every mesh holds whole lines, with indices that fit 16 bits
        internal const int MaxVertexCount  = 65000 - 4;
        const int kMinimumCapacity          = 256;

        const MeshUpdateFlags kUpdateFlags = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers |
                                             MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontResetBoneBounds;

        // as LineVertex lays them out
        static readonly VertexAttributeDescriptor[] s_Layout =
        {
            new(VertexAttribute.Position,  VertexAttributeFormat.Float32, 3),
            new(VertexAttribute.Color,     VertexAttributeFormat.UNorm8,  4),
            new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 3),
            new(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4),
        };

        sealed class LineMesh
        {
            internal Mesh mesh;
            internal int  capacity;     // the corners its buffers hold
            internal int  vertexCount;

            // Puts count corners of vertices, from start on, in the mesh; its buffers only grow
            public void Commit(NativeArray<LineVertex> vertices, int start, int count)
            {
                if (!mesh)
                {
                    mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                    mesh.MarkDynamic();
                    capacity = 0;
                }
                if (count > capacity)
                {
                    capacity = math.min(MaxVertexCount, math.max(kMinimumCapacity, math.ceilpow2(count)));
                    var indexCount = capacity / 4 * 6;
                    mesh.SetVertexBufferParams(capacity, s_Layout);
                    mesh.SetIndexBufferParams(indexCount, IndexFormat.UInt16);
                    var indices = new NativeArray<ushort>(indexCount, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                    for (int i = 0, j = 0; j < indexCount; i += 4, j += 6)
                    {
                        indices[j + 0] = (ushort)(i + 0); indices[j + 1] = (ushort)(i + 1); indices[j + 2] = (ushort)(i + 2);
                        indices[j + 3] = (ushort)(i + 0); indices[j + 4] = (ushort)(i + 2); indices[j + 5] = (ushort)(i + 3);
                    }
                    mesh.SetIndexBufferData(indices, 0, 0, indexCount, kUpdateFlags);
                    indices.Dispose();
                    mesh.subMeshCount = 1;
                }

                var bounds = LineQuads.BoundsOf(vertices, start, count);
                mesh.SetVertexBufferData(vertices, start, 0, count, 0, kUpdateFlags);
                mesh.SetSubMesh(0, new SubMeshDescriptor(0, count / 4 * 6) { bounds = bounds, vertexCount = count }, kUpdateFlags);
                mesh.bounds = bounds;
                vertexCount = count;
            }

            internal void Destroy()
            {
                if (mesh) UnityEngine.Object.DestroyImmediate(mesh);
                mesh = null;
                capacity = 0;
                vertexCount = 0;
            }
        }

        readonly List<LineMesh> lineMeshes = new();
        int usedMeshCount = 0;
        NativeList<LineVertex> vertices;
        static float s_PixelsPerPoint = 1.0f;

        internal static float PixelsPerPoint { get { return s_PixelsPerPoint; } }

        public LineMeshManager()
        {
            s_PixelsPerPoint = UnityEditor.EditorGUIUtility.pixelsPerPoint;
        }

        // the corners of the lines drawn since Begin, made when first drawn into
        internal NativeList<LineVertex> Vertices
        {
            get
            {
                if (!vertices.IsCreated)
                    vertices = new NativeList<LineVertex>(Allocator.Persistent);
                return vertices;
            }
        }

        internal bool HasVertices { get { return vertices.IsCreated; } }

        // the meshes Render draws, as End made them
        internal int MeshCount { get { return usedMeshCount; } }
        internal Mesh GetMesh(int index) { return lineMeshes[index].mesh; }

        public void Begin()
        {
            Clear();
        }

        public void End()
        {
            usedMeshCount = 0;
            if (!vertices.IsCreated)
                return;
            var all = vertices.AsArray();
            for (int start = 0; start < all.Length; start += MaxVertexCount)
            {
                if (usedMeshCount == lineMeshes.Count)
                    lineMeshes.Add(new LineMesh());
                lineMeshes[usedMeshCount].Commit(all, start, math.min(MaxVertexCount, all.Length - start));
                usedMeshCount++;
            }
        }

        public void Render(Camera camera, Material lineMaterial)
        {
            if (Event.current.type != EventType.Repaint)
                return;

            if (usedMeshCount == 0 || !lineMaterial)
                return;

            SceneHandleMaterialManager.InitGenericLineMaterial(lineMaterial);
            if (lineMaterial.SetPass(0))
            {
                for (int i = 0; i < usedMeshCount; i++)
                {
                    var mesh = lineMeshes[i].mesh;
                    if (lineMeshes[i].vertexCount == 0 || !mesh)
                        continue;

                    Graphics.DrawMeshNow(mesh, Matrix4x4.identity, 0);
                }
            }
        }

        static bool IsFinite(Vector3 A, Vector3 B)
        {
            return !(float.IsInfinity(A.x) || float.IsInfinity(A.y) || float.IsInfinity(A.z) ||
                     float.IsInfinity(B.x) || float.IsInfinity(B.y) || float.IsInfinity(B.z) ||
                     float.IsNaN(A.x) || float.IsNaN(A.y) || float.IsNaN(A.z) ||
                     float.IsNaN(B.x) || float.IsNaN(B.y) || float.IsNaN(B.z));
        }

        // a line from A to B, left out when an end isn't finite; the dash offsets are those at A and at B
        internal void AddLine(Vector3 A, Vector3 B, float thickness, float dashSize, Color32 color, float dashOffsetA = 0, float dashOffsetB = 0)
        {
            if (!IsFinite(A, B))
                return;
            thickness *= s_PixelsPerPoint;
            var output = Vertices;
            output.Add(new LineVertex { position = B, color = color, other = A, side = new float4(-thickness, dashSize, dashOffsetB, 0) });
            output.Add(new LineVertex { position = B, color = color, other = A, side = new float4( thickness, dashSize, dashOffsetB, 0) });
            output.Add(new LineVertex { position = A, color = color, other = B, side = new float4(-thickness, dashSize, dashOffsetA, 0) });
            output.Add(new LineVertex { position = A, color = color, other = B, side = new float4( thickness, dashSize, dashOffsetA, 0) });
        }

        // a line of a line loop, its dashes going on from dashOffset; the offset the next line goes on from
        float AddLine(Vector3 A, Vector3 B, float thickness, float dashSize, Color32 color, float dashOffset)
        {
            if (!IsFinite(A, B))
                return dashOffset;
            var dashOffset2 = dashOffset + (B - A).magnitude;
            AddLine(A, B, thickness, dashSize, color, dashOffset, dashOffset2);
            return dashOffset2;
        }

        public void DrawLine(Vector3 A, Vector3 B, Color32 color, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            AddLine(A, B, thickness, dashSize, color);
        }

        public void DrawLine(Matrix4x4 matrix, Vector3 A, Vector3 B, Color32 color, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            AddLine(matrix.MultiplyPoint(A), matrix.MultiplyPoint(B), thickness, dashSize, color);
        }

        public void DrawLines(Matrix4x4 matrix, Vector3[] vertices, int[] indices, Color32 color, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            for (int i = 0; i < indices.Length; i += 2)
                AddLine(matrix.MultiplyPoint(vertices[indices[i + 0]]), matrix.MultiplyPoint(vertices[indices[i + 1]]), thickness, dashSize, color);
        }

        public void DrawLines(Matrix4x4 matrix, float3[] vertices, int[] indices, Color32 color, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            LineQuads.Add(Vertices, matrix, vertices, indices, thickness * s_PixelsPerPoint, dashSize, color);
        }

        // a line with an index outside vertices is left out
        public void DrawLines(Vector3[] vertices, int[] indices, Color32 color, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            for (int i = 0; i < indices.Length; i += 2)
            {
                var index0 = indices[i + 0];
                var index1 = indices[i + 1];
                if (index0 < 0 || index0 >= vertices.Length ||
                    index1 < 0 || index1 >= vertices.Length)
                    continue;
                AddLine(vertices[index0], vertices[index1], thickness, dashSize, color);
            }
        }

        // a color per line; a line with an index outside vertices is left out
        public void DrawLines(Vector3[] vertices, int[] indices, Color32[] colors, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            for (int i = 0, c = 0; i < indices.Length; i += 2, c++)
            {
                var index0 = indices[i + 0];
                var index1 = indices[i + 1];
                if (index0 < 0 || index0 >= vertices.Length ||
                    index1 < 0 || index1 >= vertices.Length)
                    continue;
                AddLine(vertices[index0], vertices[index1], thickness, dashSize, colors[c]);
            }
        }

        public void DrawLineLoop(Matrix4x4 matrix, Vector3[] vertices, int startIndex, int length, Color32 color, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            var last = startIndex + length;
            float dashOffset = 0;
            for (int j = last - 1, i = startIndex; i < last; j = i, i++)
                dashOffset = AddLine(matrix.MultiplyPoint(vertices[j]), matrix.MultiplyPoint(vertices[i]), thickness, dashSize, color, dashOffset);
        }

        public void DrawLineLoop(Matrix4x4 matrix, List<Vector3> vertices, int startIndex, int length, Color32 color, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            var last = startIndex + length;
            float dashOffset = 0;
            for (int j = last - 1, i = startIndex; i < last; j = i, i++)
                dashOffset = AddLine(matrix.MultiplyPoint(vertices[j]), matrix.MultiplyPoint(vertices[i]), thickness, dashSize, color, dashOffset);
        }

        public void DrawLineLoop(Matrix4x4 matrix, float3[] vertices, int startIndex, int length, Color32 color, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            var last = startIndex + length;
            float dashOffset = 0;
            for (int j = last - 1, i = startIndex; i < last; j = i, i++)
                dashOffset = AddLine(matrix.MultiplyPoint(vertices[j]), matrix.MultiplyPoint(vertices[i]), thickness, dashSize, color, dashOffset);
        }

        public void DrawContinuousLines(Matrix4x4 matrix, Vector3[] vertices, int startIndex, int length, Color32 color, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            var last = startIndex + length - 1;
            for (int i = startIndex; i < last; i++)
                AddLine(matrix.MultiplyPoint(vertices[i + 0]), matrix.MultiplyPoint(vertices[i + 1]), thickness, dashSize, color);
        }

        public void DrawContinuousLines(Matrix4x4 matrix, float3[] vertices, int startIndex, int length, Color32 color, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            var last = startIndex + length - 1;
            for (int i = startIndex; i < last; i++)
                AddLine(matrix.MultiplyPoint(vertices[i + 0]), matrix.MultiplyPoint(vertices[i + 1]), thickness, dashSize, color);
        }

        // the pairs of vertices from startIndex up to length
        public void DrawLines(Matrix4x4 matrix, Vector3[] vertices, int startIndex, int length, Color32 color, float thickness = 1.0f, float dashSize = 0.0f)
        {
            for (int i = startIndex; i < length; i += 2)
                AddLine(matrix.MultiplyPoint(vertices[i + 0]), matrix.MultiplyPoint(vertices[i + 1]), thickness, dashSize, color);
        }

        public void DrawLines(Matrix4x4 matrix, Vector3[] vertices, Color32 color, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            for (int i = 0; i < vertices.Length; i += 2)
                AddLine(matrix.MultiplyPoint(vertices[i + 0]), matrix.MultiplyPoint(vertices[i + 1]), thickness, dashSize, color);
        }

        public void DrawLines(Vector3[] vertices, Color32 color, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            for (int i = 0; i < vertices.Length; i += 2)
                AddLine(vertices[i + 0], vertices[i + 1], thickness, dashSize, color);
        }

        // a color per line; a line with an index outside vertices is left out
        public void DrawLines(Matrix4x4 matrix, Vector3[] vertices, int[] indices, Color32[] colors, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            for (int i = 0, c = 0; i < indices.Length; i += 2, c++)
            {
                var index0 = indices[i + 0];
                var index1 = indices[i + 1];
                if (index0 < 0 || index1 < 0 || index0 >= vertices.Length || index1 >= vertices.Length)
                    continue;
                AddLine(matrix.MultiplyPoint(vertices[index0]), matrix.MultiplyPoint(vertices[index1]), thickness, dashSize, colors[c]);
            }
        }

        public void DrawLines(Matrix4x4 matrix, Vector3[] vertices, Color32[] colors, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            for (int i = 0, c = 0; i < vertices.Length; i += 2, c++)
                AddLine(matrix.MultiplyPoint(vertices[i + 0]), matrix.MultiplyPoint(vertices[i + 1]), thickness, dashSize, colors[c]);
        }

        public void DrawLines(Vector3[] vertices, Color32[] colors, float thickness = 1.0f, float dashSize = 0.0f)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            for (int i = 0, c = 0; i < vertices.Length; i += 2, c++)
                AddLine(vertices[i + 0], vertices[i + 1], thickness, dashSize, colors[c]);
        }

        public void Destroy()
        {
            for (int i = 0; i < lineMeshes.Count; i++)
                lineMeshes[i].Destroy();
            lineMeshes.Clear();
            usedMeshCount = 0;
            if (vertices.IsCreated)
                vertices.Dispose();
            vertices = default;
        }

        public void Clear()
        {
            usedMeshCount = 0;
            if (vertices.IsCreated)
                vertices.Clear();
        }
    }
}
