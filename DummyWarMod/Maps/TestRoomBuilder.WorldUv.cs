using System.Collections.Generic;
using UnityEngine;

namespace DummyWarMod.Maps
{
    /// <summary>
    /// Box meshes with texture coordinates in metres, so bricks, planks and tiles keep their real size
    /// on every wall instead of stretching with it. Equal boxes share one mesh.
    /// </summary>
    public sealed partial class TestRoomBuilder
    {
        private readonly Dictionary<(int x, int y, int z, int u, int v), Mesh> worldUvMeshes =
            new Dictionary<(int x, int y, int z, int u, int v), Mesh>(128);

        private float TextureMetres(Material mat)
        {
            if (mat == matBrick || mat == matSandbag) return 1.3f;
            if (mat == matWoodPlank || mat == matWood || mat == matCrate || mat == matDarkWood) return 1.2f;
            if (mat == matTileFloor) return 1.2f;
            if (mat == matDangerStripe) return 0.8f;
            if (mat == matContainer || mat == matContainerRed || mat == matContainerBlue) return 1.6f;
            if (mat == matAsphalt || mat == matGrass) return 3.0f;
            return 2.4f;
        }

        private void ApplyWorldUv(GameObject go, Vector3 size, Material mat)
        {
            if (mat == null || mat.mainTexture == null) return;
            MeshFilter mf = go.GetComponent<MeshFilter>();
            if (mf == null) return;

            Vector2 tiling = mat.mainTextureScale;
            float metres = TextureMetres(mat);
            float ku = 1f / (metres * Mathf.Max(0.01f, Mathf.Abs(tiling.x)));
            float kv = 1f / (metres * Mathf.Max(0.01f, Mathf.Abs(tiling.y)));
            var key = (Mathf.RoundToInt(size.x * 100f), Mathf.RoundToInt(size.y * 100f), Mathf.RoundToInt(size.z * 100f),
                Mathf.RoundToInt(ku * 1000f), Mathf.RoundToInt(kv * 1000f));
            if (!worldUvMeshes.TryGetValue(key, out Mesh mesh) || mesh == null)
            {
                mesh = BuildWorldUvCube(size, ku, kv);
                worldUvMeshes[key] = mesh;
            }
            mf.sharedMesh = mesh;
        }

        private static Mesh BuildWorldUvCube(Vector3 size, float ku, float kv)
        {
            var verts = new Vector3[24];
            var normals = new Vector3[24];
            var tangents = new Vector4[24];
            var uvs = new Vector2[24];
            var tris = new int[36];
            for (int f = 0; f < 6; f++)
            {
                int axis = f / 2;
                float sign = (f & 1) == 0 ? 1f : -1f;
                Vector3 n = axis == 0 ? new Vector3(sign, 0f, 0f) : (axis == 1 ? new Vector3(0f, sign, 0f) : new Vector3(0f, 0f, sign));
                // Up is vertical on walls and Z on floors, so brick courses always run level
                Vector3 up = axis == 1 ? new Vector3(0f, 0f, 1f) : new Vector3(0f, 1f, 0f);
                Vector3 right = Vector3.Cross(up, n);
                float w = Mathf.Abs(right.x) * size.x + Mathf.Abs(right.y) * size.y + Mathf.Abs(right.z) * size.z;
                float h = up.y > 0.5f ? size.y : size.z;
                bool flip = Vector3.Dot(Vector3.Cross(up, right), n) < 0f;
                Vector4 tang = new Vector4(right.x, right.y, right.z, flip ? 1f : -1f);
                for (int k = 0; k < 4; k++)
                {
                    float r = k == 1 || k == 2 ? 0.5f : -0.5f;
                    float u = k >= 2 ? 0.5f : -0.5f;
                    verts[f * 4 + k] = n * 0.5f + right * r + up * u;
                    normals[f * 4 + k] = n;
                    tangents[f * 4 + k] = tang;
                    uvs[f * 4 + k] = new Vector2((r + 0.5f) * w * ku, (u + 0.5f) * h * kv);
                }
                int t = f * 6, b = f * 4;
                tris[t] = b;
                tris[t + 1] = flip ? b + 1 : b + 2;
                tris[t + 2] = flip ? b + 2 : b + 1;
                tris[t + 3] = b;
                tris[t + 4] = flip ? b + 2 : b + 3;
                tris[t + 5] = flip ? b + 3 : b + 2;
            }
            var mesh = new Mesh { name = "DW_WorldUvBox", hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.SetTangents(new List<Vector4>(tangents));
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private void DestroyWorldUvMeshes()
        {
            foreach (Mesh m in worldUvMeshes.Values)
                if (m != null) Destroy(m);
            worldUvMeshes.Clear();
        }
    }
}
