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
                for (int i = 0; i < scratchBrains.Count; i++)
                {
                    CombatBrain o = scratchBrains[i];
                    if (o != null && o.Alive && o.Team != __instance.Team && o.Captive == CombatBrain.Captivity.None)
                        cluster++;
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
            private static void Postfix(CombatBrain __instance, Vector3 aim)
            {
                if (__instance == null) return;
                TacticalCombatManager.Instance?.RecordGrenadeThrown(__instance, aim);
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
                if (Time.time < st.NextSurrenderCheck) return false;
                st.NextSurrenderCheck = Time.time + 1.45f;

                // Witnessed POW execution or active commissar deterrence -> NEVER surrenders!
                if (st.Memory.NeverSurrender || st.IsCommissarDeterred) return false;

                // Quick exit for healthy armed soldiers with decent morale
                bool outOfAmmo = __instance.Body != null && __instance.Body.Rifle != null && __instance.Body.Rifle.Empty;
                bool unarmed = __instance.Body == null || !__instance.Body.Armed;
                if (st.Morale.Morale > 30f && !outOfAmmo && !unarmed) return false;

                Vector3 pos = TacticalCombatManager.SafePos(__instance);
                Vector3 headPos = (__instance.Body != null && __instance.Body.Body != null && __instance.Body.Body.Head != null)
                    ? __instance.Body.Body.Head.Body.position
                    : pos + Vector3.up * 1.45f;

                mgr.SoldierGrid.QueryRadius(pos.x, pos.z, 30f, scratchBrains);
                int armedAllies = 0;
                int visibleEnemies = 0;
                float nearestEnemy = 999f;
                bool aimedAt = false;
                bool ruthlessAllyWatching = false;
                bool deterrableByWatch = st.Traits.Archetype == BotArchetype.Disciplined
                    || st.Traits.Archetype == BotArchetype.Stoic
                    || st.Traits.Archetype == BotArchetype.Aggressive;

                for (int i = 0; i < scratchBrains.Count; i++)
                {
                    CombatBrain o = scratchBrains[i];
                    if (o == null || o == __instance || !o.Alive || o.Captive != CombatBrain.Captivity.None) continue;
                    Vector3 oPos = TacticalCombatManager.SafePos(o);
                    float d = Flat(oPos - pos).magnitude;
                    if (o.Team == __instance.Team)
                    {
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
                    else if (d < 28f)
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
                        if (d < nearestEnemy) nearestEnemy = d;
                        if (d < 15f && o.Body != null && o.Body.Rifle != null)
                        {
                            Vector3 toMe = pos - oPos;
                            if (toMe.sqrMagnitude > 0.01f && Vector3.Angle(o.Body.Rifle.transform.forward, toMe) < 18f)
                                aimedAt = true;
                        }
                    }
                }

                var decision = PrisonerModel.EvaluateSurrender(new SurrenderInput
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
                    Archetype = st.Traits.Archetype
                });

                if (decision.ShouldSurrender)
                {
                    __instance.Surrender();
                }
                // Skip vanilla's duplicate surrender roll so surrender is evaluated ONCE with realistic criteria!
                return false;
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
                // Witnessed POW execution or active commissar deterrence -> NEVER surrenders!
                if (st != null && (st.Memory.NeverSurrender || st.IsCommissarDeterred))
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
                    TacticalCombatManager mgr = TacticalCombatManager.Instance;
                    if (mgr != null)
                    {
                        SoldierTacticalState st = mgr.GetState(__instance);
                        if (st != null) st.SurrenderedAt = Time.time;
                        mgr.EvaluatePerfidyOnSurrender(__instance);
                        mgr.HandleAllyWitnessedSurrender(__instance);
                    }
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance, VoiceCategory.PleadMercy);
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
                ArenaTarget body = __instance.Body;

                if (st.PowCommand == PrisonerCommand.FollowEscort && st.PlayerCaptor != null && st.PlayerCaptor.Alive)
                {
                    if (body != null && body.KneelingHeld) body.HoldKneel(false, default(Vector3));
                    Vector3 capPos = TacticalCombatManager.SafePos(st.PlayerCaptor);
                    Vector3 here = TacticalCombatManager.SafePos(__instance);
                    float d = Flat(capPos - here).magnitude;
                    orders.HandsBehindHead = true;
                    orders.HandsUp = false;
                    orders.Prone = false;
                    orders.StayDown = false;
                    orders.Crouch = 0f;
                    orders.Carry = RifleCarry.Loose;
                    if (d > 2.4f && d < 40f && TacticalReflectionCache.BrainSteer != null)
                    {
                        Vector3 followSpot = capPos - Flat(capPos - here).normalized * 2.0f;
                        orders.Speed = body != null ? body.WalkSpeed * 1.18f : 1.5f;
                        TacticalReflectionCache.BrainSteer(__instance, followSpot, ref orders);
                    }
                    else
                    {
                        orders.Move = false;
                        orders.Face = true;
                        orders.FaceTo = capPos;
                    }
                }
                else if (st.PowCommand == PrisonerCommand.KneelDown)
                {
                    Vector3 lookAt = (st.PlayerCaptor != null && st.PlayerCaptor.Alive)
                        ? TacticalCombatManager.SafePos(st.PlayerCaptor)
                        : (TacticalCombatManager.SafePos(__instance) + Vector3.forward * 3f);
                    orders.HandsBehindHead = true;
                    orders.HandsUp = false;
                    orders.Move = false;
                    orders.Prone = false;
                    orders.StayDown = false;
                    orders.Crouch = 1f;
                    orders.Hunch = 0.25f;
                    orders.Face = true;
                    orders.FaceTo = lookAt;
                    if (body != null && body.Phase == ActiveRagdollPhase.Walking && !body.KneelingHeld)
                    {
                        body.HoldKneel(true, lookAt, ArenaTarget.KneelWork.Press, -1);
                    }
                }
                else if (st.PowCommand == PrisonerCommand.LieProne)
                {
                    if (body != null && body.KneelingHeld) body.HoldKneel(false, default(Vector3));
                    orders.HandsBehindHead = true;
                    orders.HandsUp = false;
                    orders.Move = false;
                    orders.Prone = true;
                    orders.StayDown = true;
                    orders.Crouch = 1f;
                    if (body != null && !body.Prone && body.Phase == ActiveRagdollPhase.Walking)
                    {
                        body.GoProne();
                    }
                }
                else if (st.PowCommand == PrisonerCommand.HoldHere)
                {
                    if (body != null && body.KneelingHeld) body.HoldKneel(false, default(Vector3));
                    orders.HandsUp = true;
                    orders.HandsBehindHead = false;
                    orders.Prone = false;
                    orders.StayDown = false;
                    orders.Move = false;
                    orders.Crouch = 0f;
                    if (st.PlayerCaptor != null && st.PlayerCaptor.Alive)
                    {
                        orders.Face = true;
                        orders.FaceTo = TacticalCombatManager.SafePos(st.PlayerCaptor);
                    }
                }
                else if (st.PowCommand == PrisonerCommand.Released)
                {
                    if (body != null && body.KneelingHeld) body.HoldKneel(false, default(Vector3));
                    orders.HandsUp = false;
                    orders.HandsBehindHead = false;
                    orders.Prone = false;
                    orders.StayDown = false;
                    orders.Hunch = 0.65f;
                    Vector3 home = BattleDirector.Instance != null ? BattleDirector.Instance.BasePoint(__instance.Team) : __instance.PrisonPoint;
                    if (Flat(home - TacticalCombatManager.SafePos(__instance)).magnitude > 3f && TacticalReflectionCache.BrainSteer != null)
                    {
                        orders.Speed = body != null ? body.RunSpeed * 0.85f : 2.8f;
                        TacticalReflectionCache.BrainSteer(__instance, home, ref orders);
                    }
                    else
                    {
                        orders.Move = false;
                    }
                }

                // Subtle behavioral tell for observant players: a faking prisoner lowers one hand nervously toward holster/hip!
                if (st.Perfidy == PerfidyState.FakingSurrender && body != null && body.Body != null && body.Body.Pelvis != null)
                {
                    orders.HandsBehindHead = false;
                    orders.HandsUp = true;
                    orders.Hunch = Mathf.Max(orders.Hunch, 0.22f);
                    if (body.Body.Hands != null && body.Body.Hands.Length >= 2 && body.Body.Hands[1] != null && body.Body.Hands[1].Body != null && !body.Body.Hands[1].Body.isKinematic)
                    {
                        Vector3 holsterPos = body.Body.Pelvis.Body.position + body.Body.Pelvis.transform.right * 0.20f + Vector3.up * 0.08f;
                        Vector3 pull = Vector3.ClampMagnitude((holsterPos - body.Body.Hands[1].Body.position) * 18f, 10f);
                        body.Body.Hands[1].Body.AddForce(pull, ForceMode.Acceleration);
                    }
                }

                // Respect fractured arms on prisoners: a broken arm hangs limp and NEVER yanks behind the head!
                if (st.LastPose.LeftArmForceLimp || st.LastPose.RightArmForceLimp)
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
                if (mgr != null && mgr.IsPowMenuOpen)
                {
                    if (a == Keys.Act.Weapon1 || a == Keys.Act.Weapon2 || a == Keys.Act.Weapon3
                        || a == Keys.Act.Bandage || a == Keys.Act.Inject || a == Keys.Act.CallMedic)
                    {
                        __result = false;
                        return false;
                    }
                }
                else if (mgr != null && mgr.IsSquadMenuOpen)
                {
                    if (a == Keys.Act.Weapon1 || a == Keys.Act.Weapon2 || a == Keys.Act.Weapon3
                        || a == Keys.Act.Bandage || a == Keys.Act.Inject)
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
