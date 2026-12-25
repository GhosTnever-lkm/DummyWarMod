using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using UnityEngine;
using UnityEngine.AI;

namespace DummyWarMod.Tactics
{
    public sealed partial class TacticalCombatManager
    {
        private readonly Dictionary<int, int> blockedGrenadeStreakBySoldier = new Dictionary<int, int>(64);
        internal void ClearGrenadeBackoffCache() => blockedGrenadeStreakBySoldier.Clear();

        public bool CanThrowTacticalGrenade(CombatBrain thrower, Vector3 targetPos, int clusterCount, bool inCover, out float nextDelay)
        {
            nextDelay = 3f;
            if (thrower == null || !thrower.Alive || thrower.PlayerControlled) return true;
            if (!ModConfig.EnableTacticalCoordination.Value) return true;

            SoldierTacticalState st = GetState(thrower);
            int team = Mathf.Clamp(thrower.Team, 0, 1);
            float now = Time.time;

            // Prune stale sector entries (> 20s)
            for (int i = recentGrenadeZones.Count - 1; i >= 0; i--)
            {
                if (now - recentGrenadeZones[i].Time > 20f) recentGrenadeZones.RemoveAt(i);
            }

            float sectorAge = 999f;
            bool inFlightNear = false;
            for (int i = 0; i < recentGrenadeZones.Count; i++)
            {
                var gz = recentGrenadeZones[i];
                if (gz.Team != team) continue;
                float d = FlatDist(gz.Target, targetPos);
                if (d < 16f)
                {
                    float age = now - gz.Time;
                    if (age < sectorAge) sectorAge = age;
                }
                if (d < 10f && (now - gz.Time) < 4.5f)
                {
                    inFlightNear = true;
                }
            }

            // Friendly & civilian proximity check near blast zone
            float nearestFriendly = 999f;
            SoldierGrid.QueryRadius(targetPos.x, targetPos.z, 15f, queryScratch);
            for (int i = 0; i < queryScratch.Count; i++)
            {
                CombatBrain o = queryScratch[i];
                if (o == null || o == thrower || !o.Alive) continue;
                if (o.Team == thrower.Team)
                {
                    float d = FlatDist(SafePos(o), targetPos);
                    if (d < nearestFriendly) nearestFriendly = d;
                }
            }

            float nearestCiv = 999f;
            var civs = DummyWarMod.Civilians.CivilianManager.All;
            if (civs != null)
            {
                for (int i = 0; i < civs.Count; i++)
                {
                    var c = civs[i];
                    if (c == null || !c.Alive) continue;
                    float d = FlatDist(c.Position, targetPos);
                    if (d < nearestCiv) nearestCiv = d;
                }
            }

            Vector3 srcPos = SafePos(thrower);
            // Individual habit: RoomEntryGrenadePropensity biases CQB/cover grenade readiness
            float rawRng = UnityEngine.Random.value;
            float habitRng = inCover
                ? Mathf.Clamp01(rawRng - (st.Skills.RoomEntryGrenadePropensity - 0.45f) * 0.30f)
                : rawRng;
            int soldierKey = thrower.GetInstanceID();
            int blockedStreak = 0;
            blockedGrenadeStreakBySoldier.TryGetValue(soldierKey, out blockedStreak);
            var dec = GrenadeDisciplineModel.EvaluateThrow(new GrenadeThrowInput
            {
                MatchElapsedSec = MatchElapsedSeconds,
                SoldierInitialHoldSec = st.GrenadeInitialHoldSec,
                TimeSinceOwnThrowSec = now - st.LastSituationalGrenadeAt,
                TimeSinceTeamThrowSec = now - lastTeamGrenadeAt[team],
                TimeSinceSectorThrowSec = sectorAge,
                FriendlyGrenadeInFlightNearTarget = inFlightNear,
                TargetDist = FlatDist(srcPos, targetPos),
                EnemyCountAtTarget = clusterCount,
                TargetInCoverOrBuilding = inCover,
                NearestFriendlyToTargetDist = nearestFriendly,
                NearestCivilianToTargetDist = nearestCiv,
                Archetype = st.Traits.Archetype,
                Rng01 = habitRng,
                ConsecutiveBlockedChecks = blockedStreak
            });

            nextDelay = dec.NextCheckDelaySec;
            if (!dec.AllowThrow)
            {
                int nextStreak = blockedStreak < 6 ? blockedStreak + 1 : 6;
                if (blockedGrenadeStreakBySoldier.Count > 256) blockedGrenadeStreakBySoldier.Clear();
                blockedGrenadeStreakBySoldier[soldierKey] = nextStreak;
                if (float.IsNaN(nextDelay) || float.IsInfinity(nextDelay) || nextDelay <= 0f)
                    nextDelay = GrenadeDisciplineModel.ComputeBlockedBackoffDelay(3f, nextStreak);
                if (dec.Reason == "match_start_hold" || dec.Reason == "team_grenade_cooldown" || dec.Reason == "sector_grenade_cooldown")
                {
                    TacticalTelemetry.EarlyGrenadesBlocked++;
                }
                return false;
            }
            if (blockedStreak > 0)
                blockedGrenadeStreakBySoldier[soldierKey] = 0;
            return true;
        }

        public void RecordGrenadeThrown(CombatBrain thrower, Vector3 targetPos)
        {
            if (thrower == null || !thrower.Alive) return;
            int team = Mathf.Clamp(thrower.Team, 0, 1);
            float now = Time.time;
            lastTeamGrenadeAt[team] = now;
            recentGrenadeZones.Add(new GrenadeZoneRecord { Team = team, Target = targetPos, Time = now });
            SoldierTacticalState st = GetState(thrower);
            if (st != null) st.LastSituationalGrenadeAt = now;
            blockedGrenadeStreakBySoldier[thrower.GetInstanceID()] = 0;
            TacticalTelemetry.GrenadesApproved++;

            // Thrower shouts "Граната пошла!" ONLY when a real throw actually started.
            // Incoming "ГРАНАТА!" warnings are NEVER fired telepathically at throw-time —
            // they are driven by StepLiveGrenadeWarnings() once an observer actually SEES or hears the live grenade!
            VoiceSoundManager.Instance?.TryPlaySoldierVoice(thrower, VoiceCategory.GrenadeThrow);
        }

        public void RegisterLiveGrenade(HandGrenade grenade, ArenaTarget thrower)
        {
            if (grenade == null) return;
            CombatBrain throwerBrain = thrower != null ? thrower.Brain : null;
            int team = throwerBrain != null ? Mathf.Clamp(throwerBrain.Team, 0, 1) : -1;
            if (activeGrenadeAlerts.Count >= 16) activeGrenadeAlerts.RemoveAt(0);
            activeGrenadeAlerts.Add(new ActiveGrenadeAlert
            {
                Grenade = grenade,
                Rb = grenade.GetComponent<Rigidbody>(),
                Thrower = throwerBrain,
                ThrowerTeam = team,
                ThrownAt = Time.time,
                WarnedEnemyTeam = false,
                WarnedFriendlyTeam = false
            });
        }

        private void StepLiveGrenadeWarnings()
        {
            if (activeGrenadeAlerts.Count == 0) return;
            float now = Time.time;

            for (int i = activeGrenadeAlerts.Count - 1; i >= 0; i--)
            {
                ActiveGrenadeAlert alert = activeGrenadeAlerts[i];
                if (alert.Grenade == null || (now - alert.ThrownAt) > 7.5f || (alert.WarnedEnemyTeam && alert.WarnedFriendlyTeam))
                {
                    activeGrenadeAlerts.RemoveAt(i);
                    continue;
                }

                float age = now - alert.ThrownAt;
                if (age < VoicePerceptionModel.MinGrenadeReactionSec) continue;

                Vector3 gPos = alert.Grenade.transform.position;
                Vector3 gLosTarget = gPos + Vector3.up * 0.14f;
                float gSpeed = alert.Rb != null ? alert.Rb.velocity.magnitude : 0f;

                SoldierGrid.QueryRadius(gPos.x, gPos.z, 14f, grenadeAlertScratch);
                if (grenadeAlertScratch.Count == 0) continue;

                // Evaluate AI observers FIRST (prefer AI squadmate warning over player self-shout!)
                CombatBrain playerCandidate = null;
                for (int k = 0; k < grenadeAlertScratch.Count; k++)
                {
                    CombatBrain obs = grenadeAlertScratch[k];
                    if (obs == null || !obs.Alive || obs == alert.Thrower) continue;
                    if (obs.Captive != CombatBrain.Captivity.None) continue;

                    bool sameTeam = alert.ThrowerTeam >= 0 && obs.Team == alert.ThrowerTeam;
                    if (sameTeam && alert.WarnedFriendlyTeam) continue;
                    if (!sameTeam && alert.WarnedEnemyTeam) continue;

                    if (obs.PlayerControlled)
                    {
                        playerCandidate = obs;
                        continue;
                    }

                    if (TryEmitPerceivedGrenadeWarning(obs, in alert, gPos, gLosTarget, age, gSpeed, sameTeam))
                    {
                        if (sameTeam) alert.WarnedFriendlyTeam = true;
                        else alert.WarnedEnemyTeam = true;
                        activeGrenadeAlerts[i] = alert;
                        if (alert.WarnedEnemyTeam && alert.WarnedFriendlyTeam) break;
                    }
                }

                // Only evaluate player-controlled avatar if no AI teammate already warned AND player is looking directly at the live enemy grenade!
                if (playerCandidate != null && !alert.WarnedEnemyTeam && (alert.ThrowerTeam < 0 || playerCandidate.Team != alert.ThrowerTeam))
                {
                    if (TryEmitPerceivedGrenadeWarning(playerCandidate, in alert, gPos, gLosTarget, age, gSpeed, sameTeam: false))
                    {
                        alert.WarnedEnemyTeam = true;
                        activeGrenadeAlerts[i] = alert;
                    }
                }
            }
        }

        private bool TryEmitPerceivedGrenadeWarning(
            CombatBrain obs,
            in ActiveGrenadeAlert alert,
            Vector3 gPos,
            Vector3 gLosTarget,
            float age,
            float gSpeed,
            bool sameTeam)
        {
            bool conscious = IsSoldierConscious(obs, 0.30f);
            bool blinded = IsSoldierBlinded(obs);
            if (!conscious || blinded) return false;

            GetObserverEyeAndForward(obs, out Vector3 eye, out Vector3 fwd);
            Vector3 toGren = gLosTarget - eye;
            float dist = toGren.magnitude;
            if (dist > 14f || dist < 0.1f) return false;
            float angle = Vector3.Angle(fwd, toGren / dist);

            // Fast pre-reject before physics raycast
            var preInput = new GrenadePerceptionInput
            {
                ObserverAlive = obs.Alive,
                ObserverConscious = conscious,
                ObserverCaptive = obs.Captive != CombatBrain.Captivity.None,
                ObserverBlinded = blinded,
                ObserverIsPlayer = obs.PlayerControlled,
                IsSameTeamGrenade = sameTeam,
                IsOwnThrownGrenade = obs == alert.Thrower,
                GrenadeAgeSec = age,
                DistanceMeters = dist,
                GrenadeSpeedMps = gSpeed,
                ViewAngleDeg = angle,
                HasClearLineOfSight = true
            };
            if (!VoicePerceptionModel.CanPerceiveGrenadeWarning(in preInput))
                return false;

            bool los = HasClearThreatLineOfSight(eye, gLosTarget);
            preInput.HasClearLineOfSight = los;
            if (!VoicePerceptionModel.CanPerceiveGrenadeWarning(in preInput))
                return false;

            return VoiceSoundManager.Instance != null
                && VoiceSoundManager.Instance.TryPlaySoldierVoice(obs, VoiceCategory.GrenadeWarning);
        }

        public void TriggerCommanderRallyAura(CombatBrain commander, Vector3 pos)
        {
            if (commander == null || !commander.Alive) return;
            SoldierTacticalState cst = GetState(commander);
            if (cst == null || Time.time < cst.NextCommanderRallyAt) return;
            cst.NextCommanderRallyAt = Time.time + 14f;

            SoldierGrid.QueryRadius(pos.x, pos.z, 28f, queryScratch);
            int rallied = 0;
            for (int i = 0; i < queryScratch.Count; i++)
            {
                CombatBrain ally = queryScratch[i];
                if (ally == null || !ally.Alive || ally.Team != commander.Team || ally.Captive != CombatBrain.Captivity.None) continue;
                SoldierTacticalState ast = GetState(ally);
                if (ast == null) continue;
                ast.CommanderRallyUntil = Time.time + 15f;
                if (ast.Morale.Morale < 65f)
                {
                    ast.Morale.OnObjectiveCaptured();
                    rallied++;
                }
            }
            if (rallied > 0)
            {
                TacticalTelemetry.CommanderRallies++;
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(commander, VoiceCategory.CommanderNoSurrender);
            }
        }

        public void RecordKillzone(int victimTeam, Vector3 pos, float weight = 1.0f)
        {
            int t = Mathf.Clamp(victimTeam, 0, 1);
            var list = Killzones[t];
            if (list.Count >= 24) list.RemoveAt(0);
            list.Add(new KillzoneEntry { Position = ToSim(pos), Timestamp = Time.time, DangerWeight = weight });
        }

        public void NotifyTeamObjectiveCaptured(int team)
        {
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b != null && b.Alive && b.Team == team)
                {
                    SoldierTacticalState st = GetState(b);
                    st.Morale.OnObjectiveCaptured();
                    st.Memory.RecordObjectiveVictory();
                }
            }
        }

        private bool TryComputeWithdrawGoal(CombatBrain b, Vector3 pos, Vector3 threatPos, out Vector3 goal)
        {
            goal = pos;
            Vector3 away = pos - threatPos; away.y = 0f;
            if (away.sqrMagnitude < 0.01f)
            {
                Vector3 home = b.HasHome ? b.HomeBase : (BattleDirector.Instance != null ? BattleDirector.Instance.BasePoint(Mathf.Clamp(b.Team, 0, 1)) : pos - b.transform.forward * 12f);
                away = home - pos; away.y = 0f;
            }
            if (away.sqrMagnitude < 0.01f) away = -b.transform.forward;
            away.Normalize();

            // 1. Prefer unoccupied rear cover that moves away from threat and protects from threatPos
            CoverGrid.QueryRadius(pos.x, pos.z, 26f, coverScratch);
            CoverPoint bestCover = null;
            float bestScore = float.MaxValue;
            float curThreatDist = FlatDist(pos, threatPos);
            for (int i = 0; i < coverScratch.Count; i++)
            {
                CoverPoint c = coverScratch[i];
                if (c == null || (c.Occupant != null && c.Occupant != b)) continue;
                Vector3 dVec = c.Position - pos; dVec.y = 0f;
                float dist = dVec.magnitude;
                if (dist < 2.2f || dist > 26f) continue;
                float newThreatDist = FlatDist(c.Position, threatPos);
                if (newThreatDist < curThreatDist + 1.5f) continue; // Must actually withdraw rearward!
                float alignAway = Vector3.Dot(dVec / dist, away);
                float score = dist - alignAway * 7f - (c.Protects(threatPos) ? 10f : 0f);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestCover = c;
                }
            }
            if (bestCover != null)
            {
                goal = bestCover.Position;
                return true;
            }

            // 2. Fall back toward nearest alive armed ally who is farther from threat
            float bestAllyDist = float.MaxValue;
            Vector3 allyFallback = Vector3.zero;
            bool foundAlly = false;
            SoldierGrid.QueryRadius(pos.x, pos.z, 30f, helperQueryScratch);
            for (int i = 0; i < helperQueryScratch.Count; i++)
            {
                CombatBrain o = helperQueryScratch[i];
                if (o == null || o == b || !o.Alive || o.Team != b.Team || o.Captive != CombatBrain.Captivity.None) continue;
                if (o.Body == null || !o.Body.Armed) continue;
                Vector3 oPos = SafePos(o);
                if (FlatDist(oPos, threatPos) <= curThreatDist + 2.5f) continue;
                float d = FlatDist(pos, oPos);
                if (d > 3.5f && d < bestAllyDist)
                {
                    bestAllyDist = d;
                    allyFallback = oPos;
                    foundAlly = true;
                }
            }
            if (foundAlly && NavMesh.SamplePosition(allyFallback, out NavMeshHit allyHit, 4f, -1))
            {
                goal = allyHit.position;
                return true;
            }

            // 3. Controlled NavMesh fallback point blended toward friendly home base
            Vector3 homeBias = b.HasHome ? b.HomeBase : (BattleDirector.Instance != null ? BattleDirector.Instance.BasePoint(Mathf.Clamp(b.Team, 0, 1)) : pos + away * 12f);
            Vector3 toHome = homeBias - pos; toHome.y = 0f;
            Vector3 retreatDir = toHome.sqrMagnitude > 4f ? (away * 0.65f + toHome.normalized * 0.35f).normalized : away;
            Vector3 probe = pos + retreatDir * 11f;
            if (NavMesh.SamplePosition(probe, out NavMeshHit navHit, 5.5f, -1))
            {
                goal = navHit.position;
                return true;
            }
            return false;
        }

        private void UpdateAntiStuck(CombatBrain b, SoldierTacticalState st, Vector3 pos, float dt)
        {
            ArenaTarget body = b.Body;
            CombatOrders orders = body.Orders;
            bool tryingToMove = orders.Active && orders.Move && orders.Speed > 0.25f
                && body.Phase == ActiveRagdollPhase.Walking
                && body.Moving == ArenaTarget.MoveKind.None
                && b.Current != CombatBrain.Mode.Aid
                && b.Current != CombatBrain.Mode.Treat
                && b.Current != CombatBrain.Mode.Down;

            if (!tryingToMove)
            {
                st.StuckTimer = 0f;
                st.StuckEscalation = 0;
                st.LastProgressPos = pos;
                return;
            }

            Vector3 flatDelta = pos - st.LastProgressPos;
            flatDelta.y = 0f;
            float moved = flatDelta.magnitude;

            if (moved >= 0.65f)
            {
                if (st.CurrentlyStuck)
                {
                    // Do not reset LastProgressPos prematurely before confirming >= 1.1f exit from stuck point
                    if (moved >= 1.1f)
                    {
                        st.CurrentlyStuck = false;
                        TacticalTelemetry.RecoveredStuckCount++;
                        st.LastProgressPos = pos;
                        st.StuckTimer = 0f;
                        st.StuckEscalation = 0;
                    }
                    else
                    {
                        // Bot is actively moving away from the stuck spot: pause escalation timer
                        st.StuckTimer = 0f;
                    }
                    return;
                }
                st.LastProgressPos = pos;
                st.StuckTimer = 0f;
                st.StuckEscalation = 0;
                return;
            }

            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless) TraceSpot(b, st, pos, orders);
            st.StuckTimer += dt;
            if (st.StuckTimer > 0.6f && Time.time >= st.NextPassAt && Time.time >= st.DetourUntil) PassComrade(b, st, pos, orders);
            if (st.StuckTimer < 2.0f) return;

            // Stuck detected! Escalate recovery cleanly
            st.StuckTimer = 0.6f;

            if (!st.CurrentlyStuck && Time.time - st.LastStuckCountedAt > 6f)
            {
                st.CurrentlyStuck = true;
                st.LastStuckCountedAt = Time.time;
                if (DummyWarMod.TestLab.TestLabConfig.IsHeadless) LogStuckCause(b, st, pos, orders);
                TacticalTelemetry.RecordStuck(st.InstanceId, $"{b.name} stuck in {b.Current} at ({pos.x:0.0},{pos.y:0.0},{pos.z:0.0})");
            }

            Vector3 dir = orders.MoveTo - pos;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = body.Body.Chest.transform.forward;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 0.001f ? dir.normalized : Vector3.forward;

            // A slow crawl under fire covers little ground without being stuck: no jumps or detours for that.
            if (moved > orders.Speed * 0.5f) return;
            st.StuckEscalation++;
            // Remember what is in the way unless it is a comrade, so the next route leads around it.
            if (st.Nav != null && !BlockedByComrade(b, pos, dir)) st.Nav.Bumped(pos, dir);

            if (st.StuckEscalation == 1)
            {
                // Level 1: In tight CQB/doorways, try a gentle lateral side-step before jumping into a wall/frame
                Vector3 rightPerp = Vector3.Cross(Vector3.up, dir);
                if (rightPerp.sqrMagnitude < 0.001f) rightPerp = Vector3.right;
                rightPerp.Normalize();
                float pref = ((st.InstanceId & 1) == 0) ? 1f : -1f;
                Vector3 rayStart = pos + Vector3.up * 0.9f;
                Vector3 fwdProbe = pos + dir * 1.15f + Vector3.up * 0.9f;
                bool fwdBlocked = Physics.Linecast(rayStart, fwdProbe, -261, QueryTriggerInteraction.Ignore);
                bool didSideStep = false;
                if (fwdBlocked)
                {
                    for (int s = 0; s < 2; s++)
                    {
                        Vector3 sideDir = (s == 0 ? pref : -pref) * rightPerp;
                        Vector3 sideTarget = pos + sideDir * 1.35f;
                        if (!NavMesh.SamplePosition(sideTarget, out NavMeshHit sHit, 1.5f, -1)) continue;
                        if (!Physics.Linecast(rayStart, sHit.position + Vector3.up * 0.9f, -261, QueryTriggerInteraction.Ignore))
                        {
                            body.TryMove(sideDir, jumpIfNothing: false);
                            didSideStep = true;
                            break;
                        }
                    }
                }
                if (!didSideStep)
                {
                    body.TryMove(dir, jumpIfNothing: true);
                }
                ClearDestination(b);
            }
            else if (st.StuckEscalation == 2)
            {
                // Level 2: Probe short CQB detours (1.4-2.1m) FIRST, then wider 4.5-4.6m detours for open terrain
                Vector3 rightPerp = Vector3.Cross(Vector3.up, dir);
                if (rightPerp.sqrMagnitude < 0.001f) rightPerp = Vector3.right;
                rightPerp.Normalize();
                float pref = ((st.InstanceId & 1) == 0) ? 1f : -1f;

                Vector3 c1 = pos + rightPerp * (pref * 1.6f);
                Vector3 c2 = pos - rightPerp * (pref * 1.6f);
                Vector3 c3 = pos + (dir * 0.72f + rightPerp * (pref * 0.72f)) * 2.1f;
                Vector3 c4 = pos + (dir * 0.72f - rightPerp * (pref * 0.72f)) * 2.1f;

                Vector3 p1 = pos + rightPerp * (pref * 4.5f) - dir * 1.2f;
                Vector3 p2 = pos - rightPerp * (pref * 4.5f) - dir * 1.2f;
                Vector3 p3 = pos + (dir * 0.72f + rightPerp * (pref * 0.72f)) * 4.6f;
                Vector3 p4 = pos + (dir * 0.72f - rightPerp * (pref * 0.72f)) * 4.6f;

                Vector3 chosenDetour = Vector3.zero;
                bool foundClear = false;
                Vector3 rayStart = pos + Vector3.up * 0.9f;

                for (int c = 0; c < 8; c++)
                {
                    bool isShort = c < 4;
                    Vector3 cand = c == 0 ? c1 : c == 1 ? c2 : c == 2 ? c3 : c == 3 ? c4
                        : (c == 4 ? p1 : (c == 5 ? p2 : (c == 6 ? p3 : p4)));
                    float sampleRad = isShort ? 1.8f : 4.5f;
                    float minDistSq = isShort ? 0.64f : 1.44f;
                    if (!NavMesh.SamplePosition(cand, out NavMeshHit hit, sampleRad, -1)) continue;
                    Vector3 flatToHit = hit.position - pos; flatToHit.y = 0f;
                    if (flatToHit.sqrMagnitude < minDistSq) continue;

                    Vector3 rayEnd = hit.position + Vector3.up * 0.9f;
                    bool physClear = !Physics.Linecast(rayStart, rayEnd, -261, QueryTriggerInteraction.Ignore);
                    bool navClear = !NavMesh.Raycast(pos, hit.position, out NavMeshHit _, -1);
                    if (physClear && navClear)
                    {
                        chosenDetour = hit.position;
                        foundClear = true;
                        break;
                    }
                    if (!foundClear && chosenDetour == Vector3.zero && physClear)
                    {
                        chosenDetour = hit.position;
                    }
                }

                if (foundClear || chosenDetour != Vector3.zero)
                {
                    st.ActiveDetourTarget = chosenDetour;
                    st.DetourUntil = Time.time + 2.4f;
                }
                ReleaseCover(b);
                ClearDestination(b);
            }
            else
            {
                // Level 3: Snap toward nearest valid NavMesh position via gentle physical impulse + opposite detour
                Vector3 perp = Vector3.Cross(Vector3.up, dir);
                if (perp.sqrMagnitude < 0.001f) perp = Vector3.right;
                perp.Normalize();
                float side = ((st.InstanceId & 1) == 0) ? -1f : 1f;

                if (NavMesh.SamplePosition(pos, out NavMeshHit navHit, 6f, -1))
                {
                    Vector3 pull = navHit.position - pos;
                    float pullSqr = pull.sqrMagnitude;
                    Vector3 impulseDir = pullSqr > 0.16f && pullSqr < 30.25f
                        ? pull.normalized
                        : (perp * side - dir * 0.4f).normalized;
                    if (body.Body != null && body.Body.Pelvis != null && body.Body.Pelvis.Body != null)
                    {
                        body.Body.Pelvis.Body.AddForce((impulseDir * 3.5f + Vector3.up * 2.5f), ForceMode.VelocityChange);
                    }
                    Vector3 detourProbe = navHit.position + perp * (side * 4.2f) - dir * 1.2f;
                    if (NavMesh.SamplePosition(detourProbe, out NavMeshHit detHit, 4.5f, -1))
                        st.ActiveDetourTarget = detHit.position;
                    else
                        st.ActiveDetourTarget = navHit.position + perp * (side * 3.5f);
                    st.DetourUntil = Time.time + 2.8f;
                }
                ReleaseCover(b);
                st.StuckEscalation = 0;
                ClearDestination(b);
            }
        }

        private readonly System.Collections.Generic.List<CombatBrain> stuckScratch = new System.Collections.Generic.List<CombatBrain>(8);

        private void TraceSpot(CombatBrain b, SoldierTacticalState st, Vector3 pos, CombatOrders orders)
        {
            Vector3 dir = orders.MoveTo - pos;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.zero;
            Vector3 goal = TacticalReflectionCache.BrainDestRef != null ? TacticalReflectionCache.BrainDestRef(b) : pos;
            if (st.StuckTimer <= 0f)
            {
                st.DbgTurns = st.DbgGoals = st.DbgTicks = 0;
                st.DbgPath = 0f;
                st.DbgStart = Time.time;
            }
            else
            {
                if (Vector3.Dot(dir, st.DbgDir) < 0.2f) st.DbgTurns++;
                if (FlatDist(goal, st.DbgGoal) > 0.7f) st.DbgGoals++;
                st.DbgPath += FlatDist(pos, st.DbgPos);
                st.DbgTicks++;
            }
            st.DbgDir = dir; st.DbgGoal = goal; st.DbgPos = pos;
        }

        // Test lab only: what exactly keeps this man on the spot.
        private void LogStuckCause(CombatBrain b, SoldierTacticalState st, Vector3 pos, CombatOrders orders)
        {
            Vector3 to = orders.MoveTo - pos;
            to.y = 0f;
            float gap = to.magnitude;
            Vector3 dir = gap > 0.01f ? to / gap : Vector3.forward;
            string wall = "none";
            float feet = b.Body.Body.Feet[0].Body.position.y;
            for (int i = 0; i < 3 && wall == "none"; i++)
            {
                Vector3 from = new Vector3(pos.x, feet + 0.25f + 0.45f * i, pos.z);
                if (Physics.SphereCast(from, 0.18f, dir, out RaycastHit hit, 1.1f, -261, QueryTriggerInteraction.Ignore))
                    wall = $"{hit.collider.name}@{0.25f + 0.45f * i:0.0}m/ny{hit.normal.y:0.0}";
            }
            bool on = UnityEngine.AI.NavMesh.SamplePosition(new Vector3(pos.x, feet, pos.z), out UnityEngine.AI.NavMeshHit nav, 4f, -1);
            Vector3 off = nav.position - new Vector3(pos.x, nav.position.y, pos.z);
            float goal = TacticalReflectionCache.BrainDestRef != null ? FlatDist(TacticalReflectionCache.BrainDestRef(b), pos) : -1f;
            Vector3 v = b.Body.Body.Pelvis.Body.velocity;
            Debug.Log($"[StuckCause] mode={b.Current} speed={orders.Speed:0.00} real={new Vector2(v.x, v.z).magnitude:0.00} crouch={orders.Crouch:0.00} prone={orders.Prone} strafe={orders.Strafe}"
                + $" step={gap:0.0} goal={goal:0.0} wall={wall} mate={BlockedByComrade(b, pos, dir)} mesh={(on ? off.magnitude : -1f):0.00} sup={b.Suppression:0.00} sev={b.Severity:0.00}"
                + $" sees={b.EnemyVisible} intent={st.LastDecision.Intent} partial={(st.Nav != null && st.Nav.Partial)} role={st.Role} hit={Time.time < st.HitReactionUntil} turns={st.DbgTurns} goals={st.DbgGoals} ticks={st.DbgTicks} walked={st.DbgPath:0.0} secs={Time.time - st.DbgStart:0.0} detour={Time.time < st.DetourUntil} face={Vector3.Angle(new Vector3(b.Body.Body.Chest.transform.forward.x, 0f, b.Body.Body.Chest.transform.forward.z), dir):0} pos=({pos.x:0},{pos.y:0},{pos.z:0})");
        }

        /// <summary>A comrade stands in the way: step round him on the free side instead of pushing his back.</summary>
        private void PassComrade(CombatBrain b, SoldierTacticalState st, Vector3 pos, CombatOrders orders)
        {
            st.NextPassAt = Time.time + 0.5f;
            Vector3 dir = orders.MoveTo - pos;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.25f) return;
            dir.Normalize();
            Vector3 right = new Vector3(dir.z, 0f, -dir.x);
            SoldierGrid.QueryRadius(pos.x, pos.z, 1.7f, stuckScratch);
            float nearest = 9f, lateral = 0f;
            for (int i = 0; i < stuckScratch.Count; i++)
            {
                CombatBrain o = stuckScratch[i];
                if (o == null || o == b) continue;
                Vector3 d = SafePos(o) - pos;
                d.y = 0f;
                float ahead = Vector3.Dot(d, dir), side = Vector3.Dot(d, right);
                if (ahead < 0.15f || Mathf.Abs(side) > 0.8f || d.sqrMagnitude >= nearest) continue;
                nearest = d.sqrMagnitude;
                lateral = side;
            }
            if (nearest < 9f && NavMesh.SamplePosition(pos, out NavMeshHit foot, 2.2f, -1))
            {
                float first = Mathf.Abs(lateral) > 0.12f ? -Mathf.Sign(lateral) : ((st.InstanceId & 1) == 0 ? 1f : -1f);
                for (int s = 0; s < 4; s++)
                {
                    float side = (s & 1) == 0 ? first : -first;
                    Vector3 to = foot.position + right * side * (s < 2 ? 1.0f : 1.5f) + dir * (s < 2 ? 1.1f : 0.2f);
                    if (NavMesh.Raycast(foot.position, to, out NavMeshHit _, -1)) continue;
                    bool taken = false;
                    for (int i = 0; i < stuckScratch.Count && !taken; i++)
                    {
                        CombatBrain o = stuckScratch[i];
                        if (o != null && o != b) taken = FlatDist(SafePos(o), to) < 0.6f;
                    }
                    if (taken) continue;
                    st.ActiveDetourTarget = to;
                    st.DetourUntil = Time.time + 1.3f;
                    st.NextPassAt = Time.time + 2f;
                    ClearDestination(b);
                    break;
                }
            }
            stuckScratch.Clear();
        }

        private bool BlockedByComrade(CombatBrain b, Vector3 pos, Vector3 dir)
        {
            SoldierGrid.QueryRadius(pos.x, pos.z, 1.5f, stuckScratch);
            bool blocked = false;
            for (int i = 0; i < stuckScratch.Count && !blocked; i++)
            {
                CombatBrain o = stuckScratch[i];
                if (o == null || o == b) continue;
                Vector3 d = SafePos(o) - pos;
                d.y = 0f;
                blocked = Vector3.Dot(d, dir) > 0.2f;
            }
            stuckScratch.Clear();
            return blocked;
        }

        private void StepSquadCoordination()
        {
            if (!ModConfig.EnableTacticalCoordination.Value) return;
            var all = CombatBrain.All;
            if (all.Count < 2) return;

            teamList0.Clear();
            teamList1.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || !b.Alive || b.Captive != CombatBrain.Captivity.None || b.PlayerControlled) continue;
                if (b.Team == 0) teamList0.Add(b);
                else teamList1.Add(b);
            }

            if ((coordStepParity++ & 1) == 0)
            {
                CoordinateTeam(0, teamList0);
                CoordinateTeam(1, teamList1);
            }
            else
            {
                CoordinateTeam(1, teamList1);
                CoordinateTeam(0, teamList0);
            }

            RefreshActivePlayerSquadOrder();
        }

        // =========================================================================
        //  PLAYER SQUAD TACTICAL COMMANDS (IDEA-001: SquadCommandKey = U -> 1..5)
        // =========================================================================
        public void CloseSquadMenu()
        {
            SquadMenuExpiresAt = 0f;
        }

        private void HandlePlayerSquadCommandInput()
        {
            if (!ModConfig.EnablePlayerSquadCommands.Value)
            {
                if (SquadMenuExpiresAt > 0f) CloseSquadMenu();
                return;
            }
            if (UI.ModUI.IsAnyWindowOpen || SandboxEditor.Typing || Autopilot.AutopilotManager.IsActive)
                return;

            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive
                || dir.Possessed.Captive != CombatBrain.Captivity.None)
            {
                if (SquadMenuExpiresAt > 0f) CloseSquadMenu();
                return;
            }

            if (IsSquadMenuOpen)
            {
                if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(ModConfig.SquadCommandKey.Value))
                {
                    if (Input.GetKeyDown(KeyCode.Escape)) DummyWarMod.UI.ModUI.ConsumeEscapeThisFrame();
                    CloseSquadMenu();
                    return;
                }
                if (Input.GetKeyDown(KeyCode.Alpha1)) { IssuePlayerSquadOrder(PlayerSquadOrderKind.FollowMe); CloseSquadMenu(); return; }
                if (Input.GetKeyDown(KeyCode.Alpha2)) { IssuePlayerSquadOrder(PlayerSquadOrderKind.HoldSector); CloseSquadMenu(); return; }
                if (Input.GetKeyDown(KeyCode.Alpha3)) { IssuePlayerSquadOrder(PlayerSquadOrderKind.SuppressPoint); CloseSquadMenu(); return; }
                if (Input.GetKeyDown(KeyCode.Alpha4)) { IssuePlayerSquadOrder(PlayerSquadOrderKind.FlankPoint); CloseSquadMenu(); return; }
                if (Input.GetKeyDown(KeyCode.Alpha5)) { IssuePlayerSquadOrder(PlayerSquadOrderKind.FreeRoam); CloseSquadMenu(); return; }
                return;
            }

            if (Input.GetKeyDown(ModConfig.SquadCommandKey.Value))
            {
                ClosePowMenu();
                SquadMenuExpiresAt = Time.unscaledTime + 7.5f;
            }
        }

        public void IssuePlayerSquadOrder(
            PlayerSquadOrderKind kind,
            Vector3? explicitTargetPos = null,
            CombatBrain focusEnemy = null,
            bool focusFire = false)
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
                return;

            CombatBrain player = dir.Possessed;
            int team = Mathf.Clamp(player.Team, 0, 1);
            Vector3 playerPos = SafePos(player);
            float now = Time.time;

            // Cancel previous player orders for this team
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || b.Team != team) continue;
                if (states.TryGetValue(b.GetInstanceID(), out SoldierTacticalState bst))
                {
                    bst.ActivePlayerOrderKind = PlayerSquadOrderKind.FreeRoam;
                    bst.PlayerOrderExpiresAt = -100f;
                }
            }

            if (kind == PlayerSquadOrderKind.FreeRoam)
            {
                ActivePlayerSquadOrder = TacticalCoordinatorModel.CreatePlayerSquadOrder(
                    PlayerSquadOrderKind.FreeRoam, ToSim(playerPos), ToSim(playerPos), now);
                ActivePlayerOrderUnitCount = 0;
                dir.Notice?.Invoke("Отряд: Вольно (свободные действия)");
                return;
            }

            // Compute aimed world point (fallback 16m ahead of camera) unless caller supplied exact target coords
            Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
            Vector3 targetPos = explicitTargetPos.HasValue ? explicitTargetPos.Value : playerPos;
            if (!explicitTargetPos.HasValue && kind != PlayerSquadOrderKind.FollowMe && cam != null)
            {
                Vector3 camPos = cam.transform.position;
                Vector3 camFwd = cam.transform.forward;
                if (Physics.Raycast(camPos + camFwd * 0.4f, camFwd, out RaycastHit hit, 95f, -5, QueryTriggerInteraction.Ignore))
                {
                    targetPos = hit.point;
                }
                else
                {
                    Vector3 flatFwd = new Vector3(camFwd.x, 0f, camFwd.z);
                    if (flatFwd.sqrMagnitude > 0.01f) flatFwd.Normalize();
                    else flatFwd = Vector3.forward;
                    targetPos = playerPos + flatFwd * 18f;
                }
            }

            PlayerSquadOrder order = TacticalCoordinatorModel.CreatePlayerSquadOrder(
                kind, ToSim(playerPos), ToSim(targetPos), now);
            ActivePlayerSquadOrder = order;

            // Gather nearby same-team candidates (zero GC!)
            squadOrderCandidatesScratch.Clear();
            squadOrderBrainsScratch.Clear();
            SoldierGrid.QueryRadius(playerPos.x, playerPos.z, order.CaptureRadiusM + 2f, helperQueryScratch);
            for (int i = 0; i < helperQueryScratch.Count; i++)
            {
                CombatBrain o = helperQueryScratch[i];
                if (o == null || o == player || o.Team != team) continue;
                SoldierTacticalState ost = GetState(o);
                if (ost == null) continue;

                bool isBusyMedic = o.Dragging != null || o.Patient != null || o.Treating || o.Aiding
                    || o.Current == CombatBrain.Mode.Treat || o.Current == CombatBrain.Mode.Aid;
                bool isArmed = o.Body != null && o.Body.Armed && o.Body.Rifle != null && !o.Body.Rifle.Empty;
                int idx = squadOrderBrainsScratch.Count;
                squadOrderBrainsScratch.Add(o);
                squadOrderCandidatesScratch.Add(new SquadOrderCandidate
                {
                    UnitId = idx,
                    Position = ToSim(SafePos(o)),
                    Alive = o.Alive,
                    IsPlayerControlled = o.PlayerControlled,
                    IsCaptive = o.Captive != CombatBrain.Captivity.None,
                    IsBusyMedic = isBusyMedic,
                    IsPanicked = ost.LastMorale.State == MoraleState.Panicked,
                    Armed = isArmed
                });
            }

            int assigned = TacticalCoordinatorModel.SelectAlliesForPlayerOrder(
                in order, now, squadOrderCandidatesScratch, squadOrderResultsScratch);
            ActivePlayerOrderUnitCount = assigned;

            if (assigned <= 0)
            {
                ActivePlayerSquadOrder = default;
                dir.Notice?.Invoke("Нет доступных союзников рядом (<24 м) для выполнения приказа");
                return;
            }

            CombatBrain voiceSpeaker = null;
            for (int i = 0; i < assigned; i++)
            {
                SquadOrderAssignment a = squadOrderResultsScratch[i];
                if (a.UnitId < 0 || a.UnitId >= squadOrderBrainsScratch.Count) continue;
                CombatBrain ally = squadOrderBrainsScratch[a.UnitId];
                if (ally == null) continue;
                SoldierTacticalState ast = GetState(ally);
                if (ast == null) continue;

                Vector3 goal = ToUnity(a.AssignedGoal);
                if (kind != PlayerSquadOrderKind.SuppressPoint && NavMesh.SamplePosition(goal, out NavMeshHit navHit, 4.5f, -1))
                {
                    goal = navHit.position;
                }

                ast.ActivePlayerOrderKind = order.Kind;
                ast.PlayerOrderGoal = goal;
                ast.PlayerOrderAimPoint = targetPos;
                ast.PlayerOrderExpiresAt = order.ExpiresAtSec;
                ast.Role = a.AssignedRole;
                ClearDestination(ally);
                if (focusEnemy != null && focusEnemy.Alive && focusEnemy.Team != team)
                {
                    try { ally.Reveal(focusEnemy); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("SquadCoord.RevealFocusEnemy", ex); }
                    if (focusFire)
                    {
                        if (TacticalReflectionCache.BrainEnemyRef != null)
                            TacticalReflectionCache.BrainEnemyRef(ally) = focusEnemy;
                        if (TacticalReflectionCache.BrainEnemyLastSeenRef != null)
                            TacticalReflectionCache.BrainEnemyLastSeenRef(ally) = targetPos;
                    }
                }
                if (voiceSpeaker == null) voiceSpeaker = ally;
            }

            if (voiceSpeaker != null)
            {
                float ackDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.28f, UnityEngine.Random.value);
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(voiceSpeaker, VoiceCategory.SquadOrderAck, ackDelay);
            }

            if (kind != PlayerSquadOrderKind.FollowMe && kind != PlayerSquadOrderKind.FreeRoam)
            {
                TacticalPingKind pk = (focusFire || kind == PlayerSquadOrderKind.SuppressPoint)
                    ? TacticalPingKind.EnemyContact
                    : TacticalPingKind.MoveRally;
                string pingLabel = focusFire
                    ? "ФОКУС ОГНЯ"
                    : $"ОТРЯД: {TacticalCoordinatorModel.PlayerOrderNameRu(kind)}";
                TacticalPingSystem.Instance?.PlacePingAtWorld(
                    targetPos + Vector3.up * 0.8f, pk,
                    pingLabel,
                    durationSec: 16f, playSound: false);
            }

            if (focusFire)
            {
                string targetLabel = focusEnemy != null ? focusEnemy.name : "цели";
                dir.Notice?.Invoke($"Отряд ({assigned} бойцов): ФОКУС ОГНЯ по {targetLabel}!");
            }
            else
            {
                dir.Notice?.Invoke($"Отряд ({assigned} бойцов): {TacticalCoordinatorModel.PlayerOrderNameRu(kind)}");
            }
        }

        /// <summary>
        /// Issues a precision tactical order directly to ONE specific allied soldier (or their 2-man fireteam),
        /// without cancelling orders on the rest of the squad! Includes SquadOrderAck voice confirmation ("Принял!")
        /// and a 3D destination marker in the world.
        /// </summary>
        public void IssuePlayerUnitOrder(
            CombatBrain specificAlly,
            PlayerSquadOrderKind kind,
            Vector3? explicitAimPoint = null,
            bool includeFireteam = false)
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
                return;
            if (specificAlly == null || !specificAlly.Alive || specificAlly.Team != dir.Possessed.Team || specificAlly.PlayerControlled)
                return;

            CombatBrain player = dir.Possessed;
            Vector3 playerPos = SafePos(player);
            float now = Time.time;

            Vector3 targetPos = explicitAimPoint ?? playerPos;
            if (!explicitAimPoint.HasValue && kind != PlayerSquadOrderKind.FollowMe)
            {
                Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
                if (cam != null)
                {
                    Vector3 camPos = cam.transform.position;
                    Vector3 camFwd = cam.transform.forward;
                    if (Physics.Raycast(camPos + camFwd * 0.4f, camFwd, out RaycastHit hit, 95f, -5, QueryTriggerInteraction.Ignore))
                        targetPos = hit.point;
                    else
                        targetPos = playerPos + new Vector3(camFwd.x, 0f, camFwd.z).normalized * 16f;
                }
            }

            PlayerSquadOrder order = TacticalCoordinatorModel.CreatePlayerSquadOrder(
                kind, ToSim(playerPos), ToSim(targetPos), now);

            Vector3 goal = kind == PlayerSquadOrderKind.FollowMe ? playerPos : targetPos;
            if (kind != PlayerSquadOrderKind.SuppressPoint && NavMesh.SamplePosition(goal, out NavMeshHit navHit, 4.5f, -1))
            {
                goal = navHit.position;
            }

            int ordered = 0;
            void AssignSingle(CombatBrain u, Vector3 uGoal)
            {
                SoldierTacticalState ust = GetState(u);
                if (ust == null) return;
                ust.ActivePlayerOrderKind = kind;
                ust.PlayerOrderGoal = uGoal;
                ust.PlayerOrderAimPoint = targetPos;
                ust.PlayerOrderExpiresAt = order.ExpiresAtSec;
                ClearDestination(u);
                ordered++;
            }

            AssignSingle(specificAlly, goal);

            if (includeFireteam)
            {
                Vector3 aPos = SafePos(specificAlly);
                SoldierGrid.QueryRadius(aPos.x, aPos.z, 10f, helperQueryScratch);
                for (int i = 0; i < helperQueryScratch.Count && ordered < 2; i++)
                {
                    CombatBrain mate = helperQueryScratch[i];
                    if (mate == null || mate == specificAlly || mate == player || !mate.Alive || mate.Team != player.Team) continue;
                    if (mate.Captive != CombatBrain.Captivity.None || mate.Treating || mate.Dragging != null) continue;
                    Vector3 mGoal = goal + new Vector3(1.8f, 0f, 1.2f);
                    if (NavMesh.SamplePosition(mGoal, out NavMeshHit mh, 4f, -1)) mGoal = mh.position;
                    AssignSingle(mate, mGoal);
                }
            }

            float ackDelay = VoicePerceptionModel.ComputeResponseDelaySec(0.26f, UnityEngine.Random.value);
            VoiceSoundManager.Instance?.TryPlaySoldierVoice(specificAlly, VoiceCategory.SquadOrderAck, ackDelay);

            if (kind != PlayerSquadOrderKind.FollowMe && kind != PlayerSquadOrderKind.FreeRoam)
            {
                TacticalPingKind pk = kind == PlayerSquadOrderKind.SuppressPoint ? TacticalPingKind.EnemyContact : TacticalPingKind.MoveRally;
                TacticalPingSystem.Instance?.PlacePingAtWorld(
                    targetPos + Vector3.up * 0.85f, pk,
                    $"{specificAlly.name}: {TacticalCoordinatorModel.PlayerOrderNameRu(kind)}",
                    durationSec: 18f, playSound: true);
            }

            string unitLabel = ordered > 1 ? $"{specificAlly.name} (+звено)" : specificAlly.name;
            dir.Notice?.Invoke($"{unitLabel}: «Принял!» — {TacticalCoordinatorModel.PlayerOrderNameRu(kind)}");
        }

        private void RefreshActivePlayerSquadOrder()
        {
            if (!ActivePlayerSquadOrder.IsActive(Time.time))
            {
                ActivePlayerOrderUnitCount = 0;
                return;
            }

            BattleDirector dir = BattleDirector.Instance;
            CombatBrain player = (dir != null && dir.Mode == BattleDirector.ViewMode.Possessed) ? dir.Possessed : null;
            bool follow = ActivePlayerSquadOrder.Kind == PlayerSquadOrderKind.FollowMe && player != null && player.Alive;
            Vector3 playerPos = follow ? SafePos(player) : Vector3.zero;

            int activeCount = 0;
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || !b.Alive || b.PlayerControlled || b.Captive != CombatBrain.Captivity.None) continue;
                if (!states.TryGetValue(b.GetInstanceID(), out SoldierTacticalState st) || !st.HasActivePlayerOrder) continue;

                if (st.LastMorale.State == MoraleState.Panicked || b.Dragging != null || b.Treating || b.Aiding)
                {
                    st.ActivePlayerOrderKind = PlayerSquadOrderKind.FreeRoam;
                    st.PlayerOrderExpiresAt = -100f;
                    continue;
                }

                if (follow && st.ActivePlayerOrderKind == PlayerSquadOrderKind.FollowMe)
                {
                    float r = 2.6f + (activeCount % 3) * 0.85f;
                    float ang = activeCount * 2.399963f;
                    Vector3 desired = new Vector3(
                        playerPos.x + Mathf.Cos(ang) * r,
                        playerPos.y,
                        playerPos.z + Mathf.Sin(ang) * r);
                    if (NavMesh.SamplePosition(desired, out NavMeshHit hit, 3.5f, -1))
                    {
                        st.PlayerOrderGoal = hit.position;
                    }
                    else
                    {
                        st.PlayerOrderGoal = desired;
                    }
                }
                activeCount++;
            }

            ActivePlayerOrderUnitCount = activeCount;
            if (activeCount == 0)
            {
                ActivePlayerSquadOrder = default;
            }
        }

        private void CoordinateTeam(int team, List<CombatBrain> squad)
        {
            int count = squad.Count;
            if (count == 0) return;

            // Find known enemy center for this team
            Vector3 enemySum = Vector3.zero;
            int enemyRefs = 0;
            CombatBrain primarySpottedEnemy = null;

            for (int i = 0; i < count; i++)
            {
                CombatBrain b = squad[i];
                if (b.Enemy != null && b.Enemy.Alive && b.Enemy.Captive == CombatBrain.Captivity.None)
                {
                    enemySum += PerceivedEnemyPos(b);
                    enemyRefs++;
                    if (primarySpottedEnemy == null) primarySpottedEnemy = b.Enemy;
                }
            }

            Vector3 threatCenter = enemyRefs > 0 ? enemySum / enemyRefs : Vector3.zero;
            bool hasThreat = enemyRefs > 0;

            // Squad-level tactical planning, dynamic commander/medic role reassignment, bounding overwatch & order delay!
            if (count > teamInitialCount[team]) teamInitialCount[team] = count;
            float casualtyRatio = teamInitialCount[team] > 0
                ? Mathf.Clamp01(1f - (count / (float)teamInitialCount[team]))
                : 0f;
            Vector3 squadCenter = Vector3.zero;
            float avgSuppression = 0f;
            int aliveOverwatchAllies = 0;
            int coverCount = 0;
            squadBriefScratch.Clear();
            for (int i = 0; i < count; i++)
            {
                CombatBrain b = squad[i];
                SoldierTacticalState st = GetState(b);
                squadCenter += SafePos(b);
                avgSuppression += Mathf.Clamp01(b.Suppression);
                if (b.AtCover) coverCount++;
                if (b.Alive && b.Enemy != null && b.EnemyVisible && b.Attack) aliveOverwatchAllies++;
                squadBriefScratch.Add(new SquadMemberBrief
                {
                    MemberId = st.InstanceId,
                    IsNominalCommander = b.Duty == CombatBrain.Role.Commander,
                    IsNominalMedic = b.Duty == CombatBrain.Role.Medic,
                    IsHeavyOrSniper = b.Duty == CombatBrain.Role.Gunner || b.Duty == CombatBrain.Role.Sniper,
                    Discipline = st.Traits.Discipline,
                    Courage = st.Traits.Courage,
                    Empathy = st.Traits.Empathy,
                    PreferredPeekSide = st.Skills.PreferredPeekSide
                });
            }
            squadCenter /= count;
            avgSuppression /= count;
            bool squadInCover = coverCount * 2 >= count;
            float allySuppressingFire01 = Mathf.Clamp01(aliveOverwatchAllies / (float)Mathf.Max(1, count));
            bool squadCqb = hasThreat && FlatDist(squadCenter, threatCenter) < 24f;
            SquadPlanState prevPlanState = TeamPlans[team];
            SquadPlanKind prevPlan = prevPlanState.Plan;
            TacticalCoordinatorModel.SelectSquadPlan(
                ref TeamPlans[team], count, enemyRefs, TeamAverageMorale[team], casualtyRatio, squadCqb, Time.time, team * 7919 + 1337);
            bool planChanged = TeamPlans[team].Plan != prevPlan;
            if (planChanged && prevPlanState.Initialized)
            {
                float elapsedSincePlan = Time.time - prevPlanState.ChosenAtSec;
                bool isEmergencyPlan = casualtyRatio >= 0.55f || TeamAverageMorale[team] < 0.30f;
                float curPriority = isEmergencyPlan ? 0.30f : 0.55f;
                float propPriority = isEmergencyPlan ? 1.0f : Mathf.Clamp01(0.65f + casualtyRatio * 0.25f + (squadCqb ? 0.08f : 0f));
                float orderCooldown = SquadTacticsExtModel.ComputeOrderSwitchCooldownSec(squadCqb, squadInCover, avgSuppression);
                bool allowSwitch = elapsedSincePlan >= orderCooldown
                    ? SquadTacticsExtModel.CanAcceptTacticalOrderChange(
                        elapsedSincePlan, curPriority, propPriority, squadCqb, squadInCover, avgSuppression, isEmergencyPlan)
                    : TacticalCoordinatorModel.ShouldSwitchSquadOrder(
                        PlayerSquadOrderKind.HoldSector, PlayerSquadOrderKind.FlankPoint,
                        elapsedSincePlan, curPriority, propPriority, isEmergencyPlan, squadCqb);
                if (!allowSwitch)
                {
                    TeamPlans[team] = prevPlanState;
                    planChanged = false;
                }
            }
            TacticalCoordinatorModel.AssignDynamicSquadRoles(squadBriefScratch, ref TeamPlans[team], squadRoleScratch);

            // Locate acting commander position for realistic distance-scaled order propagation delay
            Vector3 commanderPos = squadCenter;
            int actCmdId = TeamPlans[team].ActingCommanderId;
            for (int i = 0; i < count; i++)
            {
                if (squad[i].GetInstanceID() == actCmdId)
                {
                    commanderPos = SafePos(squad[i]);
                    break;
                }
            }

            bool anyFlankerMoving = false;

            for (int i = 0; i < count; i++)
            {
                CombatBrain b = squad[i];
                SoldierTacticalState st = GetState(b);
                st.SquadSlot = i;

                FireteamRole targetRole = i < squadRoleScratch.Count
                    ? squadRoleScratch[i]
                    : TacticalCoordinatorModel.AssignRole(i, count, b.Duty == CombatBrain.Role.Medic, b.Duty == CombatBrain.Role.Gunner || b.Duty == CombatBrain.Role.Sniper);

                if (st.Role != targetRole || planChanged)
                {
                    float distCmd = FlatDist(SafePos(b), commanderPos);
                    float propDelay = TacticalCoordinatorModel.ComputeOrderPropagationDelaySec(distCmd, st.Traits.Discipline, st.InstanceId);
                    st.PendingRole = targetRole;
                    st.PendingRoleApplyAt = Time.time + propDelay;
                }
                if (!hasThreat)
                {
                    st.BoundingPhase = BoundingOverwatchPhase.FreeMove;
                }
                else
                {
                    float unitSup = Mathf.Clamp01(b.Suppression);
                    BoundingOverwatchPhaseInfo bw = TacticalCoordinatorModel.EvaluateSafeBoundingWindow(
                        st.Role, in TeamPlans[team], Time.time, allySuppressingFire01, unitSup, b.AtCover, squadCqb);
                    if (bw.RecommendedPhase == BoundingOverwatchPhase.MoveBound
                        && !SquadTacticsExtModel.ShouldStartBoundingDash(allySuppressingFire01, aliveOverwatchAllies, false, unitSup, squadCqb))
                    {
                        st.BoundingPhase = BoundingOverwatchPhase.HoldAndCover;
                    }
                    else
                    {
                        st.BoundingPhase = bw.RecommendedPhase;
                    }
                }

                // Realistic vocal Squad Intel sharing ("Контакт! Вижу противника / группу в том секторе!")
                // Replaces telepathic GPS Reveal(): requires actual forward FOV + LOS (never behind back!),
                // skips player avatar/blinded/captive bots, and only shouts when there are real nearby allies to warn!
                if (!b.PlayerControlled && b.Captive == CombatBrain.Captivity.None
                    && b.Enemy != null && b.Enemy.Alive && b.EnemyVisible && b.Enemy.Captive == CombatBrain.Captivity.None
                    && Time.time >= st.BlindedUntil)
                {
                    Vector3 spotterPos = SafePos(b);
                    Vector3 enemyPos = PerceivedEnemyPos(b);
                    bool conscious = IsSoldierConscious(b, 0.35f);

                    GetObserverEyeAndForward(b, out Vector3 spotEye, out Vector3 spotFwd);
                    Vector3 enemyChest = (b.Enemy.Body != null && b.Enemy.Body.Body != null && b.Enemy.Body.Body.Chest != null && b.Enemy.Body.Body.Chest.Body != null)
                        ? b.Enemy.Body.Body.Chest.Body.position
                        : (enemyPos + Vector3.up * 1.0f);
                    Vector3 toEnemy = enemyChest - spotEye;
                    float enemyDist = toEnemy.magnitude;
                    float viewAng = enemyDist > 0.1f ? Vector3.Angle(spotFwd, toEnemy / enemyDist) : 0f;
                    bool spotHasFovAndLos = VoicePerceptionModel.CanVisuallySpotTarget(
                        b.Alive, conscious, false, viewAng, enemyDist, 72f, 120f,
                        HasClearThreatLineOfSight(spotEye, enemyChest), closeProximityOverrideM: 0f);

                    if (spotHasFovAndLos)
                    {
                        int groupCount = 1;
                        SoldierGrid.QueryRadius(enemyPos.x, enemyPos.z, 11f, queryScratch);
                        for (int g = 0; g < queryScratch.Count; g++)
                        {
                            CombatBrain eo = queryScratch[g];
                            if (eo != null && eo != b.Enemy && eo.Alive && eo.Team != team && eo.Captive == CombatBrain.Captivity.None)
                                groupCount++;
                        }

                        if (st.SquadIntel.TryEmitSpotCallout(new SpotCalloutInput
                        {
                            SpotterId = st.InstanceId,
                            SpotterPos = ToSim(spotterPos),
                            EnemyActualPos = ToSim(enemyPos),
                            NearbyEnemiesAtTarget = groupCount,
                            NowSec = Time.time,
                            SpotterAlive = b.Alive,
                            SpotterConscious = conscious,
                            EnemyCurrentlyVisible = true,
                            ThroatDamaged = st.Anatomy.ThroatDamaged || st.NeckWound.Active,
                            MouthJawDamaged = st.Anatomy.MouthJawDamaged,
                            LungDamaged = st.Anatomy.LungDamaged,
                            WindKnockedOut = st.Anatomy.WindKnockedOutSec > 0f,
                            SpotterStress01 = Mathf.Clamp01(b.Suppression)
                        }, out float vocalRangeM))
                        {
                            int recipients = 0;
                            float rangeSq = vocalRangeM * vocalRangeM;
                            for (int m = 0; m < count; m++)
                            {
                                CombatBrain mate = squad[m];
                                if (mate == null || mate == b || !mate.Alive || mate.Captive != CombatBrain.Captivity.None) continue;

                                Vector3 matePos = SafePos(mate);
                                if ((matePos - spotterPos).sqrMagnitude > rangeSq) continue;

                                // Always count an alive player teammate within hearing range as a valid listener
                                if (mate.PlayerControlled)
                                {
                                    recipients++;
                                    continue;
                                }

                                if (mate.Enemy != null && mate.EnemyVisible) continue; // Already fighting own visible target!

                                SoldierTacticalState mst = GetState(mate);
                                if (mst.LastPose.WinningState >= ExclusivePoseState.DefensiveHandShield) continue;

                                mst.SquadIntel.ReceiveSquadCallout(
                                    st.InstanceId,
                                    ToSim(matePos),
                                    ToSim(enemyPos),
                                    groupCount,
                                    Mathf.Clamp01(mate.Suppression),
                                    (mst.Traits.Courage + mst.Traits.Discipline) * 0.5f,
                                    Time.time,
                                    UnityEngine.Random.Range(1, int.MaxValue));
                                mst.LastSquadReport = mst.SquadIntel.CurrentReport;

                                Vector3 fuzzyWorld = ToUnity(mst.LastSquadReport.EstimatedPos);
                                if (TacticalReflectionCache.BrainHeardAtRef != null) TacticalReflectionCache.BrainHeardAtRef(mate) = fuzzyWorld;
                                if (TacticalReflectionCache.BrainHeardTimeRef != null) TacticalReflectionCache.BrainHeardTimeRef(mate) = Time.time;
                                recipients++;
                            }
                            if (recipients > 0)
                            {
                                VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.SquadContactCallout);
                                TacticalTelemetry.SquadIntelCalloutsShared++;
                            }
                        }
                    }
                }

                // Assign orthogonal flanking waypoints for flankers during active firefights / advances (supports CQB rooms >= 9m!)
                if (hasThreat && (st.Role == FireteamRole.FlankLeft || st.Role == FireteamRole.FlankRight)
                    && b.Attack && st.LastMorale.State < MoraleState.Breaking)
                {
                    Vector3 unitPos = SafePos(b);
                    float distSqToThreat = (unitPos - threatCenter).sqrMagnitude;
                    if (!float.IsNaN(distSqToThreat) && !float.IsInfinity(distSqToThreat) && distSqToThreat > 81f && distSqToThreat < 12100f)
                    {
                        float distToThreat = Mathf.Sqrt(distSqToThreat);
                        bool isCqb = distToThreat < 24f;
                        float flankOffset = isCqb ? 10f : 22f;
                        float arriveSq = isCqb ? 9f : 49f;

                        if (!st.HasFlankWaypoint || Time.time - st.FlankWaypointSetAt > (isCqb ? 5.0f : 8.0f)
                            || (st.FlankWaypoint - unitPos).sqrMagnitude < arriveSq)
                        {
                            Vector3 probe;
                            if (distToThreat >= 10.2f)
                            {
                                SimVec3 raw = TacticalCoordinatorModel.ComputeFlankWaypoint(ToSim(unitPos), ToSim(threatCenter), st.Role, flankOffset);
                                probe = ToUnity(raw);
                            }
                            else
                            {
                                // Close CQB flank (9..10.2m): compute orthogonal room/corridor swing directly
                                Vector3 toT = threatCenter - unitPos; toT.y = 0f;
                                Vector3 fwd = toT.sqrMagnitude > 0.01f ? toT.normalized : b.transform.forward;
                                Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
                                float side = st.Role == FireteamRole.FlankLeft ? -1f : 1f;
                                probe = unitPos + fwd * (distToThreat * 0.55f) + right * (Mathf.Min(flankOffset, distToThreat * 0.55f) * side);
                            }

                            if (NavMesh.SamplePosition(probe, out NavMeshHit hit, isCqb ? 5.5f : 8f, -1))
                            {
                                // Avoid placing flank waypoint inside a recent killzone
                                if (TacticalCoordinatorModel.KillzonePenalty(ToSim(hit.position), Killzones[team], Time.time) < 12f)
                                {
                                    st.FlankWaypoint = hit.position;
                                    st.HasFlankWaypoint = true;
                                    st.FlankWaypointSetAt = Time.time;
                                }
                            }
                        }
                        if (st.HasFlankWaypoint && (st.FlankWaypoint - unitPos).sqrMagnitude > arriveSq)
                        {
                            anyFlankerMoving = true;
                        }
                    }
                    else
                    {
                        st.HasFlankWaypoint = false;
                    }
                }
                else
                {
                    st.HasFlankWaypoint = false;
                }
            }

            // Bounding overwatch: when flankers are moving, Base-of-Fire units lay down covering fire!
            if (anyFlankerMoving && TacticalReflectionCache.BrainCallCoveringFire != null)
            {
                for (int i = 0; i < count; i++)
                {
                    CombatBrain b = squad[i];
                    SoldierTacticalState st = GetState(b);
                    if (st.Role == FireteamRole.BaseOfFire && b.Enemy != null)
                    {
                        try { TacticalReflectionCache.BrainCallCoveringFire(b, 6f); }
                        catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.CallCoverFire", ex); }
                        break;
                    }
                }
            }
        }
    }
}
