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
    /// Zero-GC physical exit-wound blood splatter &amp; gravity wall-drip pool:
    /// 1. Launches real ballistic blood droplets &amp; mist from the exit wound along outDir via ReconstructionDemo.Burst.
    /// 2. Casts a 1.5..3.0 m ray to walls/columns behind the victim, applies parabolic gravity drop &amp; realistic
    ///    droplet flight delay (0.01..0.26 s), and aligns pooled splatter decals to wall hit.normal with
    ///    incidence-angle tangent stretch &amp; arterial vessel scaling.
    /// 3. Uses 4 dedicated pre-sliced UV Quad meshes (100% immune to Sprites/Default ignoring _MainTex_ST!).
    /// 4. Spawns 1..3 pooled viscous gravity drips that flow down vertical walls (clamped cleanly above floor).
    /// 5. Smoothly oxidizes/darkens fresh wet blood into dried dark maroon over ~28 seconds via MaterialPropertyBlock.
    /// </summary>
    public sealed class WallBloodDecalPool : MonoBehaviour
    {
        public static WallBloodDecalPool Instance { get; private set; }

        public const int MaxDecals = 96;
        public const int MaxDrips = 48;
        private const int MaxPending = 32;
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

        private struct PendingSplatter
        {
            public bool Active;
            public float SpawnAt;
            public Collider WallCollider;
            public Vector3 Point;
            public Vector3 Normal;
            public Vector3 BulletDir;
            public WallSplatterSpec Spec;
            public bool HitMajorVessel;
        }

        private struct DecalState
        {
            public bool Active;
            public bool Fresh;
            public bool Arterial;
            public float BornAt;
            public float BaseAlpha;
        }

        private struct DripSlot
        {
            public bool Active;
            public bool Flowing;
            public bool Fresh;
            public bool Arterial;
            public float BornAt;
            public float Duration;
            public float Width;
            public float MaxLength;
            public float BaseAlpha;
            public GameObject Obj;
            public Transform Tf;
            public MeshRenderer Rend;
        }

        private GameObject poolRoot;
        private readonly Mesh[] tileQuadMeshes = new Mesh[4];
        private Mesh dripQuadMesh;
        private Texture2D sharedAtlasTex;
        private Texture2D sharedDripTex;
        private Material sharedDecalMat;
        private Material sharedDripMat;
        private MaterialPropertyBlock sharedPropBlock;

        private readonly GameObject[] slotObjects = new GameObject[MaxDecals];
        private readonly MeshFilter[] slotFilters = new MeshFilter[MaxDecals];
        private readonly MeshRenderer[] slotRenderers = new MeshRenderer[MaxDecals];
        private readonly Transform[] slotTransforms = new Transform[MaxDecals];
        private readonly DecalState[] decalStates = new DecalState[MaxDecals];

        private readonly PendingSplatter[] pendingQueue = new PendingSplatter[MaxPending];
        private readonly DripSlot[] dripSlots = new DripSlot[MaxDrips];

        private int nextSlot;
        private int nextDrip;
        private int variantCounter;
        private int activePendingCount;
        private int activeFlowingDrips;
        private float nextDryRefreshAt;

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
            for (int i = 0; i < MaxPending; i++) pendingQueue[i] = default;
            activePendingCount = 0;

            for (int i = 0; i < MaxDecals; i++)
            {
                decalStates[i] = default;
                if (slotObjects[i] != null && slotObjects[i].activeSelf)
                    slotObjects[i].SetActive(false);
            }
            nextSlot = 0;

            for (int i = 0; i < MaxDrips; i++)
            {
                dripSlots[i].Active = false;
                dripSlots[i].Flowing = false;
                dripSlots[i].Fresh = false;
                if (dripSlots[i].Obj != null && dripSlots[i].Obj.activeSelf)
                    dripSlots[i].Obj.SetActive(false);
            }
            nextDrip = 0;
            activeFlowingDrips = 0;
        }

        private void CleanupResources()
        {
            if (poolRoot != null) { Destroy(poolRoot); poolRoot = null; }
            for (int i = 0; i < MaxDecals; i++)
            {
                slotObjects[i] = null;
                slotFilters[i] = null;
                slotRenderers[i] = null;
                slotTransforms[i] = null;
                decalStates[i] = default;
            }
            for (int i = 0; i < MaxDrips; i++) dripSlots[i] = default;
            for (int i = 0; i < MaxPending; i++) pendingQueue[i] = default;
            activePendingCount = 0;
            activeFlowingDrips = 0;

            for (int i = 0; i < 4; i++)
            {
                if (tileQuadMeshes[i] != null) { Destroy(tileQuadMeshes[i]); tileQuadMeshes[i] = null; }
            }
            if (dripQuadMesh != null) { Destroy(dripQuadMesh); dripQuadMesh = null; }
            if (sharedDecalMat != null) { Destroy(sharedDecalMat); sharedDecalMat = null; }
            if (sharedDripMat != null) { Destroy(sharedDripMat); sharedDripMat = null; }
            if (sharedAtlasTex != null) { Destroy(sharedAtlasTex); sharedAtlasTex = null; }
            if (sharedDripTex != null) { Destroy(sharedDripTex); sharedDripTex = null; }
        }

        /// <summary>
        /// Emits physical air-borne exit blood spray (ReconstructionDemo.Burst) AND casts a 1.5..3.0 m
        /// splatter ray along outDir to schedule a flight-delayed, gravity-dropped wall blood decal + drips.
        /// </summary>
        public static bool TrySpawnExitSplatter(
            HitZone exitZone,
            Vector3 exitPoint,
            Vector3 outDir,
            float exitEnergy,
            in BleedProfile strongestBleed,
            bool hitMajorVessel,
            RagdollBody ignoreBody)
        {
            if (outDir.sqrMagnitude < 1e-6f) return false;
            Vector3 dir = outDir.normalized;

            // 1. Launch real ballistic airborne droplets & mist cone from the exit wound along deflected outDir!
            if (!TestLabConfig.IsHeadless && exitZone != null && ReconstructionDemo.Instance != null)
            {
                try
                {
                    float burstEnergy = Mathf.Clamp(exitEnergy * (hitMajorVessel ? 1.45f : 1.05f), 0.45f, 3.6f);
                    ReconstructionDemo.Instance.Burst(exitZone, exitPoint, dir, burstEnergy, exit: true);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("WallBloodDecalPool.ExitBurst", ex);
                }
            }

            // 2. Compute wall splatter ray range (strictly 1.5 .. 3.0 m)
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

            // Project parabolic gravity drop onto the wall surface so distant splatters land slightly below bullet line
            Vector3 impactPt = wallHit.point;
            if (spec.GravityDropM > 0.005f && Mathf.Abs(wallNormal.y) < 0.75f)
            {
                Vector3 downOnWall = Vector3.ProjectOnPlane(Vector3.down, wallNormal);
                if (downOnWall.sqrMagnitude > 1e-4f)
                {
                    downOnWall.Normalize();
                    // Make sure the dropped point still sits above any floor right beneath it
                    float drop = spec.GravityDropM;
                    if (Physics.Raycast(impactPt + wallNormal * 0.03f, downOnWall, out RaycastHit floorCheck, drop + 0.06f, WallRayMask, QueryTriggerInteraction.Ignore))
                    {
                        drop = Mathf.Max(0f, floorCheck.distance - 0.06f);
                    }
                    impactPt += downOnWall * drop;
                }
            }

            if (Instance != null)
            {
                Instance.ScheduleSplatter(wallHit.collider, impactPt, wallNormal, dir, in spec, hitMajorVessel);
            }
            return true;
        }

        private void ScheduleSplatter(Collider wallCol, Vector3 point, Vector3 normal, Vector3 bulletDir, in WallSplatterSpec spec, bool hitMajorVessel)
        {
            int slotIdx = -1;
            for (int i = 0; i < MaxPending; i++)
            {
                if (!pendingQueue[i].Active) { slotIdx = i; break; }
            }
            if (slotIdx < 0)
            {
                // Queue full -> commit immediately instead of dropping
                CommitWallSplatter(wallCol, point, normal, bulletDir, in spec, hitMajorVessel);
                return;
            }

            pendingQueue[slotIdx] = new PendingSplatter
            {
                Active = true,
                SpawnAt = Time.time + spec.FlightDelaySec,
                WallCollider = wallCol,
                Point = point,
                Normal = normal,
                BulletDir = bulletDir,
                Spec = spec,
                HitMajorVessel = hitMajorVessel
            };
            activePendingCount++;
        }

        private void Update()
        {
            if (TestLabConfig.IsHeadless) return;
            float now = Time.time;

            // 1. Deliver flight-delayed wall splatters right as airborne droplets arrive at the wall!
            if (activePendingCount > 0)
            {
                int rem = 0;
                for (int i = 0; i < MaxPending; i++)
                {
                    if (!pendingQueue[i].Active) continue;
                    if (now >= pendingQueue[i].SpawnAt)
                    {
                        PendingSplatter p = pendingQueue[i];
                        pendingQueue[i].Active = false;
                        CommitWallSplatter(p.WallCollider, p.Point, p.Normal, p.BulletDir, in p.Spec, p.HitMajorVessel);
                    }
                    else
                    {
                        rem++;
                    }
                }
                activePendingCount = rem;
            }

            // 2. Advance flowing viscous gravity drips along vertical walls
            if (activeFlowingDrips > 0)
            {
                int flowing = 0;
                for (int i = 0; i < MaxDrips; i++)
                {
                    if (!dripSlots[i].Active || !dripSlots[i].Flowing) continue;
                    ref DripSlot d = ref dripSlots[i];
                    if (d.Obj == null || d.Tf == null)
                    {
                        d.Active = false;
                        d.Flowing = false;
                        continue;
                    }
                    float elapsed = now - d.BornAt;
                    float prog = BallisticPenetrationModel.EvaluateDripRunoffProgress01(elapsed, d.Duration);
                    float curLen = Mathf.Lerp(0.025f, d.MaxLength, prog);
                    d.Tf.localScale = new Vector3(d.Width, curLen, 1f);
                    if (elapsed >= d.Duration)
                    {
                        d.Flowing = false;
                    }
                    else
                    {
                        flowing++;
                    }
                }
                activeFlowingDrips = flowing;
            }

            // 3. Smooth blood drying/oxidation darkening (4 Hz, strictly zero-GC, only touches fresh slots < 28 s!)
            if (now >= nextDryRefreshAt)
            {
                nextDryRefreshAt = now + 0.25f;
                StepBloodDrying(now);
            }
        }

        private void StepBloodDrying(float now)
        {
            if (sharedPropBlock == null) return;

            for (int i = 0; i < MaxDecals; i++)
            {
                if (!decalStates[i].Active || !decalStates[i].Fresh) continue;
                MeshRenderer mr = slotRenderers[i];
                if (mr == null) { decalStates[i].Fresh = false; continue; }

                float dry = BallisticPenetrationModel.EvaluateBloodDrying01(now - decalStates[i].BornAt, 28f);
                ApplyBloodTint(mr, decalStates[i].Arterial, decalStates[i].BaseAlpha, dry);
                if (dry >= 0.995f) decalStates[i].Fresh = false;
            }

            for (int i = 0; i < MaxDrips; i++)
            {
                if (!dripSlots[i].Active || !dripSlots[i].Fresh) continue;
                MeshRenderer mr = dripSlots[i].Rend;
                if (mr == null) { dripSlots[i].Fresh = false; continue; }

                float dry = BallisticPenetrationModel.EvaluateBloodDrying01(now - dripSlots[i].BornAt, 28f);
                ApplyBloodTint(mr, dripSlots[i].Arterial, dripSlots[i].BaseAlpha, dry);
                if (dry >= 0.995f) dripSlots[i].Fresh = false;
            }
        }

        private void ApplyBloodTint(MeshRenderer mr, bool arterial, float alpha, float dry01)
        {
            // Fresh arterial = vibrant crimson -> oxidizes to deep dried burgundy
            // Fresh venous   = rich dark red   -> oxidizes to dark dried brown-maroon
            Color freshCol = arterial
                ? new Color(0.68f, 0.032f, 0.024f, alpha)
                : new Color(0.42f, 0.020f, 0.022f, alpha);
            Color dryCol = arterial
                ? new Color(0.22f, 0.014f, 0.016f, alpha * 0.94f)
                : new Color(0.15f, 0.011f, 0.013f, alpha * 0.92f);

            sharedPropBlock.Clear();
            sharedPropBlock.SetColor("_Color", Color.Lerp(freshCol, dryCol, dry01));
            mr.SetPropertyBlock(sharedPropBlock);
        }

        private void CommitWallSplatter(Collider wallCol, Vector3 point, Vector3 normal, Vector3 dir, in WallSplatterSpec spec, bool hitMajorVessel)
        {
            TryFeedVanillaBloodSurface(wallCol, point, normal, dir, in spec);

            PlacePooledDecal(point, normal, dir, in spec, isSatellite: false);

            if (hitMajorVessel && spec.Intensity01 > 0.45f)
            {
                Vector3 tang = Vector3.ProjectOnPlane(dir, normal);
                if (tang.sqrMagnitude > 1e-4f)
                {
                    tang.Normalize();
                    WallSplatterSpec sat = spec;
                    sat.BaseSizeM *= 0.64f;
                    sat.TangentStretch = Mathf.Min(3.0f, spec.TangentStretch * 1.18f);
                    sat.Intensity01 *= 0.80f;
                    PlacePooledDecal(point + tang * (spec.BaseSizeM * 0.42f), normal, dir, in sat, isSatellite: true);
                }
            }

            // Spawn physical viscous gravity drips on vertical/sloped walls (never on flat floors!)
            if (spec.DripCount > 0 && Mathf.Abs(normal.y) < 0.55f)
            {
                SpawnGravityDrips(point, normal, in spec);
            }
        }

        private void SpawnGravityDrips(Vector3 center, Vector3 wallNormal, in WallSplatterSpec spec)
        {
            EnsurePoolInitialized();
            if (sharedDripMat == null || dripQuadMesh == null) return;

            Vector3 downOnWall = Vector3.ProjectOnPlane(Vector3.down, wallNormal);
            if (downOnWall.sqrMagnitude < 1e-4f) return;
            downOnWall.Normalize();
            Vector3 sideOnWall = Vector3.Cross(wallNormal, downOnWall).normalized;

            int count = Mathf.Clamp(spec.DripCount, 1, 3);
            for (int k = 0; k < count; k++)
            {
                float frac = count == 1 ? 0f : ((float)k / (count - 1) - 0.5f) * 2f;
                float latJitter = ((variantCounter++ & 7) / 7f - 0.5f) * 0.05f;
                float lateralOffset = frac * (spec.BaseSizeM * 0.24f) + latJitter;
                Vector3 startPt = center + sideOnWall * lateralOffset + downOnWall * (spec.BaseSizeM * 0.14f);

                // Clamp drip length cleanly above floor / baseboard so streaks never poke through floor!
                float maxLen = spec.DripMaxLengthM * (k == 0 ? 1.0f : (0.62f + 0.25f * ((variantCounter & 3) / 3f)));
                if (Physics.Raycast(startPt + wallNormal * 0.03f, downOnWall, out RaycastHit floorHit, maxLen + 0.04f, WallRayMask, QueryTriggerInteraction.Ignore))
                {
                    maxLen = Mathf.Max(0.05f, floorHit.distance - 0.02f);
                }
                if (maxLen < 0.07f) continue;

                int idx = nextDrip;
                nextDrip = (nextDrip + 1) % MaxDrips;

                ref DripSlot d = ref dripSlots[idx];
                if (d.Obj == null)
                {
                    GameObject go = new GameObject("ModWallBloodDrip_" + idx);
                    go.layer = 2;
                    go.transform.SetParent(poolRoot.transform, false);
                    MeshFilter mf = go.AddComponent<MeshFilter>();
                    mf.sharedMesh = dripQuadMesh;
                    MeshRenderer mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = sharedDripMat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.lightProbeUsage = LightProbeUsage.Off;
                    mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    d.Obj = go;
                    d.Tf = go.transform;
                    d.Rend = mr;
                }

                float zOffset = 0.0055f + (idx & 7) * 0.0004f;
                d.Tf.position = startPt + wallNormal * zOffset;
                // Local +Y points UP along wall (-downOnWall), and dripQuadMesh vertices span y = [0 .. -1] downward!
                d.Tf.rotation = Quaternion.LookRotation(-wallNormal, -downOnWall);

                float width = Mathf.Clamp(0.018f + spec.Intensity01 * 0.020f + (spec.ArterialBrightRed ? 0.008f : 0f), 0.016f, 0.052f);
                d.Width = width;
                d.MaxLength = maxLen;
                d.Duration = spec.DripDurationSec * (0.78f + 0.32f * ((k + 1) / (float)count));
                d.BornAt = Time.time;
                d.Arterial = spec.ArterialBrightRed;
                d.BaseAlpha = Mathf.Clamp(spec.Intensity01 * 0.90f, 0.34f, 0.90f);
                d.Active = true;
                d.Flowing = true;
                d.Fresh = true;

                d.Tf.localScale = new Vector3(width, 0.025f, 1f);
                ApplyBloodTint(d.Rend, d.Arterial, d.BaseAlpha, 0f);
                if (!d.Obj.activeSelf) d.Obj.SetActive(true);
                activeFlowingDrips++;
            }
        }

        private static void TryFeedVanillaBloodSurface(Collider wallCol, Vector3 point, Vector3 normal, Vector3 dir, in WallSplatterSpec spec)
        {
            if (wallCol == null) return;
            try
            {
                ReconstructionDemo demo = ReconstructionDemo.Instance;
                if (demo != null && refDemoTraces != null)
                {
                    BloodTracePool pool = refDemoTraces(demo);
                    if (pool != null)
                    {
                        float vol = Mathf.Clamp(spec.BaseSizeM * spec.Intensity01 * 0.24f, 0.04f, 0.32f);
                        pool.DepositSurface(wallCol, point, normal, dir * 6.5f, vol, spec.BaseSizeM * 0.68f);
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
            for (int t = 0; t < 4; t++)
            {
                if (tileQuadMeshes[t] == null) tileQuadMeshes[t] = BuildTileQuadMesh(t);
            }
            if (dripQuadMesh == null)
            {
                dripQuadMesh = BuildTopAnchoredDripQuadMesh();
            }
            if (sharedAtlasTex == null)
            {
                sharedAtlasTex = BuildSplatterAtlasTexture();
            }
            if (sharedDripTex == null)
            {
                sharedDripTex = BuildDripStreakTexture();
            }
            Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("Standard");
            if (sh != null)
            {
                if (sharedDecalMat == null)
                {
                    sharedDecalMat = new Material(sh)
                    {
                        name = "ModWallBloodDecalMat",
                        mainTexture = sharedAtlasTex,
                        color = Color.white,
                        hideFlags = HideFlags.HideAndDontSave
                    };
                }
                if (sharedDripMat == null)
                {
                    sharedDripMat = new Material(sh)
                    {
                        name = "ModWallBloodDripMat",
                        mainTexture = sharedDripTex,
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
            if (sharedDecalMat == null || tileQuadMeshes[0] == null) return;

            int idx = nextSlot;
            nextSlot = (nextSlot + 1) % MaxDecals;

            GameObject go = slotObjects[idx];
            MeshFilter mf = slotFilters[idx];
            MeshRenderer mr = slotRenderers[idx];
            Transform tf = slotTransforms[idx];

            if (go == null)
            {
                go = new GameObject("ModWallBlood_" + idx);
                go.layer = 2; // Ignore Raycast
                go.transform.SetParent(poolRoot.transform, false);
                mf = go.AddComponent<MeshFilter>();
                mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = sharedDecalMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                slotObjects[idx] = go;
                slotFilters[idx] = mf;
                slotRenderers[idx] = mr;
                slotTransforms[idx] = tf = go.transform;
            }

            // Pick 1 of 4 pre-sliced UV quad meshes (guaranteed single tile in Sprites/Default — zero 2x2 grid artifacts!)
            int tile = (variantCounter++ + (isSatellite ? 2 : 0)) & 3;
            mf.sharedMesh = tileQuadMeshes[tile];

            // Orient quad: local +Y aligns with bullet tangent along wall plane so grazing hits streak naturally
            Vector3 tangent = Vector3.ProjectOnPlane(bulletDir, normal);
            if (tangent.sqrMagnitude < 1e-4f)
            {
                tangent = Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.forward;
                tangent = Vector3.ProjectOnPlane(tangent, normal);
            }
            tangent.Normalize();

            float zOffset = 0.0045f + (idx & 7) * 0.00045f;
            tf.position = point + normal * zOffset;
            tf.rotation = Quaternion.LookRotation(-normal, tangent);

            float width = spec.BaseSizeM;
            float height = spec.BaseSizeM * spec.TangentStretch;
            tf.localScale = new Vector3(width, height, 1f);

            float alpha = Mathf.Clamp(spec.Intensity01 * (spec.ArterialBrightRed ? 0.94f : 0.88f), 0.30f, 0.94f);
            decalStates[idx] = new DecalState
            {
                Active = true,
                Fresh = true,
                Arterial = spec.ArterialBrightRed,
                BornAt = Time.time,
                BaseAlpha = alpha
            };
            ApplyBloodTint(mr, spec.ArterialBrightRed, alpha, 0f);

            if (!go.activeSelf) go.SetActive(true);
        }

        private static Mesh BuildTileQuadMesh(int tileIdx)
        {
            float u0 = (tileIdx & 1) * 0.5f + 0.004f;
            float v0 = ((tileIdx >> 1) & 1) * 0.5f + 0.004f;
            float u1 = u0 + 0.492f;
            float v1 = v0 + 0.492f;

            Mesh m = new Mesh { name = "ModWallBloodTile_" + tileIdx, hideFlags = HideFlags.HideAndDontSave };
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
                new Vector2(u0, v0),
                new Vector2(u1, v0),
                new Vector2(u1, v1),
                new Vector2(u0, v1)
            };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Top-anchored quad spanning y = [0 .. -1] so scaling localScale.y elongates the blood drip downward along the wall.
        /// </summary>
        private static Mesh BuildTopAnchoredDripQuadMesh()
        {
            Mesh m = new Mesh { name = "ModWallBloodDripQuad", hideFlags = HideFlags.HideAndDontSave };
            m.vertices = new[]
            {
                new Vector3(-0.5f, -1.0f, 0f),
                new Vector3( 0.5f, -1.0f, 0f),
                new Vector3( 0.5f,  0.0f, 0f),
                new Vector3(-0.5f,  0.0f, 0f)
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
        /// Generates a 128x128 2x2 atlas of 4 high-detail organic directional blood splatters
        /// (dense splash core + radial spines + elongated forward mist droplets).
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
                    float[] dropX = new float[24];
                    float[] dropY = new float[24];
                    float[] dropR = new float[24];
                    for (int d = 0; d < 24; d++)
                    {
                        seed = seed * 1664525u + 1013904223u;
                        float a = ((seed >> 8) & 0xFFFF) / 65535f * 6.2831853f;
                        seed = seed * 1664525u + 1013904223u;
                        float dist = 0.24f + ((seed >> 8) & 0xFFFF) / 65535f * 0.64f;
                        seed = seed * 1664525u + 1013904223u;
                        float rad = 0.025f + ((seed >> 8) & 0xFFFF) / 65535f * 0.062f;
                        dropX[d] = Mathf.Cos(a) * dist * 0.76f;
                        dropY[d] = Mathf.Sin(a) * dist * 0.90f + 0.07f;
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

                            float lobe = 0.34f
                                + 0.12f * Mathf.Sin(ang * (3f + tileIdx) + tileIdx * 1.3f)
                                + 0.09f * Mathf.Cos(ang * 7f - tileIdx * 0.9f)
                                + 0.06f * Mathf.Sin(ang * 13f + tileIdx * 2.1f);
                            float alpha = 0f;
                            if (r < lobe)
                            {
                                alpha = Mathf.Clamp01((lobe - r) / 0.09f);
                            }

                            for (int d = 0; d < 24; d++)
                            {
                                float dx = nx - dropX[d];
                                float dy = (ny - dropY[d]) * 0.68f;
                                float dd = Mathf.Sqrt(dx * dx + dy * dy);
                                if (dd < dropR[d])
                                {
                                    float da = Mathf.Clamp01((dropR[d] - dd) / (dropR[d] * 0.40f));
                                    if (da > alpha) alpha = da;
                                }
                            }

                            float edge = Mathf.Max(Mathf.Abs(nx), Mathf.Abs(ny));
                            if (edge > 0.86f) alpha *= Mathf.Clamp01((1f - edge) / 0.14f);

                            // Slight internal density modulation (darker core, richer splash rims)
                            byte lum = (byte)Mathf.Clamp(Mathf.RoundToInt((0.80f + 0.20f * Mathf.Clamp01(r / 0.55f)) * 255f), 170, 255);
                            byte aByte = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                            int gx = tx * Half + pxLocal;
                            int gy = ty * Half + py;
                            px[gy * S + gx] = new Color32(lum, lum, lum, aByte);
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

        /// <summary>
        /// Generates a 32x64 organic viscous blood drip texture (wider anchor at top v=1, slight sinusoidal
        /// stream wobble down the middle, rounded bulbous droplet bead at the bottom tip v=0).
        /// </summary>
        private static Texture2D BuildDripStreakTexture()
        {
            const int W = 32;
            const int H = 64;
            Color32[] px = new Color32[W * H];

            for (int y = 0; y < H; y++)
            {
                float v = (y + 0.5f) / H; // 0 = bottom droplet tip, 1 = top anchor inside main splatter
                float wobble = Mathf.Sin(v * 9.5f) * 0.08f;
                // Tear-drop bulb at bottom (v in 0..0.18), slender viscous trail (0.18..0.85), flared root at top (0.85..1.0)
                float halfW;
                if (v < 0.16f)
                {
                    float t = (v - 0.08f) / 0.08f;
                    halfW = Mathf.Sqrt(Mathf.Max(0f, 1f - t * t)) * 0.42f;
                }
                else if (v > 0.86f)
                {
                    halfW = Mathf.Lerp(0.24f, 0.52f, (v - 0.86f) / 0.14f);
                }
                else
                {
                    halfW = 0.22f + 0.05f * Mathf.Sin(v * 14f);
                }

                for (int x = 0; x < W; x++)
                {
                    float u = (x + 0.5f) / W * 2f - 1f;
                    float dist = Mathf.Abs(u - wobble);
                    float alpha = halfW > 0.01f ? Mathf.Clamp01((halfW - dist) / 0.12f) : 0f;
                    if (v > 0.94f) alpha *= Mathf.Clamp01((1f - v) / 0.06f);

                    // Slightly thicker/darker bead at the bottom droplet head
                    byte lum = (byte)(v < 0.18f ? 215 : 245);
                    byte aByte = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                    px[y * W + x] = new Color32(lum, lum, lum, aByte);
                }
            }

            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true);
            tex.name = "ModWallBloodDripTex";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.SetPixels32(px);
            tex.Apply(true, false);
            return tex;
        }
    }
}
