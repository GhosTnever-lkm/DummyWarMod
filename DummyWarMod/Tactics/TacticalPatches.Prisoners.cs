using System;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    public static partial class TacticalPatches
    {
        // =========================================================================
        //  4. PRISONERS / SURRENDER & GRENADE DISCIPLINE OVERHAUL
        // =========================================================================
        [HarmonyPatch(typeof(CombatBrain), "TryGrenade")]
        private static class Patch_CombatBrain_TryGrenade
        {
            private static bool Prefix(CombatBrain __instance, ref bool __result)
            {
                if (!ModConfig.EnableTacticalCoordination.Value || __instance == null || __instance.PlayerControlled)
                    return true;
                if (__instance.Grenades <= 0 || __instance.Body == null || __instance.Body.Throwing || __instance.Reloading)
                    return true;
                TacticalCombatManager mgrPre = TacticalCombatManager.Instance;
                if (mgrPre != null)
                {
                    SoldierTacticalState stPre = mgrPre.GetState(__instance);
                    if (stPre != null && (stPre.Anatomy.RightArmBroken || stPre.Anatomy.ArmsParalyzed))
                    {
                        __result = false;
                        return false;
                    }
                }
                if (TacticalReflectionCache.BrainNextGrenadeLookRef != null && Time.time < TacticalReflectionCache.BrainNextGrenadeLookRef(__instance))
                {
                    __result = false;
                    return false;
                }

                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return true;

                // Evaluate grenade discipline BEFORE vanilla spawns opening-second grenade volleys!
                Vector3 targetPos = (__instance.Enemy != null && __instance.Enemy.Alive)
                    ? TacticalCombatManager.SafePos(__instance.Enemy)
                    : TacticalCombatManager.SafePos(__instance) + __instance.transform.forward * 16f;

                int cluster = 0;
                mgr.SoldierGrid.QueryRadius(targetPos.x, targetPos.z, 6.5f, scratchBrains);
                try
                {
                    for (int i = 0; i < scratchBrains.Count; i++)
                    {
                        CombatBrain o = scratchBrains[i];
                        if (o != null && o.Alive && o.Team != __instance.Team && o.Captive == CombatBrain.Captivity.None)
                            cluster++;
                    }
                }
                finally
                {
                    scratchBrains.Clear();
                }

                bool targetInCover = __instance.Enemy != null && TacticalCombatManager.GetVanillaCover(__instance.Enemy) != null;
                if (!mgr.CanThrowTacticalGrenade(__instance, targetPos, cluster, targetInCover, out float nextDelay))
                {
                    if (TacticalReflectionCache.BrainNextGrenadeLookRef != null)
                    {
                        TacticalReflectionCache.BrainNextGrenadeLookRef(__instance) = Time.time + Mathf.Max(1.5f, nextDelay);
                    }
                    __result = false;
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.ThrowGrenade))]
        private static class Patch_CombatBrain_ThrowGrenade
        {
            private struct ThrowGrenadePreState
            {
                public int PreGrenades;
                public bool PreThrowing;
            }

            private static void Prefix(CombatBrain __instance, out ThrowGrenadePreState __state)
            {
                __state = default;
                if (__instance == null) return;
                __state.PreGrenades = __instance.Grenades;
                __state.PreThrowing = __instance.Body != null && __instance.Body.Throwing;
            }

            private static void Postfix(CombatBrain __instance, Vector3 aim, ThrowGrenadePreState __state)
            {
                if (__instance == null) return;
                // Only trigger grenade voice/cooldown when a grenade was ACTUALLY consumed / throw animation ACTUALLY began!
                // Prevents pressing G with 0 grenades (or while switching/downed) from shouting "Граната пошла!"
                bool actuallyStarted = __instance.Grenades < __state.PreGrenades
                    || (!__state.PreThrowing && __instance.Body != null && __instance.Body.Throwing);
                if (!actuallyStarted) return;

                TacticalCombatManager.Instance?.RecordGrenadeThrown(__instance, aim);
            }
        }

        [HarmonyPatch(typeof(HandGrenade), nameof(HandGrenade.Throw))]
        private static class Patch_HandGrenade_Throw
        {
            private static void Postfix(HandGrenade __result, ArenaTarget thrower)
            {
                if (__result == null) return;
                TacticalCombatManager.Instance?.RegisterLiveGrenade(__result, thrower);
            }
        }

        [HarmonyPatch(typeof(CombatBrain), "ConsiderSurrender")]
        private static class Patch_CombatBrain_ConsiderSurrender
        {
            private static bool Prefix(CombatBrain __instance)
            {
                if (!ModConfig.EnablePrisonerOverhaul.Value || __instance == null) return true;
                // Prisoner liberation / return-to-combat is handled by PrisonerModel.EvaluatePrisonerLiberation in StepTacticalStates
                // (prevents vanilla ConsiderTakingUpArms from overriding Released mercy POWs or ignoring archetypes!)
                if (__instance.Captive != CombatBrain.Captivity.None || __instance.PlayerControlled || !__instance.Alive) return false;

                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return true;
                SoldierTacticalState st = mgr.GetState(__instance);
                if (st == null) return false;
                if (Time.time < st.NextSurrenderCheck) return false;
                st.NextSurrenderCheck = Time.time + 3.4f;

                // Active commissar deterrence blocks passive surrender
                if (st.IsCommissarDeterred) return false;

                // NEVER suddenly surrender in the middle of an active gunfight/burst!
                bool inActiveFirefight = __instance.Body != null && (Time.time - __instance.Body.LastAttackTime) < 2.6f;

                // Quick exit for healthy armed soldiers with decent morale (unless flashed/concussed!)
                bool outOfAmmo = __instance.Body != null && __instance.Body.Rifle != null && __instance.Body.Rifle.Empty;
                bool unarmed = __instance.Body == null || !__instance.Body.Armed;
                bool isFlashed = Time.time < st.BlindedUntil;
                if (PrisonerModel.IsInResurrenderCooldown(Time.time - st.LiberatedAt, directDemandShouted: false, unarmedOrDry: unarmed || outOfAmmo, morale: st.Morale.Morale))
                    return false;
                if (inActiveFirefight && !isFlashed && !unarmed) return false;
                if (st.Morale.Morale > 26f && !outOfAmmo && !unarmed && !isFlashed) return false;

                Vector3 pos = TacticalCombatManager.SafePos(__instance);
                Vector3 headPos = (__instance.Body != null && __instance.Body.Body != null && __instance.Body.Body.Head != null && __instance.Body.Body.Head.Body != null)
                    ? __instance.Body.Body.Head.Body.position
                    : pos + Vector3.up * 1.45f;
                Vector3 myRight = (__instance.Body != null && __instance.Body.Body != null && __instance.Body.Body.Chest != null)
                    ? __instance.Body.Body.Chest.transform.right : __instance.transform.right;
                myRight.y = 0f;
                if (myRight.sqrMagnitude < 1e-4f) myRight = Vector3.right;
                myRight.Normalize();

                mgr.SoldierGrid.QueryRadius(pos.x, pos.z, 30f, scratchBrains);
                int armedAllies = 0;
                int surrenderedAllies = 0;
                int visibleEnemies = 0;
                float nearestEnemy = 999f;
                CombatBrain nearestEnemyBrain = null;
                bool aimedAt = false;
                bool surroundedL = false;
                bool surroundedR = false;
                bool ruthlessAllyWatching = false;
                bool deterrableByWatch = st.Traits.Archetype == BotArchetype.Disciplined
                    || st.Traits.Archetype == BotArchetype.Stoic
                    || st.Traits.Archetype == BotArchetype.Aggressive;

                try
                {
                    for (int i = 0; i < scratchBrains.Count; i++)
                    {
                        CombatBrain o = scratchBrains[i];
                        if (o == null || o == __instance || !o.Alive) continue;
                    Vector3 oPos = TacticalCombatManager.SafePos(o);
                    float dSq = Flat(oPos - pos).sqrMagnitude;
                    if (dSq > 784f) continue;
                    float d = Mathf.Sqrt(dSq);
                    if (o.Team == __instance.Team)
                    {
                        if (o.Captive != CombatBrain.Captivity.None)
                        {
                            if (d <= 14f) surrenderedAllies++;
                            continue;
                        }
                        if (d < 24f && o.Body != null && o.Body.Armed && o.Severity < 0.6f)
                        {
                            armedAllies++;
                            if (deterrableByWatch && !ruthlessAllyWatching && ModConfig.EnableFriendlyDeserterResponse.Value
                                && !o.PlayerControlled && d <= 14f && o.Body.Rifle != null && !o.Body.Rifle.Empty)
                            {
                                SoldierTacticalState ost = mgr.GetState(o);
                                if (ost != null && (ost.Traits.Archetype == BotArchetype.Fanatic || ost.Memory.WitnessedPowExecution))
                                {
                                    Vector3 oEye = (o.Body.Body != null && o.Body.Body.Head != null && o.Body.Body.Head.Body != null)
                                        ? o.Body.Body.Head.Body.position : (oPos + Vector3.up * 1.45f);
                                    if (TacticalCombatManager.HasClearThreatLineOfSight(oEye, headPos))
                                        ruthlessAllyWatching = true;
                                }
                            }
                        }
                    }
                    else if (o.Captive == CombatBrain.Captivity.None && d < 28f)
                    {
                        // CRITICAL FIX: Require REAL Line-of-Sight so bots NEVER surrender to enemies behind concrete walls!
                        bool canSee = false;
                        if (TacticalReflectionCache.BrainCanSee != null)
                        {
                            try { canSee = TacticalReflectionCache.BrainCanSee(__instance, headPos, o); }
                            catch (Exception ex)
                            {
                                ModDiagnostics.LogCaught("TacticalPatches.CanSee", ex);
                                canSee = false;
                            }
                        }
                        if (!canSee) continue;

                        visibleEnemies++;
                        if (d < nearestEnemy)
                        {
                            nearestEnemy = d;
                            nearestEnemyBrain = o;
                        }
                        if (d <= 15f)
                        {
                            float side = Vector3.Dot(oPos - pos, myRight);
                            if (side < -1.5f) surroundedL = true;
                            else if (side > 1.5f) surroundedR = true;
                        }
                        if (d < 15f && o.Body != null && o.Body.Rifle != null)
                        {
                            Vector3 toMe = pos - oPos;
                            if (toMe.sqrMagnitude > 0.01f && Vector3.Angle(o.Body.Rifle.transform.forward, toMe) < 18f)
                                aimedAt = true;
                        }
                    }
                    }
                }
                finally
                {
                    scratchBrains.Clear();
                }

                var sIn = new SurrenderInput
                {
                    Morale = st.Morale.Morale,
                    Suppression = Mathf.Max(__instance.Suppression, st.LastSuppression.Level),
                    InjurySeverity = __instance.Severity,
                    OutOfAmmo = outOfAmmo,
                    Unarmed = unarmed,
                    NearbyArmedAllies = armedAllies,
                    NearbyVisibleEnemies = visibleEnemies,
                    NearestEnemyDist = nearestEnemy,
                    DirectDemandShouted = false,
                    AimedAtByEnemy = aimedAt,
                    WitnessedPowExecution = st.Memory.WitnessedPowExecution,
                    DistrustPenalty = st.Memory.ComputeSurrenderDistrust(),
                    MercyTrustBonus = st.Memory.ComputeMercyTrustBonus(),
                    MatchElapsedSec = mgr.MatchElapsedSeconds,
                    CommanderRallyActive = st.IsRallySteeled,
                    CommissarDeterrenceActive = st.IsCommissarDeterred || ruthlessAllyWatching,
                    RecentlyLiberated = (Time.time - st.LiberatedAt) < 30f,
                    Archetype = st.Traits.Archetype,
                    IsFlashedOrConcussed = isFlashed,
                    NearbySurrenderedAllies = surrenderedAllies,
                    Surrounded = (surroundedL && surroundedR) || (visibleEnemies >= 3 && nearestEnemy <= 12f),
                    InActiveFirefight = inActiveFirefight,
                    PersonalSurrenderChance = PrisonerModel.ComputePersonalSurrenderChance(in st.Traits)
                };

                var decision = PrisonerModel.EvaluateSurrender(in sIn);
                if (decision.ShouldSurrender)
                {
                    // Nearby AI captor realistically shouts "Бросай оружие!" ONLY when facing & seeing the surrendering enemy!
                    float replyDelay = 0f;
                    if (TryPlayAiCaptorDemandShout(mgr, nearestEnemyBrain, headPos, nearestEnemy))
                    {
                        replyDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.68f, UnityEngine.Random.value);
                    }
                    mgr.CompleteSurrenderTransition(__instance, st, nearestEnemyBrain, playerTriggered: false, voiceDelaySec: replyDelay);
                }
                else if (PrisonerModel.ShouldEnterSurrenderHesitation(in sIn, in decision) && st.SurrenderStage == SurrenderPhase.None)
                {
                    float replyDelay = 0f;
                    if (TryPlayAiCaptorDemandShout(mgr, nearestEnemyBrain, headPos, nearestEnemy))
                    {
                        replyDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.65f, UnityEngine.Random.value);
                    }
                    mgr.BeginSurrenderHesitation(__instance, st, nearestEnemyBrain, voiceDelaySec: replyDelay);
                }
                return false;
            }

            private static bool TryPlayAiCaptorDemandShout(TacticalCombatManager mgr, CombatBrain captor, Vector3 targetHeadPos, float dist)
            {
                if (captor == null || captor.PlayerControlled || dist > 15f) return false;
                if (!TacticalCombatManager.IsSoldierConscious(captor, 0.35f) || mgr.IsSoldierBlinded(captor)) return false;
                if (captor.Body == null || !captor.Body.Armed) return false;

                TacticalCombatManager.GetObserverEyeAndForward(captor, out Vector3 capEye, out Vector3 capFwd);
                Vector3 toTarget = targetHeadPos - capEye;
                float d = toTarget.magnitude;
                if (d < 0.1f || d > 16f || float.IsNaN(d) || float.IsInfinity(d)) return false;
                float ang = Vector3.Angle(capFwd, toTarget / d);
                if (!VoicePerceptionModel.CanVisuallySpotTarget(
                    captor.Alive, true, false, ang, d, 68f, 16f,
                    TacticalCombatManager.HasClearThreatLineOfSight(capEye, targetHeadPos), closeProximityOverrideM: 0f))
                    return false;

                return VoiceSoundManager.Instance != null
                    && VoiceSoundManager.Instance.TryPlaySoldierVoice(captor, VoiceCategory.PowDemandSurrender);
            }
        }

        [HarmonyPatch(typeof(CombatBrain), nameof(CombatBrain.Surrender))]
        private static class Patch_CombatBrain_Surrender
        {
            private static bool Prefix(CombatBrain __instance)
            {
                if (__instance == null) return true;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return true;
                SoldierTacticalState st = mgr.GetState(__instance);
                // Active commissar deterrence blocks surrender
                if (st != null && st.IsCommissarDeterred)
                {
                    return false;
                }
                return true;
            }

            private static void Postfix(CombatBrain __instance)
            {
                if (__instance != null && __instance.Captive == CombatBrain.Captivity.Surrendered)
                {
                    TacticalTelemetry.SurrenderEvents++;
                    float pleadDelay = 0f;
                    TacticalCombatManager mgr = TacticalCombatManager.Instance;
                    if (mgr != null)
                    {
                        SoldierTacticalState st = mgr.GetState(__instance);
                        if (st != null)
                        {
                            pleadDelay = st.PendingSurrenderVoiceDelaySec;
                            st.PendingSurrenderVoiceDelaySec = 0f;
                            st.SurrenderedAt = Time.time;
                            st.LastCombatShotBeforeSurrenderAt = __instance.Body != null ? __instance.Body.LastAttackTime : -100f;
                            // Track who caused this surrender immediately so if that enemy dies, prisoner liberates cleanly!
                            if (st.OriginalCaptor == null)
                            {
                                CombatBrain guessCaptor = __instance.Captor != null ? __instance.Captor : __instance.Enemy;
                                if (guessCaptor != null && guessCaptor.Alive && guessCaptor.Team != __instance.Team)
                                {
                                    st.OriginalCaptor = guessCaptor;
                                    st.CaptorWasAlive = true;
                                    st.CaptorNeutralizedAt = -100f;
                                }
                            }
                        }
                        mgr.EvaluatePerfidyOnSurrender(__instance);
                        mgr.HandleAllyWitnessedSurrender(__instance);
                    }
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance, VoiceCategory.PleadMercy, pleadDelay);
                }
            }
        }

        [HarmonyPatch(typeof(BattleDirector), "DecideSurrender")]
        private static class Patch_BattleDirector_DecideSurrender
        {
            private static void Prefix(BattleDirector __instance)
            {
                if (ModConfig.EnablePrisonerOverhaul.Value && ModConfig.HumanePrisonerEscort.Value && __instance != null)
                {
                    if (__instance.CaptureChance < 0.92f) __instance.CaptureChance = 0.95f;
                }
            }

            private static void Postfix(CombatBrain p)
            {
                if (p == null) return;
                SoldierTacticalState st = TacticalCombatManager.Instance != null ? TacticalCombatManager.Instance.GetState(p) : null;
                if (p.Captor != null && st != null)
                {
                    st.OriginalCaptor = p.Captor;
                    st.CaptorWasAlive = p.Captor.Alive;
                    st.CaptorNeutralizedAt = -100f;
                }
                if (p.Captive == CombatBrain.Captivity.Escorted)
                {
                    // AI escorts automatically disarm genuine compliant prisoners (perfidy fakers keep concealed sidearms!)
                    if (st == null || st.Perfidy != PerfidyState.FakingSurrender)
                    {
                        TacticalCombatManager.DisarmCompletely(p);
                    }
                    TacticalTelemetry.EscortEvents++;
                    TacticalTelemetry.OrdersIssued++;
                }
            }
        }

        [HarmonyPatch(typeof(CombatBrain), "Captured")]
        private static class Patch_CombatBrain_Captured
        {
            private static void Postfix(CombatBrain __instance, ref CombatOrders orders)
            {
                if (!ModConfig.EnablePrisonerOverhaul.Value || __instance == null) return;
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                if (mgr == null) return;
                SoldierTacticalState st = mgr.GetState(__instance);
                if (st == null) return;
                ArenaTarget body = __instance.Body;
                Vector3 here = TacticalCombatManager.SafePos(__instance);

                CombatBrain activeCaptor = st.PlayerCaptor != null && st.PlayerCaptor.Alive
                    ? st.PlayerCaptor
                    : (__instance.Captor != null && __instance.Captor.Alive ? __instance.Captor : st.OriginalCaptor);
                bool hasCaptor = activeCaptor != null && activeCaptor.Alive;
                Vector3 capPos = hasCaptor ? TacticalCombatManager.SafePos(activeCaptor) : (here + __instance.transform.forward * 4f);
                float capDist = hasCaptor ? Flat(capPos - here).magnitude : 20f;
                if (float.IsNaN(capDist) || float.IsInfinity(capDist)) capDist = 20f;

                float sup = Mathf.Max(__instance.Suppression, st.LastSuppression.Level);
                bool blastOrCrossfire = st.Suppression.FlinchTimer > 0.12f || sup >= 0.62f;
                float age = st.SurrenderedAt > 0f ? Mathf.Max(0f, Time.time - st.SurrenderedAt) : 5f;
                bool legInjured = st.Anatomy.LeftLegOrKneeBroken || st.Anatomy.RightLegOrKneeBroken || __instance.Severity >= 0.55f;
                bool armBroken = st.LastPose.LeftArmForceLimp || st.LastPose.RightArmForceLimp;

                PrisonerPosturePlan plan = PrisonerModel.EvaluatePrisonerPosture(
                    st.PowCommand, sup, blastOrCrossfire, age, capDist, legInjured, armBroken, st.Perfidy);
                st.LastPowPosture = plan;
                st.SurrenderStage = plan.Phase;

                // Apply realistic posture & movement cleanly through one unified arbiter!
                orders.HandsUp = plan.HandsUp;
                orders.HandsBehindHead = plan.HandsBehindHead;
                orders.Crouch = plan.Crouch01;
                orders.Hunch = plan.Hunch01;
                orders.Prone = plan.Prone;
                orders.StayDown = plan.Prone;
                orders.Carry = RifleCarry.Loose;

                if (plan.Prone)
                {
                    if (body != null && body.KneelingHeld) body.HoldKneel(false, default(Vector3));
                    orders.Move = false;
                    if (body != null && !body.Prone && body.Phase == ActiveRagdollPhase.Walking)
                    {
                        body.GoProne();
                    }
                }
                else if (plan.Kneel)
                {
                    orders.Move = false;
                    orders.Face = plan.FaceCaptor;
                    if (plan.FaceCaptor) orders.FaceTo = capPos;
                    if (body != null && body.Phase == ActiveRagdollPhase.Walking && !body.KneelingHeld)
                    {
                        body.HoldKneel(true, capPos, ArenaTarget.KneelWork.Press, -1);
                    }
                }
                else if (st.PowCommand == PrisonerCommand.FollowEscort && hasCaptor)
                {
                    if (body != null && body.KneelingHeld) body.HoldKneel(false, default(Vector3));
                    if (capDist > 2.3f && capDist < 42f && TacticalReflectionCache.BrainSteer != null)
                    {
                        Vector3 dirToCap = Flat(capPos - here);
                        Vector3 followSpot = dirToCap.sqrMagnitude > 0.01f
                            ? (capPos - dirToCap.normalized * 1.95f)
                            : capPos;
                        orders.Speed = (body != null ? body.WalkSpeed : 1.5f) * plan.SpeedMult;
                        TacticalReflectionCache.BrainSteer(__instance, followSpot, ref orders);
                    }
                    else
                    {
                        orders.Move = false;
                        orders.Face = true;
                        orders.FaceTo = capPos;
                    }
                }
                else if (st.PowCommand == PrisonerCommand.Released)
                {
                    if (body != null && body.KneelingHeld) body.HoldKneel(false, default(Vector3));
                    Vector3 home = BattleDirector.Instance != null ? BattleDirector.Instance.BasePoint(__instance.Team) : __instance.PrisonPoint;
                    if (Flat(home - here).sqrMagnitude > 9f && TacticalReflectionCache.BrainSteer != null)
                    {
                        orders.Speed = (body != null ? body.RunSpeed : 2.8f) * plan.SpeedMult;
                        TacticalReflectionCache.BrainSteer(__instance, home, ref orders);
                    }
                    else
                    {
                        orders.Move = false;
                    }
                }
                else if (st.PowCommand == PrisonerCommand.MarchToRearPowPoint)
                {
                    if (body != null && body.KneelingHeld) body.HoldKneel(false, default(Vector3));
                    if (Flat(__instance.PrisonPoint - here).sqrMagnitude > 5.76f && TacticalReflectionCache.BrainSteer != null)
                    {
                        orders.Speed = (body != null ? body.WalkSpeed : 1.5f) * plan.SpeedMult;
                        TacticalReflectionCache.BrainSteer(__instance, __instance.PrisonPoint, ref orders);
                    }
                    else
                    {
                        orders.Move = false;
                    }
                }
                else
                {
                    if (body != null && body.KneelingHeld) body.HoldKneel(false, default(Vector3));
                    orders.Move = false;
                    if (plan.FaceCaptor)
                    {
                        orders.Face = true;
                        orders.FaceTo = capPos;
                    }
                }

                // Periodic human pleading / begging under fire or close aim (strictly rate-limited 7..12s, zero spam!)
                if (plan.WantsPleadVoice && Time.time >= st.NextPowPleadVoiceAt)
                {
                    st.NextPowPleadVoiceAt = Time.time + UnityEngine.Random.Range(7.5f, 12.5f);
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance, VoiceCategory.PleadMercy);
                }

                // Bound wrists hold hands firmly restrained (never slipping to holster)
                if (st.HandsBound)
                {
                    orders.HandsUp = false;
                    orders.HandsBehindHead = true;
                }
                // Subtle behavioral tell for observant players: a faking prisoner doesn't raise hands all the way
                // and nervously glances toward their concealed holster / nearest dropped weapon!
                else if (st.Perfidy == PerfidyState.FakingSurrender && body != null && body.Body != null && body.Body.Pelvis != null && body.Body.Pelvis.Body != null)
                {
                    orders.HandsBehindHead = false;
                    orders.HandsUp = true;
                    orders.Hunch = Mathf.Max(orders.Hunch, 0.26f);
                    if (body.Body.Hands != null && body.Body.Hands.Length >= 2)
                    {
                        // Right hand drifts down toward hip/holster; left hand rises slightly lower than compliant POW
                        if (body.Body.Hands[1] != null && body.Body.Hands[1].Body != null && !body.Body.Hands[1].Body.isKinematic)
                        {
                            Vector3 holsterPos = body.Body.Pelvis.Body.position + body.Body.Pelvis.transform.right * 0.22f + Vector3.up * 0.06f;
                            Vector3 pull = Vector3.ClampMagnitude((holsterPos - body.Body.Hands[1].Body.position) * 20f, 11f);
                            body.Body.Hands[1].Body.AddForce(pull, ForceMode.Acceleration);
                        }
                        if (body.Body.Hands[0] != null && body.Body.Hands[0].Body != null && !body.Body.Hands[0].Body.isKinematic)
                        {
                            body.Body.Hands[0].Body.AddForce(Vector3.down * 3.2f, ForceMode.Acceleration);
                        }
                    }
                    // Subtle periodic glance toward nearby dropped weapon (visible tell for observant players!)
                    if (((int)(Time.time * 0.65f) & 1) == 1)
                    {
                        CarriedRifle nearGun = Weapons.WeaponDropPickupSystem.FindNearestLooseWeapon(here, 4.8f);
                        if (nearGun != null)
                        {
                            orders.Face = true;
                            orders.FaceTo = Vector3.Lerp(capPos, nearGun.transform.position, 0.55f);
                        }
                    }
                }

                // Respect fractured arms on prisoners: a broken arm hangs limp and NEVER yanks behind the head!
                if (armBroken)
                {
                    orders.HandsBehindHead = false;
                    orders.HandsUp = st.LastPose.UseLeftArm || st.LastPose.UseRightArm;
                }
            }
        }

        // Suppress vanilla 1..6 weapon/med hotkeys while the compact Y POW or U Squad command HUD is open!
        [HarmonyPatch(typeof(Keys), nameof(Keys.Down))]
        private static class Patch_Keys_Down_PowMenu
        {
            private static bool Prefix(Keys.Act a, ref bool __result)
            {
                TacticalCombatManager mgr = TacticalCombatManager.Instance;
                bool blockHotkeys = (mgr != null && (mgr.IsPowMenuOpen || mgr.IsSquadMenuOpen)) || UI.ContextualRadialMenu.IsOpen;
                if (blockHotkeys)
                {
                    if (a == Keys.Act.Weapon1 || a == Keys.Act.Weapon2 || a == Keys.Act.Weapon3
                        || a == Keys.Act.Bandage || a == Keys.Act.Inject || a == Keys.Act.CallMedic)
                    {
                        __result = false;
                        return false;
                    }
                }
                return true;
            }
        }
    }
}
