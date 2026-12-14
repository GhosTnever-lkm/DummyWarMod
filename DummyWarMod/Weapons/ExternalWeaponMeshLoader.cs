using System;
using System.Collections.Generic;
using System.IO;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// Fast binary loader for pre-converted `.dwmesh` (magic "DWM1") 3D weapon & attachment meshes
    /// imported from real 3D packs (FBX/GLB) and Sculta CAD models.
    ///
    /// Binary format (little-endian):
    ///   4 bytes  : ASCII "DWM1"
    ///   uint32   : submeshCount
    ///   Per submesh:
    ///     6x float32 : r, g, b, a, metallic, gloss
    ///     uint32     : vertCount (non-indexed triangle list: vertCount % 3 == 0)
    ///     vertCount * 3 float32 : positions (x, y, z)
    ///     vertCount * 3 float32 : normals   (nx, ny, nz)
    ///     vertCount * 2 float32 : uvs       (u, v)
    /// </summary>
    public static class ExternalWeaponMeshLoader
    {
        public sealed class SubmeshAsset
        {
            public Mesh Mesh;
            public Material Material;
        }

        public static string AssetsRootDir = "";

        private static readonly Dictionary<string, SubmeshAsset[]> weaponCache = new Dictionary<string, SubmeshAsset[]>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, SubmeshAsset[]> attachmentCache = new Dictionary<string, SubmeshAsset[]>(StringComparer.OrdinalIgnoreCase);
        private static Texture2D microGrainTex;
        private static Shader cachedStandardShader;

        public static string WeaponsDir => string.IsNullOrEmpty(AssetsRootDir) ? "" : Path.Combine(AssetsRootDir, "Weapons");
        public static string AttachmentsDir => string.IsNullOrEmpty(AssetsRootDir) ? "" : Path.Combine(AssetsRootDir, "Attachments");

        private static Texture2D EnsureMicroGrainTexture()
        {
            if (microGrainTex != null) return microGrainTex;
            const int S = 128;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true)
            {
                name = "DW_ExternalWeaponGrain",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            Color32[] px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                float brush = Mathf.Sin(y * 1.15f) * 0.032f + Mathf.Sin(y * 0.37f) * 0.018f;
                for (int x = 0; x < S; x++)
                {
                    int h1 = ((x * 73856093) ^ (y * 19349663)) & 1023;
                    int h2 = (((x >> 1) * 83492791) ^ ((y >> 1) * 297121507)) & 1023;
                    float fine = (h1 / 1023f - 0.5f) * 0.11f;
                    float coarse = (h2 / 1023f - 0.5f) * 0.07f;
                    float v = 0.90f + brush + fine + coarse;
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 175, 255);
                    px[y * S + x] = new Color32(b, b, b, 255);
                }
            }
            t.SetPixels32(px);
            t.Apply(true, false);
            microGrainTex = t;
            return microGrainTex;
        }

        private static Material CreatePbrMaterial(string name, float r, float g, float b, float a, float metallic, float gloss)
        {
            if (cachedStandardShader == null)
                cachedStandardShader = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            var mat = new Material(cachedStandardShader)
            {
                name = name,
                color = new Color(Mathf.Clamp01(r), Mathf.Clamp01(g), Mathf.Clamp01(b), Mathf.Clamp01(a)),
                hideFlags = HideFlags.HideAndDontSave
            };
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", Mathf.Clamp01(metallic));
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", Mathf.Clamp01(gloss));
            Texture2D grain = EnsureMicroGrainTexture();
            if (grain != null && mat.HasProperty("_MainTex"))
            {
                mat.mainTexture = grain;
                mat.mainTextureScale = new Vector2(4f, 4f);
            }
            return mat;
        }

        /// <summary>
        /// Loads and caches a `.dwmesh` file into Unity Meshes + PBR Materials.
        /// Returns null if the file does not exist or cannot be parsed.
        /// </summary>
        public static SubmeshAsset[] LoadDwMesh(string filePath, string assetTag)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return null;

            try
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                if (bytes == null || bytes.Length < 8) return null;
                if (bytes[0] != (byte)'D' || bytes[1] != (byte)'W' || bytes[2] != (byte)'M' || bytes[3] != (byte)'1')
                {
                    Plugin.Log?.LogWarning($"[ExternalMesh] Invalid header in {filePath}");
                    return null;
                }

                using (var ms = new MemoryStream(bytes, writable: false))
                using (var br = new BinaryReader(ms))
                {
                    br.ReadBytes(4); // DWM1
                    uint subCount = br.ReadUInt32();
                    if (subCount == 0 || subCount > 64) return null;

                    var result = new List<SubmeshAsset>((int)subCount);
                    for (int s = 0; s < subCount; s++)
                    {
                        float r = br.ReadSingle();
                        float g = br.ReadSingle();
                        float b = br.ReadSingle();
                        float a = br.ReadSingle();
                        float metallic = br.ReadSingle();
                        float gloss = br.ReadSingle();
                        uint vCount = br.ReadUInt32();

                        if (vCount < 3 || vCount > 65000 || (vCount % 3) != 0)
                        {
                            Plugin.Log?.LogWarning($"[ExternalMesh] Bad vertCount={vCount} in {filePath} submesh {s}");
                            return null;
                        }

                        var verts = new Vector3[vCount];
                        for (int i = 0; i < vCount; i++)
                        {
                            float x = br.ReadSingle();
                            float y = br.ReadSingle();
                            float z = br.ReadSingle();
                            verts[i] = new Vector3(x, y, z);
                        }

                        var norms = new Vector3[vCount];
                        for (int i = 0; i < vCount; i++)
                        {
                            float nx = br.ReadSingle();
                            float ny = br.ReadSingle();
                            float nz = br.ReadSingle();
                            norms[i] = new Vector3(nx, ny, nz);
                        }

                        var uvs = new Vector2[vCount];
                        for (int i = 0; i < vCount; i++)
                        {
                            float u = br.ReadSingle();
                            float v = br.ReadSingle();
                            uvs[i] = new Vector2(u, v);
                        }

                        var tris = new int[vCount];
                        for (int i = 0; i < vCount; i++) tris[i] = i;

                        var mesh = new Mesh
                        {
                            name = $"{assetTag}_Sub{s}",
                            hideFlags = HideFlags.HideAndDontSave
                        };
                        mesh.vertices = verts;
                        mesh.normals = norms;
                        mesh.uv = uvs;
                        mesh.triangles = tris;
                        mesh.RecalculateBounds();

                        Material mat = CreatePbrMaterial($"{assetTag}_Mat{s}", r, g, b, a, metallic, gloss);
                        result.Add(new SubmeshAsset { Mesh = mesh, Material = mat });
                    }

                    return result.ToArray();
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("ExternalWeaponMeshLoader.LoadDwMesh", ex);
                return null;
            }
        }

        /// <summary>
        /// Tries to load a converted `.dwmesh` weapon model (`Assets/Weapons/weapon_&lt;id&gt;.dwmesh`)
        /// and returns `RifleKit.Piece` entries ready for `CustomWeaponMeshBuilder`.
        /// </summary>
        public static List<RifleKit.Piece> TryLoadWeaponPieces(string weaponId)
        {
            if (string.IsNullOrEmpty(weaponId) || string.IsNullOrEmpty(WeaponsDir)) return null;

            if (!weaponCache.TryGetValue(weaponId, out SubmeshAsset[] cached))
            {
                string path = Path.Combine(WeaponsDir, "weapon_" + weaponId.ToLowerInvariant() + ".dwmesh");
                cached = LoadDwMesh(path, "DW_Wpn_" + weaponId);
                weaponCache[weaponId] = cached;
                if (cached != null)
                {
                    Plugin.Log?.LogInfo($"[ExternalMesh] Loaded 3D weapon pack model 'weapon_{weaponId}.dwmesh' ({cached.Length} submeshes).");
                }
            }

            if (cached == null || cached.Length == 0) return null;

            var pieces = new List<RifleKit.Piece>(cached.Length);
            for (int i = 0; i < cached.Length; i++)
            {
                SubmeshAsset sub = cached[i];
                if (sub == null || sub.Mesh == null || sub.Material == null) continue;
                pieces.Add(new RifleKit.Piece
                {
                    Name = i == 0 ? "Receiver" : ("Part_" + i),
                    Mesh = sub.Mesh,
                    Materials = new[] { sub.Material },
                    Position = Vector3.zero
                });
            }
            return pieces.Count > 0 ? pieces : null;
        }

        public enum AttachmentMountMode
        {
            Raw = 0,
            TopRail = 1,
            MuzzleCoaxial = 2,
            UnderRail = 3
        }

        /// <summary>
        /// Tries to attach a converted `.dwmesh` attachment model (`Assets/Attachments/&lt;attKey&gt;.dwmesh`)
        /// as child renderers under `parent`, with optional physical dimension clamping and exact pivot alignment.
        /// </summary>
        public static bool TryAttachExternalAttachment(
            Transform parent,
            string attKey,
            Vector3 localPos,
            float uniformScale = 1.0f,
            AttachmentMountMode mountMode = AttachmentMountMode.Raw,
            float targetLengthM = 0f,
            float maxDiameterM = 0f,
            float maxHeightM = 0f)
        {
            if (parent == null || string.IsNullOrEmpty(attKey) || string.IsNullOrEmpty(AttachmentsDir)) return false;

            if (!attachmentCache.TryGetValue(attKey, out SubmeshAsset[] cached))
            {
                string path = Path.Combine(AttachmentsDir, attKey + ".dwmesh");
                cached = LoadDwMesh(path, "DW_Att_" + attKey);
                attachmentCache[attKey] = cached;
            }

            if (cached == null || cached.Length == 0) return false;

            // Measure combined mesh bounds in raw mesh space
            Bounds combined = new Bounds(Vector3.zero, Vector3.zero);
            bool hasBounds = false;
            for (int i = 0; i < cached.Length; i++)
            {
                SubmeshAsset sub = cached[i];
                if (sub == null || sub.Mesh == null) continue;
                if (!hasBounds)
                {
                    combined = sub.Mesh.bounds;
                    hasBounds = true;
                }
                else
                {
                    combined.Encapsulate(sub.Mesh.bounds);
                }
            }

            Vector3 scaleVec = Vector3.one * Mathf.Max(0.1f, uniformScale);
            Vector3 pivotOffset = Vector3.zero;

            if (hasBounds && mountMode != AttachmentMountMode.Raw)
            {
                float sx = Mathf.Max(1e-4f, combined.size.x);
                float sy = Mathf.Max(1e-4f, combined.size.y);
                float sz = Mathf.Max(1e-4f, combined.size.z);

                float baseScale = Mathf.Max(0.1f, uniformScale);
                if (targetLengthM > 0.001f)
                {
                    baseScale = (targetLengthM / sz) * Mathf.Max(0.1f, uniformScale);
                }

                float scaleX = baseScale;
                float scaleY = baseScale;
                float scaleZ = baseScale;

                if (maxDiameterM > 0.001f)
                {
                    float radialMax = Mathf.Max(sx * scaleX, sy * scaleY);
                    if (radialMax > maxDiameterM)
                    {
                        float radialFactor = maxDiameterM / radialMax;
                        scaleX *= radialFactor;
                        scaleY *= radialFactor;
                    }
                }

                if (maxHeightM > 0.001f)
                {
                    float curH = sy * scaleY;
                    if (curH > maxHeightM)
                    {
                        float hFactor = maxHeightM / curH;
                        scaleX *= hFactor;
                        scaleY *= hFactor;
                        scaleZ *= hFactor;
                    }
                }

                scaleVec = new Vector3(scaleX, scaleY, scaleZ);

                if (mountMode == AttachmentMountMode.TopRail)
                {
                    // Bottom of rail clamp sits flush at localY = 0; centered in X and Z
                    pivotOffset = new Vector3(
                        -combined.center.x * scaleX,
                        -combined.min.y * scaleY,
                        -combined.center.z * scaleZ);
                }
                else if (mountMode == AttachmentMountMode.MuzzleCoaxial)
                {
                    // Bore centerline at exact (0, 0) in XY; rear threads overlap barrel tip by 6mm for seamless join
                    pivotOffset = new Vector3(
                        -combined.center.x * scaleX,
                        -combined.center.y * scaleY,
                        -combined.min.z * scaleZ - 0.006f * Mathf.Clamp(uniformScale, 0.6f, 1.2f));
                }
                else if (mountMode == AttachmentMountMode.UnderRail)
                {
                    // Top of rail clamp sits flush at localY = 0; centered in X and Z
                    pivotOffset = new Vector3(
                        -combined.center.x * scaleX,
                        -combined.max.y * scaleY,
                        -combined.center.z * scaleZ);
                }
            }

            var holder = new GameObject("ExtMesh_" + attKey);
            holder.transform.SetParent(parent, false);
            holder.transform.localPosition = localPos + pivotOffset;
            holder.transform.localRotation = Quaternion.identity;
            holder.transform.localScale = scaleVec;

            for (int i = 0; i < cached.Length; i++)
            {
                SubmeshAsset sub = cached[i];
                if (sub == null || sub.Mesh == null || sub.Material == null) continue;

                var go = new GameObject("Sub_" + i);
                go.transform.SetParent(holder.transform, false);
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = sub.Mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = sub.Material;
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
            }

            return true;
        }
    }
}
