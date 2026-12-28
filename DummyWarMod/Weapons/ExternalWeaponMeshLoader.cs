using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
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
            public string PartName;
            public Vector3 Offset;
            public float BoreHeight;
            internal WeaponAssembly Assembly;
            /// <summary>Distance copies from the optional `.dwlod` (null entry = hidden at that level); built by WeaponLodSystem.</summary>
            public Mesh[] Lods;
        }

        internal static bool TryGetBoreHeight(string id, out float y)
        {
            y = 0f;
            if (!weaponCache.TryGetValue(id, out var pack) || pack == null || pack.Length == 0) return false;
            y = pack[0].BoreHeight;
            return y > 0.01f && y < 0.15f;
        }

        // A kit supplied by another mod may reuse an ID but have entirely different mesh origins.
        internal static WeaponAssembly AssemblyFor(string id, RifleKit.Piece[] pieces)
        {
            if (string.IsNullOrEmpty(id) || pieces == null || pieces.Length == 0 ||
                !weaponCache.TryGetValue(id, out var pack) || pack == null || pack.Length == 0 ||
                pieces[0]?.Mesh != pack[0].Mesh) return null;
            return pack[0].Assembly;
        }

        public static string AssetsRootDir = "";

        private static readonly Dictionary<string, SubmeshAsset[]> weaponCache = new Dictionary<string, SubmeshAsset[]>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, SubmeshAsset[]> attachmentCache = new Dictionary<string, SubmeshAsset[]>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, SubmeshAsset[]> gearCache = new Dictionary<string, SubmeshAsset[]>(StringComparer.OrdinalIgnoreCase);
        private static Texture2D microGrainTex, walnutTex;
        private static Texture2D microBumpTex;
        private static Shader cachedStandardShader;
        private static WeaponSurface[] surfaces;
        private static bool surfacesTried;

        /// <summary>One tileable surface of `weapon_surfaces.dwtex`: albedo with smoothness in alpha, and a normal map.</summary>
        private sealed class WeaponSurface
        {
            public Texture2D Albedo, Normal;
            public float Gain;
        }

        public static string WeaponsDir => string.IsNullOrEmpty(AssetsRootDir) ? "" : Path.Combine(AssetsRootDir, "Weapons");
        public static string AttachmentsDir => string.IsNullOrEmpty(AssetsRootDir) ? "" : Path.Combine(AssetsRootDir, "Attachments");
        public static string GearDir => string.IsNullOrEmpty(AssetsRootDir) ? "" : Path.Combine(AssetsRootDir, "Gear");

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static float SanitizeFinite(float v, float fallback = 0f) => IsFinite(v) ? v : fallback;

        private static void DestroySubmeshes(SubmeshAsset[] assets)
        {
            if (assets == null) return;
            for (int i = 0; i < assets.Length; i++)
            {
                SubmeshAsset sub = assets[i];
                if (sub == null) continue;
                if (sub.Mesh != null) UnityEngine.Object.Destroy(sub.Mesh);
                if (sub.Material != null) UnityEngine.Object.Destroy(sub.Material);
                DestroyLods(sub);
            }
        }

        private static void DestroySubmeshes(List<SubmeshAsset> assets)
        {
            if (assets == null) return;
            for (int i = 0; i < assets.Count; i++)
            {
                SubmeshAsset sub = assets[i];
                if (sub == null) continue;
                if (sub.Mesh != null) UnityEngine.Object.Destroy(sub.Mesh);
                if (sub.Material != null) UnityEngine.Object.Destroy(sub.Material);
                DestroyLods(sub);
            }
        }

        private static void DestroyLods(SubmeshAsset sub)
        {
            if (sub.Lods == null) return;
            foreach (Mesh m in sub.Lods) if (m != null) UnityEngine.Object.Destroy(m);
            sub.Lods = null;
        }

        /// <summary>Releases cached weapon/attachment meshes, materials, and grain texture.</summary>
        public static void ClearCache()
        {
            CustomWeaponRegistry.ClearFittedKits();
            WeaponLodSystem.ClearRegistry();
            foreach (var kv in weaponCache) DestroySubmeshes(kv.Value);
            weaponCache.Clear();
            foreach (var kv in attachmentCache) DestroySubmeshes(kv.Value);
            attachmentCache.Clear();
            foreach (var kv in gearCache) DestroySubmeshes(kv.Value);
            gearCache.Clear();
            if (walnutTex != null) { UnityEngine.Object.Destroy(walnutTex); walnutTex = null; }
            if (microGrainTex != null) { UnityEngine.Object.Destroy(microGrainTex); microGrainTex = null; }
            if (microBumpTex != null) { UnityEngine.Object.Destroy(microBumpTex); microBumpTex = null; }
            DestroySurfaces(surfaces);
            surfaces = null;
            surfacesTried = false;
            cachedStandardShader = null;
        }

        private static void DestroySurfaces(WeaponSurface[] list)
        {
            if (list == null) return;
            foreach (WeaponSurface s in list)
            {
                if (s == null) continue;
                if (s.Albedo != null) UnityEngine.Object.Destroy(s.Albedo);
                if (s.Normal != null) UnityEngine.Object.Destroy(s.Normal);
            }
        }

        /// <summary>Loads the shared weapon textures once (built by ModelArt/textures.py). Null when the file is absent or damaged.</summary>
        private static WeaponSurface[] EnsureSurfaces()
        {
            if (surfacesTried) return surfaces;
            surfacesTried = true;
            string path = Path.Combine(WeaponsDir, "weapon_surfaces.dwtex");
            if (!File.Exists(path)) return null;
            WeaponSurface[] list = null;
            try
            {
                using (var ms = new MemoryStream(File.ReadAllBytes(path), writable: false))
                using (var br = new BinaryReader(ms))
                {
                    if (br.ReadUInt32() != 0x31545744) throw new InvalidDataException("not a DWT1 file");
                    uint count = br.ReadUInt32();
                    if (count == 0 || count > 16) throw new InvalidDataException("bad surface count");
                    list = new WeaponSurface[count];
                    for (int i = 0; i < count; i++)
                    {
                        int size = br.ReadUInt16();
                        float mean = br.ReadSingle();
                        if (size < 4 || size > 2048 || !(mean > 0.2f)) throw new InvalidDataException("bad surface header");
                        var s = list[i] = new WeaponSurface { Gain = 1f / mean };
                        s.Albedo = ReadSurfaceTexture(br, size, "DW_WpnSurface_" + i, false);
                        s.Normal = ReadSurfaceTexture(br, size, "DW_WpnSurfaceNormal_" + i, true);
                    }
                }
                surfaces = list;
                Plugin.Log?.LogInfo($"[ExternalMesh] Loaded {list.Length} weapon surface textures.");
            }
            catch (Exception ex)
            {
                DestroySurfaces(list);
                ModDiagnostics.LogCaught("ExternalWeaponMeshLoader.EnsureSurfaces", ex);
            }
            return surfaces;
        }

        private static Texture2D ReadSurfaceTexture(BinaryReader br, int size, string name, bool linear)
        {
            byte[] packed = br.ReadBytes((int)br.ReadUInt32());
            var raw = new byte[size * size * 4];
            using (var ds = new DeflateStream(new MemoryStream(packed, writable: false), CompressionMode.Decompress))
            {
                int at = 0, got;
                while (at < raw.Length && (got = ds.Read(raw, at, raw.Length - at)) > 0) at += got;
                if (at != raw.Length) throw new InvalidDataException("truncated texture " + name);
            }
            var px = new Color32[size * size];
            for (int i = 0, b = 0; i < px.Length; i++, b += 4) px[i] = new Color32(raw[b], raw[b + 1], raw[b + 2], raw[b + 3]);
            var t = new Texture2D(size, size, TextureFormat.RGBA32, true, linear)
            {
                name = name, wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear, hideFlags = HideFlags.HideAndDontSave
            };
            t.SetPixels32(px);
            t.Apply(true, true); // the CPU copy is not needed after upload
            return t;
        }

        /// <summary>Surface index per submesh from the optional ART2 footer, or null.</summary>
        private static byte[] ReadSurfaceKinds(byte[] file, int subCount)
        {
            int at = file.Length - subCount - 5;
            if (at < 8 || BitConverter.ToUInt32(file, at) != 0x32545241 || file[at + 4] != subCount) return null;
            var kinds = new byte[subCount];
            Array.Copy(file, at + 5, kinds, 0, subCount);
            return kinds;
        }

        private static void ApplySurface(Material mat, WeaponSurface s)
        {
            mat.mainTexture = s.Albedo;
            mat.mainTextureScale = new Vector2(1f, 1f);
            if (mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", s.Normal);
                mat.SetTextureScale("_BumpMap", new Vector2(1f, 1f));
                if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 1f);
                mat.EnableKeyword("_NORMALMAP");
            }
            // Smoothness from albedo alpha. If the build stripped this variant, _Glossiness still applies.
            if (mat.HasProperty("_SmoothnessTextureChannel")) mat.SetFloat("_SmoothnessTextureChannel", 1f);
            if (mat.HasProperty("_GlossMapScale")) mat.SetFloat("_GlossMapScale", 1f);
            mat.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
        }

        /// <summary>Per-face tangents, needed for a normal map to be lit from the right side.</summary>
        internal static Vector4[] BuildTangents(Vector3[] v, Vector3[] n, Vector2[] uv)
        {
            var result = new Vector4[v.Length];
            for (int i = 0; i + 2 < v.Length; i += 3)
            {
                Vector3 e1 = v[i + 1] - v[i], e2 = v[i + 2] - v[i];
                Vector2 d1 = uv[i + 1] - uv[i], d2 = uv[i + 2] - uv[i];
                float det = d1.x * d2.y - d2.x * d1.y;
                float sign = det < 0f ? -1f : 1f;
                Vector3 tu = (e1 * d2.y - e2 * d1.y) * sign, tv = (e2 * d1.x - e1 * d2.x) * sign;
                for (int k = i; k < i + 3; k++)
                {
                    Vector3 t = tu - n[k] * Vector3.Dot(n[k], tu);
                    float len = Mathf.Sqrt(Vector3.Dot(t, t));
                    if (len < 1e-12f) { result[k] = new Vector4(1f, 0f, 0f, 1f); continue; }
                    t = t * (1f / len);
                    result[k] = new Vector4(t.x, t.y, t.z, Vector3.Dot(Vector3.Cross(n[k], t), tv) < 0f ? -1f : 1f);
                }
            }
            return result;
        }

        /// <summary>Object-space walnut UV, so grain runs along the furniture across UV seams.</summary>
        internal static Vector2 WoodUv(Vector3 v) => new Vector2(v.z * 3.2f, (v.y + v.x * 0.55f) * 10f);

        private static Texture2D WalnutTexture()
        {
            if (walnutTex != null) return walnutTex;
            const int size = 256;
            walnutTex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "DW_Walnut", wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color32[size * size];
            for (int row = 0; row < size; row++)
            for (int col = 0; col < size; col++)
            {
                float u = col * (6.2831853f / size), v = row * (6.2831853f / size);
                float wave = Mathf.Sin(u + 2f * v) + 0.42f * Mathf.Sin(3f * u - v);
                float ring = v * 13f + 3.6f * wave + 0.45f * Mathf.Sin(13f * v + u);
                float fibres = Mathf.Sin(5f * ring + 11f * u) * Mathf.Sin(9f * v + u);
                float grain = 0.88f + 0.045f * Mathf.Sin(ring) + 0.035f * fibres + 0.04f * wave;
                pixels[row * size + col] = new Color32((byte)(255*grain), (byte)(247*grain), (byte)(232*grain), 255);
            }
            walnutTex.SetPixels32(pixels);
            walnutTex.Apply(true, false);
            return walnutTex;
        }

        private static Texture2D EnsureMicroGrainTexture()
        {
            if (microGrainTex != null) return microGrainTex;
            const int S = 256;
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
                float brush = Mathf.Sin(y * 0.42f) * 0.008f + Mathf.Sin(y * 1.13f) * 0.004f;
                for (int x = 0; x < S; x++)
                {
                    int h1 = ((x * 73856093) ^ (y * 19349663)) & 1023;
                    int h2 = (((x >> 2) * 83492791) ^ ((y >> 1) * 297121507)) & 1023;
                    int h3 = (((x >> 3) * 15485863) ^ ((y >> 3) * 32452843)) & 1023;
                    float fine = (h1 / 1023f - 0.5f) * 0.035f;
                    float streak = (h2 / 1023f - 0.5f) * 0.022f;
                    float patina = (h3 / 1023f - 0.5f) * 0.018f;
                    float v = 0.94f + brush + fine + streak + patina;
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 210, 255);
                    px[y * S + x] = new Color32(b, b, b, 255);
                }
            }
            t.SetPixels32(px);
            t.Apply(true, false);
            microGrainTex = t;
            return microGrainTex;
        }

        private static Texture2D EnsureMicroBumpTexture()
        {
            if (microBumpTex != null) return microBumpTex;
            const int S = 256;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true, true)
            {
                name = "DW_ExternalWeaponNormal",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            float[] h = new float[S * S];
            for (int y = 0; y < S; y++)
            {
                float rowLine = Mathf.Sin(y * 0.42f) * 0.05f;
                for (int x = 0; x < S; x++)
                {
                    int n1 = ((x * 73856093) ^ (y * 19349663)) & 1023;
                    int n2 = (((x >> 2) * 83492791) ^ ((y >> 1) * 297121507)) & 1023;
                    h[y * S + x] = rowLine + (n1 / 1023f - 0.5f) * 0.18f + (n2 / 1023f - 0.5f) * 0.10f;
                }
            }
            Color32[] px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                int ym = (y - 1 + S) & (S - 1);
                int yp = (y + 1) & (S - 1);
                for (int x = 0; x < S; x++)
                {
                    int xm = (x - 1 + S) & (S - 1);
                    int xp = (x + 1) & (S - 1);
                    float dx = (h[y * S + xp] - h[y * S + xm]) * 0.65f;
                    float dy = (h[yp * S + x] - h[ym * S + x]) * 0.85f;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    byte nr = (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255);
                    byte ng = (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255);
                    byte nb = (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255);
                    // Unity uncompressed tangent normal map reads (R, G, B) directly
                    px[y * S + x] = new Color32(nr, ng, nb, nr);
                }
            }
            t.SetPixels32(px);
            t.Apply(true, false);
            microBumpTex = t;
            return microBumpTex;
        }

        private static Material CreatePbrMaterial(string name, float r, float g, float b, float a, float metallic, float gloss)
        {
            if (cachedStandardShader == null)
                cachedStandardShader = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            var mat = new Material(cachedStandardShader)
            {
                name = name,
                color = new Color(
                    Mathf.Clamp01(SanitizeFinite(r, 0.5f)),
                    Mathf.Clamp01(SanitizeFinite(g, 0.5f)),
                    Mathf.Clamp01(SanitizeFinite(b, 0.5f)),
                    Mathf.Clamp01(SanitizeFinite(a, 1f))),
                hideFlags = HideFlags.HideAndDontSave,
                // Soldiers carrying the same gun at the same distance level share one instanced draw.
                enableInstancing = true
            };
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", Mathf.Clamp01(SanitizeFinite(metallic, 0f)));
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", Mathf.Clamp01(SanitizeFinite(gloss, 0.5f)));
            Texture2D grain = EnsureMicroGrainTexture();
            if (grain != null && mat.HasProperty("_MainTex"))
            {
                mat.mainTexture = grain;
                mat.mainTextureScale = new Vector2(5f, 5f);
            }
            Texture2D bump = EnsureMicroBumpTexture();
            if (bump != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", bump);
                mat.SetTextureScale("_BumpMap", new Vector2(5f, 5f));
                if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 0.06f);
                mat.EnableKeyword("_NORMALMAP");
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

            List<SubmeshAsset> result = null;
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

                    // The bundled MP7 was exported butt-first. Rotate both normals and
                    // positions about the grip pivot before calibrating its rig points.
                    bool reverse = assetTag == "DW_Wpn_mp7" && subCount == 2 && bytes.Length == 466144;
                    byte[] kinds = assetTag.StartsWith("DW_Wpn_", StringComparison.Ordinal) ||
                        assetTag.StartsWith("DW_Att_att_dw_", StringComparison.Ordinal) ? ReadSurfaceKinds(bytes, (int)subCount) : null;
                    WeaponSurface[] skins = kinds != null ? EnsureSurfaces() : null;
                    result = new List<SubmeshAsset>((int)subCount);
                    var woodParts = new bool[subCount];
                    var tangentParts = new bool[subCount];
                    int lodMagazine = -1;
                    Vector3 lodPivot = Vector3.zero;
                    for (int s = 0; s < subCount; s++)
                    {
                        if (ms.Length - ms.Position < 28)
                        {
                            Plugin.Log?.LogWarning($"[ExternalMesh] Truncated submesh header in {filePath} submesh {s}");
                            DestroySubmeshes(result);
                            return null;
                        }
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
                            DestroySubmeshes(result);
                            return null;
                        }

                        if (ms.Length - ms.Position < (long)vCount * 32L)
                        {
                            Plugin.Log?.LogWarning($"[ExternalMesh] Truncated vertex data in {filePath} submesh {s}");
                            DestroySubmeshes(result);
                            return null;
                        }

                        var verts = new Vector3[vCount];
                        for (int i = 0; i < vCount; i++)
                        {
                            float x = br.ReadSingle();
                            float y = br.ReadSingle();
                            float z = br.ReadSingle();
                            if (!IsFinite(x) || !IsFinite(y) || !IsFinite(z))
                            {
                                Plugin.Log?.LogWarning($"[ExternalMesh] Non-finite vertex in {filePath} submesh {s} idx {i}");
                                DestroySubmeshes(result);
                                return null;
                            }
                            verts[i] = reverse ? new Vector3(-x, y, -z) : new Vector3(x, y, z);
                        }

                        var norms = new Vector3[vCount];
                        for (int i = 0; i < vCount; i++)
                        {
                            float nx = br.ReadSingle();
                            float ny = br.ReadSingle();
                            float nz = br.ReadSingle();
                            if (reverse) { nx = -nx; nz = -nz; }
                            norms[i] = (!IsFinite(nx) || !IsFinite(ny) || !IsFinite(nz) || (nx * nx + ny * ny + nz * nz) < 1e-10f)
                                ? Vector3.up : new Vector3(nx, ny, nz).normalized;
                        }

                        var uvs = new Vector2[vCount];
                        for (int i = 0; i < vCount; i++)
                        {
                            uvs[i] = new Vector2(SanitizeFinite(br.ReadSingle(), 0f), SanitizeFinite(br.ReadSingle(), 0f));
                        }

                        bool weapon = assetTag.StartsWith("DW_Wpn_", StringComparison.Ordinal);
                        WeaponSurface skin = skins != null && kinds[s] < skins.Length ? skins[kinds[s]] : null;
                        bool wood = skin == null && weapon && metallic < 0.10f && r > 0.30f && r > 1.65f * g && assetTag != "DW_Wpn_aps";
                        if (wood)
                        {
                            // Use object space so grain runs along the furniture across UV seams.
                            for (int i = 0; i < vCount; i++)
                                uvs[i] = WoodUv(verts[i]);
                        }
                        else if (weapon && metallic > 0.4f)
                        {
                            // Keep blued steel distinct from matte polymer without a reflection probe.
                            metallic = Mathf.Min(metallic, 0.46f);
                            gloss = Mathf.Clamp(gloss, 0.39f, 0.55f);
                            r *= 1.22f; g *= 1.23f; b *= 1.24f;
                        }
                        // Textures average below white, so lift the tint to keep each finish at its authored brightness.
                        if (skin != null) { r *= skin.Gain; g *= skin.Gain; b *= skin.Gain; }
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
                        if (skin != null) mesh.SetTangents(BuildTangents(verts, norms, uvs));
                        mesh.triangles = tris;
                        mesh.RecalculateBounds();

                        Material mat = CreatePbrMaterial($"{assetTag}_Mat{s}", r, g, b, a, metallic, gloss);
                        if (wood && mat.HasProperty("_MainTex"))
                        {
                            mat.mainTexture = WalnutTexture();
                            mat.mainTextureScale = new Vector2(1f, 1f);
                        }
                        if (skin != null) ApplySurface(mat, skin);
                        woodParts[s] = wood;
                        tangentParts[s] = skin != null;
                        result.Add(new SubmeshAsset { Mesh = mesh, Material = mat });
                    }

                    // Optional ART1 metadata on the new weapon pack. Plain DWM1 and unrelated packs
                    // keep their existing part names and origins. Shift vertices only once, before caching.
                    long remaining = ms.Length - ms.Position;
                    int footerBytes = kinds != null ? 27 + kinds.Length : 22;
                    bool fitted = remaining == footerBytes + WeaponAssembly.HeaderBytes + subCount;
                    if ((remaining == footerBytes || fitted) && assetTag.StartsWith("DW_Wpn_", StringComparison.Ordinal)
                        && br.ReadUInt32() == 0x31545241)
                    {
                        int magazine = br.ReadByte(), slide = br.ReadByte();
                        Vector3 pivot = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                        result[0].BoreHeight = br.ReadSingle();
                        if (magazine < result.Count && pivot.sqrMagnitude < 1f)
                        {
                            SubmeshAsset part = result[magazine];
                            part.PartName = "Magazine";
                            part.Offset = pivot;
                            var local = part.Mesh.vertices;
                            for (int k = 0; k < local.Length; k++) local[k] -= pivot;
                            part.Mesh.vertices = local;
                            part.Mesh.RecalculateBounds();
                            lodMagazine = magazine;
                            lodPivot = pivot;
                        }
                        if (slide < result.Count && slide != magazine) result[slide].PartName = "Bolt";
                        if (fitted)
                        {
                            var assembly = WeaponAssembly.Read(br, result.Count);
                            result[0].Assembly = assembly;
                            for (int i = 0; i < result.Count; i++)
                                if (result[i].PartName == null) result[i].PartName = assembly.Name(i);
                        }
                    }
                    SubmeshAsset[] loaded = result.ToArray();
                    // Optional distance copies (ModelArt `.dwlod`), built over the next frames.
                    if (!reverse)
                        WeaponLodSystem.Queue(new WeaponLodSystem.PendingLevels
                        {
                            Path = Path.ChangeExtension(filePath, ".dwlod"), Tag = assetTag, Assets = loaded,
                            Wood = woodParts, Tangents = tangentParts, Magazine = lodMagazine, Pivot = lodPivot
                        });
                    return loaded;
                }
            }
            catch (Exception ex)
            {
                DestroySubmeshes(result);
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
            bool hasReceiver = false;
            for (int i = 0; i < cached.Length; i++)
            {
                SubmeshAsset sub = cached[i];
                if (sub == null || sub.Mesh == null || sub.Material == null) continue;
                string name = sub.PartName ?? (hasReceiver ? "Part_" + i : "Receiver");
                if (name == "Receiver") hasReceiver = true;
                pieces.Add(new RifleKit.Piece
                {
                    Name = name,
                    Mesh = sub.Mesh,
                    Materials = new[] { sub.Material },
                    Position = sub.Offset
                });
            }
            return pieces.Count > 0 ? pieces : null;
        }

        /// <summary>
        /// Loads and caches a tactical gear `.dwmesh` model (`Assets/Gear/&lt;gearKey&gt;.dwmesh`).
        /// </summary>
        public static SubmeshAsset[] TryLoadGearSubmeshes(string gearKey)
        {
            if (string.IsNullOrEmpty(gearKey) || string.IsNullOrEmpty(GearDir)) return null;
            if (!gearCache.TryGetValue(gearKey, out SubmeshAsset[] cached))
            {
                string path = Path.Combine(GearDir, gearKey.ToLowerInvariant() + ".dwmesh");
                cached = LoadDwMesh(path, "DW_Gear_" + gearKey);
                gearCache[gearKey] = cached;
                if (cached != null)
                {
                    Plugin.Log?.LogInfo($"[ExternalMesh] Loaded 3D gear model '{gearKey}.dwmesh' ({cached.Length} submeshes).");
                }
            }
            return (cached != null && cached.Length > 0) ? cached : null;
        }

        /// <summary>
        /// Instantiates a cached `.dwmesh` tactical gear model under `parent`.
        /// Clones materials into `ownedMaterials` when provided so studio material tweaks never mutate shared cache.
        /// </summary>
        public static GameObject TryAttachGearModel(
            Transform parent,
            string gearKey,
            Vector3 localPos,
            Vector3 localEuler,
            float uniformScale = 1f,
            List<Material> ownedMaterials = null)
        {
            if (parent == null) return null;
            SubmeshAsset[] subs = TryLoadGearSubmeshes(gearKey);
            if (subs == null || subs.Length == 0) return null;

            GameObject holder = new GameObject("Gear_" + gearKey);
            holder.transform.SetParent(parent, false);
            holder.transform.localPosition = localPos;
            holder.transform.localRotation = Quaternion.Euler(localEuler);
            holder.transform.localScale = Vector3.one * Mathf.Max(0.05f, SanitizeFinite(uniformScale, 1f));

            for (int i = 0; i < subs.Length; i++)
            {
                SubmeshAsset sub = subs[i];
                if (sub == null || sub.Mesh == null || sub.Material == null) continue;
                GameObject subGo = new GameObject($"{gearKey}_Sub{i}");
                subGo.transform.SetParent(holder.transform, false);
                MeshFilter mf = subGo.AddComponent<MeshFilter>();
                mf.sharedMesh = sub.Mesh;
                MeshRenderer mr = subGo.AddComponent<MeshRenderer>();
                Material mat = sub.Material;
                if (ownedMaterials != null)
                {
                    mat = new Material(sub.Material)
                    {
                        name = sub.Material.name + "_Inst",
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    if (mat.HasProperty("_Metallic") && mat.GetFloat("_Metallic") > 0.22f)
                        mat.SetFloat("_Metallic", 0.22f);
                    if (mat.HasProperty("_Glossiness"))
                        mat.SetFloat("_Glossiness", Mathf.Clamp(mat.GetFloat("_Glossiness"), 0.28f, 0.65f));
                    ownedMaterials.Add(mat);
                }
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            return holder;
        }

        public enum AttachmentMountMode
        {
            Raw = 0,
            TopRail = 1,
            MuzzleCoaxial = 2,
            UnderRail = 3,
            StockFace = 4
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

            float safeUniformScale = Mathf.Max(0.1f, SanitizeFinite(uniformScale, 1f));
            float safeTargetLen = SanitizeFinite(targetLengthM, 0f);
            float safeMaxDiam = SanitizeFinite(maxDiameterM, 0f);
            float safeMaxHeight = SanitizeFinite(maxHeightM, 0f);
            Vector3 scaleVec = Vector3.one * safeUniformScale;
            Vector3 pivotOffset = Vector3.zero;

            bool boundsValid = hasBounds
                && IsFinite(combined.size.x) && IsFinite(combined.size.y) && IsFinite(combined.size.z)
                && IsFinite(combined.center.x) && IsFinite(combined.center.y) && IsFinite(combined.center.z);

            if (boundsValid && mountMode != AttachmentMountMode.Raw)
            {
                float sx = Mathf.Max(1e-4f, combined.size.x);
                float sy = Mathf.Max(1e-4f, combined.size.y);
                float sz = Mathf.Max(1e-4f, combined.size.z);

                float uniformClamped = safeTargetLen > 0.001f ? (safeTargetLen / sz) : safeUniformScale;

                if (safeMaxDiam > 0.001f)
                {
                    float radialMax = Mathf.Max(sx * uniformClamped, sy * uniformClamped);
                    if (radialMax > safeMaxDiam)
                    {
                        uniformClamped *= (safeMaxDiam / radialMax);
                    }
                }

                if (safeMaxHeight > 0.001f)
                {
                    float curH = sy * uniformClamped;
                    if (curH > safeMaxHeight)
                    {
                        uniformClamped *= (safeMaxHeight / curH);
                    }
                }

                uniformClamped = SanitizeFinite(uniformClamped, safeUniformScale);
                float scaleX = uniformClamped;
                float scaleY = uniformClamped;
                float scaleZ = uniformClamped;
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
                    // Bore centerline at exact (0, 0) in XY; rear threads overlap barrel tip by 6mm scaled with actual scaleZ
                    pivotOffset = new Vector3(
                        -combined.center.x * scaleX,
                        -combined.center.y * scaleY,
                        -combined.min.z * scaleZ - 0.006f * Mathf.Clamp(scaleZ, 0.5f, 1.2f));
                }
                else if (mountMode == AttachmentMountMode.StockFace)
                {
                    pivotOffset = new Vector3(0f, 0f, -combined.max.z * scaleZ);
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

        internal static List<RifleKit.Piece> TryLoadAttachmentPieces(string attKey, string piecePrefix, Vector3 localOffset)
        {
            if (string.IsNullOrEmpty(attKey) || string.IsNullOrEmpty(AttachmentsDir)) return null;

            if (!attachmentCache.TryGetValue(attKey, out SubmeshAsset[] cached))
            {
                string path = Path.Combine(AttachmentsDir, attKey + ".dwmesh");
                cached = LoadDwMesh(path, "DW_Att_" + attKey);
                attachmentCache[attKey] = cached;
            }

            if (cached == null || cached.Length == 0) return null;

            var pieces = new List<RifleKit.Piece>(cached.Length);
            for (int i = 0; i < cached.Length; i++)
            {
                SubmeshAsset sub = cached[i];
                if (sub == null || sub.Mesh == null || sub.Material == null) continue;
                pieces.Add(new RifleKit.Piece
                {
                    Name = piecePrefix + "_" + i,
                    Mesh = sub.Mesh,
                    Materials = new[] { sub.Material },
                    Position = localOffset
                });
            }
            return pieces.Count > 0 ? pieces : null;
        }
    }
}
