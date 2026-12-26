using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// High-visibility daylight/CQB tracers + zero-allocation pooled material-aware surface impact VFX:
    /// - Increases tracer frequency (every 2nd round + player/MG/sniper rounds) and raises TracerLimit.
    /// - Eliminates vanilla's 4..16m tracer blind-zone fade-in so tracers read crisply in CQB & daylight.
    /// - Adds subtle, cheap, material-classified bullet impact puffs/clods/sparks/splinters on dirt,
    ///   concrete, brick, metal, wood, and glass using vanilla ShotEffects' existing ParticleSystems
    ///   under a strict per-second & camera-distance budget (zero GC, zero new GameObjects).
    /// </summary>
    public static class BallisticsVfxPatches
    {
        private static int tracerShotCounter;
        private static int vfxWindowSec = -1;
        private static int vfxCountThisSec;
        private static readonly object[] vaporRounds = new object[6];
        private static int vaporWindow = -1, vaporCount;
        private const int MaxEnhancedImpactsPerSec = 28;
        private const float MaxImpactVfxDistSq = 135f * 135f;

        private struct ImpactSurface
        {
            public Collider Collider;
            public ObstacleMaterial Material;
            public bool IsBody;
        }
        private static readonly Dictionary<int, ImpactSurface> impactMatCache = new Dictionary<int, ImpactSurface>(1024);

        public static void ResetCache()
        {
            impactMatCache.Clear();
            tracerShotCounter = 0;
            vfxWindowSec = -1;
            vfxCountThisSec = 0;
            System.Array.Clear(vaporRounds, 0, vaporRounds.Length);
            vaporWindow = -1; vaporCount = 0;
        }

        [HarmonyPatch(typeof(Ballistics), "Awake")]
        private static class Patch_Ballistics_Awake
        {
            private static void Postfix(Ballistics __instance)
            {
                if (!ModConfig.EnableEnhancedTracers.Value || __instance == null) return;
                if (TacticalReflectionCache.BallisticsTracerLimitRef != null)
                {
                    int limit = ModConfig.RagdollSolverPreset.Value >= 3 ? 72 : 120;
                    TacticalReflectionCache.BallisticsTracerLimitRef(__instance) = Mathf.Max(
                        TacticalReflectionCache.BallisticsTracerLimitRef(__instance), limit);
                }
                if (TacticalReflectionCache.BallisticsStreakTimeRef != null)
                {
                    float cur = TacticalReflectionCache.BallisticsStreakTimeRef(__instance);
                    TacticalReflectionCache.BallisticsStreakTimeRef(__instance) = Mathf.Max(cur, 0.044f);
                }
            }
        }

        [HarmonyPatch(typeof(Ballistics), nameof(Ballistics.Fire))]
        private static class Patch_Ballistics_Fire
        {
            private static void Prefix(Ballistics __instance, ArenaTarget shooter, WeaponDef weapon, ref bool tracer, bool pellet)
            {
                if (!ModConfig.EnableEnhancedTracers.Value || pellet) return;

                if (__instance != null && TacticalReflectionCache.BallisticsTracerLimitRef != null)
                {
                    int targetLimit = ModConfig.RagdollSolverPreset.Value >= 3 ? 72 : 120;
                    if (TacticalReflectionCache.BallisticsTracerLimitRef(__instance) < targetLimit)
                        TacticalReflectionCache.BallisticsTracerLimitRef(__instance) = targetLimit;
                }

                int boost = ModConfig.TracerFrequencyBoost.Value;
                if (boost > 1 && !tracer)
                {
                    bool isPlayer = shooter != null && shooter.Brain != null && shooter.Brain.PlayerControlled;
                    bool isHeavyOrSniper = weapon != null && (weapon.BulletMass >= 0.0085f || weapon.Magazine >= 60);
                    int n = ++tracerShotCounter;

                    if (boost >= 3)
                    {
                        // High boost: ~75% of all rounds + 100% of player/heavy rounds
                        tracer = isPlayer || isHeavyOrSniper || (n % 4 != 0);
                    }
                    else
                    {
                        // Balanced boost (default = 2): 100% of sniper/heavy, ~67% of player, 50% of AI rifle fire
                        if (isHeavyOrSniper) tracer = true;
                        else if (isPlayer) tracer = (n % 3 != 0);
                        else tracer = (n & 1) == 0;
                    }
                }

                if (tracer)
                {
                    TacticalTelemetry.EnhancedTracersFired++;
                }
            }
        }

        [HarmonyPatch]
        private static class Patch_Ballistics_Draw
        {
            private static MethodBase TargetMethod() => TacticalReflectionCache.RoundType != null
                ? AccessTools.Method(typeof(Ballistics), "Draw", new[] { TacticalReflectionCache.RoundType, typeof(Transform) })
                : AccessTools.Method(typeof(Ballistics), "Draw");

            private static void Postfix(Ballistics __instance, object r, Transform view)
            {
                if (!ModConfig.EnableEnhancedTracers.Value || r == null) return;
                if (DummyWarMod.TestLab.TestLabConfig.IsHeadless) return;
                if (TacticalReflectionCache.RoundLineRef == null
                    || TacticalReflectionCache.RoundPosRef == null
                    || TacticalReflectionCache.RoundVelRef == null) return;

                LineRenderer lr = TacticalReflectionCache.RoundLineRef(r);
                if (lr == null || !lr.enabled) return;

                bool isPellet = TacticalReflectionCache.RoundPelletRef != null && TacticalReflectionCache.RoundPelletRef(r);
                if (isPellet) return;

                Vector3 pos = TacticalReflectionCache.RoundPosRef(r);
                Vector3 vel = TacticalReflectionCache.RoundVelRef(r);
                float speed = vel.magnitude;
                if (speed < 10f) return;

                float travelled = TacticalReflectionCache.RoundTravelledRef != null ? TacticalReflectionCache.RoundTravelledRef(r) : 8f;
                float age = TacticalReflectionCache.RoundAgeRef != null ? TacticalReflectionCache.RoundAgeRef(r) : 0.05f;
                EmitCaliberVapor(r, pos, vel, age);
                float streakSec = TacticalReflectionCache.BallisticsStreakTimeRef != null
                    ? Mathf.Max(0.044f, TacticalReflectionCache.BallisticsStreakTimeRef(__instance))
                    : 0.046f;

                // Crisp visible streak even at close CQB distances (clamped strictly to travelled so tail never pokes behind muzzle!)
                float desiredLen = Mathf.Max(1.05f, speed * streakSec * 1.28f);
                float streakLen = Mathf.Min(travelled * 0.92f, desiredLen);
                if (streakLen < 0.12f) return;

                Vector3 dir = vel / speed;
                Vector3 tail = pos - dir * streakLen;

                float camDist = view != null ? Vector3.Distance(view.position, pos) : 20f;
                // Slightly thicker, sharper daylight silhouette without turning into giant sci-fi lasers
                float headWidth = Mathf.Clamp(Mathf.Max(0.036f, camDist * 0.00235f), 0.036f, 0.24f);
                float tailWidth = headWidth * 0.42f;

                // Start fading in right at 0.8m (instead of vanilla 4..16m blind-zone!) so CQB tracers read clearly
                float fadeIn = Mathf.Clamp01((travelled - 0.65f) / 2.6f);
                float fadeOut = 1f - Mathf.Clamp01((age - 2.6f) / 0.55f);
                float vis = fadeIn * fadeOut;

                Color baseCol = TacticalReflectionCache.RoundColorRef != null
                    ? TacticalReflectionCache.RoundColorRef(r)
                    : new Color(1.0f, 0.72f, 0.26f, 1f);

                // Ensure high-contrast HDR luminance against sunlit sky & grey urban concrete while preserving tracer hue (red/green/amber)
                float maxCh = Mathf.Max(baseCol.r, Mathf.Max(baseCol.g, baseCol.b));
                float cr, cg, cb;
                if (maxCh < 0.05f)
                {
                    cr = 1.0f; cg = 0.72f; cb = 0.26f;
                }
                else
                {
                    float inv = 1f / maxCh;
                    cr = baseCol.r * inv;
                    cg = baseCol.g * inv;
                    cb = baseCol.b * inv;
                }

                // Crisp Linear-ColorSpace luminance preserving exact tracer hue (red/green/amber) without sky blow-out
                float lumBoost = 2.35f * (0.45f + 0.55f * vis);
                if (ModConfig.LightingMode.Value > 0) lumBoost *= 1.20f;
                Color headCol = new Color(
                    Mathf.Min(3.0f, cr * lumBoost),
                    Mathf.Min(3.0f, cg * lumBoost),
                    Mathf.Min(3.0f, cb * lumBoost),
                    Mathf.Clamp01(0.95f * vis));

                Color tailCol = new Color(
                    headCol.r * 0.68f,
                    headCol.g * 0.62f,
                    headCol.b * 0.56f,
                    Mathf.Clamp01(0.20f * vis));

                lr.SetPosition(0, tail);
                lr.SetPosition(1, pos);
                lr.startWidth = tailWidth;
                lr.endWidth = headWidth;
                lr.startColor = tailCol;
                lr.endColor = headCol;
            }
        }

        private static void EmitCaliberVapor(object round, Vector3 position, Vector3 velocity, float age)
        {
            if (!ModConfig.EnableFirstPersonPolish.Value || age > 0.12f || age < 0.015f
                || TacticalReflectionCache.RoundMassRef == null || ShotEffects.Instance == null) return;
            CaliberVaporTrailSpec spec = GraphicsVfxModel.EvaluateCaliberVaporTrail(
                TacticalReflectionCache.RoundMassRef(round) * 1000f, velocity.magnitude);
            if (!spec.Enabled) return;
            int second = (int)Time.unscaledTime;
            if (second != vaporWindow)
            {
                vaporWindow = second; vaporCount = 0;
                System.Array.Clear(vaporRounds, 0, vaporRounds.Length);
            }
            if (vaporCount >= spec.MaxPerSecond) return;
            for (int i = 0; i < vaporCount; i++) if (ReferenceEquals(vaporRounds[i], round)) return;
            ParticleSystem smoke = TacticalReflectionCache.ShotFxGunSmokeRef != null
                ? TacticalReflectionCache.ShotFxGunSmokeRef(ShotEffects.Instance) : null;
            if (smoke == null) return;
            vaporRounds[vaporCount++] = round;
            Vector3 direction = velocity.normalized;
            for (int i = 0; i < 6; i++)
            {
                var particle = new ParticleSystem.EmitParams { position = position - direction * (i * 0.8f),
                    velocity = Vector3.up * 0.025f, startSize = spec.WidthM,
                    startLifetime = spec.LifetimeSec, startColor = new Color(0.9f, 0.94f, 1f, 0.12f) };
                smoke.Emit(particle, 1);
            }
        }

        [HarmonyPatch(typeof(ShotEffects), nameof(ShotEffects.Impact))]
        private static class Patch_ShotEffects_Impact_MaterialVfx
        {
            private static void Postfix(ShotEffects __instance, RaycastHit hit, Vector3 direction)
            {
                if (!ModConfig.EnableMaterialImpactVfx.Value || __instance == null) return;
                if (DummyWarMod.TestLab.TestLabConfig.IsHeadless) return;

                Collider col = hit.collider;
                if (col == null) return;

                // Strict camera distance & per-second budget driven by Zero-Loss VFX Governor
                VfxFrameBudget vfxBudget = BattlefieldVfxSystem.GetCurrentBudget();
                if (vfxBudget.MaxImpactsPerSec <= 0) return;

                Camera cam = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                    ? BattleDirector.Instance.View
                    : ModCameraUtil.GetActiveCamera();
                float distSq = cam != null ? (hit.point - cam.transform.position).sqrMagnitude : 100f;
                float maxDist = Mathf.Max(45f, vfxBudget.MaxVfxDistanceM);
                if (distSq > maxDist * maxDist) return;
                ImpactSurface surface = ClassifyColliderMaterial(col);
                if (!ImpactPresentationModel.ShouldEmitSurface(surface.IsBody)) return;

                int sec = (int)Time.unscaledTime;
                if (sec != vfxWindowSec)
                {
                    vfxWindowSec = sec;
                    vfxCountThisSec = 0;
                }
                int maxBudget = Mathf.Min(vfxBudget.MaxImpactsPerSec, ModConfig.RagdollSolverPreset.Value >= 3 ? 16 : 44);
                // Always allow very close shots (< 24m) up to a hard safety ceiling
                if (vfxCountThisSec >= maxBudget && (distSq > 24f * 24f || vfxCountThisSec >= maxBudget + 12))
                    return;
                vfxCountThisSec++;

                ObstacleMaterial mat = surface.Material;
                Vector3 pt = hit.point;
                Vector3 nrm = hit.normal.sqrMagnitude > 0.01f ? hit.normal.normalized : Vector3.up;
                Vector3 refl = direction.sqrMagnitude > 0.01f
                    ? Vector3.Reflect(direction.normalized, nrm)
                    : nrm;

                ParticleSystem dustPs = TacticalReflectionCache.ShotFxDustRef != null ? TacticalReflectionCache.ShotFxDustRef(__instance) : null;
                ParticleSystem smokePs = TacticalReflectionCache.ShotFxGunSmokeRef != null ? TacticalReflectionCache.ShotFxGunSmokeRef(__instance) : null;
                ParticleSystem chipsPs = TacticalReflectionCache.ShotFxChipsRef != null ? TacticalReflectionCache.ShotFxChipsRef(__instance) : null;

                ImpactVisualSpec spec = ImpactPresentationModel.Evaluate(mat, Mathf.Sqrt(distSq), vfxBudget.ParticleCountScale01);
                if (spec.ParticleCount <= 0) return;
                Color dustTint = new Color(spec.DustTint.X, spec.DustTint.Y, spec.DustTint.Z, 0.52f);
                Color chipTint = new Color(spec.ChipTint.X, spec.ChipTint.Y, spec.ChipTint.Z,
                    mat == ObstacleMaterial.Glass ? 0.82f : 0.92f);
                if (spec.SparkCount > 0)
                {
                    __instance.Sparks(pt + nrm * 0.015f, refl * 0.65f + nrm * 0.35f, spec.SparkCount, 6.4f);
                    if (spec.Flare) __instance.Flare(pt + nrm * 0.01f, 0.16f);
                }
                EmitPuff(dustPs ?? smokePs, pt, nrm, spec.DustCount,
                    0.14f * spec.SizeScale, 0.30f * spec.SizeScale,
                    0.38f * spec.LifeScale, 0.82f * spec.LifeScale, dustTint, 1.1f, 2.6f);
                // Splinters/shards retain narrow size, rather than reading as floating rocks.
                EmitChips(chipsPs, pt, nrm, spec.ChipCount,
                    0.016f * spec.SizeScale, 0.042f * spec.SizeScale,
                    0.20f * spec.LifeScale, 0.52f * spec.LifeScale, chipTint, 1.3f, 3.3f);
                for (int i = 0; i < spec.ClodCount; i++)
                {
                    Vector3 v = nrm * UnityEngine.Random.Range(1.8f, 3.8f)
                        + Vector3.up * UnityEngine.Random.Range(0.9f, 2.2f)
                        + UnityEngine.Random.insideUnitSphere * 1.1f;
                    __instance.Clod(pt + nrm * 0.02f, v, UnityEngine.Random.Range(0.025f, 0.055f));
                }

                TacticalTelemetry.MaterialImpactsRendered++;
            }

            private static ImpactSurface ClassifyColliderMaterial(Collider col)
            {
                int id = col.GetInstanceID();
                if (!impactMatCache.TryGetValue(id, out ImpactSurface cached) || cached.Collider != col)
                {
                    if (impactMatCache.Count >= 1024) impactMatCache.Clear();
                    ObstacleMaterial mat;
                    bool isBody = col.GetComponentInParent<HitZone>() != null;
                    if (col.GetType().Name == "TerrainCollider")
                    {
                        mat = ObstacleMaterial.EarthSandbag;
                    }
                    else
                    {
                        Renderer r = col.GetComponent<Renderer>();
                        if (r == null) r = col.GetComponentInParent<Renderer>();
                        string matName = (r != null && r.sharedMaterial != null) ? r.sharedMaterial.name : "";
                        mat = BallisticsModel.ClassifyMaterial(matName, col.name);
                    }
                    Vehicle nv = col.GetComponentInParent<Vehicle>();
                    TacticalVehicle tv = col.GetComponentInParent<TacticalVehicle>();
                    bool isHeavyArmor = (nv != null && nv.Armoured)
                        || (tv != null && (tv.Spec.TypeId == VehicleTypeId.Tank_T72B3
                            || tv.Spec.TypeId == VehicleTypeId.IFV_BMP2M
                            || tv.Spec.TypeId == VehicleTypeId.APC_BTR82A));
                    mat = ImpactPresentationModel.ResolveVehicleFallback(mat, nv != null || tv != null, isHeavyArmor);
                    cached = new ImpactSurface { Collider = col, Material = mat, IsBody = isBody };
                    impactMatCache[id] = cached;
                }
                return cached;
            }

            private static void EmitPuff(
                ParticleSystem ps,
                Vector3 pt,
                Vector3 nrm,
                int count,
                float minSize,
                float maxSize,
                float minLife,
                float maxLife,
                Color col,
                float minSpd,
                float maxSpd)
            {
                if (ps == null) return;
                Color32 c32 = col;
                for (int i = 0; i < count; i++)
                {
                    var ep = new ParticleSystem.EmitParams
                    {
                        position = pt + nrm * 0.03f + UnityEngine.Random.insideUnitSphere * 0.025f,
                        velocity = nrm * UnityEngine.Random.Range(minSpd, maxSpd)
                            + UnityEngine.Random.insideUnitSphere * 0.65f
                            + Vector3.up * 0.35f,
                        startLifetime = UnityEngine.Random.Range(minLife, maxLife),
                        startSize = UnityEngine.Random.Range(minSize, maxSize),
                        rotation = UnityEngine.Random.Range(0f, 360f),
                        startColor = c32
                    };
                    ps.Emit(ep, 1);
                }
            }

            private static void EmitChips(
                ParticleSystem ps,
                Vector3 pt,
                Vector3 nrm,
                int count,
                float minSize,
                float maxSize,
                float minLife,
                float maxLife,
                Color col,
                float minSpd,
                float maxSpd)
            {
                if (ps == null) return;
                Color32 c32 = col;
                for (int i = 0; i < count; i++)
                {
                    var ep = new ParticleSystem.EmitParams
                    {
                        position = pt + nrm * 0.02f,
                        velocity = nrm * UnityEngine.Random.Range(minSpd, maxSpd)
                            + UnityEngine.Random.insideUnitSphere * 1.15f
                            + Vector3.up * 0.45f,
                        startLifetime = UnityEngine.Random.Range(minLife, maxLife),
                        startSize = UnityEngine.Random.Range(minSize, maxSize),
                        rotation = UnityEngine.Random.Range(0f, 360f),
                        startColor = c32
                    };
                    ps.Emit(ep, 1);
                }
            }
        }

        [HarmonyPatch(typeof(ShotEffects), nameof(ShotEffects.Flash), new[] { typeof(Vector3), typeof(Vector3), typeof(WeaponDef), typeof(float) })]
        private static class Patch_ShotEffects_Flash_MuzzleGas
        {
            private const int EnvMask = ~((1 << 2) | (1 << 8));

            private static void Postfix(ShotEffects __instance, Vector3 muzzle, Vector3 f, WeaponDef def, float heat)
            {
                if (__instance == null || DummyWarMod.TestLab.TestLabConfig.IsHeadless) return;
                if (!ModConfig.EnableMaterialImpactVfx.Value) return;

                VfxFrameBudget budget = BattlefieldVfxSystem.GetCurrentBudget();
                if (budget.NearFullFidelityRadiusM <= 1f) return;

                Camera cam = ModCameraUtil.GetActiveCamera();
                if (cam == null) return;
                float distSq = (muzzle - cam.transform.position).sqrMagnitude;
                if (distSq > budget.NearFullFidelityRadiusM * budget.NearFullFidelityRadiusM) return;

                Vector3 fwd = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
                Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
                if (right.sqrMagnitude < 0.01f) right = Vector3.right;

                bool suppressed = def != null && (def.Suppressed || DummyWarMod.Weapons.AttachmentCatalog.IsIntegralSuppressed(def));
                bool isShotgun = def != null && def.Pellets > 1;
                MuzzleDeviceClass dev = suppressed ? MuzzleDeviceClass.Suppressor
                    : (def != null && def.BulletMass >= 0.0085f ? MuzzleDeviceClass.MuzzleBrakeDtk : MuzzleDeviceClass.BareOrFlashHider);

                float groundH = 1.4f;
                if (!suppressed && Physics.Raycast(muzzle, Vector3.down, out RaycastHit gh, 1.0f, EnvMask, QueryTriggerInteraction.Ignore))
                {
                    groundH = gh.distance;
                }

                float energyJ = def != null ? 0.5f * def.BulletMass * def.MuzzleVelocity * def.MuzzleVelocity : 1800f;
                MuzzleGasSpec gas = GraphicsVfxModel.EvaluateMuzzleGas(dev, energyJ, heat, groundH, isShotgun);

                if (gas.PortPuffStrength > 0.30f)
                {
                    __instance.PortPuff(muzzle - fwd * 0.32f, right, Mathf.Clamp01(gas.PortPuffStrength * (suppressed ? 0.85f : 0.45f)));
                }
                if (gas.GroundDustStrength > 0.12f)
                {
                    __instance.MuzzleDust(muzzle, fwd, gas.GroundDustStrength);
                }
                if (gas.SideJetCount > 0)
                {
                    ParticleSystem gunSmoke = TacticalReflectionCache.ShotFxGunSmokeRef != null
                        ? TacticalReflectionCache.ShotFxGunSmokeRef(__instance)
                        : null;
                    if (gunSmoke != null)
                    {
                        Color32 jetCol = new Color32(190, 186, 178, 105);
                        for (int s = -1; s <= 1; s += 2)
                        {
                            var ep = new ParticleSystem.EmitParams
                            {
                                position = muzzle + right * (s * 0.04f),
                                velocity = (right * s * 0.88f + fwd * 0.22f) * 3.8f,
                                startLifetime = 0.24f,
                                startSize = 0.18f,
                                rotation = UnityEngine.Random.Range(0f, 360f),
                                startColor = jetCol
                            };
                            gunSmoke.Emit(ep, 1);
                        }
                    }
                }
            }
        }
    }
}
