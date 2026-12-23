using System;
using System.Collections.Generic;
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
    /// Zero-GC 5-layer physical blood splatter, mist, wall-drip, expanding death-pool &amp; bloody-footprint system:
    /// 1. Volumetric impact blood mist (DropKind.Puff) + high-velocity airborne spray cone (Burst + DropKind.Spray).
    /// 2. Flight-delayed, gravity-dropped multi-cluster wall blood splatters (1.5..3.0 m) using 4 dedicated
    ///    pre-sliced UV quad meshes (immune to Sprites/Default ignoring _MainTex_ST) + 1..2 satellite sprays.
    /// 3. Directional floor/asphalt splatters on open ground when bullets exit without a close wall behind.
    /// 4. Viscous vertical wall gravity drips (56 slots, clamped cleanly above floor) &amp; 28 s oxidation/drying curve.
    /// 5. Expanding dark-crimson death blood pools beneath fallen corpses (24 slots) + fading bloody boot footprints
    ///    (48 slots) when nearby living soldiers walk through wet blood puddles!
    /// </summary>
    public sealed class WallBloodDecalPool : MonoBehaviour
    {
        public static WallBloodDecalPool Instance { get; private set; }

        public const int MaxDecals = 128;
        public const int MaxDrips = 56;
        public const int MaxDeathPools = 24;
        public const int MaxFootprints = 48;
        private const int MaxPending = 40;
        private const int MaxWetFloorSpots = 32;
        private const int MaxTrackedWalkers = 16;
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
            public bool IsFloorDirectional;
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

        private struct DeathPoolSlot
        {
            public bool Active;
            public bool Placed;
            public bool Expanding;
            public bool Fresh;
            public bool HighVolume;
            public ArenaTarget Target;
            public float PlaceAt;
            public float BornAt;
            public float Duration;
            public float StartDiam;
            public float MaxDiam;
            public float BaseAlpha;
            public GameObject Obj;
            public Transform Tf;
            public MeshRenderer Rend;
        }

        private struct WetFloorSpot
        {
            public bool Active;
            public Vector3 Position;
            public float RadiusSq;
            public float WetUntil;
        }

        private struct FootprintSlot
        {
            public bool Active;
            public bool Fresh;
            public float BornAt;
            public float BaseAlpha;
            public GameObject Obj;
            public Transform Tf;
            public MeshRenderer Rend;
        }

        private struct BloodyWalkerState
        {
            public int BrainId;
            public int StepsLeft;
            public int StepIndex;
            public bool NextLeftFoot;
            public Vector3 LastStepPos;
            public float ExpiresAt;
        }

        private GameObject poolRoot;
        private readonly Mesh[] tileQuadMeshes = new Mesh[4];
        private Mesh dripQuadMesh;
        private Mesh fullUnitQuadMesh;
        private Texture2D sharedAtlasTex;
        private Texture2D sharedDripTex;
        private Texture2D sharedPoolTex;
        private Texture2D sharedBootTex;
        private Material sharedDecalMat;
        private Material sharedDripMat;
        private Material sharedPoolMat;
        private Material sharedBootMat;
        private MaterialPropertyBlock sharedPropBlock;

        private readonly GameObject[] slotObjects = new GameObject[MaxDecals];
        private readonly MeshFilter[] slotFilters = new MeshFilter[MaxDecals];
        private readonly MeshRenderer[] slotRenderers = new MeshRenderer[MaxDecals];
        private readonly Transform[] slotTransforms = new Transform[MaxDecals];
        private readonly DecalState[] decalStates = new DecalState[MaxDecals];

        private readonly PendingSplatter[] pendingQueue = new PendingSplatter[MaxPending];
        private readonly DripSlot[] dripSlots = new DripSlot[MaxDrips];
        private readonly DeathPoolSlot[] deathPoolSlots = new DeathPoolSlot[MaxDeathPools];
        private readonly WetFloorSpot[] wetFloorSpots = new WetFloorSpot[MaxWetFloorSpots];
        private readonly FootprintSlot[] footprintSlots = new FootprintSlot[MaxFootprints];
        private readonly BloodyWalkerState[] bloodyWalkers = new BloodyWalkerState[MaxTrackedWalkers];

        private int nextSlot;
        private int nextDrip;
        private int nextDeathPool;
        private int nextWetSpot;
        private int nextFootprint;
        private int variantCounter;
        private int activePendingCount;
        private int activeFlowingDrips;
        private int activeDeathPoolsCount;
        private int activeWetSpotsCount;
        private float nextDryRefreshAt;
        private float nextFootprintCheckAt;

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

        public static void WarmupAssetsStatic()
        {
            Instance?.WarmupAssets();
        }

        /// <summary>
        /// Eagerly creates shared mipmapped blood textures, quad meshes, and materials
        /// outside combat so the first hit/explosion does not stall on Texture2D.Apply(true, false).
        /// </summary>
        public void WarmupAssets()
        {
            if (TestLabConfig.IsHeadless || Application.isBatchMode) return;
            EnsurePoolInitialized();
        }

        public void SpawnDirectSurfaceSplatter(Vector3 point, Vector3 normal, Vector3 dir, bool arterial, bool heavy)
        {
            if (TestLabConfig.IsHeadless || Application.isBatchMode) return;
            WallSplatterSpec spec = new WallSplatterSpec
            {
                ShouldCastWall = true,
                MaxRayDistanceM = 2.3f,
                FlightDelaySec = 0f,
                GravityDropM = 0f,
                BaseSizeM = heavy ? 0.28f : 0.14f,
                TangentStretch = heavy ? 1.35f : 1.10f,
                Intensity01 = arterial ? 0.88f : 0.72f,
                ArterialBrightRed = arterial,
                DripCount = heavy && Mathf.Abs(normal.y) < 0.35f ? 1 : 0,
                DripMaxLengthM = heavy ? 0.38f : 0.18f,
                DripDurationSec = 4.5f
            };
            bool isFloor = normal.y > 0.65f;
            CommitWallSplatter(null, point, normal, dir, in spec, arterial, isFloor);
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

            for (int i = 0; i < MaxDeathPools; i++)
            {
                deathPoolSlots[i].Active = false;
                deathPoolSlots[i].Placed = false;
                deathPoolSlots[i].Expanding = false;
                deathPoolSlots[i].Fresh = false;
                deathPoolSlots[i].Target = null;
                if (deathPoolSlots[i].Obj != null && deathPoolSlots[i].Obj.activeSelf)
                    deathPoolSlots[i].Obj.SetActive(false);
            }
            nextDeathPool = 0;
            activeDeathPoolsCount = 0;

            for (int i = 0; i < MaxWetFloorSpots; i++) wetFloorSpots[i] = default;
            nextWetSpot = 0;
            activeWetSpotsCount = 0;

            for (int i = 0; i < MaxFootprints; i++)
            {
                footprintSlots[i].Active = false;
                footprintSlots[i].Fresh = false;
                if (footprintSlots[i].Obj != null && footprintSlots[i].Obj.activeSelf)
                    footprintSlots[i].Obj.SetActive(false);
            }
            nextFootprint = 0;

            for (int i = 0; i < MaxTrackedWalkers; i++) bloodyWalkers[i] = default;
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
            for (int i = 0; i < MaxDeathPools; i++) deathPoolSlots[i] = default;
            for (int i = 0; i < MaxWetFloorSpots; i++) wetFloorSpots[i] = default;
            for (int i = 0; i < MaxFootprints; i++) footprintSlots[i] = default;
            for (int i = 0; i < MaxTrackedWalkers; i++) bloodyWalkers[i] = default;
            for (int i = 0; i < MaxPending; i++) pendingQueue[i] = default;
            activePendingCount = 0;
            activeFlowingDrips = 0;
            activeDeathPoolsCount = 0;
            activeWetSpotsCount = 0;

            for (int i = 0; i < 4; i++)
            {
                if (tileQuadMeshes[i] != null) { Destroy(tileQuadMeshes[i]); tileQuadMeshes[i] = null; }
            }
            if (dripQuadMesh != null) { Destroy(dripQuadMesh); dripQuadMesh = null; }
            if (fullUnitQuadMesh != null) { Destroy(fullUnitQuadMesh); fullUnitQuadMesh = null; }
            if (sharedDecalMat != null) { Destroy(sharedDecalMat); sharedDecalMat = null; }
            if (sharedDripMat != null) { Destroy(sharedDripMat); sharedDripMat = null; }
            if (sharedPoolMat != null) { Destroy(sharedPoolMat); sharedPoolMat = null; }
            if (sharedBootMat != null) { Destroy(sharedBootMat); sharedBootMat = null; }
            if (sharedAtlasTex != null) { Destroy(sharedAtlasTex); sharedAtlasTex = null; }
            if (sharedDripTex != null) { Destroy(sharedDripTex); sharedDripTex = null; }
            if (sharedPoolTex != null) { Destroy(sharedPoolTex); sharedPoolTex = null; }
            if (sharedBootTex != null) { Destroy(sharedBootTex); sharedBootTex = null; }
        }

        // =========================================================================
        //  PUBLIC ENTRY POINTS: EXIT SPLATTER + MIST + EXPANDING CORPSE BLOOD POOL
        // =========================================================================

        /// <summary>
        /// Emits volumetric impact blood mist + airborne droplet cone (ReconstructionDemo.Burst &amp; Droplets),
        /// casts a 1.5..3.0 m splatter ray to walls behind the victim (multi-cluster + vertical drips), AND
        /// casts a downward-angled ballistic floor splatter ray on open ground or heavy/vessel wounds.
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

            // 1. Volumetric red impact blood mist + high-velocity flying spray droplets right behind exit wound!
            if (!TestLabConfig.IsHeadless && !Application.isBatchMode && exitZone != null && ReconstructionDemo.Instance != null)
            {
                EmitImpactBloodMist(exitZone, exitPoint, dir, exitEnergy, hitMajorVessel || strongestBleed.IsArterial);
            }

            // 2. Compute wall splatter ray range (strictly 1.5 .. 3.0 m)
            WallSplatterSpec probe = BallisticPenetrationModel.EvaluateWallSplatter(
                exitEnergy, 1.0f, 1.0f, in strongestBleed, hitMajorVessel);
            if (!probe.ShouldCastWall) return false;

            float maxDist = probe.MaxRayDistanceM;
            Vector3 origin = exitPoint + dir * 0.03f;
            bool spawnedAny = false;

            if (TryFindSolidSurfaceHit(origin, dir, maxDist, out RaycastHit wallHit))
            {
                Vector3 wallNormal = wallHit.normal.sqrMagnitude > 1e-4f ? wallHit.normal.normalized : -dir;
                float cosAngle = Mathf.Abs(Vector3.Dot(dir, -wallNormal));

                WallSplatterSpec spec = BallisticPenetrationModel.EvaluateWallSplatter(
                    exitEnergy, wallHit.distance, cosAngle, in strongestBleed, hitMajorVessel);
                if (spec.BaseSizeM > 0.01f)
                {
                    TacticalTelemetry.WallBloodDecalsSpawned++;
                    spawnedAny = true;

                    if (!TestLabConfig.IsHeadless)
                    {
                        Vector3 impactPt = ApplyGravityDropOnWall(wallHit.point, wallNormal, spec.GravityDropM);
                        Instance?.ScheduleSplatter(wallHit.collider, impactPt, wallNormal, dir, in spec, hitMajorVessel, isFloorDirectional: wallNormal.y >= 0.72f);
                    }
                }
            }

            // 3. Directional floor/asphalt blood splatter when shooting in open areas (no wall behind) OR on heavy/arterial hits!
            bool headOrHeavy = hitMajorVessel || strongestBleed.IsArterial || exitEnergy >= 1.15f
                || (exitZone != null && exitZone.Region == BodyRegion.Head);
            if (!TestLabConfig.IsHeadless && !Application.isBatchMode && (!spawnedAny || headOrHeavy))
            {
                Vector3 floorRayDir = (dir * 0.70f + Vector3.down * 0.71f).normalized;
                if (TryFindSolidSurfaceHit(origin, floorRayDir, 2.9f, out RaycastHit floorHit)
                    && floorHit.normal.y >= 0.72f)
                {
                    WallSplatterSpec floorSpec = BallisticPenetrationModel.EvaluateWallSplatter(
                        exitEnergy * 0.92f, floorHit.distance, 0.58f, in strongestBleed, hitMajorVessel);
                    if (floorSpec.BaseSizeM > 0.01f)
                    {
                        floorSpec.BaseSizeM = Mathf.Clamp(floorSpec.BaseSizeM * 1.14f, 0.24f, 0.88f);
                        floorSpec.TangentStretch = Mathf.Clamp(floorSpec.TangentStretch * 0.85f, 1.15f, 2.05f);
                        floorSpec.DripCount = 0; // No vertical drips on horizontal floors
                        Instance?.ScheduleSplatter(floorHit.collider, floorHit.point, floorHit.normal.normalized, dir, in floorSpec, hitMajorVessel, isFloorDirectional: true);
                        spawnedAny = true;
                    }
                }
            }

            return spawnedAny;
        }

        /// <summary>
        /// Schedules a slowly expanding dark-crimson blood puddle beneath a newly killed soldier once they settle.
        /// </summary>
        public static void RegisterDeathBloodPool(ArenaTarget target, bool highVolume)
        {
            if (Instance == null || target == null || target.Body == null) return;
            if (TestLabConfig.IsHeadless || Application.isBatchMode) return;
            Instance.AddDeathPoolInternal(target, highVolume);
        }

        private static void EmitImpactBloodMist(HitZone exitZone, Vector3 exitPoint, Vector3 dir, float exitEnergy, bool arterial)
        {
            ReconstructionDemo demo = ReconstructionDemo.Instance;
            if (demo == null) return;

            try
            {
                float burstEnergy = Mathf.Clamp(exitEnergy * (arterial ? 1.50f : 1.15f), 0.50f, 3.8f);
                demo.Burst(exitZone, exitPoint, dir, burstEnergy, exit: true);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("WallBloodDecalPool.ExitBurst", ex);
            }

            if (demo.Droplets == null) return;

            int srcId = exitZone.Owner != null ? exitZone.Owner.GetInstanceID() : exitZone.GetInstanceID();
            Vector3 bodyVel = exitZone.Body != null ? Vector3.ClampMagnitude(exitZone.Body.velocity, 4.5f) : Vector3.zero;
            bool isHead = exitZone.Region == BodyRegion.Head;
            int puffCount = (arterial || isHead) ? 4 : 3;
            int sprayCount = (arterial || isHead) ? 9 : 6;

            Optimization.OptimizationPatches.BypassDropletThrottle = true;
            try
            {
                // Volumetric crimson mist bloom right behind exit point (signature Ashfront impact silhouette!)
                for (int p = 0; p < puffCount; p++)
                {
                    float puffSize = UnityEngine.Random.Range(isHead || arterial ? 0.17f : 0.13f, isHead || arterial ? 0.30f : 0.23f);
                    float puffSpd = UnityEngine.Random.Range(1.2f, 3.5f);
                    Vector3 vel = bodyVel + (dir + UnityEngine.Random.insideUnitSphere * 0.34f).normalized * puffSpd;
                    demo.Droplets.Emit(exitPoint + dir * (0.03f + p * 0.02f), vel, puffSize, 0f, DropKind.Puff,
                        srcId, UnityEngine.Random.Range(0.42f, 0.68f), 0f, arterial ? 0.98f : 0.88f, 0, -1);
                }

                // High-contrast crisp flying blood droplets arching toward walls & floor
                for (int s = 0; s < sprayCount; s++)
                {
                    Vector3 jet = (dir + UnityEngine.Random.insideUnitSphere * 0.30f + Vector3.up * 0.08f).normalized;
                    float spd = UnityEngine.Random.Range(2.6f, arterial ? 7.4f : 5.6f);
                    float vol = UnityEngine.Random.Range(0.18f, 0.46f);
                    float diam = Mathf.Pow(6f * vol * 1e-6f / 3.14159265f, 1f / 3f) * UnityEngine.Random.Range(1.15f, 1.48f);
                    demo.Droplets.Emit(exitPoint + dir * 0.02f, bodyVel + jet * spd, diam, vol, DropKind.Spray,
                        srcId, 3.8f, 0f, arterial ? 0.98f : 0.90f, 0, -1);
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("WallBloodDecalPool.ImpactMist", ex);
            }
            finally
            {
                Optimization.OptimizationPatches.BypassDropletThrottle = false;
            }
        }

        private static bool TryFindSolidSurfaceHit(Vector3 origin, Vector3 dir, float maxDist, out RaycastHit bestHit)
        {
            bestHit = default;
            int hits = Physics.RaycastNonAlloc(origin, dir, wallRayBuf, maxDist, WallRayMask, QueryTriggerInteraction.Ignore);
            if (hits <= 0) return false;

            int bestIdx = -1;
            float bestDist = float.MaxValue;
            for (int i = 0; i < hits; i++)
            {
                RaycastHit h = wallRayBuf[i];
                if (h.collider == null || h.distance < 0.03f || h.distance >= bestDist) continue;
                HitZone hz = ShotQuery.ZoneOf(h.collider);
                if (hz != null) continue;
                if (h.collider.GetComponentInParent<CarriedRifle>() != null) continue;
                bestDist = h.distance;
                bestIdx = i;
            }
            if (bestIdx < 0) return false;
            bestHit = wallRayBuf[bestIdx];
            return true;
        }

        private static Vector3 ApplyGravityDropOnWall(Vector3 point, Vector3 wallNormal, float gravityDropM)
        {
            if (gravityDropM <= 0.005f || Mathf.Abs(wallNormal.y) >= 0.75f) return point;
            Vector3 downOnWall = Vector3.ProjectOnPlane(Vector3.down, wallNormal);
            if (downOnWall.sqrMagnitude < 1e-4f) return point;
            downOnWall.Normalize();

            float drop = gravityDropM;
            if (Physics.Raycast(point + wallNormal * 0.03f, downOnWall, out RaycastHit floorCheck, drop + 0.06f, WallRayMask, QueryTriggerInteraction.Ignore))
            {
                drop = Mathf.Max(0f, floorCheck.distance - 0.06f);
            }
            return point + downOnWall * drop;
        }

        private void ScheduleSplatter(Collider wallCol, Vector3 point, Vector3 normal, Vector3 bulletDir, in WallSplatterSpec spec, bool hitMajorVessel, bool isFloorDirectional)
        {
            int slotIdx = -1;
            for (int i = 0; i < MaxPending; i++)
            {
                if (!pendingQueue[i].Active) { slotIdx = i; break; }
            }
            if (slotIdx < 0)
            {
                CommitWallSplatter(wallCol, point, normal, bulletDir, in spec, hitMajorVessel, isFloorDirectional);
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
                HitMajorVessel = hitMajorVessel,
                IsFloorDirectional = isFloorDirectional
            };
            activePendingCount++;
        }

        private void AddDeathPoolInternal(ArenaTarget target, bool highVolume)
        {
            int idx = nextDeathPool;
            nextDeathPool = (nextDeathPool + 1) % MaxDeathPools;

            ref DeathPoolSlot s = ref deathPoolSlots[idx];
            if (!s.Active) activeDeathPoolsCount++;

            float now = Time.time;
            s.Active = true;
            s.Placed = false;
            s.Expanding = false;
            s.Fresh = true;
            s.HighVolume = highVolume;
            s.Target = target;
            s.PlaceAt = now + 1.15f; // Wait briefly for knee-buckle collapse to settle on the ground
            s.Duration = highVolume ? 6.5f : 9.0f;
            s.StartDiam = highVolume ? 0.22f : 0.16f;
            s.MaxDiam = highVolume ? UnityEngine.Random.Range(0.74f, 0.98f) : UnityEngine.Random.Range(0.54f, 0.76f);
            s.BaseAlpha = highVolume ? 0.92f : 0.84f;
            if (s.Obj != null && s.Obj.activeSelf) s.Obj.SetActive(false);
        }

        private void RegisterWetFloorSpot(Vector3 pos, float radiusM)
        {
            int idx = nextWetSpot;
            nextWetSpot = (nextWetSpot + 1) % MaxWetFloorSpots;
            if (!wetFloorSpots[idx].Active) activeWetSpotsCount++;
            float r = Mathf.Clamp(radiusM, 0.25f, 0.90f);
            wetFloorSpots[idx] = new WetFloorSpot
            {
                Active = true,
                Position = pos,
                RadiusSq = r * r,
                WetUntil = Time.time + 22f
            };
        }

        // =========================================================================
        //  CENTRAL ZERO-GC UPDATE LOOP (DELAYED SPLATTERS, DRIPS, POOLS, FOOTPRINTS)
        // =========================================================================

        private void Update()
        {
            if (TestLabConfig.IsHeadless || Application.isBatchMode) return;
            float now = Time.time;

            // 1. Deliver flight-delayed wall & floor splatters right as droplets arrive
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
                        CommitWallSplatter(p.WallCollider, p.Point, p.Normal, p.BulletDir, in p.Spec, p.HitMajorVessel, p.IsFloorDirectional);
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
                    if (elapsed >= d.Duration) d.Flowing = false;
                    else flowing++;
                }
                activeFlowingDrips = flowing;
            }

            // 3. Place & smoothly expand death blood pools beneath settled corpses
            if (activeDeathPoolsCount > 0)
            {
                StepDeathBloodPools(now);
            }

            // 4. Bloody boot footprints when nearby soldiers step through wet floor blood (~3.5 Hz)
            if (now >= nextFootprintCheckAt)
            {
                nextFootprintCheckAt = now + 0.28f;
                StepBloodyFootprints(now);
            }

            // 5. Smooth blood oxidation/drying darkening (4 Hz, zero-GC, only fresh decals < 28 s)
            if (now >= nextDryRefreshAt)
            {
                nextDryRefreshAt = now + 0.25f;
                StepBloodDrying(now);
            }
        }

        private void StepDeathBloodPools(float now)
        {
            int live = 0;
            for (int i = 0; i < MaxDeathPools; i++)
            {
                if (!deathPoolSlots[i].Active) continue;
                ref DeathPoolSlot s = ref deathPoolSlots[i];

                if (!s.Placed)
                {
                    if (s.Target == null || s.Target.Body == null)
                    {
                        s.Active = false;
                        continue;
                    }
                    live++;
                    if (now < s.PlaceAt) continue;

                    Vector3 origin = s.Target.Body.Chest != null && s.Target.Body.Chest.Body != null
                        ? s.Target.Body.Chest.Body.position
                        : (s.Target.Body.Pelvis != null ? s.Target.Body.Pelvis.transform.position : s.Target.transform.position);

                    if (!TryFindSolidSurfaceHit(origin + Vector3.up * 0.25f, Vector3.down, 2.2f, out RaycastHit floorHit)
                        || floorHit.normal.y < 0.72f)
                    {
                        s.Active = false;
                        continue;
                    }

                    EnsurePoolInitialized();
                    if (sharedPoolMat == null || fullUnitQuadMesh == null)
                    {
                        s.Active = false;
                        continue;
                    }

                    if (s.Obj == null)
                    {
                        GameObject go = new GameObject("ModDeathBloodPool_" + i);
                        go.layer = 2;
                        go.transform.SetParent(poolRoot.transform, false);
                        go.AddComponent<MeshFilter>().sharedMesh = fullUnitQuadMesh;
                        MeshRenderer mr = go.AddComponent<MeshRenderer>();
                        mr.sharedMaterial = sharedPoolMat;
                        mr.shadowCastingMode = ShadowCastingMode.Off;
                        mr.receiveShadows = false;
                        mr.lightProbeUsage = LightProbeUsage.Off;
                        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                        s.Obj = go;
                        s.Tf = go.transform;
                        s.Rend = mr;
                    }

                    Vector3 n = floorHit.normal.normalized;
                    float yawRad = ((variantCounter++ * 73) & 255) / 255f * 6.2831853f;
                    Vector3 tang = Vector3.ProjectOnPlane(new Vector3(Mathf.Cos(yawRad), 0f, Mathf.Sin(yawRad)), n);
                    if (tang.sqrMagnitude < 1e-4f) tang = Vector3.forward;
                    tang.Normalize();

                    float zOffset = 0.0040f + (i & 7) * 0.00035f;
                    s.Tf.position = floorHit.point + n * zOffset;
                    s.Tf.rotation = ModCameraUtil.SafeLookRotation(-n, tang);
                    s.Tf.localScale = new Vector3(s.StartDiam, s.StartDiam * 1.12f, 1f);
                    s.BornAt = now;
                    s.Placed = true;
                    s.Expanding = true;
                    s.Fresh = true;
                    s.Target = null; // Release reference once anchored on floor

                    ApplyBloodTint(s.Rend, arterial: s.HighVolume, s.BaseAlpha, 0f);
                    if (!s.Obj.activeSelf) s.Obj.SetActive(true);
                    RegisterWetFloorSpot(floorHit.point, s.MaxDiam * 0.58f);
                }
                else if (s.Expanding)
                {
                    if (s.Obj == null || s.Tf == null)
                    {
                        s.Active = false;
                        s.Expanding = false;
                        continue;
                    }
                    float elapsed = now - s.BornAt;
                    float diam = BallisticPenetrationModel.EvaluateDeathPoolDiameterM(elapsed, s.Duration, s.StartDiam, s.MaxDiam);
                    s.Tf.localScale = new Vector3(diam, diam * 1.12f, 1f);
                    if (elapsed >= s.Duration)
                    {
                        s.Expanding = false;
                    }
                    else
                    {
                        live++;
                    }
                }
            }
            activeDeathPoolsCount = live;
        }

        private void StepBloodyFootprints(float now)
        {
            // Prune expired wet blood spots
            int activeWet = 0;
            for (int i = 0; i < MaxWetFloorSpots; i++)
            {
                if (!wetFloorSpots[i].Active) continue;
                if (now >= wetFloorSpots[i].WetUntil) wetFloorSpots[i].Active = false;
                else activeWet++;
            }
            activeWetSpotsCount = activeWet;

            bool anyWalkerActive = false;
            for (int w = 0; w < MaxTrackedWalkers; w++)
            {
                if (bloodyWalkers[w].StepsLeft > 0)
                {
                    if (now >= bloodyWalkers[w].ExpiresAt) bloodyWalkers[w] = default;
                    else anyWalkerActive = true;
                }
            }
            if (activeWet == 0 && !anyWalkerActive) return;

            Camera cam = ModCameraUtil.GetActiveCamera();
            Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
            bool hasCam = cam != null;

            var brains = CombatBrain.All;
            int checkedCount = 0;
            for (int i = 0; i < brains.Count && checkedCount < 14; i++)
            {
                CombatBrain b = brains[i];
                if (b == null || !b.Alive || b.Body == null || b.Body.Body == null || b.Body.Body.Pelvis == null) continue;
                Vector3 pos = b.Body.Body.Pelvis.transform.position;
                if (hasCam && (pos - camPos).sqrMagnitude > 22f * 22f) continue;
                checkedCount++;

                int bid = b.GetInstanceID();
                int wIdx = FindWalkerSlot(bid);

                // Check if soldier stepped through any wet blood puddle/splatter
                if (activeWet > 0)
                {
                    for (int s = 0; s < MaxWetFloorSpots; s++)
                    {
                        if (!wetFloorSpots[s].Active) continue;
                        Vector3 dp = pos - wetFloorSpots[s].Position;
                        if (Mathf.Abs(dp.y) > 1.35f) continue;
                        float flatSq = dp.x * dp.x + dp.z * dp.z;
                        if (flatSq <= wetFloorSpots[s].RadiusSq)
                        {
                            wIdx = AcquireWalkerSlot(bid, pos, now);
                            break;
                        }
                    }
                }

                if (wIdx < 0 || bloodyWalkers[wIdx].StepsLeft <= 0) continue;

                ref BloodyWalkerState ws = ref bloodyWalkers[wIdx];
                Vector3 move = pos - ws.LastStepPos;
                move.y = 0f;
                float moveDist = move.magnitude;
                if (moveDist < 0.56f) continue;

                Vector3 moveDir = move / moveDist;
                Vector3 right = new Vector3(moveDir.z, 0f, -moveDir.x);
                float sideSign = ws.NextLeftFoot ? -0.11f : 0.11f;
                Vector3 footOrigin = pos + right * sideSign;

                if (TryFindSolidSurfaceHit(footOrigin + Vector3.up * 0.20f, Vector3.down, 1.6f, out RaycastHit groundHit)
                    && groundHit.normal.y >= 0.72f)
                {
                    float alpha = BallisticPenetrationModel.EvaluateFootprintAlpha(ws.StepIndex, 5, 0.78f);
                    if (alpha > 0.05f)
                    {
                        PlaceBloodyFootprint(groundHit.point, groundHit.normal.normalized, moveDir, ws.NextLeftFoot, alpha);
                    }
                }

                ws.LastStepPos = pos;
                ws.NextLeftFoot = !ws.NextLeftFoot;
                ws.StepIndex++;
                ws.StepsLeft--;
                if (ws.StepsLeft <= 0) ws = default;
            }
        }

        private int FindWalkerSlot(int brainId)
        {
            for (int i = 0; i < MaxTrackedWalkers; i++)
            {
                if (bloodyWalkers[i].StepsLeft > 0 && bloodyWalkers[i].BrainId == brainId)
                    return i;
            }
            return -1;
        }

        private int AcquireWalkerSlot(int brainId, Vector3 pos, float now)
        {
            int empty = -1;
            for (int i = 0; i < MaxTrackedWalkers; i++)
            {
                if (bloodyWalkers[i].StepsLeft > 0 && bloodyWalkers[i].BrainId == brainId)
                {
                    bloodyWalkers[i].StepsLeft = 5;
                    bloodyWalkers[i].StepIndex = 0;
                    bloodyWalkers[i].ExpiresAt = now + 12f;
                    return i;
                }
                if (empty < 0 && bloodyWalkers[i].StepsLeft <= 0) empty = i;
            }
            int idx = empty >= 0 ? empty : (brainId & (MaxTrackedWalkers - 1));
            bloodyWalkers[idx] = new BloodyWalkerState
            {
                BrainId = brainId,
                StepsLeft = 5,
                StepIndex = 0,
                NextLeftFoot = (brainId & 1) == 0,
                LastStepPos = pos,
                ExpiresAt = now + 12f
            };
            return idx;
        }

        private void PlaceBloodyFootprint(Vector3 point, Vector3 normal, Vector3 forwardDir, bool isLeftFoot, float alpha)
        {
            EnsurePoolInitialized();
            if (sharedBootMat == null || fullUnitQuadMesh == null) return;

            int idx = nextFootprint;
            nextFootprint = (nextFootprint + 1) % MaxFootprints;

            ref FootprintSlot fp = ref footprintSlots[idx];
            if (fp.Obj == null)
            {
                GameObject go = new GameObject("ModBloodFootprint_" + idx);
                go.layer = 2;
                go.transform.SetParent(poolRoot.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = fullUnitQuadMesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = sharedBootMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                fp.Obj = go;
                fp.Tf = go.transform;
                fp.Rend = mr;
            }

            Vector3 tang = Vector3.ProjectOnPlane(forwardDir, normal);
            if (tang.sqrMagnitude < 1e-4f) tang = Vector3.forward;
            tang.Normalize();

            float zOffset = 0.0052f + (idx & 7) * 0.0003f;
            fp.Tf.position = point + normal * zOffset;
            fp.Tf.rotation = ModCameraUtil.SafeLookRotation(-normal, tang);
            fp.Tf.localScale = new Vector3(isLeftFoot ? 0.135f : -0.135f, 0.285f, 1f);
            fp.Active = true;
            fp.Fresh = true;
            fp.BornAt = Time.time;
            fp.BaseAlpha = alpha;

            ApplyBloodTint(fp.Rend, arterial: false, alpha, 0.12f);
            if (!fp.Obj.activeSelf) fp.Obj.SetActive(true);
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

            for (int i = 0; i < MaxDeathPools; i++)
            {
                if (!deathPoolSlots[i].Placed || !deathPoolSlots[i].Fresh) continue;
                MeshRenderer mr = deathPoolSlots[i].Rend;
                if (mr == null) { deathPoolSlots[i].Fresh = false; continue; }

                float dry = BallisticPenetrationModel.EvaluateBloodDrying01(now - deathPoolSlots[i].BornAt, 32f);
                ApplyBloodTint(mr, deathPoolSlots[i].HighVolume, deathPoolSlots[i].BaseAlpha, dry);
                if (dry >= 0.995f) deathPoolSlots[i].Fresh = false;
            }

            for (int i = 0; i < MaxFootprints; i++)
            {
                if (!footprintSlots[i].Active || !footprintSlots[i].Fresh) continue;
                MeshRenderer mr = footprintSlots[i].Rend;
                if (mr == null) { footprintSlots[i].Fresh = false; continue; }

                float dry = BallisticPenetrationModel.EvaluateBloodDrying01(now - footprintSlots[i].BornAt, 24f);
                ApplyBloodTint(mr, arterial: false, footprintSlots[i].BaseAlpha, 0.12f + dry * 0.88f);
                if (dry >= 0.995f) footprintSlots[i].Fresh = false;
            }
        }

        private void ApplyBloodTint(MeshRenderer mr, bool arterial, float alpha, float dry01)
        {
            // High-contrast rich crimson fresh -> deep dried burgundy-maroon (pops crisply on walls & asphalt!)
            Color freshCol = arterial
                ? new Color(0.72f, 0.028f, 0.022f, alpha)
                : new Color(0.46f, 0.018f, 0.020f, alpha);
            Color dryCol = arterial
                ? new Color(0.24f, 0.014f, 0.016f, alpha * 0.95f)
                : new Color(0.16f, 0.011f, 0.013f, alpha * 0.93f);

            sharedPropBlock.Clear();
            sharedPropBlock.SetColor("_Color", Color.Lerp(freshCol, dryCol, dry01));
            mr.SetPropertyBlock(sharedPropBlock);
        }

        private void CommitWallSplatter(Collider wallCol, Vector3 point, Vector3 normal, Vector3 dir, in WallSplatterSpec spec, bool hitMajorVessel, bool isFloorDirectional)
        {
            TryFeedVanillaBloodSurface(wallCol, point, normal, dir, in spec);

            PlacePooledDecal(point, normal, dir, in spec, isSatellite: false);

            if (isFloorDirectional || normal.y >= 0.72f)
            {
                RegisterWetFloorSpot(point, Mathf.Max(0.32f, spec.BaseSizeM * 0.65f));
            }

            // Multi-cluster splatter (like Ashfront Clip 1b dual-cluster wall hit + floor scatter!)
            Vector3 tang = Vector3.ProjectOnPlane(dir, normal);
            if (tang.sqrMagnitude < 1e-4f)
            {
                tang = Vector3.ProjectOnPlane(Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.forward, normal);
            }
            if (tang.sqrMagnitude > 1e-4f)
            {
                tang.Normalize();
                Vector3 biTang = Vector3.Cross(normal, tang).normalized;

                if (spec.Intensity01 > 0.34f)
                {
                    float sideJitter = ((variantCounter & 1) == 0 ? 1f : -1f) * (spec.BaseSizeM * 0.24f);
                    WallSplatterSpec sat1 = spec;
                    sat1.BaseSizeM *= hitMajorVessel ? 0.68f : 0.56f;
                    sat1.TangentStretch = Mathf.Min(3.0f, spec.TangentStretch * 1.18f);
                    sat1.Intensity01 *= 0.84f;
                    PlacePooledDecal(point + tang * (spec.BaseSizeM * 0.42f) + biTang * sideJitter, normal, dir, in sat1, isSatellite: true);
                }

                if (hitMajorVessel && spec.Intensity01 > 0.52f)
                {
                    float oppJitter = ((variantCounter & 1) == 0 ? -1f : 1f) * (spec.BaseSizeM * 0.30f);
                    WallSplatterSpec sat2 = spec;
                    sat2.BaseSizeM *= 0.46f;
                    sat2.TangentStretch = Mathf.Min(3.0f, spec.TangentStretch * 1.28f);
                    sat2.Intensity01 *= 0.72f;
                    PlacePooledDecal(point - tang * (spec.BaseSizeM * 0.26f) + biTang * oppJitter, normal, dir, in sat2, isSatellite: true);
                }
            }

            // Spawn physical viscous gravity drips on vertical/sloped walls (never on flat floors!)
            if (!isFloorDirectional && spec.DripCount > 0 && Mathf.Abs(normal.y) < 0.55f)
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
                    go.AddComponent<MeshFilter>().sharedMesh = dripQuadMesh;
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
                d.Tf.rotation = ModCameraUtil.SafeLookRotation(-wallNormal, -downOnWall);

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
            if (dripQuadMesh == null) dripQuadMesh = BuildTopAnchoredDripQuadMesh();
            if (fullUnitQuadMesh == null) fullUnitQuadMesh = BuildFullUnitQuadMesh();
            if (sharedAtlasTex == null) sharedAtlasTex = BuildSplatterAtlasTexture();
            if (sharedDripTex == null) sharedDripTex = BuildDripStreakTexture();
            if (sharedPoolTex == null) sharedPoolTex = BuildOrganicBloodPoolTexture();
            if (sharedBootTex == null) sharedBootTex = BuildBootFootprintTexture();

            Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("Standard");
            if (sh != null)
            {
                if (sharedDecalMat == null)
                {
                    sharedDecalMat = new Material(sh) { name = "ModWallBloodDecalMat", mainTexture = sharedAtlasTex, color = Color.white, hideFlags = HideFlags.HideAndDontSave };
                }
                if (sharedDripMat == null)
                {
                    sharedDripMat = new Material(sh) { name = "ModWallBloodDripMat", mainTexture = sharedDripTex, color = Color.white, hideFlags = HideFlags.HideAndDontSave };
                }
                if (sharedPoolMat == null)
                {
                    sharedPoolMat = new Material(sh) { name = "ModDeathBloodPoolMat", mainTexture = sharedPoolTex, color = Color.white, hideFlags = HideFlags.HideAndDontSave };
                }
                if (sharedBootMat == null)
                {
                    sharedBootMat = new Material(sh) { name = "ModBloodBootPrintMat", mainTexture = sharedBootTex, color = Color.white, hideFlags = HideFlags.HideAndDontSave };
                }
            }
            if (sharedPropBlock == null) sharedPropBlock = new MaterialPropertyBlock();
        }

        /// <summary>
        /// Incrementally prewarms procedural textures, meshes, materials, and pooled inactive GameObjects
        /// over multiple frames after map load so the first bullet impact triggers ZERO frame-time spikes.
        /// Returns true when all requested warmup targets are ready.
        /// </summary>
        public bool StepWarmupChunk(
            int targetDecals,
            int targetDrips,
            int targetDeathPools,
            int targetFootprints,
            int decalBatch,
            int dripBatch,
            int deathPoolBatch,
            int footprintBatch)
        {
            if (TestLabConfig.IsHeadless || Application.isBatchMode) return true;

            // Pass 0: allocate textures, quad meshes & shared materials on their own frame
            if (sharedAtlasTex == null || sharedDripTex == null || sharedPoolTex == null || sharedBootTex == null
                || tileQuadMeshes[0] == null || dripQuadMesh == null || fullUnitQuadMesh == null
                || sharedDecalMat == null || sharedDripMat == null || sharedPoolMat == null || sharedBootMat == null || sharedPropBlock == null)
            {
                EnsurePoolInitialized();
                return false;
            }

            int maxD = Mathf.Clamp(targetDecals, 0, MaxDecals);
            int maxDr = Mathf.Clamp(targetDrips, 0, MaxDrips);
            int maxP = Mathf.Clamp(targetDeathPools, 0, MaxDeathPools);
            int maxF = Mathf.Clamp(targetFootprints, 0, MaxFootprints);

            int created = 0;
            for (int i = 0; i < maxD && created < decalBatch; i++)
            {
                if (slotObjects[i] != null) continue;
                GameObject go = new GameObject("ModWallBlood_" + i);
                go.layer = 2;
                go.transform.SetParent(poolRoot.transform, false);
                MeshFilter mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = tileQuadMeshes[i & 3];
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = sharedDecalMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                go.SetActive(false);
                slotObjects[i] = go;
                slotFilters[i] = mf;
                slotRenderers[i] = mr;
                slotTransforms[i] = go.transform;
                created++;
            }

            int createdDrips = 0;
            for (int i = 0; i < maxDr && createdDrips < dripBatch; i++)
            {
                if (dripSlots[i].Obj != null) continue;
                GameObject go = new GameObject("ModWallBloodDrip_" + i);
                go.layer = 2;
                go.transform.SetParent(poolRoot.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = dripQuadMesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = sharedDripMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                go.SetActive(false);
                dripSlots[i].Obj = go;
                dripSlots[i].Tf = go.transform;
                dripSlots[i].Rend = mr;
                createdDrips++;
            }

            int createdPools = 0;
            for (int i = 0; i < maxP && createdPools < deathPoolBatch; i++)
            {
                if (deathPoolSlots[i].Obj != null) continue;
                GameObject go = new GameObject("ModDeathBloodPool_" + i);
                go.layer = 2;
                go.transform.SetParent(poolRoot.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = fullUnitQuadMesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = sharedPoolMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                go.SetActive(false);
                deathPoolSlots[i].Obj = go;
                deathPoolSlots[i].Tf = go.transform;
                deathPoolSlots[i].Rend = mr;
                createdPools++;
            }

            int createdPrints = 0;
            for (int i = 0; i < maxF && createdPrints < footprintBatch; i++)
            {
                if (footprintSlots[i].Obj != null) continue;
                GameObject go = new GameObject("ModBloodFootprint_" + i);
                go.layer = 2;
                go.transform.SetParent(poolRoot.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = fullUnitQuadMesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = sharedBootMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                go.SetActive(false);
                footprintSlots[i].Obj = go;
                footprintSlots[i].Tf = go.transform;
                footprintSlots[i].Rend = mr;
                createdPrints++;
            }

            bool allDone = true;
            for (int i = 0; i < maxD; i++) if (slotObjects[i] == null) { allDone = false; break; }
            if (allDone) for (int i = 0; i < maxDr; i++) if (dripSlots[i].Obj == null) { allDone = false; break; }
            if (allDone) for (int i = 0; i < maxP; i++) if (deathPoolSlots[i].Obj == null) { allDone = false; break; }
            if (allDone) for (int i = 0; i < maxF; i++) if (footprintSlots[i].Obj == null) { allDone = false; break; }
            return allDone;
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
                go.layer = 2;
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

            int tile = (variantCounter++ + (isSatellite ? 2 : 0)) & 3;
            mf.sharedMesh = tileQuadMeshes[tile];

            Vector3 tangent = Vector3.ProjectOnPlane(bulletDir, normal);
            if (tangent.sqrMagnitude < 1e-4f)
            {
                tangent = Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.forward;
                tangent = Vector3.ProjectOnPlane(tangent, normal);
            }
            tangent.Normalize();

            float zOffset = 0.0045f + (idx & 7) * 0.00045f;
            tf.position = point + normal * zOffset;
            tf.rotation = ModCameraUtil.SafeLookRotation(-normal, tangent);

            float width = spec.BaseSizeM;
            float height = spec.BaseSizeM * spec.TangentStretch;
            tf.localScale = new Vector3(width, height, 1f);

            float alpha = Mathf.Clamp(spec.Intensity01 * (spec.ArterialBrightRed ? 0.94f : 0.88f), 0.32f, 0.95f);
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

        // =========================================================================
        //  PROCEDURAL MESHES & TEXTURES (SPLATTER ATLAS, DRIP, DEATH POOL, BOOTPRINT)
        // =========================================================================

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
                new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, -1f),
                new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, -1f)
            };
            m.uv = new[]
            {
                new Vector2(u0, v0), new Vector2(u1, v0),
                new Vector2(u1, v1), new Vector2(u0, v1)
            };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateBounds();
            return m;
        }

        private static Mesh BuildFullUnitQuadMesh()
        {
            Mesh m = new Mesh { name = "ModBloodFullUnitQuad", hideFlags = HideFlags.HideAndDontSave };
            m.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f)
            };
            m.normals = new[]
            {
                new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, -1f),
                new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, -1f)
            };
            m.uv = new[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(1f, 1f), new Vector2(0f, 1f)
            };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateBounds();
            return m;
        }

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
                new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, -1f),
                new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, -1f)
            };
            m.uv = new[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(1f, 1f), new Vector2(0f, 1f)
            };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateBounds();
            return m;
        }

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
                    float[] dropX = new float[28];
                    float[] dropY = new float[28];
                    float[] dropR = new float[28];
                    for (int d = 0; d < 28; d++)
                    {
                        seed = seed * 1664525u + 1013904223u;
                        float a = ((seed >> 8) & 0xFFFF) / 65535f * 6.2831853f;
                        seed = seed * 1664525u + 1013904223u;
                        float dist = 0.22f + ((seed >> 8) & 0xFFFF) / 65535f * 0.68f;
                        seed = seed * 1664525u + 1013904223u;
                        float rad = 0.024f + ((seed >> 8) & 0xFFFF) / 65535f * 0.064f;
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

                            float lobe = 0.35f
                                + 0.13f * Mathf.Sin(ang * (3f + tileIdx) + tileIdx * 1.3f)
                                + 0.09f * Mathf.Cos(ang * 7f - tileIdx * 0.9f)
                                + 0.06f * Mathf.Sin(ang * 13f + tileIdx * 2.1f);
                            float alpha = 0f;
                            if (r < lobe) alpha = Mathf.Clamp01((lobe - r) / 0.085f);

                            for (int d = 0; d < 28; d++)
                            {
                                float dx = nx - dropX[d];
                                float dy = (ny - dropY[d]) * 0.66f;
                                float dd = Mathf.Sqrt(dx * dx + dy * dy);
                                if (dd < dropR[d])
                                {
                                    float da = Mathf.Clamp01((dropR[d] - dd) / (dropR[d] * 0.38f));
                                    if (da > alpha) alpha = da;
                                }
                            }

                            float edge = Mathf.Max(Mathf.Abs(nx), Mathf.Abs(ny));
                            if (edge > 0.86f) alpha *= Mathf.Clamp01((1f - edge) / 0.14f);

                            byte lum = (byte)Mathf.Clamp(Mathf.RoundToInt((0.78f + 0.22f * Mathf.Clamp01(r / 0.55f)) * 255f), 165, 255);
                            byte aByte = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                            int gx = tx * Half + pxLocal;
                            int gy = ty * Half + py;
                            px[gy * S + gx] = new Color32(lum, lum, lum, aByte);
                        }
                    }
                }
            }

            Texture2D tex = new Texture2D(S, S, TextureFormat.RGBA32, true)
            {
                name = "ModWallBloodAtlas",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixels32(px);
            tex.Apply(true, false);
            return tex;
        }

        private static Texture2D BuildDripStreakTexture()
        {
            const int W = 32;
            const int H = 64;
            Color32[] px = new Color32[W * H];

            for (int y = 0; y < H; y++)
            {
                float v = (y + 0.5f) / H;
                float wobble = Mathf.Sin(v * 9.5f) * 0.08f;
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

                    byte lum = (byte)(v < 0.18f ? 215 : 245);
                    byte aByte = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                    px[y * W + x] = new Color32(lum, lum, lum, aByte);
                }
            }

            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true)
            {
                name = "ModWallBloodDripTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixels32(px);
            tex.Apply(true, false);
            return tex;
        }

        /// <summary>
        /// Organic 64x64 viscous floor blood puddle with soft glossy meniscus edge and deeper center thickness.
        /// </summary>
        private static Texture2D BuildOrganicBloodPoolTexture()
        {
            const int S = 64;
            Color32[] px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                float ny = (y + 0.5f) / S * 2f - 1f;
                for (int x = 0; x < S; x++)
                {
                    float nx = (x + 0.5f) / S * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);
                    float n = Mathf.PerlinNoise(nx * 2.8f + 5.2f, ny * 2.8f + 9.4f);

                    float boundary = 0.72f
                        + 0.10f * Mathf.Sin(ang * 3f + 0.7f)
                        + 0.07f * Mathf.Cos(ang * 5f - 1.1f)
                        + (n - 0.5f) * 0.14f;

                    float alpha = r < boundary ? Mathf.Clamp01((boundary - r) / 0.10f) : 0f;
                    // Darker thick center, slightly brighter crimson rim meniscus
                    float lumF = Mathf.Lerp(0.68f, 0.98f, Mathf.Clamp01(r / Mathf.Max(0.2f, boundary)));
                    byte lum = (byte)Mathf.Clamp(Mathf.RoundToInt(lumF * 255f), 150, 255);
                    byte aByte = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                    px[y * S + x] = new Color32(lum, lum, lum, aByte);
                }
            }

            Texture2D tex = new Texture2D(S, S, TextureFormat.RGBA32, true)
            {
                name = "ModDeathBloodPoolTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixels32(px);
            tex.Apply(true, false);
            return tex;
        }

        /// <summary>
        /// 32x64 combat boot tread print (forefoot sole + arch gap + ribbed lug heel) for bloody footprint trails.
        /// </summary>
        private static Texture2D BuildBootFootprintTexture()
        {
            const int W = 32;
            const int H = 64;
            Color32[] px = new Color32[W * H];

            for (int y = 0; y < H; y++)
            {
                float v = (y + 0.5f) / H; // 0 = heel back, 1 = toe front
                for (int x = 0; x < W; x++)
                {
                    float u = (x + 0.5f) / W * 2f - 1f;
                    float alpha = 0f;

                    // Forefoot pad (v in 0.42 .. 0.94)
                    if (v >= 0.42f && v <= 0.94f)
                    {
                        float fv = (v - 0.68f) / 0.26f;
                        float fu = (u + 0.06f * (v - 0.5f)) / 0.62f;
                        float d = Mathf.Sqrt(fu * fu + fv * fv);
                        if (d < 1.0f)
                        {
                            float tread = ((y % 5) < 3) ? 1.0f : 0.35f;
                            alpha = Mathf.Clamp01((1.0f - d) / 0.16f) * tread;
                        }
                    }
                    // Boot heel pad (v in 0.06 .. 0.34)
                    else if (v >= 0.06f && v <= 0.34f)
                    {
                        float hv = (v - 0.20f) / 0.14f;
                        float hu = u / 0.50f;
                        float d = Mathf.Sqrt(hu * hu + hv * hv);
                        if (d < 1.0f)
                        {
                            float tread = ((y % 4) < 3) ? 1.0f : 0.40f;
                            alpha = Mathf.Clamp01((1.0f - d) / 0.18f) * tread;
                        }
                    }

                    byte aByte = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                    px[y * W + x] = new Color32(230, 230, 230, aByte);
                }
            }

            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true)
            {
                name = "ModBloodBootPrintTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixels32(px);
            tex.Apply(true, false);
            return tex;
        }
    }
}
