using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Weapons;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Fast binary loader for multi-part textured military vehicle models (`Assets\Vehicles\*.dwmesh`, magic "DWM2" or "DWM1").
    /// Uses Deflate-compressed raw RGBA32 textures + Texture2D.SetPixels32 so it has ZERO dependency on stripped ImageConversionModule!
    /// </summary>
    public static class ExternalVehicleMeshLoader
    {
        public sealed class SubmeshPart
        {
            public Mesh Mesh;
            public Material Material;
        }

        public sealed class VehicleModelBundle
        {
            public string AssetKey;
            public SubmeshPart[] Hull;
            public SubmeshPart[] Turret;
            public SubmeshPart[] Gun;
            public bool HasMeta;
            public Vector3 TurretPivot;
            public Vector3 GunPivot;
            public Vector3 MuzzleOffset;
            public bool ReverseGunMesh;
            public Vector3 ColliderCenter;
            public Vector3 ColliderSize;
        }

        private static readonly Dictionary<string, VehicleModelBundle> bundleCache =
            new Dictionary<string, VehicleModelBundle>(StringComparer.OrdinalIgnoreCase);

        private static Shader cachedStandardShader;

        public static string VehiclesDir
        {
            get
            {
                string root = ExternalWeaponMeshLoader.AssetsRootDir;
                return string.IsNullOrEmpty(root) ? "" : Path.Combine(root, "Vehicles");
            }
        }

        public static string GetAssetKey(VehicleTypeId typeId)
        {
            switch (typeId)
            {
                case VehicleTypeId.Tank_T72B3: return "tank_t72b3";
                case VehicleTypeId.APC_BTR82A: return "apc_btr82a";
                case VehicleTypeId.IFV_BMP2M: return "ifv_bmp2m";
                case VehicleTypeId.ArmoredCar_TigrM: return "car_tigrm";
                case VehicleTypeId.Guntruck_UralZU23: return "truck_ural";
                default: return "tank_t72b3";
            }
        }

        public static VehicleModelBundle TryLoadBundle(VehicleTypeId typeId)
        {
            string key = GetAssetKey(typeId);
            if (bundleCache.TryGetValue(key, out VehicleModelBundle cached))
                return cached;

            string dir = VehiclesDir;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                bundleCache[key] = null;
                return null;
            }

            string hullPath = Path.Combine(dir, key + "_hull.dwmesh");
            if (!File.Exists(hullPath))
            {
                bundleCache[key] = null;
                return null;
            }

            SubmeshPart[] hull = LoadDwMeshFile(hullPath, key + "_hull");
            if (hull == null || hull.Length == 0)
            {
                bundleCache[key] = null;
                return null;
            }

            string turretPath = Path.Combine(dir, key + "_turret.dwmesh");
            string gunPath = Path.Combine(dir, key + "_gun.dwmesh");

            var bundle = new VehicleModelBundle
            {
                AssetKey = key,
                Hull = hull,
                Turret = File.Exists(turretPath) ? LoadDwMeshFile(turretPath, key + "_turret") : null,
                Gun = File.Exists(gunPath) ? LoadDwMeshFile(gunPath, key + "_gun") : null,
            };

            string metaPath = Path.Combine(dir, key + "_meta.txt");
            if (File.Exists(metaPath))
            {
                LoadMeta(metaPath, bundle);
                CorrectStockGunMount(typeId, bundle);
            }

            bundleCache[key] = bundle;
            Plugin.Log?.LogInfo(
                $"[VehicleMesh] Loaded {key}: hull={hull.Length}, turret={(bundle.Turret != null ? bundle.Turret.Length : 0)}, gun={(bundle.Gun != null ? bundle.Gun.Length : 0)} submeshes");
            return bundle;
        }

        // Stock DWM2 metadata uses the gun group bounds, not the bore. Only correct
        // the known exports; leave custom mount coordinates supplied by players alone.
        private static void CorrectStockGunMount(VehicleTypeId typeId, VehicleModelBundle bundle)
        {
            if (!bundle.HasMeta || bundle.Gun == null || bundle.Gun.Length == 0) return;
            if (typeId == VehicleTypeId.APC_BTR82A && (bundle.MuzzleOffset - new Vector3(0f, 0f, 1.2749f)).sqrMagnitude < 1e-6f)
            {
                // The narrow tube runs toward -Z, centred at x=.303 in gun space.
                bundle.ReverseGunMesh = true;
                bundle.GunPivot.x += 0.303f;
                bundle.GunPivot.z = 0.51f;
                bundle.MuzzleOffset = new Vector3(0f, -0.024f, 2.02f);
            }
            else if (typeId == VehicleTypeId.Tank_T72B3 && (bundle.MuzzleOffset - new Vector3(0.22f, 0f, 4.551f)).sqrMagnitude < 1e-6f)
                bundle.MuzzleOffset = new Vector3(-0.004f, -0.060f, 4.551f);
            else if (typeId == VehicleTypeId.IFV_BMP2M && (bundle.MuzzleOffset - new Vector3(0f, 0f, 2.2162f)).sqrMagnitude < 1e-6f)
                bundle.MuzzleOffset = new Vector3(0.009f, -0.022f, 2.2162f);
        }

        public static void InstantiateGun(VehicleModelBundle bundle, Transform pivot)
        {
            GameObject gun = InstantiateParts(bundle.Gun, pivot, "GunMesh");
            if (gun == null || !bundle.ReverseGunMesh) return;
            gun.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            gun.transform.localPosition = new Vector3(0.303f, 0f, 0f);
        }

        public static GameObject InstantiateParts(SubmeshPart[] parts, Transform parent, string prefix)
        {
            if (parts == null || parts.Length == 0) return null;
            var container = new GameObject(prefix);
            container.transform.SetParent(parent, false);
            for (int i = 0; i < parts.Length; i++)
            {
                SubmeshPart p = parts[i];
                if (p == null || p.Mesh == null) continue;
                var go = new GameObject(prefix + "_" + i);
                go.transform.SetParent(container.transform, false);
                MeshFilter mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = p.Mesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = p.Material;
            }
            return container;
        }

        private static void LoadMeta(string path, VehicleModelBundle bundle)
        {
            try
            {
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (!TryParseVec3(v, out Vector3 vec)) continue;
                    if (k == "turret_pivot") bundle.TurretPivot = vec;
                    else if (k == "gun_pivot") bundle.GunPivot = vec;
                    else if (k == "muzzle_offset") bundle.MuzzleOffset = vec;
                    else if (k == "collider_center") bundle.ColliderCenter = vec;
                    else if (k == "collider_size") bundle.ColliderSize = vec;
                }
                bundle.HasMeta = bundle.ColliderSize.x > 0f && bundle.ColliderSize.y > 0f && bundle.ColliderSize.z > 0f
                    && bundle.TurretPivot.y > 0f && bundle.MuzzleOffset.z > 0f;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("ExternalVehicleMeshLoader.LoadMeta", ex);
            }
        }

        private static bool TryParseVec3(string s, out Vector3 v)
        {
            v = Vector3.zero;
            string[] parts = s.Split(',');
            if (parts.Length < 3) return false;
            if (!float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)) return false;
            if (!float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)) return false;
            if (!float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z)) return false;
            v = new Vector3(x, y, z);
            return true;
        }

        private static Material CreateVehicleMaterial(string name, float r, float g, float b, float a, float metallic, float gloss, Texture2D tex)
        {
            if (cachedStandardShader == null)
                cachedStandardShader = Shader.Find("Standard") ?? Shader.Find("Legacy Shaders/Diffuse");
            var mat = new Material(cachedStandardShader)
            {
                name = name,
                color = new Color(Mathf.Clamp01(r), Mathf.Clamp01(g), Mathf.Clamp01(b), Mathf.Clamp01(a)),
                enableInstancing = true,
                hideFlags = HideFlags.HideAndDontSave
            };
            // Matte military armor finish in Linear ColorSpace (matches vanilla BTR-60PB & M113 without black plastic look)
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", Mathf.Clamp(metallic, 0f, 0.12f));
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", Mathf.Clamp(gloss, 0.08f, 0.28f));
            if (tex != null && mat.HasProperty("_MainTex"))
            {
                mat.mainTexture = tex;
            }
            return mat;
        }

        private static Texture2D DecodeDeflateRgbaTexture(string name, int w, int h, byte[] compBytes)
        {
            if (w <= 0 || h <= 0 || w > 2048 || h > 2048 || compBytes == null || compBytes.Length == 0)
                return null;
            int expectedBytes = w * h * 4;
            byte[] raw = new byte[expectedBytes];
            using (var ms = new MemoryStream(compBytes, writable: false))
            using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
            {
                int offset = 0;
                while (offset < expectedBytes)
                {
                    int read = ds.Read(raw, offset, expectedBytes - offset);
                    if (read <= 0) break;
                    offset += read;
                }
            }

            int pixelCount = w * h;
            var colors = new Color32[pixelCount];
            int bi = 0;
            for (int i = 0; i < pixelCount; i++)
            {
                colors[i] = new Color32(raw[bi], raw[bi + 1], raw[bi + 2], raw[bi + 3]);
                bi += 4;
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixels32(colors);
            tex.Apply(true, false);
            return tex;
        }

        private static SubmeshPart[] LoadDwMeshFile(string filePath, string assetTag)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                if (bytes == null || bytes.Length < 8) return null;

                bool isV2 = bytes[0] == (byte)'D' && bytes[1] == (byte)'W' && bytes[2] == (byte)'M' && bytes[3] == (byte)'2';
                bool isV1 = bytes[0] == (byte)'D' && bytes[1] == (byte)'W' && bytes[2] == (byte)'M' && bytes[3] == (byte)'1';
                if (!isV2 && !isV1) return null;

                using (var ms = new MemoryStream(bytes, writable: false))
                using (var br = new BinaryReader(ms))
                {
                    br.ReadBytes(4); // magic

                    Texture2D[] textures = null;
                    if (isV2)
                    {
                        uint texCount = br.ReadUInt32();
                        if (texCount > 32) return null;
                        textures = new Texture2D[texCount];
                        for (int t = 0; t < texCount; t++)
                        {
                            ushort w = br.ReadUInt16();
                            ushort h = br.ReadUInt16();
                            uint compLen = br.ReadUInt32();
                            byte[] comp = br.ReadBytes((int)compLen);
                            textures[t] = DecodeDeflateRgbaTexture($"{assetTag}_Tex{t}", w, h, comp);
                        }
                    }

                    uint subCount = br.ReadUInt32();
                    if (subCount == 0 || subCount > 64) return null;

                    var list = new List<SubmeshPart>((int)subCount);
                    for (int s = 0; s < subCount; s++)
                    {
                        float r = br.ReadSingle();
                        float g = br.ReadSingle();
                        float b = br.ReadSingle();
                        float a = br.ReadSingle();
                        float metallic = br.ReadSingle();
                        float gloss = br.ReadSingle();
                        int texIdx = isV2 ? br.ReadInt32() : -1;
                        uint vCount = br.ReadUInt32();

                        if (vCount < 3 || vCount > 65000 || (vCount % 3) != 0)
                        {
                            Plugin.Log?.LogWarning($"[VehicleMesh] Bad vertCount={vCount} in {filePath} submesh {s}");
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

                        Texture2D tex = (textures != null && texIdx >= 0 && texIdx < textures.Length) ? textures[texIdx] : null;
                        Material mat = CreateVehicleMaterial($"{assetTag}_Mat{s}", r, g, b, a, metallic, gloss, tex);
                        list.Add(new SubmeshPart { Mesh = mesh, Material = mat });
                    }

                    return list.ToArray();
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("ExternalVehicleMeshLoader.LoadDwMeshFile", ex);
                return null;
            }
        }
    }
}
