using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics.TerminalBallistics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Real-time localized body mesh deformation & cumulative through-and-through perforation ("пробить дыру насквозь"):
    /// 1. Tracks per-soldier spatial hit clusters via WoundClusterTracker.
    /// 2. Deforms clothed MeshFilters, armor plates/helmets, and FleshDamage skin at exact impact coordinates.
    /// 3. On cumulative multi-shot concentration in the same spot (e.g. 3+ rifle hits in chest, 2 sniper rounds,
    ///    or 1 .50 BMG / 4-gauge blast), subdivides & carves a REAL 3D geometric SEE-THROUGH HOLE through both
    ///    SkinnedMeshRenderer (UniformSkin) and underlying Surface/Kit MeshFilters, lined with a hollow procedural
    ///    crimson flesh & broken white rib-bone tunnel — with ZERO changes to physics colliders or ragdoll joints!
    /// </summary>
    public sealed class BodyDeformationSystem : MonoBehaviour
    {
        public static BodyDeformationSystem Instance { get; private set; }

        private const int MaxDeformedSoldiers = 40;
        private const int MaxWoundsPerSoldier = 8;
        private const int MaxMeshUploadsPerFrame = 2;

        private sealed class ClonedMeshRecord
        {
            public MeshFilter Filter;
            public Mesh OriginalMesh;
            public Mesh ClonedMesh;
            public Vector3[] BaseVerts;
            public Vector3[] WorkVerts;
            public Vector3[] BaseNormals;
            public int HitCount;
            public int PerforationCount;
            public bool IsDirtyUpload;
        }

        private sealed class ClonedSkinnedRecord
        {
            public SkinnedMeshRenderer Renderer;
            public Mesh OriginalMesh;
            public Mesh ClonedMesh;
            public bool OriginalEnabled = true;
            public int PerforationCount;
        }

        private sealed class SoldierDeformBucket
        {
            public int TargetId;
            public int TargetGoId;
            public int BodyGoId;
            public ArenaTarget Target;
            public float LastHitTime;
            public bool HasThroughPerforation;
            public bool HasDismemberment;
            public readonly WoundClusterTracker ClusterTracker = new WoundClusterTracker();
            public readonly Dictionary<int, ClonedMeshRecord> Meshes = new Dictionary<int, ClonedMeshRecord>(8);
            public readonly Dictionary<int, ClonedSkinnedRecord> SkinnedMeshes = new Dictionary<int, ClonedSkinnedRecord>(4);
            public readonly List<GameObject> SpawnedTunnels = new List<GameObject>(4);
            public readonly List<Mesh> SpawnedTunnelMeshes = new List<Mesh>(4);
            public readonly List<GameObject> SpawnedWounds = new List<GameObject>(MaxWoundsPerSoldier);
        }

        private readonly Dictionary<int, SoldierDeformBucket> buckets = new Dictionary<int, SoldierDeformBucket>(64);
        private static readonly HashSet<int> perforatedGameObjectIds = new HashSet<int>();
        private readonly List<MeshFilter> filterScratch = new List<MeshFilter>(16);
        private readonly List<int> deadBucketIdsScratch = new List<int>(16);
        private readonly List<ClonedMeshRecord> dirtyMeshQueue = new List<ClonedMeshRecord>(16);
        private int lastUploadFrame = -1;
        private int uploadsThisFrame;
        private static float[] rustVertScratch = new float[8192 * 3];

        private static Material matTornFlesh;
        private static Material matExposedBone;
        private static Material matCharredRim;
        private static Material matWoundCore;
        private static Material matWoundRim;
        private static Material matExitCavity;
        private static Material matArmorScorch;

        private static Mesh meshWoundCore;
        private static Mesh meshWoundRing;
        private static Mesh meshExitAperture;
        private static Mesh meshArmorDentDisc;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ClearAllClones();
            BlastDismembermentPatches.ResetSceneState();
            DeathPhysicsPatches.ResetSceneState();
            RagdollPhysicsOverhaul.ResetSceneState();
            BallisticPenetrationPipeline.ResetSceneState();
            if (Instance == this)
            {
                ReleaseSharedAssets();
                Instance = null;
            }
        }

        public static void ReleaseSharedAssets()
        {
            if (matTornFlesh != null) { UnityEngine.Object.Destroy(matTornFlesh); matTornFlesh = null; }
            if (matExposedBone != null) { UnityEngine.Object.Destroy(matExposedBone); matExposedBone = null; }
            if (matCharredRim != null) { UnityEngine.Object.Destroy(matCharredRim); matCharredRim = null; }
            if (matWoundCore != null) { UnityEngine.Object.Destroy(matWoundCore); matWoundCore = null; }
            if (matWoundRim != null) { UnityEngine.Object.Destroy(matWoundRim); matWoundRim = null; }
            if (matExitCavity != null) { UnityEngine.Object.Destroy(matExitCavity); matExitCavity = null; }
            if (matArmorScorch != null) { UnityEngine.Object.Destroy(matArmorScorch); matArmorScorch = null; }

            if (meshWoundCore != null) { UnityEngine.Object.Destroy(meshWoundCore); meshWoundCore = null; }
            if (meshWoundRing != null) { UnityEngine.Object.Destroy(meshWoundRing); meshWoundRing = null; }
            if (meshExitAperture != null) { UnityEngine.Object.Destroy(meshExitAperture); meshExitAperture = null; }
            if (meshArmorDentDisc != null) { UnityEngine.Object.Destroy(meshArmorDentDisc); meshArmorDentDisc = null; }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ClearAllClones();
            BlastDismembermentPatches.ResetSceneState();
            DeathPhysicsPatches.ResetSceneState();
            RagdollPhysicsOverhaul.ResetSceneState();
            BallisticPenetrationPipeline.ResetSceneState();
        }

        private void LateUpdate()
        {
            if (dirtyMeshQueue.Count == 0) return;

            int frame = Time.frameCount;
            if (frame != lastUploadFrame)
            {
                lastUploadFrame = frame;
                uploadsThisFrame = 0;
            }

            while (dirtyMeshQueue.Count > 0 && uploadsThisFrame < MaxMeshUploadsPerFrame)
            {
                int last = dirtyMeshQueue.Count - 1;
                ClonedMeshRecord rec = dirtyMeshQueue[last];
                dirtyMeshQueue.RemoveAt(last);
                if (rec == null || !rec.IsDirtyUpload || rec.ClonedMesh == null || rec.WorkVerts == null)
                {
                    if (rec != null) rec.IsDirtyUpload = false;
                    continue;
                }
                UploadMeshNow(rec);
            }
        }

        private void UploadMeshNow(ClonedMeshRecord rec)
        {
            if (rec == null || rec.ClonedMesh == null || rec.WorkVerts == null)
            {
                if (rec != null) rec.IsDirtyUpload = false;
                return;
            }
            rec.IsDirtyUpload = false;
            rec.ClonedMesh.vertices = rec.WorkVerts;
            rec.ClonedMesh.RecalculateNormals();
            rec.ClonedMesh.RecalculateBounds();
            uploadsThisFrame++;
        }

        private void ScheduleOrUploadMesh(ClonedMeshRecord rec)
        {
            if (rec == null || rec.ClonedMesh == null || rec.WorkVerts == null) return;

            int frame = Time.frameCount;
            if (frame != lastUploadFrame)
            {
                lastUploadFrame = frame;
                uploadsThisFrame = 0;
            }

            if (uploadsThisFrame < MaxMeshUploadsPerFrame)
            {
                UploadMeshNow(rec);
            }
            else if (!rec.IsDirtyUpload)
            {
                rec.IsDirtyUpload = true;
                dirtyMeshQueue.Add(rec);
            }
        }

        private static void EnsureGoreMaterials()
        {
            if (matTornFlesh != null && matExposedBone != null && matCharredRim != null
                && matWoundCore != null && matWoundRim != null && matExitCavity != null && matArmorScorch != null)
            {
                EnsureWoundMeshes();
                return;
            }
            Shader std = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            if (std == null) return;

            if (matTornFlesh == null)
            {
                matTornFlesh = new Material(std)
                {
                    name = "Mod_TornFleshTunnel",
                    color = new Color(0.28f, 0.025f, 0.028f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matTornFlesh.HasProperty("_Glossiness")) matTornFlesh.SetFloat("_Glossiness", 0.68f);
                if (matTornFlesh.HasProperty("_Metallic")) matTornFlesh.SetFloat("_Metallic", 0.04f);
            }

            if (matExposedBone == null)
            {
                matExposedBone = new Material(std)
                {
                    name = "Mod_BrokenRibBone",
                    color = new Color(0.76f, 0.72f, 0.70f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matExposedBone.HasProperty("_Glossiness")) matExposedBone.SetFloat("_Glossiness", 0.36f);
                if (matExposedBone.HasProperty("_Metallic")) matExposedBone.SetFloat("_Metallic", 0.0f);
            }

            if (matCharredRim == null)
            {
                matCharredRim = new Material(std)
                {
                    name = "Mod_BloodSoakedRim",
                    color = new Color(0.14f, 0.015f, 0.016f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matCharredRim.HasProperty("_Glossiness")) matCharredRim.SetFloat("_Glossiness", 0.52f);
            }

            if (matWoundCore == null)
            {
                matWoundCore = new Material(std)
                {
                    name = "Mod_BulletWoundCore",
                    color = new Color(0.055f, 0.006f, 0.007f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matWoundCore.HasProperty("_Glossiness")) matWoundCore.SetFloat("_Glossiness", 0.58f);
                if (matWoundCore.HasProperty("_Metallic")) matWoundCore.SetFloat("_Metallic", 0.02f);
            }

            if (matWoundRim == null)
            {
                matWoundRim = new Material(std)
                {
                    name = "Mod_BulletWoundRim",
                    color = new Color(0.32f, 0.018f, 0.022f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matWoundRim.HasProperty("_Glossiness")) matWoundRim.SetFloat("_Glossiness", 0.74f);
                if (matWoundRim.HasProperty("_Metallic")) matWoundRim.SetFloat("_Metallic", 0.02f);
            }

            if (matExitCavity == null)
            {
                matExitCavity = new Material(std)
                {
                    name = "Mod_ExitWoundCavity",
                    color = new Color(0.24f, 0.012f, 0.015f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matExitCavity.HasProperty("_Glossiness")) matExitCavity.SetFloat("_Glossiness", 0.78f);
                if (matExitCavity.HasProperty("_Metallic")) matExitCavity.SetFloat("_Metallic", 0.03f);
            }

            if (matArmorScorch == null)
            {
                matArmorScorch = new Material(std)
                {
                    name = "Mod_ArmorScorchDent",
                    color = new Color(0.09f, 0.095f, 0.105f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matArmorScorch.HasProperty("_Glossiness")) matArmorScorch.SetFloat("_Glossiness", 0.40f);
                if (matArmorScorch.HasProperty("_Metallic")) matArmorScorch.SetFloat("_Metallic", 0.62f);
            }

            EnsureWoundMeshes();
        }

        private static void EnsureWoundMeshes()
        {
            if (meshWoundCore == null)
            {
                // 1. Concave dark bullet puncture core (unit radius = 1.0, scaled per wound)
                meshWoundCore = BuildUnitWoundDisc("ModWoundCoreMesh", segs: 12, innerZ: -0.0012f, edgeZ: 0.0005f, jaggedAmp: 0.09f, seed: 1.7f);
            }
            if (meshWoundRing == null)
            {
                // 2. Thin lacerated dark-crimson margin ring around entry hole (inner 0.66 -> outer ~1.18)
                meshWoundRing = BuildUnitWoundRing("ModWoundRingMesh", segs: 12, innerR: 0.66f, outerR: 1.16f, innerZ: 0.0010f, outerZ: 0.0001f, jaggedAmp: 0.16f, seed: 4.3f);
            }
            if (meshExitAperture == null)
            {
                // 3. Larger jagged exit flesh aperture (irregular lacerated star-polygon ring + recessed core)
                meshExitAperture = BuildUnitWoundRing("ModExitApertureMesh", segs: 14, innerR: 0.56f, outerR: 1.24f, innerZ: 0.0016f, outerZ: 0.0002f, jaggedAmp: 0.28f, seed: 9.1f);
            }
            if (meshArmorDentDisc == null)
            {
                // 4. Compact metallic armor / helmet scorch dent disc (clean circular impact, zero crimson)
                meshArmorDentDisc = BuildUnitWoundDisc("ModArmorDentMesh", segs: 12, innerZ: -0.0014f, edgeZ: 0.0006f, jaggedAmp: 0.04f, seed: 2.3f);
            }
        }

        private static Mesh BuildUnitWoundDisc(string name, int segs, float innerZ, float edgeZ, float jaggedAmp, float seed)
        {
            var verts = new Vector3[segs + 1];
            var norms = new Vector3[segs + 1];
            var tris = new int[segs * 3];

            verts[0] = new Vector3(0f, 0f, innerZ);
            norms[0] = Vector3.forward;

            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                float jag = 1f + jaggedAmp * (Mathf.PerlinNoise(cx * 2.2f + seed, sy * 2.2f + seed) - 0.5f) * 2f;
                verts[i + 1] = new Vector3(cx * jag, sy * jag, edgeZ);
                norms[i + 1] = new Vector3(cx * 0.18f, sy * 0.18f, 0.98f).normalized;

                int next = (i + 1) % segs;
                // Front-facing toward +Z outward surface normal (Cross(v[i+1], v[next+1]) = +Z)
                tris[i * 3] = 0;
                tris[i * 3 + 1] = i + 1;
                tris[i * 3 + 2] = next + 1;
            }

            Mesh m = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            m.vertices = verts;
            m.normals = norms;
            m.triangles = tris;
            m.RecalculateBounds();
            return m;
        }

        private static Mesh BuildUnitWoundRing(string name, int segs, float innerR, float outerR, float innerZ, float outerZ, float jaggedAmp, float seed)
        {
            var verts = new Vector3[segs * 2];
            var norms = new Vector3[segs * 2];
            var tris = new int[segs * 6];

            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                float nIn = 1f + (jaggedAmp * 0.45f) * (Mathf.PerlinNoise(cx * 2.6f + seed, sy * 2.6f - seed) - 0.5f) * 2f;
                float nOut = 1f + jaggedAmp * (Mathf.PerlinNoise(cx * 3.1f - seed, sy * 3.1f + seed) - 0.5f) * 2f;

                int vi = i * 2;
                verts[vi] = new Vector3(cx * innerR * nIn, sy * innerR * nIn, innerZ);
                norms[vi] = new Vector3(-cx * 0.25f, -sy * 0.25f, 0.96f).normalized;

                verts[vi + 1] = new Vector3(cx * outerR * nOut, sy * outerR * nOut, outerZ);
                norms[vi + 1] = new Vector3(cx * 0.25f, sy * 0.25f, 0.96f).normalized;

                int ni = ((i + 1) % segs) * 2;
                int t = i * 6;
                // Front-facing toward +Z outward normal (Cross(outer-inner, next-inner) = +Z)
                tris[t] = vi;
                tris[t + 1] = vi + 1;
                tris[t + 2] = ni;
                tris[t + 3] = vi + 1;
                tris[t + 4] = ni + 1;
                tris[t + 5] = ni;
            }

            Mesh m = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            m.vertices = verts;
            m.normals = norms;
            m.triangles = tris;
            m.RecalculateBounds();
            return m;
        }

        public static bool HasThroughHoleOnObject(GameObject go)
        {
            return go != null && perforatedGameObjectIds.Contains(go.GetInstanceID());
        }

        public void ClearAllClones()
        {
            dirtyMeshQueue.Clear();
            uploadsThisFrame = 0;
            lastUploadFrame = -1;
            foreach (var kv in buckets)
            {
                ReleaseBucket(kv.Value);
            }
            buckets.Clear();
            perforatedGameObjectIds.Clear();
        }

        private static void ReleaseBucket(SoldierDeformBucket b)
        {
            if (b == null) return;
            if (b.TargetGoId != 0) perforatedGameObjectIds.Remove(b.TargetGoId);
            if (b.BodyGoId != 0) perforatedGameObjectIds.Remove(b.BodyGoId);
            if (b.Target != null)
            {
                perforatedGameObjectIds.Remove(b.Target.gameObject.GetInstanceID());
                if (b.Target.Body != null)
                    perforatedGameObjectIds.Remove(b.Target.Body.gameObject.GetInstanceID());
            }
            foreach (var kv in b.Meshes)
            {
                var rec = kv.Value;
                rec.IsDirtyUpload = false;
                if (rec.Filter != null && rec.OriginalMesh != null)
                {
                    try { rec.Filter.sharedMesh = rec.OriginalMesh; }
                    catch (Exception ex) { ModDiagnostics.LogCaught("BodyDeform.RestoreMeshFilter", ex); }
                }
                if (rec.ClonedMesh != null) Destroy(rec.ClonedMesh);
            }
            b.Meshes.Clear();

            foreach (var kv in b.SkinnedMeshes)
            {
                var rec = kv.Value;
                bool keepLiveDismembered = b.HasDismemberment && b.Target != null && rec.Renderer != null;
                if (!keepLiveDismembered && rec.Renderer != null)
                {
                    try
                    {
                        if (b.HasDismemberment)
                        {
                            // NEVER restore un-clipped OriginalMesh onto a dismembered ragdoll (would re-create rubber-taffy stretching!)
                            rec.Renderer.enabled = false;
                            rec.Renderer.sharedMesh = null;
                        }
                        else if (rec.OriginalMesh != null)
                        {
                            rec.Renderer.sharedMesh = rec.OriginalMesh;
                            rec.Renderer.enabled = rec.OriginalEnabled;
                        }
                    }
                    catch (Exception ex) { ModDiagnostics.LogCaught("BodyDeform.RestoreSkinnedMesh", ex); }
                }
                if (!keepLiveDismembered && rec.ClonedMesh != null) Destroy(rec.ClonedMesh);
            }
            b.SkinnedMeshes.Clear();

            for (int i = 0; i < b.SpawnedTunnels.Count; i++)
            {
                if (b.SpawnedTunnels[i] != null) Destroy(b.SpawnedTunnels[i]);
            }
            b.SpawnedTunnels.Clear();

            for (int i = 0; i < b.SpawnedTunnelMeshes.Count; i++)
            {
                if (b.SpawnedTunnelMeshes[i] != null) Destroy(b.SpawnedTunnelMeshes[i]);
            }
            b.SpawnedTunnelMeshes.Clear();

            for (int i = 0; i < b.SpawnedWounds.Count; i++)
            {
                if (b.SpawnedWounds[i] != null) Destroy(b.SpawnedWounds[i]);
            }
            b.SpawnedWounds.Clear();
        }

        private void EnforceMemoryBudget()
        {
            if (buckets.Count < MaxDeformedSoldiers) return;

            // First prune ALL buckets whose ArenaTarget has already been destroyed
            deadBucketIdsScratch.Clear();
            foreach (var kv in buckets)
            {
                if (kv.Value.Target == null)
                {
                    deadBucketIdsScratch.Add(kv.Key);
                }
            }
            for (int i = 0; i < deadBucketIdsScratch.Count; i++)
            {
                int deadId = deadBucketIdsScratch[i];
                if (buckets.TryGetValue(deadId, out var deadBucket))
                {
                    ReleaseBucket(deadBucket);
                    buckets.Remove(deadId);
                }
            }
            if (buckets.Count < MaxDeformedSoldiers) return;

            int oldestId = 0;
            bool found = false;
            float oldestTime = float.MaxValue;
            foreach (var kv in buckets)
            {
                var b = kv.Value;
                if (b.HasDismemberment && b.Target != null) continue;
                float score = b.LastHitTime
                    - ((b.Target.Body != null && b.Target.Body.Dead) ? 60f : 0f)
                    + (b.HasThroughPerforation ? 25f : 0f);
                if (!found || score < oldestTime)
                {
                    oldestTime = score;
                    oldestId = kv.Key;
                    found = true;
                }
            }
            if (found && buckets.TryGetValue(oldestId, out var old))
            {
                ReleaseBucket(old);
                buckets.Remove(oldestId);
            }
        }

        private static int ResolveSideIndex(RagdollBody rag, HitZone zone)
        {
            if (rag == null || zone == null) return 0;
            if ((rag.Thighs != null && rag.Thighs.Length >= 2 && zone == rag.Thighs[0])
                || (rag.Shins != null && rag.Shins.Length >= 2 && zone == rag.Shins[0])
                || (rag.UpperArms != null && rag.UpperArms.Length >= 2 && zone == rag.UpperArms[0])
                || (rag.Forearms != null && rag.Forearms.Length >= 2 && zone == rag.Forearms[0])
                || (rag.Hands != null && rag.Hands.Length >= 2 && zone == rag.Hands[0]))
                return 0;
            if (zone.Region == BodyRegion.Thigh || zone.Region == BodyRegion.Shin
                || zone.Region == BodyRegion.UpperArm || zone.Region == BodyRegion.Forearm || zone.Region == BodyRegion.Hand)
                return 1;
            return 0;
        }

        /// <summary>
        /// Applies localized 3D vertex deformation + cumulative through-and-through hole punching!
        /// </summary>
        public DeformationSpec DeformAtImpact(
            ArenaTarget target,
            HitZone zone,
            Vector3 worldPoint,
            Vector3 worldDir,
            float impactEnergy,
            bool isBluntArmorDent,
            bool boneFractured)
        {
            if (!ModConfig.EnableBodyDeformation.Value || target == null || zone == null)
                return default;
            if (float.IsNaN(worldPoint.x) || float.IsNaN(worldPoint.y) || float.IsNaN(worldPoint.z)
                || float.IsInfinity(worldPoint.x) || float.IsInfinity(worldPoint.y) || float.IsInfinity(worldPoint.z))
                return default;
            if (float.IsNaN(impactEnergy) || float.IsInfinity(impactEnergy) || impactEnergy < 0f)
                impactEnergy = 0.5f;
            if (float.IsNaN(worldDir.x) || float.IsNaN(worldDir.y) || float.IsNaN(worldDir.z)
                || float.IsInfinity(worldDir.x) || float.IsInfinity(worldDir.y) || float.IsInfinity(worldDir.z))
                worldDir = Vector3.forward;

            int tid = target.GetInstanceID();
            if (!buckets.TryGetValue(tid, out SoldierDeformBucket bucket))
            {
                EnforceMemoryBudget();
                bucket = new SoldierDeformBucket
                {
                    TargetId = tid,
                    TargetGoId = target.gameObject.GetInstanceID(),
                    BodyGoId = target.Body != null ? target.Body.gameObject.GetInstanceID() : 0,
                    Target = target,
                    LastHitTime = Time.time
                };
                buckets[tid] = bucket;
            }
            bucket.LastHitTime = Time.time;

            AnatomicalRegion region = MapRegion(zone.Region);
            int sideIndex = ResolveSideIndex(target.Body, zone);
            Vector3 dir = worldDir.sqrMagnitude > 1e-6f ? worldDir.normalized : Vector3.forward;

            Vector3 localHit = zone.transform.InverseTransformPoint(worldPoint);
            Vector3 localDir = zone.transform.InverseTransformDirection(dir);
            if (localDir.sqrMagnitude < 1e-6f) localDir = Vector3.forward;
            localDir.Normalize();

            ClusterPerforationState cluster = bucket.ClusterTracker.RecordImpact(
                region,
                sideIndex,
                new SimVec3(localHit.x, localHit.y, localHit.z),
                new SimVec3(localDir.x, localDir.y, localDir.z),
                impactEnergy,
                isBluntArmorDent);

            DeformationSpec entrySpec = DeformationModel.ComputeImpactDeformation(
                region, impactEnergy, isExitWound: false, isBluntArmorDent, boneFractured, in cluster);

            TacticalTelemetry.BodyDeformationsApplied++;
            if (entrySpec.PunchThroughHole)
            {
                TacticalTelemetry.ThroughPerforationsCreated++;
            }

            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless)
            {
                return entrySpec;
            }

            // 1. Keep vanilla FleshDamage crater depth & impact punch tightly bounded (NO giant smooth pit bloat!)
            FleshDamage fd = target.Body != null ? target.Body.GetComponent<FleshDamage>() : target.GetComponent<FleshDamage>();
            if (fd != null)
            {
                fd.CraterDepth = Mathf.Clamp(fd.CraterDepth, 0.55f, 0.92f);
                fd.ImpactPunch = Mathf.Clamp(fd.ImpactPunch, 0.70f, 1.05f);
                fd.FragmentAmount = Mathf.Clamp(fd.FragmentAmount, 0.85f, 1.25f);

                if (entrySpec.ShouldKinkBone)
                {
                    Vector3 bendAxis = Vector3.Cross(dir, zone.transform.up);
                    if (bendAxis.sqrMagnitude < 0.01f) bendAxis = zone.transform.right;
                    try { fd.Kink(zone, worldPoint, bendAxis.normalized, entrySpec.KinkAngleDeg); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("BodyDeform.FleshKink", ex); }
                }
            }

            // 2. Deform visible MeshFilters attached to this HitZone (vests, helmets, clothing, civilian parts)
            filterScratch.Clear();
            zone.GetComponentsInChildren(false, filterScratch);
            float seed = (worldPoint.x * 13.7f + worldPoint.y * 29.3f + worldPoint.z * 7.1f);

            for (int i = 0; i < filterScratch.Count; i++)
            {
                MeshFilter mf = filterScratch[i];
                if (mf == null || mf.sharedMesh == null) continue;
                string n = mf.name;
                if (n.Contains("Eye") || n.Contains("Optic") || n.Contains("Laser")
                    || n.StartsWith("ModThroughHole") || n.StartsWith("ModBulletWound") || n.StartsWith("ModSeveredStump"))
                    continue;

                MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                if (mr == null) continue;

                // Allow hole-punching on Surface too when PunchThroughHole is active; otherwise let FleshDamage deform Surface
                if (n.Contains("Surface") && fd != null && !entrySpec.PunchThroughHole) continue;

                if (mr.enabled && (mr.bounds.ClosestPoint(worldPoint) - worldPoint).sqrMagnitude <= 0.11f)
                {
                    DeformMeshFilter(bucket, mf, worldPoint, dir, in entrySpec, seed);

                    if (!isBluntArmorDent && (impactEnergy >= 1.30f || entrySpec.PunchThroughHole)
                        && (region == AnatomicalRegion.Chest || region == AnatomicalRegion.Pelvis || region == AnatomicalRegion.Head || region == AnatomicalRegion.Thigh))
                    {
                        DeformationSpec exitSpec = DeformationModel.ComputeImpactDeformation(
                            region, impactEnergy, isExitWound: true, isBluntArmorDent: false, boneFractured: false, in cluster);
                        Vector3 exitPt = ComputeZoneExitWorld(zone, worldPoint, dir);
                        if ((exitPt - worldPoint).sqrMagnitude > 0.004f)
                        {
                            DeformMeshFilter(bucket, mf, exitPt, -dir, in exitSpec, seed + 19.3f);
                        }
                    }
                }

                // Punch real geometric hole through MeshFilter if cumulative threshold reached!
                if (entrySpec.PunchThroughHole)
                {
                    PunchHoleInMeshFilter(bucket, mf, zone, worldPoint, dir, entrySpec.ThroughHoleRadiusMeters);
                }
            }

            // 3. Crisp 3D Bullet Wound Entry/Exit Markers (or metallic armor scorch disc) + high-speed exit blood spray!
            UniformSkin usCheck = target.GetComponent<UniformSkin>() ?? (target.Body != null ? target.Body.GetComponent<UniformSkin>() : null);
            bool clothedByUniform = usCheck != null && usCheck.Skins != null && usCheck.Skins.Length > 0
                && region != AnatomicalRegion.Head && region != AnatomicalRegion.Hand && region != AnatomicalRegion.Foot;

            if (isBluntArmorDent)
            {
                Vector3 armorNormal = ComputeSurfaceOutwardNormal(zone, worldPoint, -dir);
                float dentRadius = Mathf.Clamp(0.0070f + Mathf.Sqrt(Mathf.Max(0.2f, impactEnergy)) * 0.0020f, 0.0070f, 0.0110f);
                SpawnBulletWoundMarker(bucket, zone, worldPoint, armorNormal, dentRadius, isExit: false, isArmorDent: true, clothedByUniform);
            }
            else
            {
                float eNorm = Mathf.Clamp01((Mathf.Pow(Mathf.Clamp(impactEnergy, 0.25f, 10f), 0.45f) - 0.55f) / 1.55f);
                if (!entrySpec.PunchThroughHole)
                {
                    // Entry: crisp 1.0-1.6cm on Head, 1.4-2.1cm on body
                    float entryRadius = region == AnatomicalRegion.Head
                        ? Mathf.Lerp(0.0050f, 0.0080f, eNorm)
                        : Mathf.Lerp(0.0070f, 0.0105f, eNorm);
                    Vector3 entryNormal = ComputeSurfaceOutwardNormal(zone, worldPoint, -dir);
                    SpawnBulletWoundMarker(bucket, zone, worldPoint, entryNormal, entryRadius, isExit: false, isArmorDent: false, clothedByUniform);
                }

                bool canExit = (impactEnergy >= 1.15f || entrySpec.PunchThroughHole)
                    && region != AnatomicalRegion.Hand && region != AnatomicalRegion.Foot;
                if (canExit)
                {
                    Vector3 exitPt = ComputeZoneExitWorld(zone, worldPoint, dir);
                    if ((exitPt - worldPoint).sqrMagnitude > 0.003f)
                    {
                        if (!entrySpec.PunchThroughHole)
                        {
                            // Exit: larger irregular dark-crimson flesh aperture (2.0-3.4cm diameter -> 1.0-1.7cm radius)
                            float exitRadius = (region == AnatomicalRegion.Chest || region == AnatomicalRegion.Pelvis)
                                ? Mathf.Lerp(0.0115f, 0.0170f, eNorm)
                                : Mathf.Lerp(0.0100f, 0.0145f, eNorm);
                            Vector3 exitNormal = ComputeSurfaceOutwardNormal(zone, exitPt, dir);
                            SpawnBulletWoundMarker(bucket, zone, exitPt, exitNormal, exitRadius, isExit: true, isArmorDent: false, clothedByUniform);
                        }

                        // Directional high-speed exit blood droplets spraying onto walls & ground behind victim!
                        EmitExitBloodSpray(target, exitPt, dir, impactEnergy);
                    }
                }
            }

            // 4. THROUGH-AND-THROUGH PERFORATION ON UniformSkin SkinnedMeshRenderers + 3D Hollow Flesh & Rib Tunnel!
            // Restrict geometric UniformSkin hole-cutting to torso/pelvis (or extreme-caliber headshots) so thin limbs
            // never get their camouflage sleeve/trouser polygons stripped off into bare solid-green capsules!
            bool allowThroughPunch = region == AnatomicalRegion.Chest
                || region == AnatomicalRegion.Pelvis
                || (region == AnatomicalRegion.Head && impactEnergy >= 4.5f);
            if (entrySpec.PunchThroughHole && allowThroughPunch && target.Body != null)
            {
                PunchThroughSoldierBody(bucket, target, zone, worldPoint, dir, entrySpec.ThroughHoleRadiusMeters, region);
            }

            return entrySpec;
        }

        private static void ComputeZoneSpanWorld(HitZone zone, Vector3 worldPt, Vector3 worldDir, out Vector3 frontWorld, out Vector3 exitWorld)
        {
            frontWorld = worldPt;
            exitWorld = worldPt + worldDir * 0.22f;
            if (zone == null) return;

            Transform tf = zone.transform;
            Vector3 center = Vector3.zero;
            Vector3 half = new Vector3(0.14f, 0.14f, 0.11f);

            if (zone.Shape is BoxCollider bc)
            {
                center = bc.center;
                half = bc.size * 0.5f;
            }
            else if (zone.Shape is CapsuleCollider cc)
            {
                center = cc.center;
                float r = cc.radius;
                float h = Mathf.Max(r * 2f, cc.height) * 0.5f;
                half = cc.direction == 0 ? new Vector3(h, r, r)
                    : (cc.direction == 2 ? new Vector3(r, r, h) : new Vector3(r, h, r));
            }

            Vector3 lp = tf.InverseTransformPoint(worldPt);
            Vector3 ld = tf.InverseTransformDirection(worldDir);
            if (ld.sqrMagnitude < 1e-6f) ld = Vector3.forward;
            ld.Normalize();

            // Clamp lp slightly inside local box so rays starting on the surface always intersect cleanly
            Vector3 minB = center - half;
            Vector3 maxB = center + half;
            Vector3 pIn = new Vector3(
                Mathf.Clamp(lp.x, minB.x + 0.002f, maxB.x - 0.002f),
                Mathf.Clamp(lp.y, minB.y + 0.002f, maxB.y - 0.002f),
                Mathf.Clamp(lp.z, minB.z + 0.002f, maxB.z - 0.002f));

            float tMin = -10f;
            float tMax = 10f;
            for (int axis = 0; axis < 3; axis++)
            {
                float o = pIn[axis];
                float d = ld[axis];
                float mn = minB[axis];
                float mx = maxB[axis];
                if (Mathf.Abs(d) < 1e-6f) continue;
                float t1 = (mn - o) / d;
                float t2 = (mx - o) / d;
                if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
                if (t1 > tMin) tMin = t1;
                if (t2 < tMax) tMax = t2;
            }

            if (tMax > tMin + 0.02f && tMax < 2f && tMin > -2f)
            {
                frontWorld = tf.TransformPoint(pIn + ld * tMin);
                exitWorld = tf.TransformPoint(pIn + ld * tMax);
            }
        }

        private static Vector3 ComputeZoneExitWorld(HitZone zone, Vector3 entryWorld, Vector3 dir)
        {
            ComputeZoneSpanWorld(zone, entryWorld, dir, out _, out Vector3 exitWorld);
            return exitWorld;
        }

        private void PunchThroughSoldierBody(
            SoldierDeformBucket bucket,
            ArenaTarget target,
            HitZone zone,
            Vector3 entryWorld,
            Vector3 dir,
            float holeRadiusM,
            AnatomicalRegion region)
        {
            EnsureGoreMaterials();

            RagdollBody rag = target.Body;
            UniformSkin us = target.GetComponent<UniformSkin>() ?? rag.GetComponent<UniformSkin>();

            // Lock UniformSkin near-LOD so SetCoarse(true) never swaps back to an un-perforated far mesh!
            bucket.HasThroughPerforation = true;
            perforatedGameObjectIds.Add(target.gameObject.GetInstanceID());
            perforatedGameObjectIds.Add(rag.gameObject.GetInstanceID());

            if (us != null && us.Skins != null && us.Skins.Length > 0)
            {
                // Ensure near LOD is active before cloning/perforating
                try
                {
                    TacticalReflectionCache.UniformSetCoarse?.Invoke(us, false);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("BodyDeform.SetCoarseNear", ex);
                }

                Vector3 boneLocalRay = zone.transform.InverseTransformDirection(dir).normalized;
                Vector3 zoneScale = zone.transform.lossyScale;
                Vector3 wideOrigin = zone.transform.InverseTransformPoint(entryWorld - dir * 0.26f);

                for (int s = 0; s < us.Skins.Length; s++)
                {
                    SkinnedMeshRenderer smr = us.Skins[s];
                    if (smr == null || smr.sharedMesh == null) continue;
                    // Resolve bone index directly from each SkinnedMeshRenderer's own bones[] array (including Drawn bone children!)
                    int boneIndex = ResolveBoneIndexForZone(smr, rag, zone);
                    if (boneIndex >= 0)
                    {
                        PunchHoleInSkinnedMesh(bucket, smr, boneIndex, wideOrigin, boneLocalRay, zoneScale, holeRadiusM * 1.15f);
                    }
                }
            }

            // Spawn / update 3D open-bore hollow flesh & broken rib tunnel inside HitZone!
            if (bucket.SpawnedTunnels.Count < 4)
            {
                ComputeZoneSpanWorld(zone, entryWorld, dir, out Vector3 frontWorld, out Vector3 exitWorld);
                Vector3 spanDir = (exitWorld - frontWorld);
                if (spanDir.sqrMagnitude > 0.0001f)
                {
                    spanDir.Normalize();
                    // Keep the gore tunnel recessed inside the body/vest surface so it never protrudes outward like a cone!
                    frontWorld += spanDir * 0.005f;
                    exitWorld -= spanDir * 0.005f;
                }

                float tunnelLen = Vector3.Distance(frontWorld, exitWorld);
                if (tunnelLen >= 0.035f && tunnelLen <= 0.55f)
                {
                    GameObject tunnelGo = BuildHollowGoreTunnel(zone.transform, frontWorld, exitWorld, holeRadiusM,
                        addRibShards: region == AnatomicalRegion.Chest || region == AnatomicalRegion.Pelvis,
                        out Mesh tunnelMesh);
                    if (tunnelGo != null)
                    {
                        bucket.SpawnedTunnels.Add(tunnelGo);
                    }
                    if (tunnelMesh != null)
                    {
                        bucket.SpawnedTunnelMeshes.Add(tunnelMesh);
                    }
                }
            }
        }

        private void PunchHoleInSkinnedMesh(
            SoldierDeformBucket bucket,
            SkinnedMeshRenderer smr,
            int targetBoneIdx,
            Vector3 boneLocalRayOrigin,
            Vector3 boneLocalRayDir,
            Vector3 boneLossyScale,
            float holeRadiusM)
        {
            int rid = smr.GetInstanceID();
            if (!bucket.SkinnedMeshes.TryGetValue(rid, out ClonedSkinnedRecord rec))
            {
                Mesh src = smr.sharedMesh;
                if (src == null || !src.isReadable) return;
                Mesh clone = Instantiate(src);
                clone.name = src.name + "_Perforated";
                clone.hideFlags = HideFlags.HideAndDontSave;
                smr.sharedMesh = clone;
                rec = new ClonedSkinnedRecord
                {
                    Renderer = smr,
                    OriginalMesh = src,
                    ClonedMesh = clone,
                    OriginalEnabled = smr.enabled
                };
                bucket.SkinnedMeshes[rid] = rec;
            }

            if (rec.PerforationCount >= 5) return;

            Mesh m = rec.ClonedMesh;
            Matrix4x4[] bindposes = m.bindposes;
            BoneWeight[] bws = m.boneWeights;
            if (bindposes == null || targetBoneIdx >= bindposes.Length || bws == null) return;

            List<Vector3> verts = new List<Vector3>(m.vertices);
            List<Vector3> norms = new List<Vector3>(m.normals);
            List<BoneWeight> weights = new List<BoneWeight>(bws);
            List<Vector4> uv0 = new List<Vector4>(); m.GetUVs(0, uv0);
            List<Vector4> uv1 = new List<Vector4>(); m.GetUVs(1, uv1);
            List<Vector4> uv2 = new List<Vector4>(); m.GetUVs(2, uv2);
            List<Vector4> uv3 = new List<Vector4>(); m.GetUVs(3, uv3);
            Color32[] origCols = m.colors32;
            List<Color32> cols = (origCols != null && origCols.Length == verts.Count) ? new List<Color32>(origCols) : new List<Color32>(0);

            bool hasNorm = norms.Count == verts.Count;
            bool hasUv0 = uv0.Count == verts.Count;
            bool hasUv1 = uv1.Count == verts.Count;
            bool hasUv2 = uv2.Count == verts.Count;
            bool hasUv3 = uv3.Count == verts.Count;
            bool hasCols = cols.Count == verts.Count;

            Matrix4x4 meshToBone = bindposes[targetBoneIdx];
            Matrix4x4 boneToMesh = meshToBone.inverse;
            float sx = Mathf.Max(0.01f, Mathf.Abs(boneLossyScale.x));
            float sy = Mathf.Max(0.01f, Mathf.Abs(boneLossyScale.y));
            float sz = Mathf.Max(0.01f, Mathf.Abs(boneLossyScale.z));

            Vector3 MetricBonePos(int vi)
            {
                Vector3 bl = meshToBone.MultiplyPoint3x4(verts[vi]);
                return new Vector3(bl.x * sx, bl.y * sy, bl.z * sz);
            }

            Vector3 rayOrigM = new Vector3(boneLocalRayOrigin.x * sx, boneLocalRayOrigin.y * sy, boneLocalRayOrigin.z * sz);
            Vector3 rayDirM = new Vector3(boneLocalRayDir.x * sx, boneLocalRayDir.y * sy, boneLocalRayDir.z * sz).normalized;

            float DistToRayM(Vector3 pM)
            {
                Vector3 v = pM - rayOrigM;
                float t = Vector3.Dot(v, rayDirM);
                if (t < -0.05f || t > 0.75f) return 999f;
                return (v - rayDirM * t).magnitude;
            }

            bool BelongsToBone(int vi)
            {
                BoneWeight bw = weights[vi];
                return (bw.boneIndex0 == targetBoneIdx && bw.weight0 > 0.25f)
                    || (bw.boneIndex1 == targetBoneIdx && bw.weight1 > 0.25f);
            }

            var edgeCache = new Dictionary<long, int>(128);
            int GetMidpoint(int a, int b)
            {
                long key = a < b ? (((long)a << 32) | (uint)b) : (((long)b << 32) | (uint)a);
                if (edgeCache.TryGetValue(key, out int idx)) return idx;
                idx = verts.Count;
                verts.Add((verts[a] + verts[b]) * 0.5f);
                if (hasNorm) norms.Add((norms[a] + norms[b]).normalized);
                weights.Add(weights[a]); // Preserve crisp skinning weight
                if (hasUv0) uv0.Add((uv0[a] + uv0[b]) * 0.5f);
                if (hasUv1) uv1.Add((uv1[a] + uv1[b]) * 0.5f);
                if (hasUv2) uv2.Add((uv2[a] + uv2[b]) * 0.5f);
                if (hasUv3) uv3.Add(uv3[a]);
                if (hasCols)
                {
                    Color32 ca = cols[a];
                    Color32 cb = cols[b];
                    cols.Add(new Color32(
                        (byte)((ca.r + cb.r) >> 1),
                        (byte)((ca.g + cb.g) >> 1),
                        (byte)((ca.b + cb.b) >> 1),
                        (byte)((ca.a + cb.a) >> 1)));
                }
                edgeCache[key] = idx;
                return idx;
            }

            int subCount = m.subMeshCount;
            var newSubs = new List<int>[subCount];
            int removedTris = 0;
            float subdivReach = holeRadiusM * 2.35f;

            // Pass 1: Local 1->4 triangle subdivision ONLY right around the bullet tunnel so low-poly quads carve a clean round hole!
            for (int sub = 0; sub < subCount; sub++)
            {
                int[] tris = m.GetTriangles(sub);
                var splitTris = new List<int>(tris.Length + 96);

                for (int t = 0; t < tris.Length; t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    if (!BelongsToBone(i0) && !BelongsToBone(i1) && !BelongsToBone(i2))
                    {
                        splitTris.Add(i0); splitTris.Add(i1); splitTris.Add(i2);
                        continue;
                    }

                    Vector3 p0 = MetricBonePos(i0);
                    Vector3 p1 = MetricBonePos(i1);
                    Vector3 p2 = MetricBonePos(i2);
                    Vector3 cent = (p0 + p1 + p2) * (1f / 3f);
                    float edgeMax = Mathf.Max((p1 - p0).magnitude, Mathf.Max((p2 - p1).magnitude, (p0 - p2).magnitude));
                    float dCent = DistToRayM(cent);

                    if (dCent < subdivReach + edgeMax * 0.5f && edgeMax > holeRadiusM * 0.72f && verts.Count < 45000)
                    {
                        int m01 = GetMidpoint(i0, i1);
                        int m12 = GetMidpoint(i1, i2);
                        int m20 = GetMidpoint(i2, i0);

                        // Optional 2nd level subdivision for large torso triangles right over the bore!
                        int[,] sub4 = { { i0, m01, m20 }, { m01, i1, m12 }, { m20, m12, i2 }, { m01, m12, m20 } };
                        for (int q = 0; q < 4; q++)
                        {
                            int a = sub4[q, 0], b = sub4[q, 1], c = sub4[q, 2];
                            Vector3 qa = MetricBonePos(a), qb = MetricBonePos(b), qc = MetricBonePos(c);
                            float qEdge = Mathf.Max((qb - qa).magnitude, Mathf.Max((qc - qb).magnitude, (qa - qc).magnitude));
                            if (DistToRayM((qa + qb + qc) * (1f / 3f)) < holeRadiusM * 1.65f && qEdge > holeRadiusM * 0.62f && verts.Count < 45000)
                            {
                                int n01 = GetMidpoint(a, b);
                                int n12 = GetMidpoint(b, c);
                                int n20 = GetMidpoint(c, a);
                                splitTris.Add(a); splitTris.Add(n01); splitTris.Add(n20);
                                splitTris.Add(n01); splitTris.Add(b); splitTris.Add(n12);
                                splitTris.Add(n20); splitTris.Add(n12); splitTris.Add(c);
                                splitTris.Add(n01); splitTris.Add(n12); splitTris.Add(n20);
                            }
                            else
                            {
                                splitTris.Add(a); splitTris.Add(b); splitTris.Add(c);
                            }
                        }
                    }
                    else
                    {
                        splitTris.Add(i0); splitTris.Add(i1); splitTris.Add(i2);
                    }
                }

                // Pass 2: Cull triangles inside the through-hole bore!
                var kept = new List<int>(splitTris.Count);
                for (int t = 0; t < splitTris.Count; t += 3)
                {
                    int i0 = splitTris[t], i1 = splitTris[t + 1], i2 = splitTris[t + 2];
                    if (BelongsToBone(i0) || BelongsToBone(i1) || BelongsToBone(i2))
                    {
                        Vector3 p0 = MetricBonePos(i0);
                        Vector3 p1 = MetricBonePos(i1);
                        Vector3 p2 = MetricBonePos(i2);
                        Vector3 cent = (p0 + p1 + p2) * (1f / 3f);
                        float jitter = 0.86f + 0.28f * Mathf.PerlinNoise(cent.x * 42f + 3.1f, cent.y * 42f + cent.z * 31f);
                        if (DistToRayM(cent) < holeRadiusM * jitter)
                        {
                            removedTris++;
                            continue;
                        }
                    }
                    kept.Add(i0); kept.Add(i1); kept.Add(i2);
                }
                newSubs[sub] = kept;
            }

            if (removedTris <= 0) return;

            // Pinch rim vertices slightly inward toward the bore wall for torn 3D depth
            for (int vi = 0; vi < verts.Count; vi++)
            {
                if (!BelongsToBone(vi)) continue;
                Vector3 pM = MetricBonePos(vi);
                Vector3 v = pM - rayOrigM;
                float t = Vector3.Dot(v, rayDirM);
                if (t < -0.05f || t > 0.75f) continue;
                Vector3 radial = v - rayDirM * t;
                float d = radial.magnitude;
                if (d > 0.001f && d < holeRadiusM * 1.45f)
                {
                    float pull = Mathf.Clamp01(1f - (d - holeRadiusM * 0.7f) / (holeRadiusM * 0.75f));
                    Vector3 newPM = pM - (radial / d) * (pull * 0.008f);
                    Vector3 newBL = new Vector3(newPM.x / sx, newPM.y / sy, newPM.z / sz);
                    verts[vi] = boneToMesh.MultiplyPoint3x4(newBL);
                }
            }

            m.SetVertices(verts);
            if (hasNorm) m.SetNormals(norms);
            m.boneWeights = weights.ToArray();
            if (hasUv0) m.SetUVs(0, uv0);
            if (hasUv1) m.SetUVs(1, uv1);
            if (hasUv2) m.SetUVs(2, uv2);
            if (hasUv3) m.SetUVs(3, uv3);
            if (hasCols) m.SetColors(cols);
            for (int sub = 0; sub < subCount; sub++)
            {
                m.SetTriangles(newSubs[sub], sub, calculateBounds: false);
            }
            m.RecalculateBounds();
            rec.PerforationCount++;
        }

        private void PunchHoleInMeshFilter(
            SoldierDeformBucket bucket,
            MeshFilter mf,
            HitZone zone,
            Vector3 entryWorld,
            Vector3 worldDir,
            float holeRadiusM)
        {
            int fid = mf.GetInstanceID();
            if (!bucket.Meshes.TryGetValue(fid, out ClonedMeshRecord rec))
            {
                Mesh src = mf.sharedMesh;
                if (src == null || !src.isReadable || src.vertexCount < 8 || src.vertexCount > 12000) return;
                Mesh clone = Instantiate(src);
                clone.name = src.name + "_Perforated";
                clone.hideFlags = HideFlags.HideAndDontSave;
                mf.sharedMesh = clone;
                rec = new ClonedMeshRecord
                {
                    Filter = mf,
                    OriginalMesh = src,
                    ClonedMesh = clone,
                    BaseVerts = clone.vertices,
                    WorkVerts = clone.vertices,
                    BaseNormals = clone.normals
                };
                bucket.Meshes[fid] = rec;
            }

            if (rec.PerforationCount >= 5) return;

            Mesh m = rec.ClonedMesh;
            Transform tf = mf.transform;
            Vector3 sc = tf.lossyScale;
            float sx = Mathf.Max(0.001f, Mathf.Abs(sc.x));
            float sy = Mathf.Max(0.001f, Mathf.Abs(sc.y));
            float sz = Mathf.Max(0.001f, Mathf.Abs(sc.z));

            Vector3 localOrig = tf.InverseTransformPoint(entryWorld - worldDir * 0.15f);
            Vector3 localRay = tf.InverseTransformDirection(worldDir);
            Vector3 rayOrigM = new Vector3(localOrig.x * sx, localOrig.y * sy, localOrig.z * sz);
            Vector3 rayDirM = new Vector3(localRay.x * sx, localRay.y * sy, localRay.z * sz).normalized;

            List<Vector3> verts = new List<Vector3>(m.vertices);
            List<Vector3> norms = new List<Vector3>(m.normals);
            List<Vector4> uvs = new List<Vector4>(); m.GetUVs(0, uvs);
            bool hasNorm = norms.Count == verts.Count;
            bool hasUv = uvs.Count == verts.Count;

            Vector3 MetricPos(int vi) => new Vector3(verts[vi].x * sx, verts[vi].y * sy, verts[vi].z * sz);
            float DistRay(Vector3 pM)
            {
                Vector3 v = pM - rayOrigM;
                float t = Vector3.Dot(v, rayDirM);
                if (t < -0.05f || t > 0.75f) return 999f;
                return (v - rayDirM * t).magnitude;
            }

            var edgeCache = new Dictionary<long, int>(64);
            int Mid(int a, int b)
            {
                long k = a < b ? (((long)a << 32) | (uint)b) : (((long)b << 32) | (uint)a);
                if (edgeCache.TryGetValue(k, out int idx)) return idx;
                idx = verts.Count;
                verts.Add((verts[a] + verts[b]) * 0.5f);
                if (hasNorm) norms.Add((norms[a] + norms[b]).normalized);
                if (hasUv) uvs.Add((uvs[a] + uvs[b]) * 0.5f);
                edgeCache[k] = idx;
                return idx;
            }

            int subCount = m.subMeshCount;
            var newSubs = new List<int>[subCount];
            int removed = 0;

            for (int sub = 0; sub < subCount; sub++)
            {
                int[] tris = m.GetTriangles(sub);
                var split = new List<int>(tris.Length + 64);
                for (int t = 0; t < tris.Length; t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    Vector3 p0 = MetricPos(i0), p1 = MetricPos(i1), p2 = MetricPos(i2);
                    float eMax = Mathf.Max((p1 - p0).magnitude, Mathf.Max((p2 - p1).magnitude, (p0 - p2).magnitude));
                    if (DistRay((p0 + p1 + p2) * (1f / 3f)) < holeRadiusM * 2.2f + eMax * 0.5f && eMax > holeRadiusM * 0.65f && verts.Count < 24000)
                    {
                        int m01 = Mid(i0, i1), m12 = Mid(i1, i2), m20 = Mid(i2, i0);
                        split.Add(i0); split.Add(m01); split.Add(m20);
                        split.Add(m01); split.Add(i1); split.Add(m12);
                        split.Add(m20); split.Add(m12); split.Add(i2);
                        split.Add(m01); split.Add(m12); split.Add(m20);
                    }
                    else
                    {
                        split.Add(i0); split.Add(i1); split.Add(i2);
                    }
                }

                var kept = new List<int>(split.Count);
                for (int t = 0; t < split.Count; t += 3)
                {
                    int i0 = split[t], i1 = split[t + 1], i2 = split[t + 2];
                    Vector3 cent = (MetricPos(i0) + MetricPos(i1) + MetricPos(i2)) * (1f / 3f);
                    if (DistRay(cent) < holeRadiusM * 0.96f)
                    {
                        removed++;
                        continue;
                    }
                    kept.Add(i0); kept.Add(i1); kept.Add(i2);
                }
                newSubs[sub] = kept;
            }

            if (removed <= 0) return;

            m.SetVertices(verts);
            if (hasNorm) m.SetNormals(norms);
            if (hasUv) m.SetUVs(0, uvs);
            for (int sub = 0; sub < subCount; sub++) m.SetTriangles(newSubs[sub], sub, false);
            m.RecalculateBounds();
            rec.BaseVerts = verts.ToArray();
            rec.WorkVerts = verts.ToArray();
            rec.BaseNormals = hasNorm ? norms.ToArray() : null;
            rec.PerforationCount++;
        }

        /// <summary>
        /// Builds a lightweight hollow, open-ended 3D anatomical flesh tunnel (NO end caps -> 100% see-through!)
        /// lined with ragged crimson tissue and broken white rib-bone splinters!
        /// </summary>
        private static Quaternion SafeLookRotation(Vector3 forward, Vector3 preferredUp, Vector3 fallbackUp)
        {
            Vector3 fwd = forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
            Vector3 up = preferredUp.sqrMagnitude > 1e-6f ? preferredUp.normalized : Vector3.up;
            if (Mathf.Abs(Vector3.Dot(fwd, up)) > 0.92f)
            {
                up = fallbackUp.sqrMagnitude > 1e-6f ? fallbackUp.normalized : Vector3.right;
                if (Mathf.Abs(Vector3.Dot(fwd, up)) > 0.92f)
                {
                    up = Mathf.Abs(fwd.y) < 0.9f ? Vector3.up : Vector3.right;
                }
            }
            return ModCameraUtil.SafeLookRotation(fwd, up);
        }

        private static GameObject BuildHollowGoreTunnel(Transform zoneTf, Vector3 frontWorld, Vector3 exitWorld, float radiusM, bool addRibShards, out Mesh createdTunnelMesh)
        {
            createdTunnelMesh = null;
            if (matTornFlesh == null) return null;
            Vector3 axis = exitWorld - frontWorld;
            float len = axis.magnitude;
            if (len < 0.03f) return null;

            GameObject root = new GameObject("ModThroughHoleTunnel");
            root.transform.SetParent(zoneTf, worldPositionStays: true);
            root.transform.position = (frontWorld + exitWorld) * 0.5f;
            root.transform.rotation = SafeLookRotation(axis / len, zoneTf.up, zoneTf.right);

            const int segs = 14;
            const int rings = 4;
            var verts = new List<Vector3>((segs + 1) * rings * 2);
            var norms = new List<Vector3>((segs + 1) * rings * 2);
            var tris = new List<int>(segs * (rings - 1) * 12);

            float seed = frontWorld.x * 19f + frontWorld.y * 37f;
            for (int r = 0; r < rings; r++)
            {
                float v = (float)r / (rings - 1);
                float z = Mathf.Lerp(-len * 0.50f, len * 0.50f, v);
                // Slightly tapered entry/exit lips (no outward funnel flare), strictly open center bore!
                float flare = 1.0f - 0.08f * Mathf.Pow(Mathf.Abs(v - 0.5f) * 2f, 2f);

                for (int s = 0; s <= segs; s++)
                {
                    float ang = (s % segs) / (float)segs * 6.2831853f;
                    float jag = 0.92f + 0.14f * Mathf.PerlinNoise(Mathf.Cos(ang) * 2.1f + seed, v * 3.4f + Mathf.Sin(ang) * 2.1f);
                    float rad = radiusM * flare * jag;
                    float cx = Mathf.Cos(ang);
                    float sy = Mathf.Sin(ang);
                    verts.Add(new Vector3(cx * rad, sy * rad, z));
                    // Inward-pointing normal so the interior wall of the open tunnel catches light realistically!
                    norms.Add(new Vector3(-cx, -sy, 0f));
                }
            }

            int stride = segs + 1;
            for (int r = 0; r < rings - 1; r++)
            {
                for (int s = 0; s < segs; s++)
                {
                    int a = r * stride + s;
                    int b = a + 1;
                    int c = a + stride;
                    int d = c + 1;
                    // Double-sided winding so inner wall & ragged lip rim are visible from any viewing angle!
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(b); tris.Add(c); tris.Add(d);
                }
            }

            Mesh tunnelMesh = new Mesh { name = "HollowGoreTunnel", hideFlags = HideFlags.HideAndDontSave };
            tunnelMesh.SetVertices(verts);
            tunnelMesh.SetNormals(norms);
            tunnelMesh.SetTriangles(tris, 0);
            tunnelMesh.RecalculateBounds();
            createdTunnelMesh = tunnelMesh;

            MeshFilter mf = root.AddComponent<MeshFilter>();
            mf.sharedMesh = tunnelMesh;
            MeshRenderer mr = root.AddComponent<MeshRenderer>();
            mr.sharedMaterial = matTornFlesh;
            mr.shadowCastingMode = ShadowCastingMode.Off;

            // Add 4 small broken white rib-bone tips protruding slightly from the left/right walls of a chest/pelvis hole
            // (strictly hugging the outer perimeter > 72% radius so the central see-through bore remains wide open!)
            if (addRibShards && matExposedBone != null)
            {
                Mesh shardMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                if (shardMesh != null)
                {
                    float[] ribAngles = { 0.25f, 2.85f, -0.35f, -2.75f };
                    for (int k = 0; k < ribAngles.Length; k++)
                    {
                        float ang = ribAngles[k];
                        GameObject rib = new GameObject("ModThroughHoleRib_" + k);
                        rib.transform.SetParent(root.transform, false);
                        float rz = (k < 2 ? -0.10f : 0.10f) * len;
                        rib.transform.localPosition = new Vector3(Mathf.Cos(ang) * (radiusM * 0.88f), Mathf.Sin(ang) * (radiusM * 0.84f), rz);
                        rib.transform.localRotation = Quaternion.Euler(k * 17f, 0f, ang * 57.29578f);
                        rib.transform.localScale = new Vector3(radiusM * 0.28f, 0.0045f, 0.008f);
                        rib.AddComponent<MeshFilter>().sharedMesh = shardMesh;
                        MeshRenderer rmr = rib.AddComponent<MeshRenderer>();
                        rmr.sharedMaterial = matExposedBone;
                        rmr.shadowCastingMode = ShadowCastingMode.Off;
                    }
                }

                // Deep dark-crimson internal organ parenchyma lobes lining the inner chest/abdomen bore wall
                Mesh organSphere = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
                if (organSphere != null && matCharredRim != null)
                {
                    float[] orgAngles = { 1.15f, -1.35f, 2.35f };
                    for (int k = 0; k < orgAngles.Length; k++)
                    {
                        float ang = orgAngles[k];
                        GameObject lobe = new GameObject("ModThroughHoleOrgan_" + k);
                        lobe.transform.SetParent(root.transform, false);
                        float oz = (k - 1) * 0.20f * len;
                        lobe.transform.localPosition = new Vector3(Mathf.Cos(ang) * (radiusM * 0.90f), Mathf.Sin(ang) * (radiusM * 0.86f), oz);
                        lobe.transform.localRotation = Quaternion.Euler(k * 28f, ang * 22f, k * 41f);
                        lobe.transform.localScale = new Vector3(radiusM * 0.42f, radiusM * 0.30f, Mathf.Clamp(len * 0.34f, 0.015f, 0.055f));
                        lobe.AddComponent<MeshFilter>().sharedMesh = organSphere;
                        MeshRenderer omr = lobe.AddComponent<MeshRenderer>();
                        omr.sharedMaterial = (k & 1) == 0 ? matCharredRim : matTornFlesh;
                        omr.shadowCastingMode = ShadowCastingMode.Off;
                    }
                }
            }

            return root;
        }

        private bool DeformMeshFilter(SoldierDeformBucket bucket, MeshFilter mf, Vector3 worldPoint, Vector3 worldInwardDir, in DeformationSpec spec, float seed)
        {
            int fid = mf.GetInstanceID();
            if (!bucket.Meshes.TryGetValue(fid, out ClonedMeshRecord rec))
            {
                Mesh src = mf.sharedMesh;
                if (src == null || !src.isReadable) return false;
                int vCount = src.vertexCount;
                if (vCount < 8 || vCount > 12000) return false;

                Mesh clone = Instantiate(src);
                clone.name = src.name + "_Deformed";
                clone.hideFlags = HideFlags.HideAndDontSave;
                mf.sharedMesh = clone;

                Vector3[] baseVerts = clone.vertices;
                Vector3[] workVerts = new Vector3[baseVerts.Length];
                Array.Copy(baseVerts, workVerts, baseVerts.Length);

                rec = new ClonedMeshRecord
                {
                    Filter = mf,
                    OriginalMesh = src,
                    ClonedMesh = clone,
                    BaseVerts = baseVerts,
                    WorkVerts = workVerts,
                    BaseNormals = clone.normals
                };
                bucket.Meshes[fid] = rec;
            }

            if (rec.HitCount >= 22) return false;

            Transform tf = mf.transform;
            Vector3 scale = tf.lossyScale;
            float sx = Mathf.Max(0.001f, Mathf.Abs(scale.x));
            float sy = Mathf.Max(0.001f, Mathf.Abs(scale.y));
            float sz = Mathf.Max(0.001f, Mathf.Abs(scale.z));

            Vector3 localCenter = tf.InverseTransformPoint(worldPoint);
            Vector3 localInward = tf.InverseTransformDirection(worldInwardDir);
            if (localInward.sqrMagnitude < 1e-6f) localInward = Vector3.forward;
            localInward.Normalize();

            float outerMetric = spec.CraterRadiusMeters * 1.42f * 1.15f;
            float outerSqr = outerMetric * outerMetric;
            int moved = 0;

            Vector3[] baseV = rec.BaseVerts;
            Vector3[] workV = rec.WorkVerts;
            Vector3[] baseN = rec.BaseNormals;

            // Fast native Rust AVX2 SIMD path for medium/large meshes (uniform scale approximation)
            if (NativeRustBridge.IsAvailable && workV.Length >= 128 && Mathf.Abs(sx - sy) < 0.08f && Mathf.Abs(sy - sz) < 0.08f)
            {
                int needed = workV.Length * 3;
                if (rustVertScratch.Length < needed) rustVertScratch = new float[needed];
                float avgScale = (sx + sy + sz) * (1f / 3f);
                float invAvg = 1f / Mathf.Max(0.01f, avgScale);
                for (int i = 0; i < workV.Length; i++)
                {
                    int b = i * 3;
                    rustVertScratch[b] = workV[i].x;
                    rustVertScratch[b + 1] = workV[i].y;
                    rustVertScratch[b + 2] = workV[i].z;
                }
                moved = NativeRustBridge.DeformMeshVertices(
                    rustVertScratch,
                    workV.Length,
                    localCenter.x, localCenter.y, localCenter.z,
                    localInward.x, localInward.y, localInward.z,
                    spec.CraterRadiusMeters * invAvg,
                    spec.CraterDepthMeters * invAvg,
                    spec.RimBulgeMeters * invAvg,
                    1.38f);
                if (moved > 0)
                {
                    float maxCapLocal = (spec.CraterDepthMeters * 1.85f) * invAvg;
                    float maxCapSq = maxCapLocal * maxCapLocal;
                    for (int i = 0; i < workV.Length; i++)
                    {
                        int b = i * 3;
                        Vector3 cand = new Vector3(rustVertScratch[b], rustVertScratch[b + 1], rustVertScratch[b + 2]);
                        Vector3 td = cand - baseV[i];
                        if (td.sqrMagnitude > maxCapSq && td.sqrMagnitude > 1e-10f)
                        {
                            cand = baseV[i] + td.normalized * maxCapLocal;
                        }
                        workV[i] = cand;
                    }
                }
            }
            else
            {
                for (int i = 0; i < workV.Length; i++)
                {
                    Vector3 dv = workV[i] - localCenter;
                    float mx = dv.x * sx;
                    float my = dv.y * sy;
                    float mz = dv.z * sz;
                    float distSqr = mx * mx + my * my + mz * mz;
                    if (distSqr >= outerSqr) continue;

                    float dist = Mathf.Sqrt(distSqr);
                    float jitter = Mathf.PerlinNoise(mx * 35f + seed, my * 35f - mz * 25f + seed * 0.7f);
                    float dispMeters = DeformationModel.EvaluateRadialProfile(dist, in spec, jitter);
                    if (Mathf.Abs(dispMeters) < 0.0002f) continue;

                    Vector3 pushDir = localInward;
                    if (baseN != null && i < baseN.Length && baseN[i].sqrMagnitude > 0.01f)
                    {
                        pushDir = (localInward * 0.65f - baseN[i] * 0.35f).normalized;
                    }

                    Vector3 deltaLocal = new Vector3(
                        pushDir.x * dispMeters / sx,
                        pushDir.y * dispMeters / sy,
                        pushDir.z * dispMeters / sz);

                    Vector3 candidate = workV[i] + deltaLocal;
                    Vector3 totalDv = candidate - baseV[i];
                    float totalMetric = Mathf.Sqrt(totalDv.x * totalDv.x * sx * sx + totalDv.y * totalDv.y * sy * sy + totalDv.z * totalDv.z * sz * sz);
                    float maxCap = spec.CraterDepthMeters * 1.85f;
                    if (totalMetric > maxCap && totalMetric > 1e-5f)
                    {
                        candidate = baseV[i] + totalDv * (maxCap / totalMetric);
                    }
                    workV[i] = candidate;
                    moved++;
                }
            }

            if (moved > 0)
            {
                rec.HitCount++;
                ScheduleOrUploadMesh(rec);
                return true;
            }
            return false;
        }

        private static int ResolveBoneIndexForZone(SkinnedMeshRenderer smr, RagdollBody rag, HitZone zone)
        {
            if (smr == null || zone == null) return -1;
            Transform zt = zone.transform;
            Transform[] bones = smr.bones;
            if (bones != null && bones.Length > 0)
            {
                for (int i = 0; i < bones.Length; i++)
                {
                    Transform b = bones[i];
                    if (b == zt || (b != null && b.parent == zt))
                    {
                        return i;
                    }
                }
            }
            return rag != null ? Array.IndexOf(UniformSkin.Zones(rag), zone) : -1;
        }

        private static Vector3 ComputeSurfaceOutwardNormal(HitZone zone, Vector3 worldPoint, Vector3 fallbackDir)
        {
            Vector3 fallback = fallbackDir.sqrMagnitude > 1e-6f ? fallbackDir.normalized : Vector3.forward;
            if (zone == null) return fallback;

            Vector3 centerWorld = zone.transform.position;
            if (zone.Shape is BoxCollider bc)
                centerWorld = zone.transform.TransformPoint(bc.center);
            else if (zone.Shape is CapsuleCollider cc)
                centerWorld = zone.transform.TransformPoint(cc.center);

            Vector3 radial = worldPoint - centerWorld;
            if (radial.sqrMagnitude < 1e-6f) return fallback;
            radial.Normalize();

            Vector3 blended = radial * 0.55f + fallback * 0.45f;
            return blended.sqrMagnitude > 1e-5f ? blended.normalized : fallback;
        }

        private void SpawnBulletWoundMarker(
            SoldierDeformBucket bucket,
            HitZone zone,
            Vector3 worldPoint,
            Vector3 outwardNormal,
            float radiusM,
            bool isExit,
            bool isArmorDent,
            bool clothedByUniform)
        {
            if (bucket == null || zone == null || radiusM <= 0.001f) return;
            EnsureGoreMaterials();
            if (meshWoundCore == null || meshWoundRing == null || meshExitAperture == null || meshArmorDentDisc == null
                || matWoundCore == null || matWoundRim == null || matExitCavity == null || matArmorScorch == null)
                return;

            // Prune destroyed references and enforce per-soldier cap (max 8)
            for (int i = bucket.SpawnedWounds.Count - 1; i >= 0; i--)
            {
                if (bucket.SpawnedWounds[i] == null) bucket.SpawnedWounds.RemoveAt(i);
            }
            while (bucket.SpawnedWounds.Count >= MaxWoundsPerSoldier)
            {
                GameObject oldest = bucket.SpawnedWounds[0];
                bucket.SpawnedWounds.RemoveAt(0);
                if (oldest != null) Destroy(oldest);
            }

            Vector3 surfWorld = zone.Shape != null ? zone.Shape.ClosestPoint(worldPoint) : worldPoint;
            Vector3 nrm = outwardNormal.sqrMagnitude > 1e-6f ? outwardNormal.normalized : zone.transform.forward;
            float lift = isArmorDent ? 0.0032f : (clothedByUniform ? 0.0085f : 0.0024f);
            Vector3 finalPos = surfWorld + nrm * lift;

            float rollDeg = ((worldPoint.x * 137.5f + worldPoint.y * 271.3f + worldPoint.z * 91.7f) % 360f);
            Quaternion rot = SafeLookRotation(nrm, zone.transform.up, zone.transform.right) * Quaternion.Euler(0f, 0f, rollDeg);

            string tagName = isArmorDent ? "ModBulletWound_Armor" : (isExit ? "ModBulletWound_Exit" : "ModBulletWound_Entry");
            GameObject root = new GameObject(tagName);
            root.transform.SetParent(zone.transform, worldPositionStays: true);
            root.transform.SetPositionAndRotation(finalPos, rot);

            // Compensate parent non-uniform scale so marker radius stays in true world meters
            Vector3 pScale = zone.transform.lossyScale;
            float invX = 1f / Mathf.Max(0.05f, Mathf.Abs(pScale.x));
            float invY = 1f / Mathf.Max(0.05f, Mathf.Abs(pScale.y));
            float invZ = 1f / Mathf.Max(0.05f, Mathf.Abs(pScale.z));
            root.transform.localScale = new Vector3(invX, invY, invZ);

            if (isArmorDent)
            {
                GameObject disc = new GameObject("ModBulletWound_Scorch");
                disc.transform.SetParent(root.transform, false);
                disc.transform.localScale = new Vector3(radiusM, radiusM, 1f);
                disc.AddComponent<MeshFilter>().sharedMesh = meshArmorDentDisc;
                MeshRenderer mr = disc.AddComponent<MeshRenderer>();
                mr.sharedMaterial = matArmorScorch;
                mr.shadowCastingMode = ShadowCastingMode.Off;
            }
            else if (isExit)
            {
                GameObject core = new GameObject("ModBulletWound_ExitCore");
                core.transform.SetParent(root.transform, false);
                core.transform.localScale = new Vector3(radiusM * 0.72f, radiusM * 0.64f, 1f);
                core.AddComponent<MeshFilter>().sharedMesh = meshWoundCore;
                MeshRenderer cmr = core.AddComponent<MeshRenderer>();
                cmr.sharedMaterial = matWoundCore;
                cmr.shadowCastingMode = ShadowCastingMode.Off;

                GameObject ring = new GameObject("ModBulletWound_ExitRim");
                ring.transform.SetParent(root.transform, false);
                ring.transform.localScale = new Vector3(radiusM, radiusM * 0.90f, 1f);
                ring.AddComponent<MeshFilter>().sharedMesh = meshExitAperture;
                MeshRenderer rmr = ring.AddComponent<MeshRenderer>();
                rmr.sharedMaterial = matExitCavity;
                rmr.shadowCastingMode = ShadowCastingMode.Off;
            }
            else
            {
                GameObject core = new GameObject("ModBulletWound_Core");
                core.transform.SetParent(root.transform, false);
                core.transform.localScale = new Vector3(radiusM * 0.78f, radiusM * 0.78f, 1f);
                core.AddComponent<MeshFilter>().sharedMesh = meshWoundCore;
                MeshRenderer cmr = core.AddComponent<MeshRenderer>();
                cmr.sharedMaterial = matWoundCore;
                cmr.shadowCastingMode = ShadowCastingMode.Off;

                GameObject ring = new GameObject("ModBulletWound_Rim");
                ring.transform.SetParent(root.transform, false);
                ring.transform.localScale = new Vector3(radiusM, radiusM, 1f);
                ring.AddComponent<MeshFilter>().sharedMesh = meshWoundRing;
                MeshRenderer rmr = ring.AddComponent<MeshRenderer>();
                rmr.sharedMaterial = matWoundRim;
                rmr.shadowCastingMode = ShadowCastingMode.Off;
            }

            bucket.SpawnedWounds.Add(root);
        }

        private static void EmitExitBloodSpray(ArenaTarget target, Vector3 exitWorld, Vector3 worldDir, float impactEnergy)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;
            ReconstructionDemo demo = ReconstructionDemo.Instance;
            if (demo == null || demo.Droplets == null || target == null) return;

            int srcId = target.Body != null ? target.Body.GetInstanceID() : target.GetInstanceID();
            Vector3 bodyVel = (target.Body != null && target.Body.Chest != null && target.Body.Chest.Body != null)
                ? Vector3.ClampMagnitude(target.Body.Chest.Body.velocity, 5f)
                : Vector3.zero;
            Vector3 dir = worldDir.sqrMagnitude > 1e-6f ? worldDir.normalized : Vector3.forward;
            float eScale = Mathf.Sqrt(Mathf.Clamp(impactEnergy, 0.5f, 6.0f));
            int drops = Mathf.Clamp(Mathf.RoundToInt(5f + eScale * 3.0f), 6, 12);

            Optimization.OptimizationPatches.BypassDropletThrottle = true;
            try
            {
                for (int i = 0; i < drops; i++)
                {
                    Vector3 spread = UnityEngine.Random.insideUnitSphere * UnityEngine.Random.Range(0.14f, 0.30f);
                    Vector3 jetDir = (dir + spread).normalized;
                    float spd = UnityEngine.Random.Range(3.8f, 7.6f) * Mathf.Clamp(eScale, 0.85f, 1.45f);
                    float vol = UnityEngine.Random.Range(0.16f, 0.44f);
                    float diam = Mathf.Pow(6f * vol * 1e-6f / 3.14159265f, 1f / 3f) * UnityEngine.Random.Range(1.05f, 1.45f);
                    demo.Droplets.Emit(exitWorld + dir * 0.018f, bodyVel + jetDir * spd, diam, vol, DropKind.Spray, srcId, 3.8f, 0f, 0.94f, 0, -1);
                }

                demo.Droplets.Emit(exitWorld + dir * 0.03f, bodyVel + dir * (1.4f * eScale) + UnityEngine.Random.insideUnitSphere * 0.25f,
                    0.12f, 0f, DropKind.Puff, srcId, 0.40f, 0f, 0.95f, 0, -1);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("BodyDeform.ExitBloodSpray", ex);
            }
            finally
            {
                Optimization.OptimizationPatches.BypassDropletThrottle = false;
            }
        }

        private static bool IsDescendantOfAny(Transform t, HashSet<Transform> roots)
        {
            Transform cur = t;
            while (cur != null)
            {
                if (roots.Contains(cur)) return true;
                cur = cur.parent;
            }
            return false;
        }

        /// <summary>
        /// Clones all SkinnedMeshRenderers on the soldier and strips every triangle bound to a severed limb (or its descendants)
        /// via ANY weight > 0.01f, scrubs residual weights, and rebinds severed bone slots in smr.bones to a safe proximal anchor
        /// so severed uniformed limbs NEVER stretch into multi-meter spikes!
        /// Locks UniformSkin LOD to near-mesh so SetCoarse(true) never restores un-clipped far geometry.
        /// </summary>
        public bool DetachLimbFromUniformSkin(ArenaTarget target, HitZone severRoot, List<HitZone> detachedParts)
        {
            if (target == null || target.Body == null || severRoot == null) return false;

            RagdollBody rag = target.Body;
            UniformSkin us = target.GetComponent<UniformSkin>() ?? rag.GetComponent<UniformSkin>();

            int tid = target.GetInstanceID();
            if (!buckets.TryGetValue(tid, out SoldierDeformBucket bucket))
            {
                EnforceMemoryBudget();
                bucket = new SoldierDeformBucket
                {
                    TargetId = tid,
                    TargetGoId = target.gameObject.GetInstanceID(),
                    BodyGoId = rag.gameObject.GetInstanceID(),
                    Target = target,
                    LastHitTime = Time.time
                };
                buckets[tid] = bucket;
            }
            bucket.LastHitTime = Time.time;
            bucket.HasThroughPerforation = true;
            bucket.HasDismemberment = true;
            perforatedGameObjectIds.Add(target.gameObject.GetInstanceID());
            perforatedGameObjectIds.Add(rag.gameObject.GetInstanceID());

            // Force near-LOD before cloning so we always clip the high-detail skinned meshes
            if (us != null)
            {
                try
                {
                    TacticalReflectionCache.UniformSetCoarse?.Invoke(us, false);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("BodyDeform.DetachSetCoarseNear", ex);
                }
            }

            var detachedTransforms = new HashSet<Transform>();
            var detachedZones = new HashSet<HitZone>();
            void RegisterDetached(HitZone hz)
            {
                if (hz == null) return;
                detachedZones.Add(hz);
                detachedTransforms.Add(hz.transform);
                Transform drawn = hz.transform.Find("Drawn bone");
                if (drawn != null) detachedTransforms.Add(drawn);
            }

            RegisterDetached(severRoot);
            if (detachedParts != null)
            {
                for (int i = 0; i < detachedParts.Count; i++)
                {
                    RegisterDetached(detachedParts[i]);
                }
            }

            // Pick a guaranteed surviving proximal anchor transform for rebinding severed bone slots
            Transform safeAnchor = null;
            if (severRoot.Joint != null && severRoot.Joint.connectedBody != null
                && !IsDescendantOfAny(severRoot.Joint.connectedBody.transform, detachedTransforms))
            {
                safeAnchor = severRoot.Joint.connectedBody.transform;
            }
            if (safeAnchor == null)
            {
                if (rag.Chest != null && !IsDescendantOfAny(rag.Chest.transform, detachedTransforms)) safeAnchor = rag.Chest.transform;
                else if (rag.Pelvis != null && !IsDescendantOfAny(rag.Pelvis.transform, detachedTransforms)) safeAnchor = rag.Pelvis.transform;
                else safeAnchor = rag.transform;
            }

            // Gather EVERY SkinnedMeshRenderer on UniformSkin, target, and RagdollBody (deduplicated)
            var allSkins = new List<SkinnedMeshRenderer>(8);
            var seenSkinIds = new HashSet<int>();
            void CollectSkin(SkinnedMeshRenderer smr)
            {
                if (smr == null || smr.sharedMesh == null) return;
                if (seenSkinIds.Add(smr.GetInstanceID())) allSkins.Add(smr);
            }
            if (us != null && us.Skins != null)
            {
                for (int s = 0; s < us.Skins.Length; s++) CollectSkin(us.Skins[s]);
            }
            SkinnedMeshRenderer[] childSkins = target.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int s = 0; s < childSkins.Length; s++) CollectSkin(childSkins[s]);
            if (rag.gameObject != target.gameObject)
            {
                SkinnedMeshRenderer[] ragSkins = rag.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int s = 0; s < ragSkins.Length; s++) CollectSkin(ragSkins[s]);
            }

            HitZone[] canonicalZones = UniformSkin.Zones(rag);
            bool spawnedSeveredUniform = false;

            for (int s = 0; s < allSkins.Count; s++)
            {
                SkinnedMeshRenderer smr = allSkins[s];
                if (smr == null || smr.sharedMesh == null) continue;

                Transform[] bones = smr.bones;
                int boneCount = (bones != null && bones.Length > 0) ? bones.Length : (canonicalZones != null ? canonicalZones.Length : 0);
                if (boneCount <= 0) continue;

                bool[] isSeveredBone = new bool[boneCount];
                bool anyMatched = false;
                int safeBoneIdx = -1;
                int severRootBoneIdx = -1;

                if (bones != null && bones.Length > 0)
                {
                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        Transform b = bones[bi];
                        if (b != null && IsDescendantOfAny(b, detachedTransforms))
                        {
                            isSeveredBone[bi] = true;
                            anyMatched = true;
                            if (severRootBoneIdx < 0 && (b == severRoot.transform || b.IsChildOf(severRoot.transform)))
                                severRootBoneIdx = bi;
                        }
                        else if (safeBoneIdx < 0 && b != null)
                        {
                            if (b == safeAnchor || (rag.Chest != null && b == rag.Chest.transform) || (rag.Pelvis != null && b == rag.Pelvis.transform))
                                safeBoneIdx = bi;
                        }
                    }
                }
                if (canonicalZones != null && boneCount == canonicalZones.Length)
                {
                    for (int zi = 0; zi < canonicalZones.Length; zi++)
                    {
                        if (canonicalZones[zi] != null && detachedZones.Contains(canonicalZones[zi]))
                        {
                            isSeveredBone[zi] = true;
                            anyMatched = true;
                            if (severRootBoneIdx < 0 && canonicalZones[zi] == severRoot)
                                severRootBoneIdx = zi;
                        }
                    }
                }
                if (severRootBoneIdx < 0)
                {
                    for (int bi = 0; bi < boneCount; bi++)
                    {
                        if (isSeveredBone[bi]) { severRootBoneIdx = bi; break; }
                    }
                }

                if (safeBoneIdx < 0)
                {
                    for (int bi = 0; bi < boneCount; bi++)
                    {
                        if (!isSeveredBone[bi]) { safeBoneIdx = bi; break; }
                    }
                }
                if (safeBoneIdx < 0) safeBoneIdx = 0;

                if (!anyMatched) continue;

                Transform[] originalBones = bones != null && bones.Length > 0 ? (Transform[])bones.Clone() : null;

                // CRITICAL ANTI-SPIKE LOCK: Rebind any severed bone slot in smr.bones (and rootBone)
                // directly to safeAnchor so NO vertex can ever physically stretch toward a flying limb!
                if (bones != null && bones.Length > 0)
                {
                    Transform[] reboundBones = (Transform[])bones.Clone();
                    for (int bi = 0; bi < reboundBones.Length && bi < boneCount; bi++)
                    {
                        if (isSeveredBone[bi]) reboundBones[bi] = safeAnchor;
                    }
                    smr.bones = reboundBones;
                }
                if (safeAnchor != null)
                {
                    smr.rootBone = safeAnchor;
                }

                int rid = smr.GetInstanceID();
                if (!bucket.SkinnedMeshes.TryGetValue(rid, out ClonedSkinnedRecord rec))
                {
                    Mesh src = smr.sharedMesh;
                    if (src == null || !src.isReadable) continue;
                    Mesh clone = Instantiate(src);
                    clone.name = src.name + "_Dismembered";
                    clone.hideFlags = HideFlags.HideAndDontSave;
                    smr.sharedMesh = clone;
                    rec = new ClonedSkinnedRecord
                    {
                        Renderer = smr,
                        OriginalMesh = src,
                        ClonedMesh = clone,
                        OriginalEnabled = smr.enabled
                    };
                    bucket.SkinnedMeshes[rid] = rec;
                }

                Mesh m = rec.ClonedMesh;
                BoneWeight[] bws = m.boneWeights;
                if (bws == null || bws.Length == 0) continue;

                bool IsSeveredVertex(int vi)
                {
                    if (vi < 0 || vi >= bws.Length) return false;
                    BoneWeight bw = bws[vi];
                    float severedWeight = 0f;
                    if (bw.weight0 > 0.01f && bw.boneIndex0 >= 0 && bw.boneIndex0 < boneCount && isSeveredBone[bw.boneIndex0]) severedWeight += bw.weight0;
                    if (bw.weight1 > 0.01f && bw.boneIndex1 >= 0 && bw.boneIndex1 < boneCount && isSeveredBone[bw.boneIndex1]) severedWeight += bw.weight1;
                    if (bw.weight2 > 0.01f && bw.boneIndex2 >= 0 && bw.boneIndex2 < boneCount && isSeveredBone[bw.boneIndex2]) severedWeight += bw.weight2;
                    if (bw.weight3 > 0.01f && bw.boneIndex3 >= 0 && bw.boneIndex3 < boneCount && isSeveredBone[bw.boneIndex3]) severedWeight += bw.weight3;
                    // Only treat vertex as severed when majority-weighted to detached limb, preventing hollowed-out gaps up the proximal stump
                    return severedWeight >= 0.45f;
                }

                int subCount = m.subMeshCount;
                var keptSubs = new List<int>[subCount];
                var severedSubs = new List<int>[subCount];
                int removedTris = 0;
                int totalKeptTris = 0;

                for (int sub = 0; sub < subCount; sub++)
                {
                    int[] tris = m.GetTriangles(sub);
                    var kept = new List<int>(tris.Length);
                    var sev = new List<int>(Mathf.Min(tris.Length, 2048));
                    for (int t = 0; t < tris.Length; t += 3)
                    {
                        int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                        if (IsSeveredVertex(i0) || IsSeveredVertex(i1) || IsSeveredVertex(i2))
                        {
                            sev.Add(i0); sev.Add(i1); sev.Add(i2);
                            removedTris++;
                            continue;
                        }
                        kept.Add(i0); kept.Add(i1); kept.Add(i2);
                    }
                    keptSubs[sub] = kept;
                    severedSubs[sub] = sev;
                    totalKeptTris += kept.Count / 3;
                }

                // Preserve real UniformSkin camo clothing & materials on the detached limb itself (no bare capsule fallback!)
                if (removedTris > 0 && severRootBoneIdx >= 0 && !DummyWarMod.TestLab.TestLabConfig.IsHeadless)
                {
                    try
                    {
                        Mesh sevMesh = Instantiate(m);
                        sevMesh.name = (m.name ?? "Uniform") + "_SeveredPart";
                        sevMesh.hideFlags = HideFlags.HideAndDontSave;

                        BoneWeight[] sevBws = sevMesh.boneWeights;
                        if (sevBws != null && sevBws.Length > 0)
                        {
                            for (int vi = 0; vi < sevBws.Length; vi++)
                            {
                                BoneWeight bw = sevBws[vi];
                                bool keep0 = bw.weight0 > 0f && bw.boneIndex0 >= 0 && bw.boneIndex0 < boneCount && isSeveredBone[bw.boneIndex0];
                                bool keep1 = bw.weight1 > 0f && bw.boneIndex1 >= 0 && bw.boneIndex1 < boneCount && isSeveredBone[bw.boneIndex1];
                                bool keep2 = bw.weight2 > 0f && bw.boneIndex2 >= 0 && bw.boneIndex2 < boneCount && isSeveredBone[bw.boneIndex2];
                                bool keep3 = bw.weight3 > 0f && bw.boneIndex3 >= 0 && bw.boneIndex3 < boneCount && isSeveredBone[bw.boneIndex3];
                                if (!keep0) { bw.weight0 = 0f; bw.boneIndex0 = severRootBoneIdx; }
                                if (!keep1) { bw.weight1 = 0f; bw.boneIndex1 = severRootBoneIdx; }
                                if (!keep2) { bw.weight2 = 0f; bw.boneIndex2 = severRootBoneIdx; }
                                if (!keep3) { bw.weight3 = 0f; bw.boneIndex3 = severRootBoneIdx; }
                                float sum = bw.weight0 + bw.weight1 + bw.weight2 + bw.weight3;
                                if (sum > 1e-4f)
                                {
                                    float inv = 1f / sum;
                                    bw.weight0 *= inv; bw.weight1 *= inv; bw.weight2 *= inv; bw.weight3 *= inv;
                                }
                                else
                                {
                                    bw.boneIndex0 = severRootBoneIdx; bw.weight0 = 1f;
                                    bw.weight1 = 0f; bw.weight2 = 0f; bw.weight3 = 0f;
                                }
                                sevBws[vi] = bw;
                            }
                            sevMesh.boneWeights = sevBws;
                        }

                        for (int sub = 0; sub < subCount; sub++)
                        {
                            sevMesh.SetTriangles(severedSubs[sub], sub, calculateBounds: false);
                        }
                        sevMesh.RecalculateBounds();

                        GameObject sevGo = new GameObject("ModSeveredUniform_" + s);
                        sevGo.layer = smr.gameObject.layer;
                        sevGo.transform.SetParent(severRoot.transform, false);
                        sevGo.transform.localPosition = Vector3.zero;
                        sevGo.transform.localRotation = Quaternion.identity;
                        sevGo.transform.localScale = Vector3.one;

                        SkinnedMeshRenderer sevSmr = sevGo.AddComponent<SkinnedMeshRenderer>();
                        sevSmr.sharedMesh = sevMesh;
                        sevSmr.sharedMaterials = smr.sharedMaterials;
                        sevSmr.shadowCastingMode = smr.shadowCastingMode;
                        sevSmr.receiveShadows = smr.receiveShadows;
                        sevSmr.lightProbeUsage = smr.lightProbeUsage;
                        sevSmr.updateWhenOffscreen = true;
                        sevSmr.rootBone = severRoot.transform;

                        if (originalBones != null && originalBones.Length > 0)
                        {
                            Transform[] sevBones = (Transform[])originalBones.Clone();
                            for (int bi = 0; bi < sevBones.Length && bi < boneCount; bi++)
                            {
                                if (!isSeveredBone[bi]) sevBones[bi] = severRoot.transform;
                            }
                            sevSmr.bones = sevBones;
                        }

                        MaterialPropertyBlock mpb = new MaterialPropertyBlock();
                        if (smr.HasPropertyBlock())
                        {
                            smr.GetPropertyBlock(mpb);
                            sevSmr.SetPropertyBlock(mpb);
                        }
                        for (int sub = 0; sub < subCount; sub++)
                        {
                            mpb.Clear();
                            smr.GetPropertyBlock(mpb, sub);
                            if (!mpb.isEmpty) sevSmr.SetPropertyBlock(mpb, sub);
                        }

                        bucket.SpawnedTunnels.Add(sevGo);
                        bucket.SpawnedTunnelMeshes.Add(sevMesh);
                        spawnedSeveredUniform = true;
                    }
                    catch (Exception ex)
                    {
                        ModDiagnostics.LogCaught("BodyDeform.SeveredUniformMesh", ex);
                    }
                }

                // Scrub EVERY residual severed-bone weight on all vertices and re-normalize remaining weights
                bool weightsDirty = false;
                for (int vi = 0; vi < bws.Length; vi++)
                {
                    BoneWeight bw = bws[vi];
                    bool hit0 = bw.weight0 > 0f && bw.boneIndex0 >= 0 && bw.boneIndex0 < boneCount && isSeveredBone[bw.boneIndex0];
                    bool hit1 = bw.weight1 > 0f && bw.boneIndex1 >= 0 && bw.boneIndex1 < boneCount && isSeveredBone[bw.boneIndex1];
                    bool hit2 = bw.weight2 > 0f && bw.boneIndex2 >= 0 && bw.boneIndex2 < boneCount && isSeveredBone[bw.boneIndex2];
                    bool hit3 = bw.weight3 > 0f && bw.boneIndex3 >= 0 && bw.boneIndex3 < boneCount && isSeveredBone[bw.boneIndex3];
                    if (!hit0 && !hit1 && !hit2 && !hit3) continue;

                    if (hit0) { bw.weight0 = 0f; bw.boneIndex0 = safeBoneIdx; }
                    if (hit1) { bw.weight1 = 0f; bw.boneIndex1 = safeBoneIdx; }
                    if (hit2) { bw.weight2 = 0f; bw.boneIndex2 = safeBoneIdx; }
                    if (hit3) { bw.weight3 = 0f; bw.boneIndex3 = safeBoneIdx; }

                    float sum = bw.weight0 + bw.weight1 + bw.weight2 + bw.weight3;
                    if (sum > 1e-4f)
                    {
                        float inv = 1f / sum;
                        bw.weight0 *= inv;
                        bw.weight1 *= inv;
                        bw.weight2 *= inv;
                        bw.weight3 *= inv;
                    }
                    else
                    {
                        bw.boneIndex0 = safeBoneIdx;
                        bw.weight0 = 1f;
                        bw.weight1 = 0f;
                        bw.weight2 = 0f;
                        bw.weight3 = 0f;
                    }
                    bws[vi] = bw;
                    weightsDirty = true;
                }

                if (removedTris <= 0 && !weightsDirty) continue;

                if (weightsDirty)
                {
                    m.boneWeights = bws;
                }

                if (removedTris > 0)
                {
                    for (int sub = 0; sub < subCount; sub++)
                    {
                        m.SetTriangles(keptSubs[sub], sub, calculateBounds: false);
                    }
                }

                if (totalKeptTris == 0)
                {
                    smr.enabled = false;
                }
                else
                {
                    m.RecalculateBounds();
                    smr.updateWhenOffscreen = true;
                    if (smr.transform.parent != null && IsDescendantOfAny(smr.transform.parent, detachedTransforms))
                    {
                        smr.transform.SetParent(safeAnchor, worldPositionStays: false);
                    }
                }
            }
            return spawnedSeveredUniform;
        }

        public static AnatomicalRegion MapRegion(BodyRegion r)
        {
            switch (r)
            {
                case BodyRegion.Head: return AnatomicalRegion.Head;
                case BodyRegion.Chest: return AnatomicalRegion.Chest;
                case BodyRegion.Pelvis: return AnatomicalRegion.Pelvis;
                case BodyRegion.Thigh: return AnatomicalRegion.Thigh;
                case BodyRegion.Shin: return AnatomicalRegion.Shin;
                case BodyRegion.UpperArm: return AnatomicalRegion.UpperArm;
                case BodyRegion.Forearm: return AnatomicalRegion.Forearm;
                case BodyRegion.Hand: return AnatomicalRegion.Hand;
                case BodyRegion.Foot: return AnatomicalRegion.Foot;
                default: return AnatomicalRegion.Chest;
            }
        }

        // =========================================================================
        //  HARMONY ENHANCEMENTS TO VANILLA FleshDamage & UniformSkin LOD GUARD
        // =========================================================================

        [HarmonyPatch(typeof(UniformSkin), "SetCoarse", new[] { typeof(bool) })]
        private static class Patch_UniformSkin_SetCoarse
        {
            private static bool Prefix(UniformSkin __instance, bool on)
            {
                // Prevent UniformSkin from swapping to an un-perforated far mesh on soldiers with through-holes!
                if (on && __instance != null && HasThroughHoleOnObject(__instance.gameObject))
                {
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(FleshDamage), nameof(FleshDamage.RegisterHit))]
        private static class Patch_FleshDamage_RegisterHit
        {
            private static void Prefix(FleshDamage __instance)
            {
                if (!ModConfig.EnableBodyDeformation.Value || __instance == null) return;
                // Keep vanilla flesh deformation crisp and localized (NO energy inflation or giant pit bloat!)
                __instance.CraterDepth = Mathf.Clamp(__instance.CraterDepth, 0.55f, 0.92f);
                __instance.ImpactPunch = Mathf.Clamp(__instance.ImpactPunch, 0.70f, 1.05f);
            }
        }

        [HarmonyPatch(typeof(FleshDamage), "Crater")]
        private static class Patch_FleshDamage_Crater
        {
            private static bool Prefix(object w)
            {
                if (!ModConfig.EnableBodyDeformation.Value || w == null) return true;
                var radiusRef = TacticalReflectionCache.FleshWoundRadiusRef;
                var exitRef = TacticalReflectionCache.FleshWoundExitRef;
                if (radiusRef != null)
                {
                    float r = radiusRef(w);
                    bool isExit = exitRef != null && exitRef(w);
                    // Prevent oversized single-hit or exit craters from puffing out unrealistic cones
                    if (!isExit && r > 0.014f)
                    {
                        radiusRef(w) = 0.014f;
                    }
                    else if (isExit && r > 0.022f)
                    {
                        radiusRef(w) = 0.022f;
                    }
                }
                else if (TacticalReflectionCache.fiFleshWoundRadius != null)
                {
                    float r = (float)TacticalReflectionCache.fiFleshWoundRadius.GetValue(w);
                    bool isExit = TacticalReflectionCache.fiFleshWoundExit != null && (bool)TacticalReflectionCache.fiFleshWoundExit.GetValue(w);
                    if (!isExit && r > 0.014f)
                    {
                        TacticalReflectionCache.fiFleshWoundRadius.SetValue(w, 0.014f);
                    }
                    else if (isExit && r > 0.022f)
                    {
                        TacticalReflectionCache.fiFleshWoundRadius.SetValue(w, 0.022f);
                    }
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(FleshDamage), "Stamp")]
        private static class Patch_FleshDamage_Stamp
        {
            private static void Prefix(object skin, Vector3 local, ref float radius, ref float blood, ref float soot)
            {
                if (!ModConfig.EnableBodyDeformation.Value || skin == null || blood <= 0.001f) return;

                HitZone zone = TacticalReflectionCache.FleshSkinZoneRef != null
                    ? TacticalReflectionCache.FleshSkinZoneRef(skin)
                    : (TacticalReflectionCache.fiFleshSkinZone != null ? TacticalReflectionCache.fiFleshSkinZone.GetValue(skin) as HitZone : null);
                if (zone == null || zone.Lost) return;

                int count = TacticalReflectionCache.GetFleshSkinWoundsCount(skin);

                if (zone.Region == BodyRegion.Head)
                {
                    if (count <= 1)
                    {
                        // Localized 1.4-2.2cm headshot wound (NEVER red paint across half the face!); preserves thin rivulets
                        if (radius > 0.022f)
                        {
                            radius = Mathf.Clamp(radius * 0.45f, 0.014f, 0.022f);
                        }
                        if (blood > 0.52f)
                        {
                            blood = 0.52f;
                        }
                    }
                    else
                    {
                        if (radius > 0.036f)
                        {
                            radius = 0.036f;
                        }
                        if (blood > 0.78f)
                        {
                            blood = 0.78f;
                        }
                    }
                }
                else
                {
                    if (count <= 1)
                    {
                        if (radius > 0.036f)
                        {
                            radius = Mathf.Clamp(radius * 0.62f, 0.022f, 0.036f);
                        }
                    }
                    else
                    {
                        if (radius > 0.058f)
                        {
                            radius = 0.058f;
                        }
                    }
                }
            }
        }
    }
}
