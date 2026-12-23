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

            FakePowWindowStatus windowStatus = PrisonerModel.EvaluateFakePowAmbushWindow(new PerfidyAmbushInput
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
                CurrentPosture = st.PowCommand,
                HandsBound = st.HandsBound,
                TreatedByCaptor = st.TreatedByCaptor
            });

            if (windowStatus == FakePowWindowStatus.Expired)
            {
                st.Perfidy = PerfidyState.None;
                st.CurrentEmotion = BotEmotion.Fear;
                return;
            }
            if (windowStatus == FakePowWindowStatus.Ready)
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
            st.PlayerCaptor = null;
            st.WasCaptiveBeforeDeath = false; // Legitimate combatant again — shooting them is NOT a POW execution!
            if (st.HandsBound)
            {
                st.HandsBound = false;
                SoldierRoleVisuals.SetPowBoundVisuals(b, false);
            }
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
            if (!st.CompletelyDisarmed && b.Body != null && b.Sidearm != null && !b.Sidearm.Empty)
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
                if ((SafePos(b) - looseGun.transform.position).sqrMagnitude < 4.84f)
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
                float distSq = (allyPos - deathPos).sqrMagnitude;
                if (distSq > 3025f) continue;
                float dist = Mathf.Sqrt(distSq);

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
                SoldierTacticalState ast = GetState(ally);
                if (ast != null) ast.Memory.RecordEnemyMercy();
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
                float distSq = (allyPos - deserterPos).sqrMagnitude;
                if (distSq > 576f || distSq < 0.36f) continue;
                float dist = Mathf.Sqrt(distSq);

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
                float distSq = (allyPos - pos).sqrMagnitude;
                if (distSq > 900f) continue;
                bool directSight = HasClearThreatLineOfSight(allyPos + Vector3.up * 1.45f, pos + Vector3.up * 0.9f);
                if (!directSight && distSq > 324f) continue;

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
            if (st.HandsBound)
            {
                st.HandsBound = false;
                SoldierRoleVisuals.SetPowBoundVisuals(b, false);
            }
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
                        if ((pos - gun.transform.position).sqrMagnitude < 4.84f)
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
        /// Backwards-compatible int wrapper delegating cleanly to strongly-typed PowAction enum.
        /// </summary>
        public void ExecutePowAction(CombatBrain target, int actionId)
        {
            ExecutePowAction(target, (PowAction)actionId);
        }

        /// <summary>
        /// Executes an explicit player prisoner command using the strongly-typed PowAction enum:
        /// Follow, Kneel, Prone, Disarm, ToRear, Release, Interrogate, BindHands, BandagePrisoner, GroupAllKneel, GroupAllFollow.
        /// </summary>
        public void ExecutePowAction(CombatBrain target, PowAction action)
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || target == null || !target.Alive) { ClosePowMenu(); return; }
            CombatBrain player = dir.Possessed;
            Vector3 playerPos = player != null ? SafePos(player) : SafePos(target);
            SoldierTacticalState st = GetState(target);
            if (st == null)
            {
                ClosePowMenu();
                return;
            }

            if (target.Captive == CombatBrain.Captivity.None)
            {
                ClosePowMenu();
                return;
            }

            if (action == PowAction.GroupAllKneel || action == PowAction.GroupAllFollow)
            {
                ExecuteGroupPowCommand(player, playerPos, action == PowAction.GroupAllFollow);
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

            VoiceCategory cmdCat = action == PowAction.Follow ? VoiceCategory.PowCmdFollow
                : (action == PowAction.Kneel ? VoiceCategory.PowCmdKneel
                : (action == PowAction.Prone ? VoiceCategory.PowCmdProne
                : (action == PowAction.Disarm ? VoiceCategory.PowCmdDisarm
                : (action == PowAction.ToRear ? VoiceCategory.PowCmdRear
                : (action == PowAction.Release ? VoiceCategory.PowCmdRelease : VoiceCategory.PowCmdKneel)))));
            if (action != PowAction.BandagePrisoner)
            {
                Audio.VoiceSoundManager.Instance?.TryPlayPlayerCommandVoice(player, cmdCat);
            }
            if (action == PowAction.Follow || action == PowAction.Kneel || action == PowAction.Prone || action == PowAction.Disarm)
            {
                float replyDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.72f, UnityEngine.Random.value);
                Audio.VoiceSoundManager.Instance?.TryPlaySoldierVoice(target, VoiceCategory.PleadMercy, replyDelay);
            }

            switch (action)
            {
                case PowAction.Follow:
                    st.PowCommand = PrisonerCommand.FollowEscort;
                    target.Body?.HoldKneel(false, default(Vector3));
                    target.Captive = CombatBrain.Captivity.Escorted;
                    target.PrisonPoint = playerPos;
                    TacticalTelemetry.EscortEvents++;
                    if (!st.CompletelyDisarmed && !st.HandsBound)
                    {
                        string riskWarn = st.Perfidy == PerfidyState.FakingSurrender
                            ? $"⚠ ВНИМАНИЕ: {target.name} НЕ ОБЫСКАН и нервно тянется к поясу! Сначала обыщите или свяжите!"
                            : $"⚠ Осторожно: {target.name} НЕ ОБЫСКАН и не связан — может скрывать оружие!";
                        dir.Notice?.Invoke(riskWarn);
                    }
                    else
                    {
                        dir.Notice?.Invoke($"Пленный {target.name}: ИДЁТ ЗА ВАМИ (Конвой)");
                    }
                    break;

                case PowAction.Kneel:
                    st.PowCommand = PrisonerCommand.KneelDown;
                    target.Captive = CombatBrain.Captivity.Held;
                    st.PowHoldPosition = SafePos(target);
                    target.PrisonPoint = st.PowHoldPosition;
                    dir.Notice?.Invoke($"Пленный {target.name}: НА КОЛЕНИ! (Руки за голову)");
                    break;

                case PowAction.Prone:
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

                case PowAction.Disarm:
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

                case PowAction.Interrogate:
                    ExecutePowInterrogation(player, target, st, dir);
                    break;

                case PowAction.BindHands:
                    st.PowCommand = PrisonerCommand.KneelDown;
                    target.Captive = CombatBrain.Captivity.Held;
                    st.PowHoldPosition = SafePos(target);
                    target.PrisonPoint = st.PowHoldPosition;
                    st.HandsBound = true;
                    SoldierRoleVisuals.SetPowBoundVisuals(target, true);
                    if (st.Perfidy == PerfidyState.FakingSurrender)
                    {
                        st.Perfidy = PerfidyState.FoiledByDisarm;
                    }
                    Audio.VoiceSoundManager.Instance?.TryPlaySoldierVoice(target, VoiceCategory.PowBoundReaction, 0.35f);
                    TacticalTelemetry.PowHandsBoundCount++;
                    dir.Notice?.Invoke($"СВЯЗАН: Руки {target.name} стянуты за спиной — побег и ложная сдача невозможны!");
                    break;

                case PowAction.BandagePrisoner:
                {
                    st.Medical.ApplyBandage();
                    st.NeckWound.Stabilize();
                    st.WoundAnim.Stabilize();
                    try
                    {
                        if (player != null) player.MedBandage(target, null);
                        else target.MedBandage(target, null);
                    }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.PowBandage", ex); }
                    st.TreatedByCaptor = true;
                    st.Memory.RecordEnemyMercy();
                    NotifyEnemyMercy(target.Team, SafePos(target));
                    Audio.VoiceSoundManager.Instance?.TryPlaySoldierVoice(target, VoiceCategory.MedicThanks, 0.55f);
                    dir.Notice?.Invoke($"МЕДПОМОЩЬ: Вы перевязали пленного {target.name} — доверие выросло, на допросе даст больше разведданных!");
                    break;
                }

                case PowAction.ToRear:
                    st.PowCommand = PrisonerCommand.MarchToRearPowPoint;
                    target.Body?.HoldKneel(false, default(Vector3));
                    target.Captive = CombatBrain.Captivity.Escorted;
                    Vector3 rear = dir.BasePoint(player != null ? player.Team : (1 - target.Team));
                    target.PrisonPoint = rear;
                    st.PlayerCaptor = null;
                    TacticalTelemetry.EscortEvents++;
                    dir.Notice?.Invoke($"Пленный {target.name}: ОТПРАВЛЕН В ТЫЛ");
                    break;

                case PowAction.Release:
                    st.PowCommand = PrisonerCommand.Released;
                    st.HandsBound = false;
                    SoldierRoleVisuals.SetPowBoundVisuals(target, false);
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

        private void ExecuteGroupPowCommand(CombatBrain player, Vector3 playerPos, bool follow)
        {
            BattleDirector dir = BattleDirector.Instance;
            int count = 0;
            int unsearched = 0;
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain c = all[i];
                if (c == null || !c.Alive || c.Captive == CombatBrain.Captivity.None) continue;
                if (player != null && c.Team == player.Team) continue;
                if ((SafePos(c) - playerPos).sqrMagnitude > 256f) continue;

                SoldierTacticalState cst = GetState(c);
                if (cst == null) continue;
                c.CaptivityDecided = true;
                if (player != null)
                {
                    c.Captor = player;
                    cst.PlayerCaptor = player;
                    cst.OriginalCaptor = player;
                    cst.CaptorWasAlive = true;
                }
                if (follow)
                {
                    cst.PowCommand = PrisonerCommand.FollowEscort;
                    c.Body?.HoldKneel(false, default(Vector3));
                    c.Captive = CombatBrain.Captivity.Escorted;
                    c.PrisonPoint = playerPos;
                    if (!cst.CompletelyDisarmed && !cst.HandsBound) unsearched++;
                }
                else
                {
                    cst.PowCommand = PrisonerCommand.KneelDown;
                    c.Captive = CombatBrain.Captivity.Held;
                    cst.PowHoldPosition = SafePos(c);
                    c.PrisonPoint = cst.PowHoldPosition;
                }
                count++;
            }

            Audio.VoiceSoundManager.Instance?.TryPlayPlayerCommandVoice(player, follow ? VoiceCategory.PowCmdFollow : VoiceCategory.PowCmdKneel);
            if (follow)
            {
                string warn = unsearched > 0 ? $" (⚠ {unsearched} не обысканы!)" : "";
                dir?.Notice?.Invoke($"ГРУППА ПЛЕННЫХ ({count}): ВСЕМ ЗА МНОЙ!{warn}");
            }
            else
            {
                dir?.Notice?.Invoke($"ГРУППА ПЛЕННЫХ ({count}): ВСЕМ НА КОЛЕНИ!");
            }
        }

        private void ExecutePowInterrogation(CombatBrain player, CombatBrain target, SoldierTacticalState st, BattleDirector dir)
        {
            if (st.Interrogated)
            {
                dir.Notice?.Invoke($"Пленный {target.name} уже допрошен — новых сведений нет.");
                return;
            }

            var res = PrisonerModel.EvaluateInterrogation(
                targetWounded: target.Severity > 0.12f,
                treatedByCaptor: st.TreatedByCaptor,
                handsBound: st.HandsBound,
                completelyDisarmed: st.CompletelyDisarmed,
                archetype: st.Traits.Archetype,
                mercyTrustBonus: st.Memory.ComputeMercyTrustBonus());

            if (!res.Succeeded)
            {
                Audio.VoiceSoundManager.Instance?.TryPlaySoldierVoice(target, VoiceCategory.WitnessExecutionRage, 0.35f);
                dir.Notice?.Invoke($"ДОПРОС: {target.name} плюёт под ноги и отказывается говорить! (Свяжите руки или окажите помощь)");
                return;
            }

            st.Interrogated = true;
            TacticalTelemetry.PowInterrogationsCompleted++;
            Vector3 origin = SafePos(target);
            int enemyTeam = target.Team;
            int playerTeam = player != null ? player.Team : (1 - enemyTeam);

            // Collect closest active enemies belonging to the prisoner's faction
            var revealedPositions = new System.Collections.Generic.List<Vector3>(res.MaxEnemiesRevealed);
            var candidates = new System.Collections.Generic.List<(float dist, CombatBrain b)>(32);
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain e = all[i];
                if (e == null || !e.Alive || e.Team != enemyTeam || e.Captive != CombatBrain.Captivity.None) continue;
                float d = Vector3.Distance(origin, SafePos(e));
                if (d <= 140f) candidates.Add((d, e));
            }
            candidates.Sort((a, b) => a.dist.CompareTo(b.dist));

            int take = Math.Min(res.MaxEnemiesRevealed, candidates.Count);
            float now = Time.time;
            if (player != null && take > 0)
            {
                SoldierGrid.QueryRadius(origin.x, origin.z, 35f, helperQueryScratch);
            }
            for (int i = 0; i < take; i++)
            {
                Vector3 ep = SafePos(candidates[i].b);
                revealedPositions.Add(ep);

                // Share directly into SquadIntelModel of nearby friendly soldiers!
                if (player != null)
                {
                    for (int a = 0; a < helperQueryScratch.Count; a++)
                    {
                        CombatBrain ally = helperQueryScratch[a];
                        if (ally == null || !ally.Alive || ally.Team != playerTeam) continue;
                        SoldierTacticalState ast = GetState(ally);
                        ast?.SquadIntel.ReceiveSquadCallout(
                            target.GetInstanceID(),
                            ToSim(SafePos(ally)),
                            ToSim(ep),
                            Math.Max(1, take),
                            ast.Suppression != null ? ast.Suppression.Level : 0.1f,
                            ast.Traits.Discipline,
                            now,
                            ally.GetInstanceID() ^ i);
                    }
                }

                // Mark 2 nearest threats with 3D tactical pings
                if (i < 2)
                {
                    TacticalPingSystem.Instance?.PlacePingAtWorld(
                        ep + Vector3.up * 1.4f, TacticalPingKind.EnemyContact,
                        "ДОПРОС", durationSec: Math.Min(25f, res.RevealDurationSec), playSound: i == 0);
                }
            }

            UI.TacticalMinimapSystem.Instance?.AddInterrogationIntel(revealedPositions, res.RevealDurationSec);
            Audio.VoiceSoundManager.Instance?.TryPlaySoldierVoice(target, VoiceCategory.PowInterrogated, 0.40f);
            Audio.CombatImmersionSystem.Instance?.PushRadioSitrep($"[РАЗВЕДКА] Допрос {target.name}: раскрыто {take} позиций врага на {res.RevealDurationSec:0}с!");
            dir.Notice?.Invoke(take > 0
                ? $"ДОПРОС УСПЕШЕН: {target.name} выдал позиции {take} врагов на карте ATAK ({res.RevealDurationSec:0}с)!"
                : $"ДОПРОС: {target.name} подтвердил, что рядом врагов нет.");
        }

        /// <summary>
        /// Blind tactical shout ("Сдавайтесь!") when no enemy is directly in line of sight (e.g. behind a wall/door).
        /// Does NOT target or highlight enemies through walls — carries acoustically to listening hostiles within 14m ahead!
        /// </summary>
        public void TryBlindShoutSurrenderFromPlayer()
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
                return;

            CombatBrain player = dir.Possessed;
            Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
            Vector3 playerPos = SafePos(player);
            Vector3 fwd = cam != null ? cam.transform.forward : player.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();

            Audio.VoiceSoundManager.Instance?.TryPlayPlayerCommandVoice(player, VoiceCategory.PowDemandSurrenderSoft);

            int shaken = 0;
            int surrendered = 0;
            SoldierGrid.QueryRadius(playerPos.x, playerPos.z, 14.5f, helperQueryScratch);
            for (int i = 0; i < helperQueryScratch.Count; i++)
            {
                CombatBrain cand = helperQueryScratch[i];
                if (cand == null || !cand.Alive || cand.Team == player.Team || cand.Captive != CombatBrain.Captivity.None)
                    continue;
                Vector3 toC = SafePos(cand) - playerPos;
                toC.y = 0f;
                float dist = toC.magnitude;
                if (dist > 14.5f || dist < 0.5f) continue;
                if (Vector3.Angle(fwd, toC / dist) > 75f) continue;

                SoldierTacticalState cst = GetState(cand);
                if (cst == null) continue;
                cst.Morale.OnSurrenderDemand(0.70f); // Acoustic pressure through door/wall (weaker than direct gunpoint)
                cst.Suppression.AddCombatShock(0.14f);
                shaken++;

                bool broken = cst.Morale.Morale < 22f && (cand.Body == null || !cand.Body.Armed || (cand.Body.Rifle != null && cand.Body.Rifle.Empty));
                if (broken && !cst.Memory.WitnessedPowExecution && cst.Traits.Archetype != BotArchetype.Fanatic)
                {
                    float replyDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.75f, UnityEngine.Random.value);
                    CompleteSurrenderTransition(cand, cst, player, playerTriggered: true, voiceDelaySec: replyDelay);
                    surrendered++;
                }
            }

            if (surrendered > 0)
                dir.Notice?.Invoke($"Крик в сектор: {surrendered} противник(ов) сложили оружие!");
            else
                dir.Notice?.Invoke("Вы прокричали «Сдавайтесь!» в сторону укрытия" + (shaken > 0 ? " (слышно замешательство)" : ""));
        }

        private void HandlePlayerPrisonerInput()
        {
            if (!ModConfig.EnablePrisonerOverhaul.Value) return;
            if (GameMenu.Blocking || SandboxEditor.Typing) return;

            // Handle quick 1-6 selection while the compact Y POW command HUD is open!
            if (IsPowMenuOpen)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) { DummyWarMod.UI.ModUI.ConsumeEscapeThisFrame(); ClosePowMenu(); return; }
                if (Input.GetKeyDown(KeyCode.Alpha1)) { ExecutePowAction(ActivePowMenuTarget, PowAction.Follow); return; }
                if (Input.GetKeyDown(KeyCode.Alpha2)) { ExecutePowAction(ActivePowMenuTarget, PowAction.Kneel); return; }
                if (Input.GetKeyDown(KeyCode.Alpha3)) { ExecutePowAction(ActivePowMenuTarget, PowAction.Prone); return; }
                if (Input.GetKeyDown(KeyCode.Alpha4)) { ExecutePowAction(ActivePowMenuTarget, PowAction.Disarm); return; }
                if (Input.GetKeyDown(KeyCode.Alpha5)) { ExecutePowAction(ActivePowMenuTarget, PowAction.ToRear); return; }
                if (Input.GetKeyDown(KeyCode.Alpha6)) { ExecutePowAction(ActivePowMenuTarget, PowAction.Release); return; }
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

        public void TryDemandSurrenderFromPlayer(CombatBrain bestTarget, SurrenderDemandKind demandKind = SurrenderDemandKind.Standard)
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

            int previewNextCount = (Time.time - st.LastDirectDemandAt <= 8.5f) ? (st.DirectDemandCount + 1) : 1;
            bool primaryArmed = bestTarget.Body != null && bestTarget.Body.Armed && bestTarget.Body.Rifle != null && !bestTarget.Body.Rifle.Empty;
            bool primaryAiming = primaryArmed && bestTarget.Enemy == player;
            SurrenderDemandEffect dlg = PrisonerModel.EvaluateDemandDialogue(demandKind, primaryArmed, primaryAiming, in st.Traits, previewNextCount);

            // Warning shot consumes 1 live round, plays real gunshot & alerts nearby enemies within 54m!
            if (demandKind == SurrenderDemandKind.WarningShot && player.Body != null && player.Body.Rifle != null && !player.Body.Rifle.Empty)
            {
                CarriedRifle r = player.Body.Rifle;
                r.Rounds = Math.Max(0, r.Rounds - 1);
                Vector3 muzzle = r.transform.position + Vector3.up * 0.45f;
                try
                {
                    Acoustics ac = Acoustics.Instance;
                    AudioClip shotClip = r.Def != null ? WeaponSounds.ShotOf(r.Def, 0, false) : null;
                    if (ac != null && shotClip != null) ac.Foley(muzzle, shotClip, 1.15f, 80f);
                }
                catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.WarningShotAudio", ex); }

                // Alert nearby enemies via DummyWar's native gunshot hearing broadcast!
                try { CombatBrain.HearShot(playerPos, player.Body); }
                catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.WarningShotHear", ex); }
            }

            // Play 3-tier escalating player surrender shout (Soft -> Firm -> Harsh)!
            VoiceCategory demandVoice = VoiceDirectorModel.ResolveSurrenderDemandCategory(dlg.EscalationLevel);
            Audio.VoiceSoundManager.Instance?.TryPlayPlayerCommandVoice(player, demandVoice);

            int surrenderedGroupCount = 0;
            int hesitatingGroupCount = 0;
            bool primarySnapFired = false;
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

                // Track repeated escalating Y demands within 8.5s window
                if (Time.time - cst.LastDirectDemandAt <= 8.5f) cst.DirectDemandCount++;
                else cst.DirectDemandCount = 1;
                cst.LastDirectDemandAt = Time.time;

                if (demandKind == SurrenderDemandKind.PromiseMercy)
                {
                    cst.Memory.RecordEnemyMercy();
                }

                float demandWeight = isPrimary ? dlg.DemandWeight : (dlg.DemandWeight * 0.68f);
                cst.Morale.OnSurrenderDemand(demandWeight);
                cst.Suppression.AddCombatShock(isPrimary ? dlg.SuppressionShock : (dlg.SuppressionShock * 0.60f));

                // DropWeapon aggressive shout carries real snap-fire risk against bold armed enemies!
                if (isPrimary && dlg.SnapFireRisk01 > 0.01f && cst.SurrenderStage != SurrenderPhase.Hesitating
                    && UnityEngine.Random.value < dlg.SnapFireRisk01)
                {
                    primarySnapFired = true;
                    cst.LastSurrenderFeedback = SurrenderFeedbackKind.Refused;
                    cst.SurrenderFeedbackUntil = Time.time + 5.0f;
                    cand.Reveal(player);
                    Audio.VoiceSoundManager.Instance?.TryPlaySoldierVoice(cand, VoiceCategory.PerfidyAmbush, 0.35f);
                    continue;
                }

                // If target was ALREADY hesitating with lowered weapon, a follow-up Y shout breaks them cleanly!
                if (cst.SurrenderStage == SurrenderPhase.Hesitating)
                {
                    float replyDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.72f, UnityEngine.Random.value);
                    CompleteSurrenderTransition(cand, cst, player, playerTriggered: true, voiceDelaySec: replyDelay);
                    if (demandKind == SurrenderDemandKind.PromiseMercy && cst.Perfidy == PerfidyState.FakingSurrender && UnityEngine.Random.value < dlg.PerfidyChanceReduction01)
                    {
                        cst.Perfidy = PerfidyState.None;
                    }
                    cst.LastSurrenderFeedback = SurrenderFeedbackKind.RaisingHands;
                    cst.SurrenderFeedbackUntil = Time.time + 5.2f;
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
                    DirectDemandCount = cst.DirectDemandCount + (demandKind == SurrenderDemandKind.WarningShot ? 1 : 0),
                    AimedAtByEnemy = isPrimary || distToPlayer < 11f,
                    WitnessedPowExecution = cst.Memory.WitnessedPowExecution,
                    DistrustPenalty = cst.Memory.ComputeSurrenderDistrust(),
                    MercyTrustBonus = cst.Memory.ComputeMercyTrustBonus() + dlg.MercyTrustBonus,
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
                if (!decision.ShouldSurrender && dlg.ScoreBonus > 0f && decision.SurrenderScore + dlg.ScoreBonus >= 1.0f)
                {
                    decision.ShouldSurrender = true;
                    decision.SurrenderScore += dlg.ScoreBonus;
                }

                if (decision.ShouldSurrender)
                {
                    float replyDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.72f, UnityEngine.Random.value);
                    CompleteSurrenderTransition(cand, cst, player, playerTriggered: true, voiceDelaySec: replyDelay);
                    if (demandKind == SurrenderDemandKind.PromiseMercy && cst.Perfidy == PerfidyState.FakingSurrender && UnityEngine.Random.value < dlg.PerfidyChanceReduction01)
                    {
                        cst.Perfidy = PerfidyState.None;
                    }
                    cst.LastSurrenderFeedback = SurrenderFeedbackKind.RaisingHands;
                    cst.SurrenderFeedbackUntil = Time.time + 5.2f;
                    surrenderedGroupCount++;
                    if (primaryCaptured == null || isPrimary) primaryCaptured = cand;
                }
                else if (PrisonerModel.ShouldEnterSurrenderHesitation(in sIn, in decision))
                {
                    float replyDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.68f, UnityEngine.Random.value);
                    BeginSurrenderHesitation(cand, cst, player, voiceDelaySec: replyDelay);
                    cst.LastSurrenderFeedback = SurrenderFeedbackKind.Hesitating;
                    cst.SurrenderFeedbackUntil = Time.time + 5.2f;
                    hesitatingGroupCount++;
                }
                else
                {
                    cst.LastSurrenderFeedback = SurrenderFeedbackKind.Refused;
                    cst.SurrenderFeedbackUntil = Time.time + 4.5f;
                    if (isPrimary)
                    {
                        float refDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.62f, UnityEngine.Random.value);
                        Audio.VoiceSoundManager.Instance?.TryPlaySoldierVoice(cand, VoiceCategory.CommanderNoSurrender, refDelay);
                    }
                }
            }

            if (surrenderedGroupCount > 0 && primaryCaptured != null)
            {
                ActivePowMenuTarget = primaryCaptured;
                PowMenuExpiresAt = Time.unscaledTime + 7.5f;
                string extra = surrenderedGroupCount > 1 ? $" (+ ещё {surrenderedGroupCount - 1} рядом!)" : "";
                string hesNote = hesitatingGroupCount > 0 ? $" | Колеблются: {hesitatingGroupCount}" : "";
                dir.Notice?.Invoke($"{primaryCaptured.name} ПОДНИМАЕТ РУКИ И СДАЁТСЯ!{extra}{hesNote} (Y -> Обыскать / Допрос / Связать)");
            }
            else if (primarySnapFired)
            {
                dir.Notice?.Invoke($"{bestTarget.name} ОГРЫЗНУЛСЯ ОГНЁМ В ОТВЕТ на жёсткое требование!");
            }
            else if (hesitatingGroupCount > 0)
            {
                dir.Notice?.Invoke(hesitatingGroupCount == 1
                    ? $"{bestTarget.name} КОЛЕБЛЕТСЯ (опустил ствол)! Повторите Y или сделайте предупредительный выстрел!"
                    : $"{hesitatingGroupCount} бойцов КОЛЕБЛЮТСЯ! Дожмите повторным Y!");
            }
            else
            {
                string arch = BotPersonalityModel.ArchetypeNameRu(st.LastDecision.EffectiveArchetype);
                string distrustNote = st.Memory.WitnessedPowExecution ? ", недоверие из-за гибели пленного" : "";
                dir.Notice?.Invoke($"{bestTarget.name} [{arch}] ОТКАЗЫВАЕТСЯ сдаться (мораль {st.Morale.Morale:0}%{distrustNote})");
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
            bool aimedAtClose = confAlive && (pos - SafePos(conf)).sqrMagnitude <= 196f;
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
