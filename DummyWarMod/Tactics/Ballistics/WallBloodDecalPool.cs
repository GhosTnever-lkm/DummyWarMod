using System;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.TestLab;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics.TerminalBallistics
{
    /// <summary>
    /// Zero-GC ring-buffered exit-wound wall blood splatter pool:
    /// - Casts a 1.5..3.0 m ray from the analytical exit wound along the bullet vector.
    /// - Spawns a pooled quad decal aligned to wall hit.normal &amp; elongated along the bullet tangent
    ///   according to wall incidence angle and severed blood-vessel profile.
    /// - Uses 1 shared Material, 1 procedural 2x2 splatter atlas Texture2D, 1 shared Quad Mesh,
    ///   MaterialPropertyBlock per slot, zero shadows, and cleans up cleanly on F2 / scene reload.
    /// </summary>
    public sealed class WallBloodDecalPool : MonoBehaviour
    {
        public static WallBloodDecalPool Instance { get; private set; }

        public const int MaxDecals = 96;
        private const int WallRayMask = ~((1 << 2) | (1 << 8) | (1 << AnatomyZoneCollider.AnatomyLayer));

        private static readonly RaycastHit[] wallRayBuf = new RaycastHit[16];
        private static readonly FieldInfo fiDemoTraces = AccessTools.Field(typeof(ReconstructionDemo), "traces");
        private static readonly AccessTools.FieldRef<ReconstructionDemo, BloodTracePool> refDemoTraces = BindTracesRef();

        private static AccessTools.FieldRef<ReconstructionDemo, BloodTracePool> BindTracesRef()
        {
            if (fiDemoTraces == null) return null;
            try { return AccessTools.FieldRefAccess<ReconstructionDemo, BloodTracePool>(fiDemoTraces); }
            catch (Exception ex) { ModDiagnostics.LogCaught("WallBloodDecalPool.BindTraces", ex); return null; }
        }

        private GameObject poolRoot;
        private Mesh sharedQuadMesh;
        private Texture2D sharedAtlasTex;
        private Material sharedDecalMat;
        private MaterialPropertyBlock sharedPropBlock;

        private readonly GameObject[] slotObjects = new GameObject[MaxDecals];
        private readonly MeshRenderer[] slotRenderers = new MeshRenderer[MaxDecals];
        private readonly Transform[] slotTransforms = new Transform[MaxDecals];
        private int nextSlot;
        private int variantCounter;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            CleanupResources();
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                ClearAllDecals();
            }
        }

        public static void ClearAllDecalsStatic()
        {
            Instance?.ClearAllDecals();
        }

        public void ClearAllDecals()
        {
            for (int i = 0; i < MaxDecals; i++)
            {
                if (slotObjects[i] != null && slotObjects[i].activeSelf)
                {
                    slotObjects[i].SetActive(false);
                }
            }
            nextSlot = 0;
        }

        private void CleanupResources()
        {
            if (poolRoot != null) { Destroy(poolRoot); poolRoot = null; }
            for (int i = 0; i < MaxDecals; i++)
            {
                slotObjects[i] = null;
                slotRenderers[i] = null;
                slotTransforms[i] = null;
            }
            if (sharedQuadMesh != null) { Destroy(sharedQuadMesh); sharedQuadMesh = null; }
            if (sharedDecalMat != null) { Destroy(sharedDecalMat); sharedDecalMat = null; }
            if (sharedAtlasTex != null) { Destroy(sharedAtlasTex); sharedAtlasTex = null; }
        }

        /// <summary>
        /// Casts a 1.5..3.0 m exit-wound splatter ray along outDir and deposits a pooled angle-stretched
        /// blood decal on the struck wall/surface, scaling size &amp; arterial vibrancy by hit vessels.
        /// </summary>
        public static bool TrySpawnExitSplatter(
            Vector3 exitPoint,
            Vector3 outDir,
            float exitEnergy,
            in BleedProfile strongestBleed,
            bool hitMajorVessel,
            RagdollBody ignoreBody)
        {
            if (outDir.sqrMagnitude < 1e-6f) return false;
            Vector3 dir = outDir.normalized;

            // Compute ray range (strictly 1.5 .. 3.0 m)
            WallSplatterSpec probe = BallisticPenetrationModel.EvaluateWallSplatter(
                exitEnergy, 1.0f, 1.0f, in strongestBleed, hitMajorVessel);
            if (!probe.ShouldCastWall) return false;

            float maxDist = probe.MaxRayDistanceM;
            Vector3 origin = exitPoint + dir * 0.03f;
            int hits = Physics.RaycastNonAlloc(origin, dir, wallRayBuf, maxDist, WallRayMask, QueryTriggerInteraction.Ignore);
            if (hits <= 0) return false;

            int bestIdx = -1;
            float bestDist = float.MaxValue;
            for (int i = 0; i < hits; i++)
            {
                RaycastHit h = wallRayBuf[i];
                if (h.collider == null || h.distance < 0.03f || h.distance >= bestDist) continue;
                HitZone hz = ShotQuery.ZoneOf(h.collider);
                if (hz != null) continue; // Only walls / floors / solid props, never another soldier
                if (h.collider.GetComponentInParent<CarriedRifle>() != null) continue;
                bestDist = h.distance;
                bestIdx = i;
            }
            if (bestIdx < 0) return false;

            RaycastHit wallHit = wallRayBuf[bestIdx];
            Vector3 wallNormal = wallHit.normal.sqrMagnitude > 1e-4f ? wallHit.normal.normalized : -dir;
            float cosAngle = Mathf.Abs(Vector3.Dot(dir, -wallNormal));

            WallSplatterSpec spec = BallisticPenetrationModel.EvaluateWallSplatter(
                exitEnergy, wallHit.distance, cosAngle, in strongestBleed, hitMajorVessel);
            if (spec.BaseSizeM <= 0.01f) return false;

            TacticalTelemetry.WallBloodDecalsSpawned++;

            if (TestLabConfig.IsHeadless) return true;

            // Also feed vanilla BloodTracePool / BloodSheets if available for seamless ground/wall continuity
            TryFeedVanillaBloodSurface(wallHit, dir, in spec);

            if (Instance != null)
            {
                Instance.PlacePooledDecal(wallHit.point, wallNormal, dir, in spec, isSatellite: false);
                if (hitMajorVessel && spec.Intensity01 > 0.50f)
                {
                    // Arterial spray creates a slightly offset directional streak mist along the wall tangent
                    Vector3 tang = Vector3.ProjectOnPlane(dir, wallNormal);
                    if (tang.sqrMagnitude > 1e-4f)
                    {
                        tang.Normalize();
                        WallSplatterSpec sat = spec;
                        sat.BaseSizeM *= 0.62f;
                        sat.TangentStretch = Mathf.Min(3.0f, spec.TangentStretch * 1.18f);
                        sat.Intensity01 *= 0.78f;
                        Instance.PlacePooledDecal(wallHit.point + tang * (spec.BaseSizeM * 0.42f), wallNormal, dir, in sat, isSatellite: true);
                    }
                }
            }
            return true;
        }

        private static void TryFeedVanillaBloodSurface(RaycastHit wallHit, Vector3 dir, in WallSplatterSpec spec)
        {
            try
            {
                ReconstructionDemo demo = ReconstructionDemo.Instance;
                if (demo != null && refDemoTraces != null)
                {
                    BloodTracePool pool = refDemoTraces(demo);
                    if (pool != null)
                    {
                        float vol = Mathf.Clamp(spec.BaseSizeM * spec.Intensity01 * 0.22f, 0.03f, 0.28f);
                        pool.DepositSurface(wallHit.collider, wallHit.point, wallHit.normal, dir * 5.5f, vol, spec.BaseSizeM * 0.65f);
                    }
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("WallBloodDecalPool.FeedVanilla", ex);
            }
        }

        private void EnsurePoolInitialized()
        {
            if (poolRoot == null)
            {
                poolRoot = new GameObject("ModWallBloodDecalPool");
                DontDestroyOnLoad(poolRoot);
                poolRoot.hideFlags = HideFlags.HideAndDontSave;
            }
            if (sharedQuadMesh == null)
            {
                sharedQuadMesh = BuildUnitQuadMesh();
            }
            if (sharedAtlasTex == null)
            {
                sharedAtlasTex = BuildSplatterAtlasTexture();
            }
            if (sharedDecalMat == null)
            {
                Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("Standard");
                if (sh != null)
                {
                    sharedDecalMat = new Material(sh)
                    {
                        name = "ModWallBloodDecalMat",
                        mainTexture = sharedAtlasTex,
                        color = Color.white,
                        hideFlags = HideFlags.HideAndDontSave
                    };
                }
            }
            if (sharedPropBlock == null)
            {
                sharedPropBlock = new MaterialPropertyBlock();
            }
        }

        private void PlacePooledDecal(Vector3 point, Vector3 normal, Vector3 bulletDir, in WallSplatterSpec spec, bool isSatellite)
        {
            EnsurePoolInitialized();
            if (sharedDecalMat == null || sharedQuadMesh == null) return;

            int idx = nextSlot;
            nextSlot = (nextSlot + 1) % MaxDecals;

            GameObject go = slotObjects[idx];
            MeshRenderer mr = slotRenderers[idx];
            Transform tf = slotTransforms[idx];

            if (go == null)
            {
                go = new GameObject("ModWallBlood_" + idx);
                go.layer = 2; // Ignore Raycast
                go.transform.SetParent(poolRoot.transform, false);
                MeshFilter mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = sharedQuadMesh;
                mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = sharedDecalMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                slotObjects[idx] = go;
                slotRenderers[idx] = mr;
                slotTransforms[idx] = tf = go.transform;
            }

            // Orient quad: local +Z faces along wall normal, local +Y aligns with bullet tangent along wall plane
            Vector3 tangent = Vector3.ProjectOnPlane(bulletDir, normal);
            if (tangent.sqrMagnitude < 1e-4f)
            {
                tangent = Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.forward;
                tangent = Vector3.ProjectOnPlane(tangent, normal);
            }
            tangent.Normalize();

            // Slight per-slot normal offset prevents Z-fighting when multiple splatters overlap on the same wall
            float zOffset = 0.0045f + (idx & 7) * 0.0005f;
            tf.position = point + normal * zOffset;
            // Unity Quad front face points along -Z, so LookRotation(-normal, tangent) faces cleanly outward along +normal
            tf.rotation = Quaternion.LookRotation(-normal, tangent);

            float width = spec.BaseSizeM;
            float height = spec.BaseSizeM * spec.TangentStretch;
            tf.localScale = new Vector3(width, height, 1f);

            // Pick 1 of 4 procedural splatter tiles in the 2x2 atlas via _MainTex_ST (zero extra textures/materials!)
            int tile = (variantCounter++ + (isSatellite ? 2 : 0)) & 3;
            float ox = (tile & 1) * 0.5f;
            float oy = ((tile >> 1) & 1) * 0.5f;

            // Arterial hits are brighter oxygen-rich crimson; venous/tissue hits are deeper dark maroon
            Color tint = spec.ArterialBrightRed
                ? new Color(0.56f, 0.032f, 0.028f, Mathf.Clamp(spec.Intensity01 * 0.92f, 0.30f, 0.92f))
                : new Color(0.32f, 0.018f, 0.020f, Mathf.Clamp(spec.Intensity01 * 0.86f, 0.28f, 0.86f));

            sharedPropBlock.Clear();
            sharedPropBlock.SetColor("_Color", tint);
            sharedPropBlock.SetVector("_MainTex_ST", new Vector4(0.5f, 0.5f, ox, oy));
            mr.SetPropertyBlock(sharedPropBlock);

            if (!go.activeSelf) go.SetActive(true);
        }

        private static Mesh BuildUnitQuadMesh()
        {
            Mesh m = new Mesh { name = "ModWallBloodQuad", hideFlags = HideFlags.HideAndDontSave };
            m.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f)
            };
            m.normals = new[]
            {
                new Vector3(0f, 0f, -1f),
                new Vector3(0f, 0f, -1f),
                new Vector3(0f, 0f, -1f),
                new Vector3(0f, 0f, -1f)
            };
            m.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Generates a 128x128 2x2 atlas of 4 organic directional blood-splatter masks (white RGB + shaped alpha)
        /// tinted at runtime via MaterialPropertyBlock _Color.
        /// </summary>
        private static Texture2D BuildSplatterAtlasTexture()
        {
            const int S = 128;
            const int Half = 64;
            Color32[] px = new Color32[S * S];
            for (int ty = 0; ty < 2; ty++)
            {
                for (int tx = 0; tx < 2; tx++)
                {
                    int tileIdx = ty * 2 + tx;
                    uint seed = (uint)(0x51A7E11u + tileIdx * 0x1B873593u);
                    // Pre-generate 18 directional satellite droplets per tile
                    float[] dropX = new float[18];
                    float[] dropY = new float[18];
                    float[] dropR = new float[18];
                    for (int d = 0; d < 18; d++)
                    {
                        seed = seed * 1664525u + 1013904223u;
                        float a = ((seed >> 8) & 0xFFFF) / 65535f * 6.2831853f;
                        seed = seed * 1664525u + 1013904223u;
                        float dist = 0.22f + ((seed >> 8) & 0xFFFF) / 65535f * 0.62f;
                        seed = seed * 1664525u + 1013904223u;
                        float rad = 0.032f + ((seed >> 8) & 0xFFFF) / 65535f * 0.068f;
                        dropX[d] = Mathf.Cos(a) * dist * 0.78f;
                        dropY[d] = Mathf.Sin(a) * dist * 0.92f + 0.08f; // slight upward/forward spray bias
                        dropR[d] = rad;
                    }

                    for (int py = 0; py < Half; py++)
                    {
                        float ny = (py + 0.5f) / Half * 2f - 1f;
                        for (int pxLocal = 0; pxLocal < Half; pxLocal++)
                        {
                            float nx = (pxLocal + 0.5f) / Half * 2f - 1f;
                            float r = Mathf.Sqrt(nx * nx + ny * ny);
                            float ang = Mathf.Atan2(ny, nx);

                            // Organic star-like splatter core with directional rays
                            float lobe = 0.36f
                                + 0.11f * Mathf.Sin(ang * (3f + tileIdx) + tileIdx * 1.3f)
                                + 0.08f * Mathf.Cos(ang * 7f - tileIdx * 0.9f)
                                + 0.05f * Mathf.Sin(ang * 13f + tileIdx * 2.1f);
                            float alpha = 0f;
                            if (r < lobe)
                            {
                                alpha = Mathf.Clamp01((lobe - r) / 0.12f);
                            }

                            // Add directional mist droplets
                            for (int d = 0; d < 18; d++)
                            {
                                float dx = nx - dropX[d];
                                float dy = (ny - dropY[d]) * 0.72f;
                                float dd = Mathf.Sqrt(dx * dx + dy * dy);
                                if (dd < dropR[d])
                                {
                                    float da = Mathf.Clamp01((dropR[d] - dd) / (dropR[d] * 0.45f));
                                    if (da > alpha) alpha = da;
                                }
                            }

                            // Soft vignette inside tile edge so UV clamping never creates box seams
                            float edge = Mathf.Max(Mathf.Abs(nx), Mathf.Abs(ny));
                            if (edge > 0.88f) alpha *= Mathf.Clamp01((1f - edge) / 0.12f);

                            byte aByte = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                            int gx = tx * Half + pxLocal;
                            int gy = ty * Half + py;
                            px[gy * S + gx] = new Color32(255, 255, 255, aByte);
                        }
                    }
                }
            }

            Texture2D tex = new Texture2D(S, S, TextureFormat.RGBA32, true);
            tex.name = "ModWallBloodAtlas";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.SetPixels32(px);
            tex.Apply(true, false);
            return tex;
        }
    }
}
