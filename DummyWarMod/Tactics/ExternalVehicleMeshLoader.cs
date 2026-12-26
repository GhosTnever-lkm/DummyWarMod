using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Threading;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Weapons;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Fast binary loader for multi-part textured military vehicle models (`Assets\Vehicles\*.dwmesh`, magic "DWM2" or "DWM1").
    /// Uses Deflate-compressed raw RGBA32 textures + Texture2D.SetPixels32 so it has ZERO dependency on stripped ImageConversionModule!
    ///
    /// Files are parsed, welded into indexed meshes, merged per material, given two cheaper LODs and
    /// split into animated wheels on a background thread (<see cref="BeginWarmup"/>); the main thread only
    /// creates the Unity meshes, textures and materials once per vehicle type.
    /// </summary>
    public static class ExternalVehicleMeshLoader
    {
        public sealed class SubmeshPart
        {
            public Mesh Mesh;
            public Material Material;
            /// <summary>Cheaper versions of <see cref="Mesh"/> (null when the part is too small to reduce).</summary>
            public Mesh Lod1;
            public Mesh Lod2;
            public int Triangles;
        }

        /// <summary>A wheel cut out of the hull mesh, pivoted on its axle so it can spin, steer and spring.</summary>
        public sealed class WheelPart
        {
            public Vector3 Center;
            public float Radius;
            public SubmeshPart[] Parts;
        }

        public sealed class VehicleModelBundle
        {
            public string AssetKey;
            public SubmeshPart[] Hull;
            public SubmeshPart[] Turret;
            public SubmeshPart[] Gun;
            public WheelPart[] Wheels;
            public bool HasMeta;
            public Vector3 TurretPivot;
            public Vector3 GunPivot;
            public Vector3 MuzzleOffset;
            public bool ReverseGunMesh;
            public Vector3 ColliderCenter;
            public Vector3 ColliderSize;
            public int Lod0Triangles;
            public float Size;
        }

        // ---- background preparation (plain C#, no Unity calls) ----
        private sealed class RawTexture { public int W, H; public Color32[] Pixels; }
        private sealed class RawGroup { public float R, G, B, A, Metallic, Gloss; public int TexIdx; public IndexedMesh Lod0, Lod1, Lod2; }
        private sealed class RawWheel { public WheelCluster Cluster; public List<KeyValuePair<int, IndexedMesh>> Parts = new List<KeyValuePair<int, IndexedMesh>>(); }
        private sealed class RawPart { public RawTexture[] Textures; public List<RawGroup> Groups; public List<RawWheel> Wheels; }
        private sealed class RawBundle { public RawPart Hull, Turret, Gun; public string Error; public double Ms; }

        private sealed class Job
        {
            public readonly ManualResetEvent Done = new ManualResetEvent(false);
            public RawBundle Result;
        }

        private static readonly object jobLock = new object();
        private static readonly Dictionary<string, Job> jobs = new Dictionary<string, Job>(StringComparer.OrdinalIgnoreCase);
        private static readonly string[] AllKeys = { "tank_t72b3", "ifv_bmp2m", "apc_btr82a", "car_tigrm" };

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

        /// <summary>
        /// Starts preparing every vehicle model on one low-priority background thread, so the first spawn of a
        /// type does not stall the game while files are decompressed and meshes are optimised. Safe to call often.
        /// </summary>
        public static void BeginWarmup()
        {
            string dir = VehiclesDir;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            var pending = new List<KeyValuePair<string, Job>>();
            lock (jobLock)
            {
                foreach (string key in AllKeys)
                {
                    if (jobs.ContainsKey(key)) continue;
                    var job = new Job();
                    jobs[key] = job;
                    pending.Add(new KeyValuePair<string, Job>(key, job));
                }
            }
            if (pending.Count == 0) return;
            var thread = new Thread(() =>
            {
                foreach (var kv in pending) RunJob(dir, kv.Key, kv.Value);
            })
            { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "DW vehicle mesh warmup" };
            thread.Start();
        }

        private static void RunJob(string dir, string key, Job job)
        {
            try { job.Result = PrepareBundle(dir, key); }
            catch (Exception ex)
            {
                job.Result = new RawBundle { Error = ex.GetType().Name + ": " + ex.Message };
            }
            finally { job.Done.Set(); }
        }

        private static RawBundle TakePrepared(string dir, string key)
        {
            Job job;
            bool mine = false;
            lock (jobLock)
            {
                if (!jobs.TryGetValue(key, out job))
                {
                    job = new Job();
                    jobs[key] = job;
                    mine = true;
                }
            }
            if (mine) RunJob(dir, key, job); // warm-up was not started: prepare here (same result, just not hidden)
            else job.Done.WaitOne();
            return job.Result;
        }

        public static VehicleModelBundle TryLoadBundle(VehicleTypeId typeId)
        {
            string key = GetAssetKey(typeId);
            if (bundleCache.TryGetValue(key, out VehicleModelBundle cached))
                return cached;

            string dir = VehiclesDir;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir) || !File.Exists(Path.Combine(dir, key + "_hull.dwmesh")))
            {
                bundleCache[key] = null;
                return null;
            }

            RawBundle raw = TakePrepared(dir, key);
            if (raw == null || raw.Hull == null || !string.IsNullOrEmpty(raw.Error))
            {
                if (raw != null && !string.IsNullOrEmpty(raw.Error))
                    Plugin.Log?.LogWarning($"[VehicleMesh] {key} could not be prepared: {raw.Error}");
                bundleCache[key] = null;
                return null;
            }

            VehicleModelBundle bundle;
            try
            {
                bundle = new VehicleModelBundle { AssetKey = key };
                bundle.Hull = BuildParts(raw.Hull, key + "_hull", out Texture2D[] hullTextures, out Material[] hullMaterials);
                bundle.Turret = raw.Turret != null ? BuildParts(raw.Turret, key + "_turret", out _, out _) : null;
                bundle.Gun = raw.Gun != null ? BuildParts(raw.Gun, key + "_gun", out _, out _) : null;
                bundle.Wheels = BuildWheels(raw.Hull, key, hullMaterials);
                bundle.Lod0Triangles = CountTriangles(bundle.Hull) + CountTriangles(bundle.Turret) + CountTriangles(bundle.Gun);
                if (bundle.Wheels != null) foreach (WheelPart w in bundle.Wheels) bundle.Lod0Triangles += CountTriangles(w.Parts);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("ExternalVehicleMeshLoader.BuildBundle", ex);
                bundleCache[key] = null;
                return null;
            }
            if (bundle.Hull == null || bundle.Hull.Length == 0)
            {
                bundleCache[key] = null;
                return null;
            }

            string metaPath = Path.Combine(dir, key + "_meta.txt");
            if (File.Exists(metaPath))
            {
                LoadMeta(metaPath, bundle);
                CorrectStockGunMount(typeId, bundle);
            }
            bundle.Size = bundle.HasMeta ? Mathf.Max(bundle.ColliderSize.x, Mathf.Max(bundle.ColliderSize.y, bundle.ColliderSize.z)) : 6f;

            bundleCache[key] = bundle;
            Plugin.Log?.LogInfo(
                $"[VehicleMesh] Loaded {key}: hull={bundle.Hull.Length}, turret={(bundle.Turret != null ? bundle.Turret.Length : 0)}, gun={(bundle.Gun != null ? bundle.Gun.Length : 0)} parts, " +
                $"wheels={(bundle.Wheels != null ? bundle.Wheels.Length : 0)}, LOD0 tris={bundle.Lod0Triangles}, prepared off-thread in {raw.Ms:F0} ms");
            return bundle;
        }

        private static int CountTriangles(SubmeshPart[] parts)
        {
            int n = 0;
            if (parts != null) foreach (SubmeshPart p in parts) if (p != null) n += p.Triangles;
            return n;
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

        /// <summary>
        /// Creates one renderer per part and LOD level under a container. LOD1/LOD2 renderers start disabled;
        /// <see cref="VehicleModelRig"/> on the vehicle switches levels. Without a rig LOD0 simply stays on.
        /// </summary>
        public static GameObject InstantiateParts(SubmeshPart[] parts, Transform parent, string prefix)
        {
            if (parts == null || parts.Length == 0) return null;
            var container = new GameObject(prefix);
            container.transform.SetParent(parent, false);
            for (int i = 0; i < parts.Length; i++)
            {
                SubmeshPart p = parts[i];
                if (p == null) continue;
                if (p.Mesh != null) AddRenderer(container.transform, prefix + "_" + i, p.Mesh, p.Material, true);
                if (p.Lod1 != null) AddRenderer(container.transform, prefix + "_" + i + "_LOD1", p.Lod1, p.Material, false);
                if (p.Lod2 != null) AddRenderer(container.transform, prefix + "_" + i + "_LOD2", p.Lod2, p.Material, false);
            }
            return container;
        }

        /// <summary>Hull plus its wheels; returns each wheel's pivot transform (on the axle) for animation.</summary>
        public static GameObject InstantiateHull(VehicleModelBundle bundle, Transform parent, out Transform[] wheels)
        {
            wheels = null;
            GameObject hull = InstantiateParts(bundle.Hull, parent, "HullMesh");
            if (hull == null || bundle.Wheels == null || bundle.Wheels.Length == 0) return hull;
            wheels = new Transform[bundle.Wheels.Length];
            for (int i = 0; i < bundle.Wheels.Length; i++)
            {
                WheelPart w = bundle.Wheels[i];
                var pivot = new GameObject("Wheel_" + i).transform;
                pivot.SetParent(hull.transform, false);
                pivot.localPosition = w.Center;
                for (int j = 0; j < w.Parts.Length; j++)
                {
                    MeshRenderer mr = AddRenderer(pivot, "WheelMesh_" + j, w.Parts[j].Mesh, w.Parts[j].Material, true);
                    // Wheels sit under the hull and track guards; their own shadow is hidden by the hull's anyway.
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                wheels[i] = pivot;
            }
            return hull;
        }

        private static MeshRenderer AddRenderer(Transform parent, string name, Mesh mesh, Material material, bool enabled)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.enabled = enabled;
            return mr;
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

        // ---------------- main thread: Unity objects from prepared data ----------------

        private static Texture2D CreateTexture(string name, RawTexture raw)
        {
            if (raw == null || raw.Pixels == null) return null;
            var tex = new Texture2D(raw.W, raw.H, TextureFormat.RGBA32, true)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixels32(raw.Pixels);
            tex.Apply(true, false);
            raw.Pixels = null; // the managed copy is no longer needed
            return tex;
        }

        private static readonly Dictionary<string, Mesh> proceduralMeshes = new Dictionary<string, Mesh>(StringComparer.Ordinal);

        /// <summary>Shared Tigr-M roof ring + shield mesh (built once).</summary>
        public static Mesh TigrRoofMountMesh() => Procedural("TigrRoofMount", 0f);

        /// <summary>Shared 12.7 mm Kord mesh reaching the given muzzle distance (built once per length).</summary>
        public static Mesh KordMesh(float muzzleZ) => Procedural("Kord127", muzzleZ);

        /// <summary>Shared Ural-4320 sculpted body armor mesh.</summary>
        public static Mesh UralBodyMesh() => Procedural("UralBody", 0f);

        /// <summary>Shared Ural-4320 dark metal chassis, bumper, bullbar, grille &amp; tanks.</summary>
        public static Mesh UralChassisMesh() => Procedural("UralChassis", 0f);

        /// <summary>Shared Ural-4320 cab glass panes.</summary>
        public static Mesh UralGlassMesh() => Procedural("UralGlass", 0f);

        /// <summary>Shared Ural-4320 off-road wheel mesh (pivoted at axle center for GPU instancing x6).</summary>
        public static Mesh UralWheelMesh() => Procedural("UralWheel", 0f);

        /// <summary>Shared ZU-23-2 rotating carriage, shield, ammo boxes and gunner seat.</summary>
        public static Mesh Zu23MountMesh() => Procedural("Zu23Mount", 0f);

        /// <summary>Shared twin 23 mm 2A14 autocannon barrels.</summary>
        public static Mesh Zu23BarrelsMesh(float barrelLength) => Procedural("Zu23Barrels", barrelLength);

        private static Mesh Procedural(string id, float length)
        {
            string key = id + "_" + length.ToString("F2", CultureInfo.InvariantCulture);
            if (proceduralMeshes.TryGetValue(key, out Mesh mesh) && mesh != null) return mesh;
            IndexedMesh data;
            switch (id)
            {
                case "Kord127": data = VehicleProceduralParts.KordGun(length); break;
                case "UralBody": data = VehicleProceduralParts.UralBodyArmor(); break;
                case "UralChassis": data = VehicleProceduralParts.UralChassisMetal(); break;
                case "UralGlass": data = VehicleProceduralParts.UralGlass(); break;
                case "UralWheel": data = VehicleProceduralParts.UralWheel(); break;
                case "Zu23Mount": data = VehicleProceduralParts.Zu23Mount(); break;
                case "Zu23Barrels": data = VehicleProceduralParts.Zu23Barrels(length); break;
                default: data = VehicleProceduralParts.TigrRoofMount(); break;
            }
            mesh = ToMesh(data, key);
            proceduralMeshes[key] = mesh;
            return mesh;
        }

        internal static Mesh ToMesh(IndexedMesh m, string name)
        {
            if (m == null || m.TriangleCount == 0) return null;
            int vc = m.VertexCount;
            var verts = new Vector3[vc];
            var norms = new Vector3[vc];
            var uvs = new Vector2[vc];
            for (int i = 0; i < vc; i++)
            {
                verts[i] = new Vector3(m.Positions[i * 3], m.Positions[i * 3 + 1], m.Positions[i * 3 + 2]);
                norms[i] = new Vector3(m.Normals[i * 3], m.Normals[i * 3 + 1], m.Normals[i * 3 + 2]);
                uvs[i] = new Vector2(m.Uvs[i * 2], m.Uvs[i * 2 + 1]);
            }
            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = m.Indices;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static SubmeshPart[] BuildParts(RawPart raw, string tag, out Texture2D[] textures, out Material[] materials)
        {
            textures = new Texture2D[raw.Textures != null ? raw.Textures.Length : 0];
            for (int t = 0; t < textures.Length; t++) textures[t] = CreateTexture($"{tag}_Tex{t}", raw.Textures[t]);
            materials = new Material[raw.Groups.Count];
            var list = new List<SubmeshPart>(raw.Groups.Count);
            for (int g = 0; g < raw.Groups.Count; g++)
            {
                RawGroup rg = raw.Groups[g];
                Texture2D tex = rg.TexIdx >= 0 && rg.TexIdx < textures.Length ? textures[rg.TexIdx] : null;
                Material mat = CreateVehicleMaterial($"{tag}_Mat{g}", rg.R, rg.G, rg.B, rg.A, rg.Metallic, rg.Gloss, tex);
                materials[g] = mat;
                // pieces of one material above 65k vertices are split, LODs follow the first piece only when unsplit
                List<IndexedMesh> pieces = VehicleMeshOptimizer.SplitByVertexLimit(rg.Lod0);
                for (int p = 0; p < pieces.Count; p++)
                {
                    var part = new SubmeshPart { Mesh = ToMesh(pieces[p], $"{tag}_Sub{g}_{p}"), Material = mat, Triangles = pieces[p].TriangleCount };
                    if (pieces.Count == 1)
                    {
                        if (rg.Lod1 != null && rg.Lod1 != rg.Lod0 && rg.Lod1.VertexCount <= 65000) part.Lod1 = ToMesh(rg.Lod1, $"{tag}_Sub{g}_LOD1");
                        if (rg.Lod2 != null && rg.Lod2 != rg.Lod1 && rg.Lod2.VertexCount <= 65000) part.Lod2 = ToMesh(rg.Lod2, $"{tag}_Sub{g}_LOD2");
                        // a missing level reuses the next better one so every level has geometry
                        if (part.Lod1 == null && part.Lod2 != null) part.Lod1 = part.Mesh;
                        if (part.Lod2 == null && part.Lod1 != null) part.Lod2 = part.Lod1;
                    }
                    if (part.Mesh != null || part.Lod1 != null) list.Add(part);
                }
            }
            return list.ToArray();
        }

        private static WheelPart[] BuildWheels(RawPart raw, string key, Material[] hullMaterials)
        {
            if (raw.Wheels == null || raw.Wheels.Count == 0) return null;
            var result = new WheelPart[raw.Wheels.Count];
            var shared = new List<KeyValuePair<IndexedMesh, Mesh>>(); // identical wheels share one Mesh -> GPU instancing
            for (int i = 0; i < raw.Wheels.Count; i++)
            {
                RawWheel rw = raw.Wheels[i];
                var parts = new SubmeshPart[rw.Parts.Count];
                for (int j = 0; j < rw.Parts.Count; j++)
                {
                    IndexedMesh im = rw.Parts[j].Value;
                    Mesh mesh = null;
                    for (int s = 0; s < shared.Count && mesh == null; s++)
                        if (VehicleMeshOptimizer.SameShape(shared[s].Key, im)) mesh = shared[s].Value;
                    if (mesh == null)
                    {
                        mesh = ToMesh(im, $"{key}_Wheel{i}_{j}");
                        shared.Add(new KeyValuePair<IndexedMesh, Mesh>(im, mesh));
                    }
                    parts[j] = new SubmeshPart { Mesh = mesh, Material = hullMaterials[rw.Parts[j].Key], Triangles = im.TriangleCount };
                }
                WheelCluster c = rw.Cluster;
                result[i] = new WheelPart { Center = new Vector3(c.CenterX, c.CenterY, c.CenterZ), Radius = c.Radius, Parts = parts };
            }
            return result;
        }

        // ---------------- background thread: parse + optimise (no Unity API) ----------------

        private static RawBundle PrepareBundle(string dir, string key)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var bundle = new RawBundle();
            string hullPath = Path.Combine(dir, key + "_hull.dwmesh");
            if (!File.Exists(hullPath)) return bundle;
            bundle.Hull = PreparePart(hullPath, true);
            string turretPath = Path.Combine(dir, key + "_turret.dwmesh");
            string gunPath = Path.Combine(dir, key + "_gun.dwmesh");
            if (File.Exists(turretPath)) bundle.Turret = PreparePart(turretPath, false);
            if (File.Exists(gunPath)) bundle.Gun = PreparePart(gunPath, false);
            bundle.Ms = sw.Elapsed.TotalMilliseconds;
            return bundle;
        }

        private sealed class SoupSub { public float R, G, B, A, Metallic, Gloss; public int TexIdx; public IndexedMesh Mesh; }

        private static RawPart PreparePart(string filePath, bool findWheels)
        {
            byte[] bytes = File.ReadAllBytes(filePath);
            if (bytes == null || bytes.Length < 8) return null;
            bool isV2 = bytes[0] == (byte)'D' && bytes[1] == (byte)'W' && bytes[2] == (byte)'M' && bytes[3] == (byte)'2';
            bool isV1 = bytes[0] == (byte)'D' && bytes[1] == (byte)'W' && bytes[2] == (byte)'M' && bytes[3] == (byte)'1';
            if (!isV2 && !isV1) return null;

            var part = new RawPart { Textures = new RawTexture[0], Groups = new List<RawGroup>() };
            var subs = new List<SoupSub>();
            using (var ms = new MemoryStream(bytes, writable: false))
            using (var br = new BinaryReader(ms))
            {
                br.ReadBytes(4); // magic
                if (isV2)
                {
                    uint texCount = br.ReadUInt32();
                    if (texCount > 32) return null;
                    part.Textures = new RawTexture[texCount];
                    for (int t = 0; t < texCount; t++)
                    {
                        ushort w = br.ReadUInt16();
                        ushort h = br.ReadUInt16();
                        uint compLen = br.ReadUInt32();
                        byte[] comp = br.ReadBytes((int)compLen);
                        part.Textures[t] = DecodeDeflateRgba(w, h, comp);
                    }
                }

                uint subCount = br.ReadUInt32();
                if (subCount == 0 || subCount > 64) return null;
                for (int s = 0; s < subCount; s++)
                {
                    var sub = new SoupSub
                    {
                        R = br.ReadSingle(), G = br.ReadSingle(), B = br.ReadSingle(), A = br.ReadSingle(),
                        Metallic = br.ReadSingle(), Gloss = br.ReadSingle(), TexIdx = isV2 ? br.ReadInt32() : -1
                    };
                    uint vCount = br.ReadUInt32();
                    if (vCount < 3 || vCount > 65000 || (vCount % 3) != 0)
                        throw new InvalidDataException($"Bad vertCount={vCount} in {Path.GetFileName(filePath)} submesh {s}");
                    var pos = new float[vCount * 3];
                    var nrm = new float[vCount * 3];
                    var uv = new float[vCount * 2];
                    for (int i = 0; i < pos.Length; i++) pos[i] = br.ReadSingle();
                    for (int i = 0; i < nrm.Length; i++) nrm[i] = br.ReadSingle();
                    for (int i = 0; i < uv.Length; i++) uv[i] = br.ReadSingle();
                    sub.Mesh = VehicleMeshOptimizer.Weld(pos, nrm, uv, (int)vCount);
                    subs.Add(sub);
                }
            }

            // one draw call per distinct material instead of one per exported submesh
            var groupOf = new int[subs.Count];
            for (int s = 0; s < subs.Count; s++)
            {
                SoupSub sub = subs[s];
                int found = -1;
                for (int g = 0; g < part.Groups.Count && found < 0; g++)
                {
                    RawGroup rg = part.Groups[g];
                    if (rg.TexIdx == sub.TexIdx && rg.R == sub.R && rg.G == sub.G && rg.B == sub.B && rg.A == sub.A && rg.Metallic == sub.Metallic && rg.Gloss == sub.Gloss)
                        found = g;
                }
                if (found < 0)
                {
                    found = part.Groups.Count;
                    part.Groups.Add(new RawGroup { R = sub.R, G = sub.G, B = sub.B, A = sub.A, Metallic = sub.Metallic, Gloss = sub.Gloss, TexIdx = sub.TexIdx });
                }
                groupOf[s] = found;
                part.Groups[found].Lod0 = VehicleMeshOptimizer.Append(part.Groups[found].Lod0, sub.Mesh);
            }

            var removed = new Dictionary<int, HashSet<int>>();
            if (findWheels)
            {
                // wheels are searched across all materials, so a tyre and its rim from different submeshes stay together
                IndexedMesh all = null;
                var owner = new List<long>();
                for (int g = 0; g < part.Groups.Count; g++)
                {
                    for (int t = 0; t < part.Groups[g].Lod0.TriangleCount; t++) owner.Add(((long)g << 32) | (uint)t);
                    all = VehicleMeshOptimizer.Append(all, part.Groups[g].Lod0);
                }
                List<WheelCluster> clusters = VehicleMeshOptimizer.FindWheels(all, 0.18f, 0.75f, 1.25f);
                part.Wheels = new List<RawWheel>(clusters.Count);
                foreach (WheelCluster c in clusters)
                {
                    var perGroup = new Dictionary<int, List<int>>();
                    foreach (int t in c.Triangles)
                    {
                        int g = (int)(owner[t] >> 32), lt = (int)(owner[t] & 0xFFFFFFFF);
                        if (!perGroup.TryGetValue(g, out List<int> l)) perGroup[g] = l = new List<int>();
                        l.Add(lt);
                        if (!removed.TryGetValue(g, out HashSet<int> hs)) removed[g] = hs = new HashSet<int>();
                        hs.Add(lt);
                    }
                    var rw = new RawWheel { Cluster = c };
                    foreach (var kv in perGroup)
                        rw.Parts.Add(new KeyValuePair<int, IndexedMesh>(kv.Key, VehicleMeshOptimizer.Subset(part.Groups[kv.Key].Lod0, kv.Value, c.CenterX, c.CenterY, c.CenterZ)));
                    part.Wheels.Add(rw);
                }
            }

            for (int g = 0; g < part.Groups.Count; g++)
            {
                RawGroup rg = part.Groups[g];
                // LODs keep the wheels baked in: past LOD0 nobody can see them turn
                rg.Lod1 = VehicleMeshOptimizer.SimplifyToRatio(rg.Lod0, 0.40f);
                rg.Lod2 = VehicleMeshOptimizer.SimplifyToRatio(rg.Lod0, 0.12f);
                if (rg.Lod2 != null && rg.Lod1 != null && rg.Lod2.TriangleCount >= rg.Lod1.TriangleCount) rg.Lod2 = rg.Lod1;
                if (removed.TryGetValue(g, out HashSet<int> hs)) rg.Lod0 = VehicleMeshOptimizer.Without(rg.Lod0, hs);
            }
            return part;
        }

        private static RawTexture DecodeDeflateRgba(int w, int h, byte[] compBytes)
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
            return new RawTexture { W = w, H = h, Pixels = colors };
        }
    }
}
