using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.AI;

namespace DummyWarMod.Maps
{
    /// <summary>
    /// Fast binary loader for pre-converted `.dwmap` (magic "DWM2") external 3D maps
    /// (Warface Neon, Battlefield Arena, Mirage CS2) with automatic MeshCollider,
    /// PBR/textured materials, safety bounds, and post-NavMesh tactical CoverPoint generation.
    /// </summary>
    public static class ExternalMapLoader
    {
        public sealed class LoadedMapInfo
        {
            public Bounds LocalBounds;
            public int ChunkCount;
            public int TotalTris;
            public readonly List<Mesh> Meshes = new List<Mesh>(24);
            public readonly List<Material> Materials = new List<Material>(24);
            public readonly List<Texture2D> Textures = new List<Texture2D>(4);
        }

        private static Texture2D mapGrainTex;

        public static string MapsDir =>
            string.IsNullOrEmpty(ExternalWeaponMeshLoader.AssetsRootDir)
                ? ""
                : Path.Combine(ExternalWeaponMeshLoader.AssetsRootDir, "Maps");

        private static Texture2D EnsureMapGrainTexture()
        {
            if (mapGrainTex != null) return mapGrainTex;
            const int S = 128;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true)
            {
                name = "DW_ExternalMapGrain",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            Color32[] px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    int h1 = ((x * 73856093) ^ (y * 19349663)) & 1023;
                    int h2 = (((x >> 2) * 83492791) ^ ((y >> 2) * 297121507)) & 1023;
                    float v = 0.92f + (h1 / 1023f - 0.5f) * 0.08f + (h2 / 1023f - 0.5f) * 0.07f;
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 190, 255);
                    px[y * S + x] = new Color32(b, b, b, 255);
                }
            }
            t.SetPixels32(px);
            t.Apply(true, false);
            mapGrainTex = t;
            return mapGrainTex;
        }

        public static LoadedMapInfo BuildMapIntoRoot(Transform root, string dwmapFileName, bool pointFilterTextures = false)
        {
            if (root == null || string.IsNullOrEmpty(dwmapFileName) || string.IsNullOrEmpty(MapsDir))
                return null;

            string fullPath = Path.Combine(MapsDir, dwmapFileName);
            if (!File.Exists(fullPath))
            {
                Plugin.Log?.LogWarning($"[ExternalMap] File not found: {fullPath}");
                return null;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(fullPath);
                if (bytes == null || bytes.Length < 32) return null;
                if (bytes[0] != (byte)'D' || bytes[1] != (byte)'W' || bytes[2] != (byte)'M' || bytes[3] != (byte)'2')
                {
                    Plugin.Log?.LogWarning($"[ExternalMap] Invalid DWM2 magic in {dwmapFileName}");
                    return null;
                }

                Shader std = Shader.Find("Standard") ?? Shader.Find("Diffuse") ?? Shader.Find("Unlit/Color");
                var texCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
                var info = new LoadedMapInfo();

                using (var ms = new MemoryStream(bytes, writable: false))
                using (var br = new BinaryReader(ms))
                {
                    br.ReadBytes(4); // DWM2
                    Vector3 bMin = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    Vector3 bMax = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    info.LocalBounds = new Bounds((bMin + bMax) * 0.5f, bMax - bMin);

                    uint chunkCount = br.ReadUInt32();
                    if (chunkCount == 0 || chunkCount > 256) return null;

                    for (int c = 0; c < chunkCount; c++)
                    {
                        ushort texLen = br.ReadUInt16();
                        string texName = texLen > 0 ? Encoding.ASCII.GetString(br.ReadBytes(texLen)) : "";

                        float r = br.ReadSingle();
                        float g = br.ReadSingle();
                        float b = br.ReadSingle();
                        float a = br.ReadSingle();
                        float metallic = br.ReadSingle();
                        float gloss = br.ReadSingle();
                        uint vCount = br.ReadUInt32();

                        if (vCount < 3 || vCount > 65000 || (vCount % 3) != 0)
                        {
                            Plugin.Log?.LogWarning($"[ExternalMap] Bad vCount={vCount} in {dwmapFileName} chunk {c}");
                            continue;
                        }

                        var verts = new Vector3[vCount];
                        for (int i = 0; i < vCount; i++)
                            verts[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

                        var norms = new Vector3[vCount];
                        for (int i = 0; i < vCount; i++)
                            norms[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

                        var uvs = new Vector2[vCount];
                        for (int i = 0; i < vCount; i++)
                            uvs[i] = new Vector2(br.ReadSingle(), br.ReadSingle());

                        var tris = new int[vCount];
                        for (int i = 0; i < vCount; i++) tris[i] = i;

                        var mesh = new Mesh
                        {
                            name = $"{dwmapFileName}_Chunk{c}",
                            hideFlags = HideFlags.HideAndDontSave
                        };
                        mesh.vertices = verts;
                        mesh.normals = norms;
                        mesh.uv = uvs;
                        mesh.triangles = tris;
                        mesh.RecalculateBounds();
                        info.Meshes.Add(mesh);

                        Material mat = new Material(std)
                        {
                            name = $"{dwmapFileName}_Mat{c}",
                            color = new Color(Mathf.Clamp01(r), Mathf.Clamp01(g), Mathf.Clamp01(b), Mathf.Clamp01(a)),
                            enableInstancing = true,
                            hideFlags = HideFlags.HideAndDontSave
                        };
                        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", Mathf.Clamp01(metallic));
                        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", Mathf.Clamp01(gloss));

                        if (!string.IsNullOrEmpty(texName))
                        {
                            if (!texCache.TryGetValue(texName, out Texture2D tex))
                            {
                                tex = LoadMapTexture(texName, pointFilterTextures);
                                texCache[texName] = tex;
                                if (tex != null) info.Textures.Add(tex);
                            }
                            if (tex != null && mat.HasProperty("_MainTex"))
                            {
                                mat.mainTexture = tex;
                            }
                        }
                        else
                        {
                            Texture2D grain = EnsureMapGrainTexture();
                            if (grain != null && mat.HasProperty("_MainTex"))
                            {
                                mat.mainTexture = grain;
                                mat.mainTextureScale = new Vector2(18f, 18f);
                            }
                        }
                        info.Materials.Add(mat);

                        var go = new GameObject($"ExtMapChunk_{c}");
                        go.layer = 0; // Default layer for bullets, physics, ragdolls & NavMesh
                        go.transform.SetParent(root, false);

                        var mf = go.AddComponent<MeshFilter>();
                        mf.sharedMesh = mesh;

                        var mr = go.AddComponent<MeshRenderer>();
                        mr.sharedMaterial = mat;

                        var mc = go.AddComponent<MeshCollider>();
                        mc.sharedMesh = mesh;

                        info.ChunkCount++;
                        info.TotalTris += (int)(vCount / 3);
                    }
                }

                // Add invisible safety catch-floor below lowest map geometry so no ragdoll or soldier falls into void
                var catchFloor = new GameObject("ExtMap_SafetyFloor");
                catchFloor.layer = 0;
                catchFloor.transform.SetParent(root, false);
                catchFloor.transform.localPosition = new Vector3(
                    info.LocalBounds.center.x,
                    info.LocalBounds.min.y - 1.5f,
                    info.LocalBounds.center.z);
                var bc = catchFloor.AddComponent<BoxCollider>();
                bc.size = new Vector3(info.LocalBounds.size.x + 12f, 1.0f, info.LocalBounds.size.z + 12f);

                Plugin.Log?.LogInfo($"[ExternalMap] Loaded '{dwmapFileName}': {info.ChunkCount} chunks, {info.TotalTris} tris, bounds={info.LocalBounds.size}");
                return info;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("ExternalMapLoader.BuildMapIntoRoot", ex);
                return null;
            }
        }

        private static System.Reflection.MethodInfo miLoadImage;

        private static Texture2D LoadMapTexture(string texName, bool pointFilter)
        {
            string texPath = Path.Combine(MapsDir, texName);
            if (!File.Exists(texPath)) return null;
            try
            {
                if (miLoadImage == null)
                {
                    Type icType = Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule");
                    if (icType != null)
                        miLoadImage = icType.GetMethod("LoadImage", new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) });
                }
                if (miLoadImage == null) return null;

                byte[] png = File.ReadAllBytes(texPath);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true)
                {
                    name = "DW_MapTex_" + texName,
                    wrapMode = TextureWrapMode.Repeat,
                    filterMode = pointFilter ? FilterMode.Point : FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave
                };
                bool ok = (bool)miLoadImage.Invoke(null, new object[] { tex, png, false });
                if (!ok)
                {
                    UnityEngine.Object.Destroy(tex);
                    return null;
                }
                return tex;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("ExternalMapLoader.LoadMapTexture", ex);
                return null;
            }
        }

        /// <summary>
        /// Automatically scans the baked NavMesh of an imported 3D map and creates tactical CoverPoints
        /// next to walls and waist-high obstacles so AI bots fight smartly using cover!
        /// </summary>
        public static int GenerateTacticalCovers(Transform root, Vector3 origin, Bounds localBounds, int maxCovers = 44)
        {
            if (root == null) return 0;

            float halfX = Mathf.Min(localBounds.extents.x * 0.85f, 44f);
            float halfZ = Mathf.Min(localBounds.extents.z * 0.85f, 44f);
            float step = Mathf.Max(4.2f, Mathf.Max(halfX, halfZ) / 7.5f);

            Vector3[] dirs = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left };
            int placed = 0;

            for (float x = -halfX; x <= halfX && placed < maxCovers; x += step)
            {
                for (float z = -halfZ; z <= halfZ && placed < maxCovers; z += step)
                {
                    Vector3 probe = origin + new Vector3(x, 1.5f, z);
                    if (!NavMesh.SamplePosition(probe, out NavMeshHit hit, 2.5f, -1)) continue;

                    // Check if a wall or crate is within 1.15m in any cardinal direction
                    for (int d = 0; d < dirs.Length; d++)
                    {
                        Vector3 dir = dirs[d];
                        Vector3 lowOrigin = hit.position + new Vector3(0f, 0.72f, 0f);
                        if (Physics.Raycast(lowOrigin, dir, out RaycastHit wallHit, 1.15f, 1 << 0))
                        {
                            // Verify opposite side is open enough for a soldier to stand
                            if (Physics.Raycast(lowOrigin, -dir, 0.75f, 1 << 0)) continue;

                            bool highWall = Physics.Raycast(hit.position + new Vector3(0f, 1.58f, 0f), dir, 1.25f, 1 << 0);
                            Vector3 coverWorld = wallHit.point - dir * 0.45f;
                            coverWorld.y = hit.position.y;

                            var go = new GameObject("ExtMapCover_" + placed);
                            go.transform.SetParent(root, false);
                            go.transform.position = coverWorld;
                            go.transform.rotation = ModCameraUtil.SafeLookRotation(dir, Vector3.up);
                            CoverPoint cp = go.AddComponent<CoverPoint>();
                            cp.Low = !highWall;
                            cp.Arc = 70f;
                            placed++;
                            break;
                        }
                    }
                }
            }
            return placed;
        }

        public static void Dispose(LoadedMapInfo info)
        {
            if (info == null) return;
            for (int i = 0; i < info.Meshes.Count; i++)
                if (info.Meshes[i] != null) UnityEngine.Object.Destroy(info.Meshes[i]);
            for (int i = 0; i < info.Materials.Count; i++)
                if (info.Materials[i] != null) UnityEngine.Object.Destroy(info.Materials[i]);
            for (int i = 0; i < info.Textures.Count; i++)
                if (info.Textures[i] != null) UnityEngine.Object.Destroy(info.Textures[i]);
            info.Meshes.Clear();
            info.Materials.Clear();
            info.Textures.Clear();
        }
    }
}
