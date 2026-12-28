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
            Mesh mesh = ToUnityMesh(data, "DW_Proc_" + key, IsDecorativePbrKey(key));
            if (mesh != null) cache[key] = mesh;
            return mesh;
        }

        // Keep the new shading stream confined to known decorative map meshes.
        // Other callers and future cache keys retain the previous conversion.
        private static bool IsDecorativePbrKey(string key)
        {
            return key == "MapStreetLampPole" || key == "MapStreetLampGlow"
                || key == "MapTreeTrunk" || key == "MapTreeCanopy"
                || key == "MapBushPrimary" || key == "MapBushAccent";
        }

        public static Mesh ToUnityMesh(ProceduralMeshData m, string name)
        {
            return ToUnityMesh(m, name, false);
        }

        private static Mesh ToUnityMesh(ProceduralMeshData m, string name, bool addTangents)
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
            if (addTangents)
                mesh.SetTangents(BuildDecorativeTangents(verts, norms, uvs, m.Indices));
            mesh.RecalculateBounds();
            return mesh;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool HasDirection(Vector3 value)
        {
            float sqrLength = value.sqrMagnitude;
            return IsFinite(sqrLength) && sqrLength > 1e-12f;
        }

        private static Vector3 NormalizeOr(Vector3 value, Vector3 fallback)
        {
            return HasDirection(value) ? value / Mathf.Sqrt(value.sqrMagnitude) : fallback;
        }

        // Once per cached mesh: accumulate tangent/bitangent directions from usable
        // UV triangles, orthogonalize against the supplied normal, preserve handedness.
        // Degenerate charts get a finite perpendicular basis without changing mesh data.
        private static List<Vector4> BuildDecorativeTangents(
            Vector3[] vertices, Vector3[] normals, Vector2[] uv, int[] indices)
        {
            int count = vertices.Length;
            var tan = new Vector3[count];
            var bitan = new Vector3[count];
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                if ((uint)a >= (uint)count || (uint)b >= (uint)count || (uint)c >= (uint)count) continue;

                Vector3 e1 = vertices[b] - vertices[a], e2 = vertices[c] - vertices[a];
                if (!HasDirection(Vector3.Cross(e1, e2))) continue;
                Vector2 d1 = uv[b] - uv[a], d2 = uv[c] - uv[a];
                float determinant = d1.x * d2.y - d1.y * d2.x;
                if (!IsFinite(determinant) || Mathf.Abs(determinant) <= 1e-10f) continue;

                float inverse = 1f / determinant;
                Vector3 t = (e1 * d2.y - e2 * d1.y) * inverse;
                Vector3 bt = (e2 * d1.x - e1 * d2.x) * inverse;
                if (!HasDirection(t) || !HasDirection(bt)) continue;

                t = NormalizeOr(t, Vector3.zero);
                bt = NormalizeOr(bt, Vector3.zero);
                tan[a] += t; tan[b] += t; tan[c] += t;
                bitan[a] += bt; bitan[b] += bt; bitan[c] += bt;
            }

            var tangents = new List<Vector4>(count);
            for (int i = 0; i < count; i++)
            {
                Vector3 n = NormalizeOr(normals[i], Vector3.up);
                Vector3 axis = Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right;
                Vector3 fallback = NormalizeOr(Vector3.Cross(axis, n), Vector3.forward);
                Vector3 t = NormalizeOr(tan[i] - n * Vector3.Dot(n, tan[i]), fallback);
                float orientation = Vector3.Dot(Vector3.Cross(n, t), bitan[i]);
                float w = IsFinite(orientation) && orientation < 0f ? -1f : 1f;
                tangents.Add(new Vector4(t.x, t.y, t.z, w));
            }
            return tangents;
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
