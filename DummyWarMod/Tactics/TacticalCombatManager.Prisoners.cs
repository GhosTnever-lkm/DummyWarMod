using System;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.AI;

namespace DummyWarMod.Tactics
{
    public sealed partial class TacticalCombatManager
    {
        // =========================================================================
        //  FAKE SURRENDER / PERFIDY (Cunning bots can trick captors & pull a gun!)
        // =========================================================================
        public void EvaluatePerfidyOnSurrender(CombatBrain b)
        {
            if (!ModConfig.EnableFakeSurrenderPerfidy.Value || b == null || b.PlayerControlled) return;
            SoldierTacticalState st = GetState(b);
            if (st == null || st.Perfidy != PerfidyState.None || st.CompletelyDisarmed) return;

            bool hasConcealed = (b.Sidearm != null && !b.Sidearm.Empty) || b.Grenades > 0;
            bool looseNear = WeaponDropPickupSystem.FindNearestLooseWeapon(SafePos(b), 5.0f) != null;

            bool willFake = PrisonerModel.ShouldPlanFakeSurrender(new PerfidyPlanInput
            {
                Traits = st.Traits,
                WitnessedPowExecution = st.Memory.WitnessedPowExecution,
                HasConcealedSidearmOrGrenade = hasConcealed,
                NearbyDroppedWeapon = looseNear,
                InjurySeverity = b.Severity,
                Rng01 = UnityEngine.Random.value
            });

            if (willFake)
            {
                st.Perfidy = PerfidyState.FakingSurrender;
                st.FakeSurrenderStartedAt = Time.time;
                st.CurrentEmotion = BotEmotion.DeceptiveCalm;
                TacticalTelemetry.FakeSurrendersPlanned++;
            }
        }

        private void StepPerfidyCheck(CombatBrain b, SoldierTacticalState st, Vector3 pos)
        {
            if (!ModConfig.EnableFakeSurrenderPerfidy.Value) return;
            if (st.Perfidy != PerfidyState.FakingSurrender) return;

            CombatBrain captor = st.PlayerCaptor != null ? st.PlayerCaptor : b.Captor;
            bool captorAlive = captor != null && captor.Alive;
            float captorDist = captorAlive ? Vector3.Distance(pos, SafePos(captor)) : 999f;

            float aimAwayDeg = 180f;
            bool captorBusy = false;
            if (captorAlive)
            {
                Vector3 capPos = SafePos(captor);
                Vector3 capFwd = (captor.Body != null && captor.Body.Body != null && captor.Body.Body.Head != null)
                    ? captor.Body.Body.Head.transform.forward : captor.transform.forward;
                capFwd.y = 0f;
                Vector3 toPow = pos - capPos; toPow.y = 0f;
                if (capFwd.sqrMagnitude > 0.01f && toPow.sqrMagnitude > 0.01f)
                    aimAwayDeg = Vector3.Angle(capFwd, toPow);
                captorBusy = captor.Reloading || captor.Current == CombatBrain.Mode.Aid || captor.Current == CombatBrain.Mode.Treat;
            }

            int otherCaptorAllies = 0;
            int captorTeam = captorAlive ? captor.Team : (1 - b.Team);
            SoldierGrid.QueryRadius(pos.x, pos.z, 13f, queryScratch);
            for (int k = 0; k < queryScratch.Count; k++)
            {
                CombatBrain o = queryScratch[k];
                if (o != null && o != captor && o.Alive && o.Team == captorTeam && o.Body != null && o.Body.Armed)
                    otherCaptorAllies++;
            }

            bool hasConcealed = !st.CompletelyDisarmed && ((b.Sidearm != null && !b.Sidearm.Empty) || b.Grenades > 0);
            CarriedRifle looseGun = WeaponDropPickupSystem.FindNearestLooseWeapon(pos, 5.2f);

            bool trigger = PrisonerModel.ShouldTriggerFakeSurrenderAmbush(new PerfidyAmbushInput
            {
                FakeDurationSec = Time.time - st.FakeSurrenderStartedAt,
                CaptorDist = captorDist,
                CaptorAimAngleAwayDeg = aimAwayDeg,
                CaptorReloadingOrBandaging = captorBusy,
                CaptorAlive = captorAlive,
                OtherArmedCaptorAlliesWithin12m = otherCaptorAllies,
                HasConcealedWeapon = hasConcealed,
                DroppedWeaponWithin5m = looseGun != null,
                CompletelyDisarmed = st.CompletelyDisarmed,
                CurrentPosture = st.PowCommand
            });

            if (trigger)
            {
                ExecuteFakeSurrenderAmbush(b, st, captor, looseGun);
            }
        }

        public void ExecuteFakeSurrenderAmbush(CombatBrain b, SoldierTacticalState st, CombatBrain captor, CarriedRifle looseGun)
        {
            if (b == null || !b.Alive || st == null) return;

            st.Perfidy = PerfidyState.AmbushTriggered;
            st.SurrenderStage = SurrenderPhase.None;
            st.HesitationConfronter = null;
            st.DirectDemandCount = 0;
            st.CurrentEmotion = BotEmotion.Rage;
            st.PowCommand = PrisonerCommand.None;
            st.SurrenderStage = SurrenderPhase.None;
            st.HesitationConfronter = null;
            st.DirectDemandCount = 0;
            st.PlayerCaptor = null;
            st.WasCaptiveBeforeDeath = false; // Legitimate combatant again — shooting them is NOT a POW execution!
            if (ActivePowMenuTarget == b) ClosePowMenu();

            if (b.Captor != null && b.Captor.EscortOf == b) b.Captor.EscortOf = null;
            b.Captor = null;
            b.Captive = CombatBrain.Captivity.None;
            b.CaptivityDecided = false;

            if (b.Body != null)
            {
                if (b.Body.KneelingHeld) b.Body.HoldKneel(false, default(Vector3));
                if (b.Body.Vitals != null) b.Body.Vitals.Stress(1.0f);
            }
            st.Morale.Reset(75f);

            string method = "схватился за оружие";
            if (!st.CompletelyDisarmed && b.Sidearm != null && !b.Sidearm.Empty)
            {
                if (b.Sidearm.Stowed) b.Sidearm.Unstow();
                if (!b.Sidearm.Held) b.Sidearm.Restore(true);
                b.Body.Rifle = b.Sidearm;
                method = $"выхватил скрытый {b.Sidearm.Def?.Name ?? "пистолет"}!";
            }
            else if (!st.CompletelyDisarmed && b.Grenades > 0 && captor != null && TacticalReflectionCache.BrainThrowGrenade != null)
            {
                try { TacticalReflectionCache.BrainThrowGrenade(b, SafePos(captor)); }
                catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.PerfidyGrenade", ex); }
                method = "выхватил спрятанную гранату!";
            }
            else if (looseGun != null)
            {
                st.AmbushScrambleWeapon = looseGun;
                if (Vector3.Distance(SafePos(b), looseGun.transform.position) < 2.2f)
                {
                    WeaponDropPickupSystem.PickupWorldWeapon(b, looseGun);
                    st.AmbushScrambleWeapon = null;
                }
                method = $"бросился за лежащим {looseGun.Def?.Name ?? "оружием"}!";
            }

            if (captor != null && captor.Alive)
            {
                b.Reveal(captor);
            }

            TacticalTelemetry.FakeSurrenderAmbushes++;
            VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.PerfidyAmbush);
            string alert = $"ЛОЖНАЯ СДАЧА! {b.name} обманул и {method}";
            BattleDirector.Report(alert, b.Team);
            BattleDirector.Instance?.Notice?.Invoke(alert);
        }

        // =========================================================================
        //  POW EXECUTION WITNESS MEMORY (Saw captive killed -> NEVER surrenders!)
        // =========================================================================
        public void NotifyPowExecuted(CombatBrain victim, Vector3 deathPos)
        {
            if (victim == null) return;
            int victimTeam = Mathf.Clamp(victim.Team, 0, 1);

            SoldierGrid.QueryRadius(deathPos.x, deathPos.z, 55f, helperQueryScratch);
            int witnessedCount = 0;
            string firstWitnessName = null;

            for (int i = 0; i < helperQueryScratch.Count; i++)
            {
                CombatBrain ally = helperQueryScratch[i];
                if (ally == null || ally == victim || !ally.Alive || ally.Team != victimTeam || ally.PlayerControlled)
                    continue;

                Vector3 allyPos = SafePos(ally);
                float dist = Vector3.Distance(allyPos, deathPos);
                if (dist > 55f) continue;

                SoldierTacticalState ast = GetState(ally);
                if (ast == null) continue;
                bool allyConscious = IsSoldierConscious(ally, 0.30f);
                bool allyBlinded = Time.time < ast.BlindedUntil;

                // Direct visual sight requires forward FOV (<=78 deg, or <=7.5m close) + clear LOS + not blinded!
                // Close audible execution (<12m while conscious) can still shake trust, but NEVER claims "saw" from 50m behind their back!
                GetObserverEyeAndForward(ally, out Vector3 allyEye, out Vector3 allyFwd);
                Vector3 toDeath = (deathPos + Vector3.up * 1.0f) - allyEye;
                float deathDist = toDeath.magnitude;
                float viewAng = deathDist > 0.1f ? Vector3.Angle(allyFwd, toDeath / deathDist) : 0f;
                bool clearLos = HasClearThreatLineOfSight(allyEye, deathPos + Vector3.up * 1.0f);
                bool directSight = VoicePerceptionModel.CanVisuallySpotTarget(
                    ally.Alive, allyConscious, allyBlinded, viewAng, deathDist, 78f, 55f, clearLos, closeProximityOverrideM: 7.5f);
                bool heardClose = allyConscious && dist <= 12f;
                if (!directSight && !heardClose) continue;

                bool wasAlreadyWitness = ast.Memory.WitnessedPowExecution;
                ast.Memory.RecordPowExecutionWitnessed(directSight, Time.time);
                ast.Morale.OnObjectiveCaptured(); // Rage overrides paralysis — turns into fierce resolve!

                if (!wasAlreadyWitness)
                {
                    witnessedCount++;
                    TacticalTelemetry.PowExecutionsWitnessed++;
                    if (firstWitnessName == null && (directSight || dist <= 10f))
                    {
                        firstWitnessName = ally.name;
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(ally, VoiceCategory.WitnessExecutionRage);
                    }
                }
            }

            if (witnessedCount > 0)
            {
                string msg = witnessedCount == 1
                    ? $"{firstWitnessName} видел убийство пленного — доверие подорвано (шанс сдачи резко снижен)!"
                    : $"{witnessedCount} бойцов видели убийство пленного — шанс сдачи отряда резко снижен!";
                BattleDirector.Report(msg, victimTeam);
                BattleDirector.Instance?.Notice?.Invoke(msg);
            }
        }

        public void NotifyEnemyMercy(int prisonerTeam, Vector3 releasePos)
        {
            SoldierGrid.QueryRadius(releasePos.x, releasePos.z, 42f, helperQueryScratch);
            for (int i = 0; i < helperQueryScratch.Count; i++)
            {
                CombatBrain ally = helperQueryScratch[i];
                if (ally == null || !ally.Alive || ally.Team != prisonerTeam) continue;
                GetState(ally).Memory.RecordEnemyMercy();
            }
        }

        // =========================================================================
        //  FRIENDLY TEAMMATE / COMMISSAR REACTION TO SURRENDERING ALLY
        // =========================================================================
        public void HandleAllyWitnessedSurrender(CombatBrain deserter)
        {
            if (!ModConfig.EnableFriendlyDeserterResponse.Value) return;
            if (deserter == null || !deserter.Alive || deserter.PlayerControlled) return;

            int team = Mathf.Clamp(deserter.Team, 0, 1);
            SoldierTacticalState deserterSt = GetState(deserter);
            if (deserterSt == null) return;

            // Count alive active squadmates on this team
            int squadAlive = 0;
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain c = all[i];
                if (c != null && c.Alive && c.Team == team && c.Captive == CombatBrain.Captivity.None)
                    squadAlive++;
            }

            Vector3 deserterPos = SafePos(deserter);
            Vector3 deserterChest = (deserter.Body != null && deserter.Body.Body != null && deserter.Body.Body.Chest != null && deserter.Body.Body.Chest.Body != null)
                ? deserter.Body.Body.Chest.Body.position
                : (deserterPos + Vector3.up * 0.95f);

            SoldierGrid.QueryRadius(deserterPos.x, deserterPos.z, 24f, deserterScanScratch);
            bool execAssigned = false;
            bool shoutTriggered = false;
            float now = Time.time;

            for (int i = 0; i < deserterScanScratch.Count; i++)
            {
                CombatBrain ally = deserterScanScratch[i];
                if (ally == null || ally == deserter || !ally.Alive || ally.Team != team || ally.PlayerControlled)
                    continue;
                if (ally.Captive != CombatBrain.Captivity.None || ally.Body == null)
                    continue;
                if (ally.Body.Phase != ActiveRagdollPhase.Walking)
                    continue;

                Vector3 allyPos = SafePos(ally);
                float dist = Vector3.Distance(allyPos, deserterPos);
                if (dist > 24f || dist < 0.6f) continue;

                SoldierTacticalState ast = GetState(ally);
                if (ast == null) continue;
                bool allyBlinded = Time.time < ast.BlindedUntil;
                GetObserverEyeAndForward(ally, out Vector3 allyEye, out Vector3 allyFwd);
                Vector3 toDeserter = deserterChest - allyEye;
                float dEye = toDeserter.magnitude;
                float viewAng = dEye > 0.1f ? Vector3.Angle(allyFwd, toDeserter / dEye) : 0f;
                if (!VoicePerceptionModel.CanVisuallySpotTarget(
                    ally.Alive, IsSoldierConscious(ally, 0.30f), allyBlinded, viewAng, dEye, 80f, 24f,
                    HasClearThreatLineOfSight(allyEye, deserterChest), closeProximityOverrideM: 4.5f))
                    continue;
                bool armedWithAmmo = ally.Body.Armed && ally.Body.Rifle != null && !ally.Body.Rifle.Empty && !ally.Body.Rifle.Launcher;

                var dec = PrisonerModel.EvaluateAllySurrenderReaction(new AllySurrenderReactionInput
                {
                    WitnessTraits = ast.Traits,
                    WitnessIsCommander = ally.Duty == CombatBrain.Role.Commander,
                    WitnessWitnessedPowExecution = ast.Memory.WitnessedPowExecution,
                    WitnessArmedWithAmmo = armedWithAmmo && !ast.Anatomy.RightArmBroken && !ast.Anatomy.ArmsParalyzed,
                    WitnessHasLineOfSight = true,
                    WitnessIsPlayerControlled = ally.PlayerControlled,
                    DistanceMeters = dist,
                    SquadAliveCount = squadAlive,
                    TimeSinceTeamDeserterExecSec = now - lastTeamDeserterExecAt[team],
                    Rng01 = UnityEngine.Random.value
                });

                if (dec.Kind == AllySurrenderReactionKind.ExecuteDeserter && !execAssigned)
                {
                    execAssigned = true;
                    lastTeamDeserterExecAt[team] = now;
                    ast.DeserterExecutionTarget = deserter;
                    ast.DeserterExecUntil = now + 5.5f;
                    ast.CurrentEmotion = BotEmotion.Rage;
                    deserterSt.TargetedByFriendlyCommissar = true;
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(ally, VoiceCategory.WitnessExecutionRage);
                    BattleDirector.Report($"{ally.name} в ярости открывает огонь по дезертиру {deserter.name}!", team);
                }
                else if (dec.Kind == AllySurrenderReactionKind.ShoutStop && !shoutTriggered)
                {
                    shoutTriggered = true;
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(ally, VoiceCategory.CommanderNoSurrender);
                    if (dec.BoostNearbyResolve)
                    {
                        for (int k = 0; k < deserterScanScratch.Count; k++)
                        {
                            CombatBrain mate = deserterScanScratch[k];
                            if (mate == null || mate == deserter || !mate.Alive || mate.Team != team || mate.Captive != CombatBrain.Captivity.None)
                                continue;
                            SoldierTacticalState mst = GetState(mate);
                            if (mst == null) continue;
                            mst.CommanderRallyUntil = Mathf.Max(mst.CommanderRallyUntil, now + 12f);
                            if (mst.Morale.Morale < 65f) mst.Morale.OnObjectiveCaptured();
                        }
                    }
                }

                if (execAssigned && shoutTriggered) break;
            }
        }

        public void OnFriendlyDeserterShot(CombatBrain victim, Vector3 pos)
        {
            if (victim == null) return;
            SoldierTacticalState vst = GetState(victim);
            if (vst != null)
            {
                if (vst.FriendlyDeserterShotRecorded) return;
                vst.FriendlyDeserterShotRecorded = true;
            }

            TacticalTelemetry.FriendlyDesertersShot++;
            int team = Mathf.Clamp(victim.Team, 0, 1);
            float now = Time.time;

            // Clear any commissar still locked onto this dead deserter
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || b.Team != team) continue;
                int id = b.GetInstanceID();
                if (states.TryGetValue(id, out SoldierTacticalState bst) && bst.DeserterExecutionTarget == victim)
                {
                    bst.DeserterExecutionTarget = null;
                    bst.DeserterExecUntil = -100f;
                }
            }

            // Apply commissar deterrence to hardened soldiers & morale shock to sensitive/cowardly soldiers
            SoldierGrid.QueryRadius(pos.x, pos.z, 30f, deserterScanScratch);
            for (int i = 0; i < deserterScanScratch.Count; i++)
            {
                CombatBrain ally = deserterScanScratch[i];
                if (ally == null || ally == victim || !ally.Alive || ally.Team != team || ally.PlayerControlled || ally.Captive != CombatBrain.Captivity.None)
                    continue;

                Vector3 allyPos = SafePos(ally);
                float dist = Vector3.Distance(allyPos, pos);
                if (dist > 30f) continue;
                bool directSight = HasClearThreatLineOfSight(allyPos + Vector3.up * 1.45f, pos + Vector3.up * 0.9f);
                if (!directSight && dist > 18f) continue;

                SoldierTacticalState ast = GetState(ally);
                if (ast == null) continue;
                BotArchetype arch = ast.Traits.Archetype;
                if (arch == BotArchetype.Disciplined || arch == BotArchetype.Stoic || arch == BotArchetype.Aggressive)
                {
                    ast.CommissarDeterrenceUntil = Mathf.Max(ast.CommissarDeterrenceUntil, now + 30f);
                }
                else if (arch == BotArchetype.Coward || arch == BotArchetype.Rookie)
                {
                    ast.Morale.OnSurrenderDemand(14f / 16f); // Exact -14 morale shock!
                    ast.CurrentEmotion = BotEmotion.Shock;
                }
                else if (arch == BotArchetype.MedicHeart)
                {
                    ast.Morale.OnSurrenderDemand(10f / 16f); // Exact -10 morale shock!
                    ast.CurrentEmotion = BotEmotion.Shock;
                }
            }

            BattleDirector.Report($"{victim.name} расстрелян своими за попытку сдачи!", team);
        }

        private void LiberatePrisoner(CombatBrain b, SoldierTacticalState st, Vector3 pos, PrisonerLiberationDecision dec, CarriedRifle nearLoose)
        {
            if (b == null || !b.Alive || st == null) return;

            if (b.Captor != null && b.Captor.EscortOf == b) b.Captor.EscortOf = null;
            if (st.OriginalCaptor != null && st.OriginalCaptor.EscortOf == b) st.OriginalCaptor.EscortOf = null;

            b.Captor = null;
            b.Captive = CombatBrain.Captivity.None;
            b.CaptivityDecided = false;

            st.PowCommand = PrisonerCommand.None;
            st.SurrenderStage = SurrenderPhase.None;
            st.HesitationConfronter = null;
            st.DirectDemandCount = 0;
            st.PlayerCaptor = null;
            st.OriginalCaptor = null;
            st.CaptorWasAlive = false;
            st.CaptorNeutralizedAt = -100f;
            st.UnguardedSeconds = 0f;
            st.TargetedByFriendlyCommissar = false;
            st.WasCaptiveBeforeDeath = false;
            if (st.Perfidy == PerfidyState.FakingSurrender) st.Perfidy = PerfidyState.None;
            if (ActivePowMenuTarget == b) ClosePowMenu();

            if (b.Body != null)
            {
                if (b.Body.KneelingHeld) b.Body.HoldKneel(false, default(Vector3));
                // Immediately drop raised hands / prone surrender posture so liberated soldiers NEVER stand with hands up!
                CombatOrders lo = b.Body.Orders;
                lo.HandsUp = false;
                lo.HandsBehindHead = false;
                lo.Prone = false;
                lo.StayDown = false;
                lo.Crouch = 0f;
                b.Body.Orders = lo;
                if (b.Body.Vitals != null) b.Body.Vitals.Stress(0.75f);
            }
            if (TacticalReflectionCache.BrainPanicUntilRef != null)
            {
                TacticalReflectionCache.BrainPanicUntilRef(b) = 0f;
            }
            st.LiberatedAt = Time.time;
            st.NextSurrenderCheck = Time.time + 28f;
            st.Morale.Reset(dec.RestoredMorale);
            st.CurrentEmotion = BotEmotion.Adrenaline;

            // Rearm immediately: concealed weapon first, otherwise scramble for nearest dropped weapon within 10.5m!
            if (b.Body != null && !b.Body.Armed)
            {
                if (!st.CompletelyDisarmed && b.Sidearm != null && !b.Sidearm.Empty)
                {
                    if (b.Sidearm.Stowed) b.Sidearm.Unstow();
                    if (!b.Sidearm.Held) b.Sidearm.Restore(true);
                    b.Body.Rifle = b.Sidearm;
                }
                else
                {
                    CarriedRifle gun = nearLoose != null ? nearLoose : WeaponDropPickupSystem.FindNearestLooseWeapon(pos, 10.5f);
                    if (gun != null && !gun.Held && !gun.Stowed)
                    {
                        if (Vector3.Distance(pos, gun.transform.position) < 2.2f)
                        {
                            WeaponDropPickupSystem.PickupWorldWeapon(b, gun);
                            st.AmbushScrambleWeapon = null;
                        }
                        else
                        {
                            st.AmbushScrambleWeapon = gun;
                        }
                    }
                }
            }

            TacticalTelemetry.PrisonersLiberated++;
            if (dec.ShoutCombatCry)
            {
                BotArchetype eff = st.Memory.WitnessedPowExecution ? BotArchetype.Vengeful : st.Traits.Archetype;
                VoiceCategory cry = (eff == BotArchetype.Fanatic || eff == BotArchetype.Vengeful)
                    ? VoiceCategory.WitnessExecutionRage
                    : VoiceCategory.CommanderFlankAttack;
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, cry);
            }
            BattleDirector.Report($"{b.name} освободился и возвращается в бой!", Mathf.Clamp(b.Team, 0, 1));
        }

        // =========================================================================
        //  PLAYER PRISONER INTERACTION (Key Y): Interactive Command Menu + Full Disarm
        // =========================================================================
        public void ClosePowMenu()
        {
            ActivePowMenuTarget = null;
            PowMenuExpiresAt = 0f;
        }

        public static int DisarmCompletely(CombatBrain target)
        {
            return DisarmCompletely(target, out _);
        }

        public static int DisarmCompletely(CombatBrain target, out bool foiledFakeSurrender)
        {
            foiledFakeSurrender = false;
            if (target == null || target.Body == null) return 0;
            int dropped = 0;
            Transform chest = target.Body.Body != null && target.Body.Body.Chest != null
                ? target.Body.Body.Chest.transform : target.transform;
            Vector3 tossBase = chest.right * 1.15f + Vector3.up * 0.55f;

            void DropSlot(CarriedRifle slot, Vector3 toss)
            {
                if (slot == null) return;
                if (WeaponDropPickupSystem.DropWeaponToWorld(target, slot, toss, autoSwitchNext: false))
                {
                    dropped++;
                }
            }

            CarriedRifle active = target.Body.Rifle;
            if (active != null && active != target.Primary && active != target.Sidearm && active != target.Shotgun && active != target.Launcher)
            {
                DropSlot(active, tossBase);
            }

            DropSlot(target.Primary, tossBase);
            DropSlot(target.Sidearm, -chest.right * 0.9f + Vector3.up * 0.45f);
            DropSlot(target.Shotgun, chest.forward * 0.8f + Vector3.up * 0.5f);
            DropSlot(target.Launcher, -chest.forward * 0.8f + Vector3.up * 0.6f);

            if (target.Grenades > 0)
            {
                dropped += target.Grenades;
                target.Grenades = 0;
            }

            SoldierTacticalState st = Instance?.GetState(target);
            if (st != null)
            {
                if (st.Perfidy == PerfidyState.FakingSurrender)
                {
                    st.Perfidy = PerfidyState.FoiledByDisarm;
                    foiledFakeSurrender = true;
                }
                st.CompletelyDisarmed = true;
            }
            return dropped;
        }

        /// <summary>
        /// Executes an explicit player prisoner command:
        /// 1 = Follow Escort, 2 = Kneel Down, 3 = Lie Prone, 4 = Drop ALL Weapons & Grenades,
        /// 5 = Send to Rear POW Point, 6 = Release Prisoner (Mercy)
        /// </summary>
        public void ExecutePowAction(CombatBrain target, int actionId)
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || target == null || !target.Alive) { ClosePowMenu(); return; }
            CombatBrain player = dir.Possessed;
            Vector3 playerPos = player != null ? SafePos(player) : SafePos(target);
            SoldierTacticalState st = GetState(target);

            if (target.Captive == CombatBrain.Captivity.None)
            {
                ClosePowMenu();
                return;
            }

            target.CaptivityDecided = true;
            if (player != null)
            {
                target.Captor = player;
                st.PlayerCaptor = player;
                st.OriginalCaptor = player;
                st.CaptorWasAlive = player.Alive;
                st.CaptorNeutralizedAt = -100f;
            }

            VoiceCategory cmdCat = actionId == 1 ? VoiceCategory.PowCmdFollow
                : (actionId == 2 ? VoiceCategory.PowCmdKneel
                : (actionId == 3 ? VoiceCategory.PowCmdProne
                : (actionId == 4 ? VoiceCategory.PowCmdDisarm
                : (actionId == 5 ? VoiceCategory.PowCmdRear : VoiceCategory.PowCmdRelease))));
            Audio.VoiceSoundManager.Instance?.TryPlayPlayerCommandVoice(player, cmdCat);
            if (actionId >= 1 && actionId <= 4)
            {
                // Natural human call-and-response delay so prisoner pleads AFTER player finishes shouting the order!
                float replyDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.72f, UnityEngine.Random.value);
                Audio.VoiceSoundManager.Instance?.TryPlaySoldierVoice(target, VoiceCategory.PleadMercy, replyDelay);
            }

            switch (actionId)
            {
                case 1: // Follow Me!
                    st.PowCommand = PrisonerCommand.FollowEscort;
                    target.Body?.HoldKneel(false, default(Vector3));
                    target.Captive = CombatBrain.Captivity.Escorted;
                    target.PrisonPoint = playerPos;
                    TacticalTelemetry.EscortEvents++;
                    dir.Notice?.Invoke($"Пленный {target.name}: ИДЁТ ЗА ВАМИ (Конвой)");
                    break;

                case 2: // Kneel Down!
                    st.PowCommand = PrisonerCommand.KneelDown;
                    target.Captive = CombatBrain.Captivity.Held;
                    st.PowHoldPosition = SafePos(target);
                    target.PrisonPoint = st.PowHoldPosition;
                    dir.Notice?.Invoke($"Пленный {target.name}: НА КОЛЕНИ! (Руки за голову)");
                    break;

                case 3: // Lie Prone!
                    st.PowCommand = PrisonerCommand.LieProne;
                    target.Body?.HoldKneel(false, default(Vector3));
                    target.Captive = CombatBrain.Captivity.Held;
                    st.PowHoldPosition = SafePos(target);
                    target.PrisonPoint = st.PowHoldPosition;
                    if (target.Body != null && !target.Body.Prone)
                    {
                        target.Body.GoProne();
                    }
                    dir.Notice?.Invoke($"Пленный {target.name}: ЛЁГ НА ЗЕМЛЮ!");
                    break;

                case 4: // Search & Drop ALL weapons, pistol, RPG, grenades (foils fake surrender + kneels prisoner + scavenges compatible rounds!)
                    st.PowCommand = PrisonerCommand.KneelDown;
                    target.Captive = CombatBrain.Captivity.Held;
                    st.PowHoldPosition = SafePos(target);
                    target.PrisonPoint = st.PowHoldPosition;

                    CarriedRifle pSlot = target.Primary;
                    CarriedRifle sSlot = target.Sidearm;
                    CarriedRifle shSlot = target.Shotgun;
                    int items = DisarmCompletely(target, out bool foiled);
                    int bonusRounds = TryConfiscateCompatibleAmmoForPlayer(player, pSlot, sSlot, shSlot);
                    string ammoNote = bonusRounds > 0 ? $" (+{bonusRounds} трофейн. патр.)" : "";
                    if (foiled)
                    {
                        dir.Notice?.Invoke($"ОБЫСК: У {target.name} НАЙДЕНО И ИЗЪЯТО СКРЫТОЕ ОРУЖИЕ ({items} ед.){ammoNote}! Обман предотвращён!");
                    }
                    else
                    {
                        dir.Notice?.Invoke(items > 0
                            ? $"ОБЫСК: {target.name} на коленях и полностью разоружён ({items} ед.){ammoNote}."
                            : $"ОБЫСК: {target.name} на коленях, оружия при себе нет{ammoNote}.");
                    }
                    break;

                case 5: // Send to Rear POW point
                    st.PowCommand = PrisonerCommand.MarchToRearPowPoint;
                    target.Body?.HoldKneel(false, default(Vector3));
                    target.Captive = CombatBrain.Captivity.Escorted;
                    Vector3 rear = dir.BasePoint(player != null ? player.Team : (1 - target.Team));
                    target.PrisonPoint = rear;
                    st.PlayerCaptor = null;
                    TacticalTelemetry.EscortEvents++;
                    dir.Notice?.Invoke($"Пленный {target.name}: ОТПРАВЛЕН В ТЫЛ");
                    break;

                case 6: // Release (Mercy!)
                    st.PowCommand = PrisonerCommand.Released;
                    target.Body?.HoldKneel(false, default(Vector3));
                    DisarmCompletely(target);
                    target.Captor = null;
                    st.PlayerCaptor = null;
                    st.OriginalCaptor = null;
                    st.CaptorWasAlive = false;
                    st.TargetedByFriendlyCommissar = false;
                    target.Captive = CombatBrain.Captivity.Held;
                    target.PrisonPoint = dir.BasePoint(target.Team);
                    NotifyEnemyMercy(target.Team, SafePos(target));
                    dir.Notice?.Invoke($"Пленный {target.name} ОТПУЩЕН (безоружный уходит; милосердие повышает шанс сдачи врагов!)");
                    break;
            }

            ClosePowMenu();
        }

        private void HandlePlayerPrisonerInput()
        {
            if (!ModConfig.EnablePrisonerOverhaul.Value) return;
            if (GameMenu.Blocking || SandboxEditor.Typing) return;

            // Handle quick 1-6 selection while the compact Y POW command HUD is open!
            if (IsPowMenuOpen)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) { DummyWarMod.UI.ModUI.ConsumeEscapeThisFrame(); ClosePowMenu(); return; }
                if (Input.GetKeyDown(KeyCode.Alpha1)) { ExecutePowAction(ActivePowMenuTarget, 1); return; }
                if (Input.GetKeyDown(KeyCode.Alpha2)) { ExecutePowAction(ActivePowMenuTarget, 2); return; }
                if (Input.GetKeyDown(KeyCode.Alpha3)) { ExecutePowAction(ActivePowMenuTarget, 3); return; }
                if (Input.GetKeyDown(KeyCode.Alpha4)) { ExecutePowAction(ActivePowMenuTarget, 4); return; }
                if (Input.GetKeyDown(KeyCode.Alpha5)) { ExecutePowAction(ActivePowMenuTarget, 5); return; }
                if (Input.GetKeyDown(KeyCode.Alpha6)) { ExecutePowAction(ActivePowMenuTarget, 6); return; }
            }

                if (ModConfig.EnableContextualRadialMenu != null && ModConfig.EnableContextualRadialMenu.Value)
                    return;

                if (!Input.GetKeyDown(ModConfig.PrisonerCommandKey.Value)) return;

            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
                return;

            CombatBrain player = dir.Possessed;
            Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;
            Vector3 playerPos = SafePos(player);

            // Find best enemy/prisoner in view cone within 24m
            CombatBrain bestTarget = null;
            float bestScore = float.MaxValue;
            SoldierGrid.QueryRadius(playerPos.x, playerPos.z, 25f, queryScratch);
            for (int i = 0; i < queryScratch.Count; i++)
            {
                CombatBrain c = queryScratch[i];
                if (c == null || !c.Alive || c.Team == player.Team) continue;
                Vector3 cPos = SafePos(c) + Vector3.up * 0.5f;
                Vector3 toC = cPos - camPos;
                float dist = toC.magnitude;
                if (dist > 25f || dist < 0.4f) continue;
                float ang = Vector3.Angle(camFwd, toC / dist);
                if (ang > 36f) continue;
                if (!HasClearThreatLineOfSight(camPos, cPos + Vector3.up * 0.55f)) continue;
                float sc = dist + ang * 0.4f;
                if (sc < bestScore) { bestScore = sc; bestTarget = c; }
            }

            if (bestTarget == null)
            {
                ClosePowMenu();
                dir.Notice?.Invoke("Нет противника/пленного в прицеле (подойдите ближе 24м и нажмите Y)");
                return;
            }

            SoldierTacticalState st = GetState(bestTarget);
            if (bestTarget.Captive != CombatBrain.Captivity.None)
            {
                // Toggle interactive prisoner command menu (1=За мной, 2=На колени, 3=Лечь, 4=Сбросить всё, 5=В тыл, 6=Отпустить)
                if (IsPowMenuOpen && ActivePowMenuTarget == bestTarget)
                {
                    ClosePowMenu();
                }
                else
                {
                    ActivePowMenuTarget = bestTarget;
                    PowMenuExpiresAt = Time.unscaledTime + 7.0f;
                }
                return;
            }

            TryDemandSurrenderFromPlayer(bestTarget);
        }

        public void TryDemandSurrenderFromPlayer(CombatBrain bestTarget)
        {
            if (bestTarget == null || !bestTarget.Alive) return;
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
                return;

            CombatBrain player = dir.Possessed;
            Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;
            Vector3 playerPos = SafePos(player);
            SoldierTacticalState st = GetState(bestTarget);
            if (st == null) return;

            // Demand surrender from active enemy — shout carries to ALL visible enemies in a 38-deg cone up to 16m (group CQB compliance!)
            Audio.VoiceSoundManager.Instance?.TryPlayPlayerCommandVoice(player, VoiceCategory.PowDemandSurrender);

            int surrenderedGroupCount = 0;
            int hesitatingGroupCount = 0;
            CombatBrain primaryCaptured = null;

            SoldierGrid.QueryRadius(playerPos.x, playerPos.z, 25f, helperQueryScratch);
            for (int cIdx = 0; cIdx < helperQueryScratch.Count; cIdx++)
            {
                CombatBrain cand = helperQueryScratch[cIdx];
                if (cand == null || !cand.Alive || cand.Team == player.Team || cand.Captive != CombatBrain.Captivity.None)
                    continue;
                bool isPrimary = cand == bestTarget;
                Vector3 candPos = SafePos(cand);
                float distToPlayer = Vector3.Distance(playerPos, candPos);
                if (!isPrimary)
                {
                    if (distToPlayer > 16f || distToPlayer < 0.4f) continue;
                    Vector3 toCand = (candPos + Vector3.up * 0.5f) - camPos;
                    if (Vector3.Angle(camFwd, toCand / Mathf.Max(0.1f, toCand.magnitude)) > 38f) continue;
                    if (!HasClearThreatLineOfSight(camPos, candPos + Vector3.up * 1.15f)) continue;
                }

                SoldierTacticalState cst = GetState(cand);
                if (cst == null) continue;

                // Track repeated escalating Y demands within 8s window
                if (Time.time - cst.LastDirectDemandAt <= 8.5f) cst.DirectDemandCount++;
                else cst.DirectDemandCount = 1;
                cst.LastDirectDemandAt = Time.time;

                float demandWeight = isPrimary ? 1.35f : 0.90f;
                cst.Morale.OnSurrenderDemand(demandWeight);
                cst.Suppression.AddCombatShock(isPrimary ? 0.30f : 0.18f);

                // If target was ALREADY hesitating with lowered weapon, a second Y shout breaks them cleanly!
                if (cst.SurrenderStage == SurrenderPhase.Hesitating)
                {
                    float replyDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.72f, UnityEngine.Random.value);
                    CompleteSurrenderTransition(cand, cst, player, playerTriggered: true, voiceDelaySec: replyDelay);
                    surrenderedGroupCount++;
                    if (primaryCaptured == null || isPrimary) primaryCaptured = cand;
                    continue;
                }

                int armedAllies = 0;
                int surrenderedAllies = 0;
                int visibleEnemies = 1;
                float nearestEnemy = distToPlayer;
                bool surroundedL = false;
                bool surroundedR = false;
                Transform cTf = cand.Body != null && cand.Body.Body != null && cand.Body.Body.Chest != null
                    ? cand.Body.Body.Chest.transform : cand.transform;
                Vector3 cRight = cTf.right; cRight.y = 0f;
                if (cRight.sqrMagnitude < 1e-4f) cRight = Vector3.right;
                cRight.Normalize();

                SoldierGrid.QueryRadius(candPos.x, candPos.z, 26f, queryScratch);
                for (int j = 0; j < queryScratch.Count; j++)
                {
                    CombatBrain o = queryScratch[j];
                    if (o == null || o == cand || o == player || !o.Alive) continue;
                    Vector3 oPos = SafePos(o);
                    float d = FlatDist(oPos, candPos);
                    if (o.Team == cand.Team)
                    {
                        if (o.Captive != CombatBrain.Captivity.None) { if (d <= 14f) surrenderedAllies++; }
                        else if (d <= 24f && o.Body != null && o.Body.Armed && o.Severity < 0.6f) armedAllies++;
                    }
                    else if (o.Captive == CombatBrain.Captivity.None && d <= 26f)
                    {
                        visibleEnemies++;
                        if (d < nearestEnemy) nearestEnemy = d;
                        if (d <= 15f)
                        {
                            float side = Vector3.Dot(oPos - candPos, cRight);
                            if (side < -1.5f) surroundedL = true;
                            else if (side > 1.5f) surroundedR = true;
                        }
                    }
                }

                bool outOfAmmo = cand.Body != null && cand.Body.Rifle != null && cand.Body.Rifle.Empty;
                bool unarmed = cand.Body == null || !cand.Body.Armed;
                var sIn = new SurrenderInput
                {
                    Morale = cst.Morale.Morale,
                    Suppression = Mathf.Max(cand.Suppression, cst.LastSuppression.Level),
                    InjurySeverity = cand.Severity,
                    OutOfAmmo = outOfAmmo,
                    Unarmed = unarmed,
                    NearbyArmedAllies = armedAllies,
                    NearbyVisibleEnemies = visibleEnemies,
                    NearestEnemyDist = nearestEnemy,
                    DirectDemandShouted = true,
                    DirectDemandCount = cst.DirectDemandCount,
                    AimedAtByEnemy = isPrimary || distToPlayer < 11f,
                    WitnessedPowExecution = cst.Memory.WitnessedPowExecution,
                    DistrustPenalty = cst.Memory.ComputeSurrenderDistrust(),
                    MercyTrustBonus = cst.Memory.ComputeMercyTrustBonus(),
                    MatchElapsedSec = MatchElapsedSeconds,
                    CommanderRallyActive = cst.IsRallySteeled,
                    CommissarDeterrenceActive = cst.IsCommissarDeterred,
                    RecentlyLiberated = (Time.time - cst.LiberatedAt) < 30f,
                    Archetype = cst.Traits.Archetype,
                    IsFlashedOrConcussed = Time.time < cst.BlindedUntil,
                    NearbySurrenderedAllies = surrenderedAllies,
                    Surrounded = (surroundedL && surroundedR) || (visibleEnemies >= 3 && nearestEnemy <= 12f),
                    InActiveFirefight = false,
                    PersonalSurrenderChance = PrisonerModel.ComputePersonalSurrenderChance(in cst.Traits)
                };
                var decision = PrisonerModel.EvaluateSurrender(in sIn);
                if (decision.ShouldSurrender)
                {
                    float replyDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.72f, UnityEngine.Random.value);
                    CompleteSurrenderTransition(cand, cst, player, playerTriggered: true, voiceDelaySec: replyDelay);
                    surrenderedGroupCount++;
                    if (primaryCaptured == null || isPrimary) primaryCaptured = cand;
                }
                else if (PrisonerModel.ShouldEnterSurrenderHesitation(in sIn, in decision))
                {
                    float replyDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.68f, UnityEngine.Random.value);
                    BeginSurrenderHesitation(cand, cst, player, voiceDelaySec: replyDelay);
                    hesitatingGroupCount++;
                }
            }

            if (surrenderedGroupCount > 0 && primaryCaptured != null)
            {
                ActivePowMenuTarget = primaryCaptured;
                PowMenuExpiresAt = Time.unscaledTime + 7.5f;
                string extra = surrenderedGroupCount > 1 ? $" (+ ещё {surrenderedGroupCount - 1} рядом!)" : "";
                string hesNote = hesitatingGroupCount > 0 ? $" | Колеблются: {hesitatingGroupCount}" : "";
                dir.Notice?.Invoke($"{primaryCaptured.name} БРОСИЛ ОРУЖИЕ И СДАЛСЯ!{extra}{hesNote} [4] Обыскать, [1-6] Приказы!");
            }
            else if (hesitatingGroupCount > 0)
            {
                dir.Notice?.Invoke(hesitatingGroupCount == 1
                    ? $"{bestTarget.name} КОЛЕБЛЕТСЯ (опустил ствол)! Нажмите Y ещё раз или держите на прицеле!"
                    : $"{hesitatingGroupCount} бойцов КОЛЕБЛЮТСЯ (опустили стволы)! Повторите Y чтобы дожать!");
            }
            else
            {
                string arch = BotPersonalityModel.ArchetypeNameRu(st.LastDecision.EffectiveArchetype);
                string distrustNote = st.Memory.WitnessedPowExecution ? ", недоверие из-за гибели пленного" : "";
                dir.Notice?.Invoke($"{bestTarget.name} [{arch}] отказывается сдаться (мораль {st.Morale.Morale:0}%{distrustNote} — подавите огнём или флешкой!)");
            }
        }

        public void BeginSurrenderHesitation(CombatBrain b, SoldierTacticalState st, CombatBrain confronter, float voiceDelaySec = 0f)
        {
            if (b == null || st == null || !b.Alive || b.Captive != CombatBrain.Captivity.None) return;
            if (st.SurrenderStage == SurrenderPhase.Hesitating) return;

            st.SurrenderStage = SurrenderPhase.Hesitating;
            st.HesitationStartedAt = Time.time;
            st.HesitationConfronter = confronter;
            st.CurrentEmotion = BotEmotion.Fear;
            VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.DefensiveCowerPlead, voiceDelaySec);
        }

        private void StepSurrenderHesitation(CombatBrain b, SoldierTacticalState st, Vector3 pos)
        {
            float elapsed = Time.time - st.HesitationStartedAt;
            CombatBrain conf = st.HesitationConfronter;
            bool confAlive = conf != null && conf.Alive && conf.Captive == CombatBrain.Captivity.None;
            float confDist = confAlive ? Vector3.Distance(pos, SafePos(conf)) : 999f;
            bool aimedAtClose = confAlive && confDist <= 14f;
            bool isFlashed = Time.time < st.BlindedUntil;
            bool unarmedOrDry = b.Body == null || !b.Body.Armed || (b.Body.Rifle != null && b.Body.Rifle.Empty);

            var outcome = PrisonerModel.EvaluateHesitationOutcome(
                st.Traits.Archetype,
                elapsed,
                st.Morale.Morale,
                Mathf.Max(b.Suppression, st.LastSuppression.Level),
                st.DirectDemandCount,
                aimedAtClose,
                isFlashed,
                unarmedOrDry,
                UnityEngine.Random.value);

            if (outcome.Action == HesitationAction.ComplySurrender)
            {
                CompleteSurrenderTransition(b, st, confAlive ? conf : null, playerTriggered: confAlive && conf.PlayerControlled);
            }
            else if (outcome.Action == HesitationAction.DesperateSnapFire)
            {
                st.SurrenderStage = SurrenderPhase.None;
                st.HesitationConfronter = null;
                st.NextSurrenderCheck = Time.time + 5.0f;
                st.CurrentEmotion = BotEmotion.Rage;
                if (confAlive) b.Reveal(conf);
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.PerfidyAmbush);
            }
        }

        public void CompleteSurrenderTransition(CombatBrain target, SoldierTacticalState st, CombatBrain captor, bool playerTriggered, float voiceDelaySec = 0f)
        {
            if (target == null || st == null || !target.Alive) return;
            if (st.IsCommissarDeterred) return;

            st.SurrenderStage = SurrenderPhase.DroppingWeapon;
            st.HesitationConfronter = null;
            st.SurrenderedAt = Time.time;
            st.LastCombatShotBeforeSurrenderAt = target.Body != null ? target.Body.LastAttackTime : -100f;
            st.SurrenderGraceUntil = Time.time + 1.85f;
            st.NextPowPleadVoiceAt = Time.time + UnityEngine.Random.Range(4.0f, 7.0f);
            st.PendingSurrenderVoiceDelaySec = Mathf.Max(0f, voiceDelaySec);

            // Realistically toss primary rifle forward-side onto the ground BEFORE hands rise!
            Transform chest = (target.Body != null && target.Body.Body != null && target.Body.Body.Chest != null)
                ? target.Body.Body.Chest.transform : target.transform;
            if (target.Primary != null && (target.Primary.Held || target.Primary.Slung))
            {
                WeaponDropPickupSystem.DropWeaponToWorld(target, target.Primary, chest.forward * 1.15f + chest.right * 0.65f + Vector3.up * 0.45f, autoSwitchNext: false);
            }

            bool calledSurrender = false;
            if (target.Captive == CombatBrain.Captivity.None)
            {
                target.Surrender();
                calledSurrender = true;
            }

            if (!calledSurrender)
            {
                EvaluatePerfidyOnSurrender(target);
            }
            if (st.Perfidy != PerfidyState.FakingSurrender)
            {
                DisarmCompletely(target);
            }

            if (playerTriggered && captor != null)
            {
                target.Captor = captor;
                target.Captive = CombatBrain.Captivity.Held;
                target.CaptivityDecided = true;
                target.PrisonPoint = SafePos(target);
                st.PlayerCaptor = captor;
                st.OriginalCaptor = captor;
                st.CaptorWasAlive = captor.Alive;
                st.CaptorNeutralizedAt = -100f;
                st.PowCommand = PrisonerCommand.HoldHere;
            }
            else if (captor != null)
            {
                st.OriginalCaptor = captor;
                st.CaptorWasAlive = captor.Alive;
                st.CaptorNeutralizedAt = -100f;
            }

            if (!calledSurrender)
            {
                float dSec = st.PendingSurrenderVoiceDelaySec;
                st.PendingSurrenderVoiceDelaySec = 0f;
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(target, VoiceCategory.PleadMercy, dSec);
                HandleAllyWitnessedSurrender(target);
            }
        }

        private static int TryConfiscateCompatibleAmmoForPlayer(CombatBrain player, CarriedRifle primary, CarriedRifle sidearm, CarriedRifle shotgun)
        {
            if (player == null || !player.Alive) return 0;
            int total = 0;
            if (primary != null && WeaponDropPickupSystem.TryScavengeAmmo(player, primary, out int r1)) total += r1;
            if (sidearm != null && WeaponDropPickupSystem.TryScavengeAmmo(player, sidearm, out int r2)) total += r2;
            if (shotgun != null && WeaponDropPickupSystem.TryScavengeAmmo(player, shotgun, out int r3)) total += r3;
            return total;
        }
    }
}
