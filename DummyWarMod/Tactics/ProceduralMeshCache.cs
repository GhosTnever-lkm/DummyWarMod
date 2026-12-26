using System;
using System.Collections.Generic;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Lazy cache turning pure-C# ProceduralMeshData from WorldModelBuilder into shared Unity Mesh instances.
    /// Every mesh is created once, marked HideAndDontSave, and reused across all soldiers/props/vehicles
    /// so GPU instancing batches draw calls with zero per-spawn mesh allocations.
    /// </summary>
    public static class ProceduralMeshCache
    {
        private static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>(96, StringComparer.Ordinal);

        public static Mesh GetOrBuild(string key, Func<ProceduralMeshData> factory)
        {
            if (string.IsNullOrEmpty(key) || factory == null) return null;
            if (cache.TryGetValue(key, out Mesh existing) && existing != null) return existing;
            ProceduralMeshData data = factory();
            Mesh mesh = ToUnityMesh(data, "DW_Proc_" + key);
            if (mesh != null) cache[key] = mesh;
            return mesh;
        }

        public static Mesh ToUnityMesh(ProceduralMeshData m, string name)
        {
            if (m == null || m.TriangleCount == 0 || m.VertexCount == 0) return null;
            int vc = m.VertexCount;
            var verts = new Vector3[vc];
            var norms = new Vector3[vc];
            var uvs = new Vector2[vc];
            float[] p = m.Positions, nr = m.Normals, u = m.Uvs;
            for (int i = 0, a = 0, b = 0; i < vc; i++, a += 3, b += 2)
            {
                verts[i] = new Vector3(p[a], p[a + 1], p[a + 2]);
                norms[i] = new Vector3(nr[a], nr[a + 1], nr[a + 2]);
                uvs[i] = new Vector2(u[b], u[b + 1]);
            }
            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = m.Indices;
            mesh.RecalculateBounds();
            return mesh;
        }

        public static GameObject AddMeshObject(
            Transform parent,
            string name,
            Mesh mesh,
            Material material,
            Vector3 localPos = default,
            Vector3 localEuler = default,
            Vector3? localScale = null,
            UnityEngine.Rendering.ShadowCastingMode shadows = UnityEngine.Rendering.ShadowCastingMode.On,
            bool receiveShadows = true)
        {
            if (parent == null || mesh == null) return null;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            if (localEuler.sqrMagnitude > 1e-6f) go.transform.localRotation = Quaternion.Euler(localEuler);
            if (localScale.HasValue) go.transform.localScale = localScale.Value;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            if (material != null) mr.sharedMaterial = material;
            mr.shadowCastingMode = shadows;
            mr.receiveShadows = receiveShadows;
            return go;
        }

        public static void ClearCaches()
        {
            foreach (var kv in cache)
            {
                if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
            }
            cache.Clear();
        }
    }
}
