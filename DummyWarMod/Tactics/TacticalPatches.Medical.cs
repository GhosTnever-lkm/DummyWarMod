using System;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Civilians;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics.TerminalBallistics;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    public static partial class TacticalPatches
    {
        // =========================================================================
        //  3. MEDICAL & CASEVAC OVERHAUL
        // =========================================================================
        [HarmonyPatch(typeof(ReconstructionDemo), nameof(ReconstructionDemo.ApplyShot),
            new[] { typeof(HitZone), typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(float), typeof(bool) })]
        private static class Patch_ReconstructionDemo_ApplyShot
        {
            private static void Postfix(HitZone zone, Vector3 point, float energy)
            {
                if (zone == null || zone.Owner == null) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;

                ArenaTarget target = zone.Owner.GetComponent<ArenaTarget>();
                if (target == null || target.Brain == null) return;

                // Only count shooting a prisoner as a POW execution if:
                // - they did NOT betray via fake surrender
                // - they were NOT shot by a friendly commissar executing a deserter
                // - they were NOT struck within the combat-momentum grace window right after throwing hands up mid-firefight!
                SoldierTacticalState stCheck = mgr.GetState(target.Brain);
                bool friendlyFireOnPow = target.LastAttacker != null && target.LastAttacker.Brain != null
                    && target.LastAttacker.Brain.Team == target.Brain.Team;
                bool friendlyDeserterHit = friendlyFireOnPow || (stCheck != null && stCheck.TargetedByFriendlyCommissar);
                float secSinceSurrender = (stCheck != null && stCheck.SurrenderedAt > 0f)
                    ? Mathf.Max(0f, Time.time - stCheck.SurrenderedAt)
                    : 10f;
                bool wasInFirefight = stCheck != null && stCheck.SurrenderedAt > 0f
                    && (stCheck.SurrenderedAt - stCheck.LastCombatShotBeforeSurrenderAt) < 3.0f;
                if (!friendlyDeserterHit && PrisonerModel.CountsAsPowExecution(
                    target.Brain.Captive != CombatBrain.Captivity.None,
                    stCheck != null ? stCheck.Perfidy : PerfidyState.None,
                    secSinceSurrender,
                    wasInFirefight))
                {
                    mgr.NotifyPowExecuted(target.Brain, point);
                }

                if (!ModConfig.EnableMedicalOverhaul.Value) return;
                if (PlayerSandboxController.IsProtectedPlayer(target)) return;

                SoldierTacticalState st = mgr.GetState(target.Brain);
                WoundZoneKind kind = MapRegion(zone.Region);
                bool arterial = (target.LastOrgans & Organ.Artery) != 0;
                bool venous = (target.LastOrgans & Organ.Vein) != 0;
                st.Medical.InflictWound(kind, energy, arterial, venous);
                st.Suppression.AddCombatShock(0.45f);
                if (ModConfig.EnableMoraleSystem.Value)
                {
                    st.Morale.OnWounded(Mathf.Clamp(energy * 0.45f, 0.15f, 0.8f));
                }
            }

            private static WoundZoneKind MapRegion(BodyRegion region)
            {
                switch (region)
                {
                    case BodyRegion.Head:
                        return WoundZoneKind.Head;
                    case BodyRegion.Chest:
                        return WoundZoneKind.Chest;
                    case BodyRegion.Pelvis:
                        return WoundZoneKind.Abdomen;
                    case BodyRegion.UpperArm:
                    case BodyRegion.Forearm:
                    case BodyRegion.Hand:
                        return WoundZoneKind.Arm;
                    default:
                        return WoundZoneKind.Leg;
                }
            }
        }

        // Enhanced CASEVAC triage rescue finder when vanilla is overly conservative
        [HarmonyPatch(typeof(CombatBrain), "FindCasualty")]
        private static class Patch_CombatBrain_FindCasualty
        {
            private static void Postfix(CombatBrain __instance, ref CombatBrain __result)
            {
                if (__result != null || !ModConfig.EnableMedicalOverhaul.Value || __instance == null) return;
                if (!__instance.RescueWounded || __instance.PlayerControlled) return;
                ArenaTarget body = __instance.Body;
                if (body == null || !body.IsBalanced) return;

                float now = Time.time;
                // Respect vanilla cooldowns so completed/aborted rescues never loop into a Drag carousel!
                if (TacticalReflectionCache.BrainNextCasualtyLookRef != null && now < TacticalReflectionCache.BrainNextCasualtyLookRef(__instance)) return;
                if (TacticalReflectionCache.BrainRescueBlockUntilRef != null && now < TacticalReflectionCache.BrainRescueBlockUntilRef(__instance)) return;

                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;

                bool isMedic = __instance.Duty == CombatBrain.Role.Medic;
                if (__instance.Severity > (isMedic ? 0.42f : 0.35f)) return;
                if (__instance.Suppression > (isMedic ? 0.86f : 0.76f)) return;

                Vector3 here = TacticalCombatManager.SafePos(__instance);
                if (float.IsNaN(here.x) || float.IsInfinity(here.x) || float.IsNaN(here.z) || float.IsInfinity(here.z)) return;
                float radius = isMedic ? Mathf.Max(__instance.RescueRadius, 38f) : Mathf.Max(__instance.RescueRadius, 30f);
                mgr.SoldierGrid.QueryRadius(here.x, here.z, radius, scratchBrains);

                CombatBrain best = null;
                float bestScore = 0f;
                try
                {
                    for (int i = 0; i < scratchBrains.Count; i++)
                {
                    CombatBrain c = scratchBrains[i];
                    if (c == null || c == __instance || c.Team != __instance.Team || !c.Alive) continue;
                    if (c.Captive != CombatBrain.Captivity.None || c.DraggedBy != null) continue;
                    if (TacticalReflectionCache.BrainRescuedAtRef != null && now - TacticalReflectionCache.BrainRescuedAtRef(c) < 12f) continue;
                    if (TacticalReflectionCache.BrainRescueTriedAtRef != null && now - TacticalReflectionCache.BrainRescueTriedAtRef(c) < 6f) continue;

                    SoldierTacticalState cSt = mgr.GetState(c);
                    if (cSt == null) continue;
                    if (!c.NeedsRescue && !cSt.LastMedical.NeedsCasevacDrag) continue;

                    CombatBrain existingRescuer = TacticalReflectionCache.BrainRescuerRef != null ? TacticalReflectionCache.BrainRescuerRef(c) : null;
                    if (existingRescuer != null && existingRescuer != __instance && existingRescuer.Alive) continue;

                    float d = Flat(TacticalCombatManager.SafePos(c) - here).magnitude;
                    if (float.IsNaN(d) || float.IsInfinity(d) || d > radius) continue;

                    // Check if casualty is already in cover
                    bool inCov = false;
                    if (TacticalReflectionCache.BrainInCoverFrom != null && TacticalReflectionCache.BrainGetDanger != null)
                    {
                        try
                        {
                            Vector3 danger = TacticalReflectionCache.BrainGetDanger(c);
                            inCov = TacticalReflectionCache.BrainInCoverFrom(c, danger);
                        }
                        catch (Exception ex)
                        {
                            ModDiagnostics.LogCaught("TacticalPatches.InCoverFrom", ex);
                        }
                    }

                    float score = MedicalModel.EvaluateCasevacScore(new CasevacEvalInput
                    {
                        CasualtyMedical = cSt.LastMedical,
                        VanillaNeedsRescue = c.NeedsRescue,
                        CasualtyInCover = inCov,
                        CasualtyIsCaptive = c.Captive != CombatBrain.Captivity.None,
                        CasualtyAlreadyDragged = c.DraggedBy != null,
                        DistanceM = d,
                        BaseRescueRadiusM = __instance.RescueRadius,
                        RescuerIsMedic = isMedic,
                        RescuerSuppression = __instance.Suppression,
                        RescuerSeverity = __instance.Severity
                    });
                    if (score > 0f)
                    {
                        FieldTriageAction nextAction = MedicalModel.GetNextTriageAction(in cSt.LastMedical);
                        float urgency = MedicalModel.ComputeTriageUrgencyScore(in cSt.LastMedical);
                        if (!float.IsNaN(urgency) && !float.IsInfinity(urgency)) score += urgency * 0.35f;
                        if (nextAction == FieldTriageAction.TourniquetOrPacking) score += 20f;
                        else if (nextAction == FieldTriageAction.ChestSealOrDecompress) score += 12f;
                        if (DeepPhysiologyRuntime.Instance != null && c.Body != null && c.Body.Body != null
                            && DeepPhysiologyRuntime.Instance.TryGetState(c.Body, out HemodynamicsState hemo, out _)
                            && !DeepPhysiologyModel.IsHemodynamicallyStable(in hemo))
                        {
                            score += 18f;
                        }
                    }
                    if (!float.IsNaN(score) && !float.IsInfinity(score) && score > bestScore)
                    {
                        bestScore = score;
                        best = c;
                    }
                    }
                }
                finally
                {
                    scratchBrains.Clear();
                }
                if (best != null) __result = best;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), "StartDrag")]
        private static class Patch_CombatBrain_StartDrag
        {
            private static void Postfix(CombatBrain __instance)
            {
                if (__instance == null) return;
                if (TacticalReflectionCache.BrainDraggingRef != null && TacticalReflectionCache.BrainDraggingRef(__instance) == null)
                    return;
                TacticalTelemetry.RescueDragCount++;
                TacticalTelemetry.OrdersIssued++;
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance, VoiceCategory.MedicEvacDrag);
            }
        }

        [HarmonyPatch(typeof(CombatBrain), "TryTreat")]
        private static class Patch_CombatBrain_TryTreat
        {
            private static void Postfix(CombatBrain __instance, bool __result)
            {
                if (!__result || __instance == null || __instance.PlayerControlled) return;
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance, VoiceCategory.MedicTreating);
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.MedBandage))]
        private static class Patch_CombatBrain_MedBandage
        {
            private static void Postfix(CombatBrain p, bool __result)
            {
                if (!__result || p == null) return;
                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(p);
                if (st != null)
                {
                    st.Medical.ApplyBandage();
                    st.NeckWound.Stabilize();
                    st.WoundAnim.Stabilize();
                }
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
                if (!p.PlayerControlled && p.Alive)
                {
                    float thanksDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.85f, UnityEngine.Random.value);
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(p, VoiceCategory.MedicThanks, thanksDelay);
                }
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.MedTourniquet))]
        private static class Patch_CombatBrain_MedTourniquet
        {
            private static void Postfix(CombatBrain p, bool __result)
            {
                if (!__result || p == null) return;
                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(p);
                if (st != null)
                {
                    st.Medical.ApplyTourniquet();
                    st.NeckWound.Stabilize();
                    st.WoundAnim.Stabilize();
                }
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.MedTransfusion))]
        private static class Patch_CombatBrain_MedTransfusion
        {
            private static void Postfix(CombatBrain p, bool __result)
            {
                if (!__result || p == null) return;
                TacticalCombatManager.Instance?.GetState(p)?.Medical.ApplyFluidResuscitation(750f);
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.MedSeal))]
        private static class Patch_CombatBrain_MedSeal
        {
            private static void Postfix(CombatBrain p, bool __result)
            {
                if (!__result || p == null) return;
                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(p);
                if (st != null) { st.Medical.ApplyChestSeal(); st.WoundAnim.Stabilize(); }
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.MedNeedle))]
        private static class Patch_CombatBrain_MedNeedle
        {
            private static void Postfix(CombatBrain p, bool __result)
            {
                if (!__result || p == null) return;
                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(p);
                if (st != null) { st.Medical.ApplyNeedleDecompression(); st.WoundAnim.Stabilize(); }
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.MedSplint))]
        private static class Patch_CombatBrain_MedSplint
        {
            private static void Postfix(CombatBrain p, bool __result)
            {
                if (!__result || p == null) return;
                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(p);
                if (st != null) { st.Medical.ApplySplint(); st.WoundAnim.Stabilize(); }
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.MedInject))]
        private static class Patch_CombatBrain_MedInject
        {
            private static void Postfix(CombatBrain p, bool __result)
            {
                if (!__result || p == null) return;
                TacticalCombatManager.Instance?.GetState(p)?.Medical.ApplyAnalgesic();
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        // Track completed Self-Aid (bandage / tourniquet / painkiller in cover or on ground) and stabilize active wound clutch!
        [HarmonyPatch(typeof(CombatBrain), "AidStep")]
        private static class Patch_CombatBrain_AidStep
        {
            private static void Prefix(CombatBrain __instance, float dt, out bool __state)
            {
                __state = false;
                if (__instance == null || float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f
                    || TacticalReflectionCache.BrainAidTimeRef == null || TacticalReflectionCache.BrainAidDurRef == null) return;
                try
                {
                    int curAid = TacticalReflectionCache.GetBrainAidInt(__instance);
                    if (curAid == 0) return;
                    float t = TacticalReflectionCache.BrainAidTimeRef(__instance);
                    float dur = TacticalReflectionCache.BrainAidDurRef(__instance);
                    if (t < dur && t + dt >= dur) __state = true;
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("TacticalPatches.AidStepPrefix", ex);
                }
            }

            private static void Postfix(CombatBrain __instance, bool __state)
            {
                if (!__state || __instance == null) return;
                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(__instance);
                if (st != null)
                {
                    st.Medical.ApplyBandage();
                    st.NeckWound.Stabilize();
                    st.WoundAnim.Stabilize();
                }
                TacticalTelemetry.WoundedTreatedCount++;
                TacticalTelemetry.OrdersCompleted++;
            }
        }

        // =========================================================================
        //  6. REALISTIC LETHALITY (FIX SVD 4-5 BODY HITS) + SMART ANTI-OPEN-FIELD BANDAGE
        //     + UNIFIED WOUND ANIMATIONS + GOD MODE SHIELDS
        // =========================================================================
        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Stops))]
        private static class Patch_ArenaTarget_Stops
        {
            private static bool Prefix(ArenaTarget __instance, HitZone zone, Vector3 point, Vector3 direction, float energy, ref ArenaTarget.Protection __result)
            {
                if (!ModConfig.EnableRealisticLethality.Value || __instance == null || __instance.Body == null || zone == null)
                    return true;
                if (float.IsNaN(energy) || float.IsInfinity(energy) || energy < 0f)
                    return true;
                if (PlayerSandboxController.IsProtectedPlayer(__instance))
                    return true;

                // Refresh vanilla armour flags once
                TacticalReflectionCache.TargetLookArmour?.Invoke(__instance);
                bool hasPlate = TacticalReflectionCache.TargetPlateRef != null && TacticalReflectionCache.TargetPlateRef(__instance);
                bool hasHelmet = TacticalReflectionCache.TargetHelmetRef != null && TacticalReflectionCache.TargetHelmetRef(__instance);

                bool isChest = zone == __instance.Body.Chest;
                bool isHead = zone == __instance.Body.Head;
                if (!isChest && !isHead)
                {
                    __result = ArenaTarget.Protection.None;
                    return false;
                }

                // Geometry coverage check matching DummyWar's real plate & helmet bounds
                int plateSide = 0;
                float incidenceDot = 1f;
                if (isChest)
                {
                    if (!hasPlate) { __result = ArenaTarget.Protection.None; return false; }
                    Transform cTf = __instance.Body.Chest.transform;
                    Vector3 lp = cTf.InverseTransformPoint(point);
                    Vector3 ld = cTf.InverseTransformDirection(direction.normalized);
                    if (Mathf.Abs(lp.x) > 0.14f || lp.y < -0.19f || lp.y > 0.15f || Mathf.Abs(ld.z) < 0.55f)
                    {
                        __result = ArenaTarget.Protection.None;
                        return false;
                    }
                    plateSide = lp.z > 0f ? 0 : 1;
                    incidenceDot = Mathf.Abs(ld.z);
                }
                else if (isHead)
                {
                    if (!hasHelmet) { __result = ArenaTarget.Protection.None; return false; }
                    Transform hTf = __instance.Body.Head.transform;
                    Vector3 lp = hTf.InverseTransformPoint(point);
                    if (!(lp.y > 0.025f) && (!(lp.y > -0.03f) || !(lp.z < -0.03f)))
                    {
                        __result = ArenaTarget.Protection.None;
                        return false;
                    }
                    Vector3 outNorm = (point - hTf.TransformPoint(new Vector3(0f, -0.02f, 0f))).normalized;
                    incidenceDot = Mathf.Clamp01(Vector3.Dot(-direction.normalized, outNorm));
                }

                SoldierTacticalState st = (__instance.Brain != null && TacticalCombatManager.Instance != null)
                    ? TacticalCombatManager.Instance.GetState(__instance.Brain) : null;
                int priorHits = st != null ? st.PlateDamage[plateSide] : 0;
                int priorHelm = st != null ? st.HelmetDamage : 0;
                if (st != null) st.PendingArmorResidualEnergy = -1f;

                var eval = RoundSpecs.ActiveSpec != null
                    ? BulletSpecModel.EvaluateArmor(RoundSpecs.ActiveSpec, RoundSpecs.ActiveSpeed, RoundSpecs.ActiveTumbling,
                        isChest, isChest ? priorHits : priorHelm, energy, incidenceDot, UnityEngine.Random.value)
                    : LethalityModel.EvaluateArmor(
                        isChest, isHead, hasPlate, hasHelmet, priorHits, energy, incidenceDot,
                        UnityEngine.Random.value, ActiveSegmentIsBluntHeavyPistol, priorHelm);
                if (RoundSpecs.ActiveSpec != null && energy > 0f
                    && (eval.Outcome == ArmorOutcome.PenetratedPlate || eval.Outcome == ArmorOutcome.PenetratedHelmet))
                {
                    RoundSpecs.ActiveArmorRetained = Mathf.Clamp01(eval.ResidualEnergy / energy);
                }
                if (st != null)
                {
                    if (isChest && eval.PlateDamageAdded > 0)
                        st.PlateDamage[plateSide] += eval.PlateDamageAdded;
                    if (isHead && eval.HelmetDamageAdded > 0)
                        st.HelmetDamage += eval.HelmetDamageAdded;
                }
                float safeBackface = (!float.IsNaN(eval.BackfaceTrauma) && !float.IsInfinity(eval.BackfaceTrauma) && eval.BackfaceTrauma > 0f) ? eval.BackfaceTrauma : 0f;
                if (eval.Outcome != ArmorOutcome.NoArmor)
                {
                    LocalFlinchController.NotifyArmorOutcome(__instance, eval.Outcome, safeBackface);
                }

                if (eval.Outcome == ArmorOutcome.StoppedByPlate)
                {
                    // Localized armor plate dent deformation + realistic backface trauma & knockdown + metallic plate thud!
                    TacticalAcousticsEngine.Instance?.PlayMaterialImpact(point, ImpactSurfaceKind.ArmorPlate, energy);
                    BodyDeformationSystem.Instance?.DeformAtImpact(__instance, zone, point, direction, energy, isBluntArmorDent: true, boneFractured: false);
                    if (TacticalReflectionCache.TargetTraumaRef != null && safeBackface > 0f)
                    {
                        TacticalReflectionCache.TargetTraumaRef(__instance) += safeBackface;
                    }
                    if (eval.KnockdownForce && __instance.Phase == ActiveRagdollPhase.Walking && TacticalReflectionCache.TargetEnterPhase != null)
                    {
                        TacticalReflectionCache.TargetEnterPhase(__instance, ActiveRagdollPhase.Falling);
                    }
                    if (__instance.Brain != null && energy >= 2.2f)
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance.Brain, VoiceCategory.PainHit, 0f, WoundSeverityTier.Graze);
                    }
                    BallisticPenetrationPipeline.NotifyArmorStopped(__instance);
                    __result = ArenaTarget.Protection.Plate;
                    return false;
                }

                if (eval.Outcome == ArmorOutcome.DeflectedByHelmet)
                {
                    TacticalAcousticsEngine.Instance?.PlayMaterialImpact(point, ImpactSurfaceKind.Helmet, energy);
                    BodyDeformationSystem.Instance?.DeformAtImpact(__instance, zone, point, direction, energy, isBluntArmorDent: true, boneFractured: false);
                    if (eval.HelmetConcussion)
                    {
                        if (st != null && ModConfig.EnableMedicalOverhaul.Value)
                        {
                            st.Medical.ApplyConcussion(Mathf.Clamp(energy * 0.28f, 0.25f, 0.85f));
                        }
                        TacticalCombatManager.Instance?.TriggerWoundAnimation(__instance, zone, point, -direction.normalized, direction, energy, helmetStopped: true);
                        if (__instance.Brain != null)
                            VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance.Brain, VoiceCategory.PainHit, 0f, WoundSeverityTier.Graze);
                    }
                    BallisticPenetrationPipeline.NotifyArmorStopped(__instance);
                    __result = ArenaTarget.Protection.Helmet;
                    return false;
                }

                if (st != null && (eval.Outcome == ArmorOutcome.PenetratedPlate || eval.Outcome == ArmorOutcome.PenetratedHelmet)
                    && eval.ResidualEnergy > 0f)
                {
                    st.PendingArmorResidualEnergy = eval.ResidualEnergy;
                }

                __result = ArenaTarget.Protection.None;
                return false;
            }
        }

        private static float ReadOpenBleeding(CombatBrain brain)
        {
            if (brain != null && brain.Body != null && TacticalReflectionCache.TargetBleedingRef != null)
            {
                WoundBleeding wb = TacticalReflectionCache.TargetBleedingRef(brain.Body);
                if (wb != null) return wb.OpenBleeding;
            }
            return 0f;
        }

        private static bool EvaluateOpenFieldSelfAidBlock(CombatBrain brain, SoldierTacticalState st, float underFireWindowSec, float openBleed)
        {
            Vector3 pos = TacticalCombatManager.SafePos(brain);
            CoverPoint cp = TacticalCombatManager.GetVanillaCover(brain);
            bool inCover = cp != null && (cp.Position - pos).sqrMagnitude < 2.6f * 2.6f;
            bool underFire = brain.Suppression > 0.14f || (brain.Body != null && Time.time - brain.Body.LastAttackTime < underFireWindowSec);
            bool onGround = brain.Body != null && brain.Body.Phase == ActiveRagdollPhase.OnGround;
            float enemyDist = (brain.Enemy != null && brain.Enemy.Body != null) ? Vector3.Distance(pos, TacticalCombatManager.PerceivedEnemyPos(brain)) : 999f;
            if (float.IsNaN(enemyDist) || float.IsInfinity(enemyDist) || enemyDist < 0f) enemyDist = 999f;
            if (float.IsNaN(openBleed) || float.IsInfinity(openBleed) || openBleed < 0f) openBleed = 0f;

            return !BotPersonalityModel.CanSafelySelfBandage(
                inCover,
                underFire,
                Mathf.Max(brain.Suppression, st.LastSuppression.Level),
                brain.EnemyVisible,
                enemyDist,
                onGround,
                openBleed,
                in st.Traits);
        }

        // Prevent bots from foolishly kneeling to bandage in the middle of an open field under fire!
        [HarmonyPatch(typeof(CombatBrain), "WantsSelfAid")]
        private static class Patch_CombatBrain_WantsSelfAid
        {
            private static bool Prefix(CombatBrain __instance, ref bool __result)
            {
                if (!ModConfig.EnableHitReactionsAndSmartBandage.Value || __instance == null || __instance.PlayerControlled)
                    return true;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return true;

                SoldierTacticalState st = mgr.GetState(__instance);
                if (Time.time < st.NextOpenFieldAidBlockUntil)
                {
                    __result = false;
                    return false;
                }

                float openBleed = ReadOpenBleeding(__instance);
                // Early exit for healthy / uninjured soldiers (zero wasted work & accurate telemetry!)
                bool needsPainkiller = __instance.Body != null && __instance.Body.FeltPain > 0.48f && __instance.Injectors > 0 && __instance.Body.Analgesia < 0.2f;
                if (openBleed <= 0.10f && !needsPainkiller)
                {
                    return true;
                }

                // Block bandaging during acute bone-shatter collapse scream (first 3.0s) or while cowering under enemy gun barrel!
                if (st.LastPose.WinningState == ExclusivePoseState.DefensiveHandShield
                    || (st.LastPose.WinningState == ExclusivePoseState.BoneFractureAgony && st.LastPose.BonePhase == BoneAgonyPhase.CollapseAndScream))
                {
                    try { TacticalReflectionCache.BrainEndAid?.Invoke(__instance); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalPatches.EndAidPoseGate", ex); }
                    st.NextOpenFieldAidBlockUntil = Time.time + 0.45f;
                    __result = false;
                    return false;
                }
                if (EvaluateOpenFieldSelfAidBlock(__instance, st, 5.0f, openBleed))
                {
                    TacticalTelemetry.OpenFieldBandagesBlocked++;
                    st.NextOpenFieldAidBlockUntil = Time.time + 0.45f;
                    __result = false;
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), "SelfAid")]
        private static class Patch_CombatBrain_SelfAid
        {
            private static bool Prefix(CombatBrain __instance, ref CombatOrders orders)
            {
                if (!ModConfig.EnableHitReactionsAndSmartBandage.Value || __instance == null || __instance.PlayerControlled)
                    return true;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return true;

                SoldierTacticalState st = mgr.GetState(__instance);
                // Block bandaging during acute bone-shatter collapse scream (first 3.0s) or while cowering under enemy gun barrel!
                if (st.LastPose.WinningState == ExclusivePoseState.DefensiveHandShield
                    || (st.LastPose.WinningState == ExclusivePoseState.BoneFractureAgony && st.LastPose.BonePhase == BoneAgonyPhase.CollapseAndScream))
                {
                    try { TacticalReflectionCache.BrainEndAid?.Invoke(__instance); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalPatches.EndAidPoseGate", ex); }
                    return false;
                }
                if (EvaluateOpenFieldSelfAidBlock(__instance, st, 4.5f, ReadOpenBleeding(__instance)))
                {
                    TacticalTelemetry.OpenFieldBandagesBlocked++;
                    st.NextOpenFieldAidBlockUntil = Time.time + 0.45f;
                    try { TacticalReflectionCache.BrainEndAid?.Invoke(__instance); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalPatches.EndAidOpenField", ex); }
                    try { TacticalReflectionCache.BrainEnterMode?.Invoke(__instance, CombatBrain.Mode.Alert); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalPatches.EnterAlertOpenField", ex); }
                    return false;
                }
                return true;
            }
        }

        // Scoped honest-lethality guard active ONLY during ArenaTarget.Hit execution (cleared in Finalizer!)
        private static int activeHitTargetId;
        private static bool suppressVanillaBrainDie;
        private static bool suppressVanillaTraumaDie;

        [HarmonyPatch(typeof(ArenaTarget), "Die", new[] { typeof(DeathCause) })]
        private static class Patch_ArenaTarget_Die_HonestAnatomy
        {
            private static bool Prefix(ArenaTarget __instance, DeathCause cause)
            {
                if (__instance == null || activeHitTargetId == 0) return true;
                if (__instance.GetInstanceID() != activeHitTargetId) return true;
                if (cause == DeathCause.Brain && suppressVanillaBrainDie) return false;
                if (cause == DeathCause.Trauma && suppressVanillaTraumaDie) return false;
                return true;
            }
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Hit))]
        private static class Patch_ArenaTarget_Hit
        {
            private struct HitState
            {
                public bool IsNeckHit;
                public bool HasPrecomputedPath;
                public AnatomyPath PrecomputedPath;
                public AnatomicalDeathDecision DeathDecision;
                public float PreTrauma;
            }

            private static bool Prefix(ArenaTarget __instance, HitZone zone, Vector3 point, Vector3 direction, Vector3 normal, ref float energy, out HitState __state)
            {
                __state = default;
                activeHitTargetId = 0;
                suppressVanillaBrainDie = false;
                suppressVanillaTraumaDie = false;
                if (PlayerSandboxController.IsProtectedPlayer(__instance))
                {
                    return false;
                }
                if (float.IsNaN(energy) || float.IsInfinity(energy) || energy < 0f) energy = 0f;
                // BP-005: Apply post-penetration ResidualEnergy when the bullet just defeated a plate or helmet!
                if (__instance != null && __instance.Brain != null && TacticalCombatManager.Instance != null)
                {
                    SoldierTacticalState stArmor = TacticalCombatManager.Instance.GetState(__instance.Brain);
                    if (stArmor != null && stArmor.PendingArmorResidualEnergy >= 0f)
                    {
                        if (ModConfig.EnableRealisticLethality.Value && stArmor.PendingArmorResidualEnergy < energy)
                        {
                            energy = stArmor.PendingArmorResidualEnergy;
                        }
                        stArmor.PendingArmorResidualEnergy = -1f;
                    }
                }
                if (__instance == null || __instance.Body == null || __instance.Body.Dead || zone == null)
                    return true;

                __state.PreTrauma = TacticalReflectionCache.TargetTraumaRef != null ? TacticalReflectionCache.TargetTraumaRef(__instance) : 0f;

                if (ModConfig.EnableMedicalOverhaul.Value)
                {
                    bool isHead = zone.Region == BodyRegion.Head && __instance.Body.Head != null;
                    bool isChest = zone.Region == BodyRegion.Chest && __instance.Body.Chest != null;
                    Vector3 localHead = isHead ? __instance.Body.Head.transform.InverseTransformPoint(point) : Vector3.zero;
                    float headY = localHead.y;
                    float chestY = isChest ? __instance.Body.Chest.transform.InverseTransformPoint(point).y : 0f;

                    // Anterior mouth / mandible hits (z >= 0.046, y > -0.085) are Jaw/Mouth wounds, NOT throat/neck wounds!
                    bool isAnteriorMouthJaw = isHead && localHead.z >= 0.046f && headY > -0.085f;
                    if (!isAnteriorMouthJaw && NeckWoundModel.IsNeckHit(isHead, headY, isChest, chestY))
                    {
                        __state.IsNeckHit = true;
                        if (isHead && energy >= 2.4f)
                        {
                            energy = 1.85f;
                        }
                    }
                }

                // Single synchronous AnatomyPath trace + honest anatomical death guard BEFORE vanilla Hit runs!
                if (ModConfig.EnableDeepAnatomy.Value && energy > 0f
                    && !float.IsNaN(direction.x) && !float.IsInfinity(direction.x) && direction.sqrMagnitude > 1e-6f)
                {
                    Vector3 dirNorm = direction.normalized;
                    int side = TacticalCombatManager.GetLimbSide(__instance.Body, zone);
                    AnatomicalRegion reg = BodyDeformationSystem.MapRegion(zone.Region);
                    BallisticPenetrationPipeline.ComputeBackfaceFreeExitPoint(zone, point, dirNorm, out Vector3 exitPt, out _, out _);
                    AnatomyPath path = AnatomyTissueModel.TracePath(
                        reg,
                        TacticalCombatManager.ToSim(zone.transform.InverseTransformPoint(point)),
                        TacticalCombatManager.ToSim(zone.transform.InverseTransformPoint(exitPt)),
                        side,
                        energy);
                    __state.HasPrecomputedPath = true;
                    __state.PrecomputedPath = path;
                    __state.DeathDecision = AnatomyModel.EvaluateAnatomicalDeathRules(reg, path.Organs, path.Fractures, energy);

                    activeHitTargetId = __instance.GetInstanceID();
                    suppressVanillaBrainDie = __state.DeathDecision.SuppressVanillaBrainDeath;
                    suppressVanillaTraumaDie = __state.DeathDecision.SuppressVanillaTraumaDeath;
                }
                return true;
            }

            private static Exception Finalizer(Exception __exception)
            {
                activeHitTargetId = 0;
                suppressVanillaBrainDie = false;
                suppressVanillaTraumaDie = false;
                return __exception;
            }

            private static void Postfix(ArenaTarget __instance, HitZone zone, Vector3 point, Vector3 direction, Vector3 normal, float energy, HitState __state)
            {
                // Release scoped guard before our own anatomical deaths run below.
                activeHitTargetId = 0;
                suppressVanillaBrainDie = false;
                suppressVanillaTraumaDie = false;

                if (__instance == null || __instance.Body == null) return;
                if (PlayerSandboxController.IsProtectedPlayer(__instance)) return;

                // Distinct flesh ballistic impact thud
                TacticalAcousticsEngine.Instance?.PlayMaterialImpact(point, ImpactSurfaceKind.Flesh, energy);

                // Clamp limb trauma so shots to foot/hand/arm/leg NEVER cause abstract HP-bar trauma death!
                if (__state.DeathDecision.ClampLimbTrauma && !__instance.Body.Dead && TacticalReflectionCache.TargetTraumaRef != null)
                {
                    float curT = TacticalReflectionCache.TargetTraumaRef(__instance);
                    float maxAllowed = Mathf.Max(__state.PreTrauma, 75f);
                    if (curT > maxAllowed) TacticalReflectionCache.TargetTraumaRef(__instance) = maxAllowed;
                }

                // 1. Realistic torso lethality (fixes SVD 7.62x54R taking 4-5 shots while keeping soft-tissue misses non-instant!)
                if (ModConfig.EnableRealisticLethality.Value && !__instance.Body.Dead && zone != null
                    && (zone.Region == BodyRegion.Chest || zone.Region == BodyRegion.Pelvis))
                {
                    float curTrauma = TacticalReflectionCache.TargetTraumaRef != null ? TacticalReflectionCache.TargetTraumaRef(__instance) : 0f;
                    bool vital = (__instance.LastOrgans & (Organ.Heart | Organ.Aorta | Organ.LeftLung | Organ.RightLung | Organ.Liver | Organ.ThoracicSpine | Organ.LumbarSpine)) != 0
                        || (__state.HasPrecomputedPath && (__state.PrecomputedPath.Organs & (AnatomicalOrgan.Heart | AnatomicalOrgan.Aorta | AnatomicalOrgan.VenaCava | AnatomicalOrgan.LeftLung | AnatomicalOrgan.RightLung | AnatomicalOrgan.Liver | AnatomicalOrgan.Spleen | AnatomicalOrgan.ThoracicSpine | AnatomicalOrgan.LumbarSpine)) != 0);
                    bool isCiv = __instance.Brain == null;
                    var lethal = LethalityModel.EvaluatePenetratingTorsoHit(
                        zone.Region == BodyRegion.Chest,
                        zone.Region == BodyRegion.Pelvis,
                        energy * RoundSpecs.ActiveWoundFactor,
                        curTrauma,
                        vital,
                        isCiv);

                    if (lethal.ExtraTrauma > 0f && TacticalReflectionCache.TargetTraumaRef != null)
                    {
                        TacticalReflectionCache.TargetTraumaRef(__instance) = curTrauma + lethal.ExtraTrauma;
                    }
                    if (lethal.ExtraBloodLossMl > 0f && __instance.Vitals != null)
                    {
                        __instance.Vitals.Bleed(lethal.ExtraBloodLossMl);
                    }
                    if (lethal.InstantLethal && TacticalReflectionCache.TargetDie != null)
                    {
                        TacticalReflectionCache.TargetDie(__instance, DeathCause.Trauma);
                    }
                    else if (lethal.ForceCollapse && !__instance.Body.Dead && __instance.Phase == ActiveRagdollPhase.Walking && TacticalReflectionCache.TargetEnterPhase != null)
                    {
                        TacticalReflectionCache.TargetEnterPhase(__instance, ActiveRagdollPhase.Collapsing);
                    }
                }

                if (__instance.Body.Dead)
                {
                    // Still deform mesh & record anatomy trace even on lethal finishing shot, and immediately cut off voice!
                    BodyDeformationSystem.Instance?.DeformAtImpact(__instance, zone, point, direction, energy, isBluntArmorDent: false, boneFractured: false);
                    if (__state.HasPrecomputedPath && __instance.Brain != null && TacticalCombatManager.Instance != null)
                    {
                        SoldierTacticalState stDead = TacticalCombatManager.Instance.GetState(__instance.Brain);
                        stDead?.Anatomy.ApplyPath(in __state.PrecomputedPath, energy);
                    }
                    if (__instance.Brain != null) VoiceSoundManager.Instance?.InterruptSpeaker(__instance.Brain.GetInstanceID());
                    return;
                }

                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;

                // 2. Deep 20-organ Anatomy + Localized Body Mesh Deformation + Neck/Spinal/Organ Wound Animations + Voices!
                if (__state.IsNeckHit)
                {
                    BodyDeformationSystem.Instance?.DeformAtImpact(__instance, zone, point, direction, energy, isBluntArmorDent: false, boneFractured: false);
                    if (__instance.Brain != null) VoiceSoundManager.Instance?.InterruptSpeaker(__instance.Brain.GetInstanceID());
                    mgr.TriggerNeckWound(__instance, zone, point, normal, direction, energy);
                    if (__instance.Brain != null) VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance.Brain, VoiceCategory.ThroatChoke);
                }
                else
                {
                    mgr.ProcessAnatomicalHit(__instance, zone, point, normal, direction, energy, helmetStopped: false,
                        hasPrecomputedPath: __state.HasPrecomputedPath, precomputedPath: in __state.PrecomputedPath);
                }

                // 3. Individual personality-driven hit reaction (or notify CivilianAgent if civilian!)
                if (__instance.Brain != null)
                {
                    mgr.TriggerHitReaction(__instance.Brain, __instance, zone, energy, direction);
                }
                else
                {
                    CivilianAgent civ = __instance.GetComponent<CivilianAgent>();
                    if (civ != null) civ.OnBulletHit(zone, point, direction, energy);
                }
            }
        }

        // Enforce true gravity-driven limp ragdoll arms AFTER ArenaTarget.FixedUpdate (overrides vanilla 260f else-branch arm drive on broken arms!)
        [HarmonyPatch(typeof(ArenaTarget), "FixedUpdate")]
        private static class Patch_ArenaTarget_FixedUpdate_BrokenArmLimp
        {
            private static void Postfix(ArenaTarget __instance)
            {
                if (TacticalCombatManager.ActiveBrokenArmCount == 0) return;
                if (__instance == null || __instance.Brain == null || __instance.Body == null || __instance.Body.Dead) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;
                SoldierTacticalState st = mgr.GetState(__instance.Brain);
                if (st == null || (!st.LastPose.LeftArmForceLimp && !st.LastPose.RightArmForceLimp)) return;

                RagdollBody rag = __instance.Body;
                if (st.LastPose.LeftArmForceLimp)
                {
                    if (rag.UpperArms != null && rag.UpperArms.Length > 0 && rag.UpperArms[0] != null)
                        JointMotor.Apply(rag.UpperArms[0], rag.UpperArms[0].RestRelative, 0f, 1.2f, 1.5f, 0f, forceWrite: true);
                    if (rag.Forearms != null && rag.Forearms.Length > 0 && rag.Forearms[0] != null)
                        JointMotor.Apply(rag.Forearms[0], rag.Forearms[0].RestRelative, 0f, 1.0f, 1.5f, 0f, forceWrite: true);
                }
                if (st.LastPose.RightArmForceLimp)
                {
                    if (rag.UpperArms != null && rag.UpperArms.Length > 1 && rag.UpperArms[1] != null)
                        JointMotor.Apply(rag.UpperArms[1], rag.UpperArms[1].RestRelative, 0f, 1.2f, 1.5f, 0f, forceWrite: true);
                    if (rag.Forearms != null && rag.Forearms.Length > 1 && rag.Forearms[1] != null)
                        JointMotor.Apply(rag.Forearms[1], rag.Forearms[1].RestRelative, 0f, 1.0f, 1.5f, 0f, forceWrite: true);
                }
            }
        }
    }
}
