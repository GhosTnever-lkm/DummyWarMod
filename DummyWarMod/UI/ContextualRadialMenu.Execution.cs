using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DummyWarMod.UI
{
    public sealed partial class ContextualRadialMenu
    {
        // =========================================================================
        //  TIMED CLOSE-RANGE PRISONER INTERACTIONS (Bind Hands 2.4s / Interrogate 1.6s)
        // =========================================================================
        private void BeginTimedPowAction(TimedPowActionKind kind, CombatBrain target, float durationSec)
        {
            if (target == null || !target.Alive || target.Captive == CombatBrain.Captivity.None) return;
            timedKind = kind;
            timedTarget = target;
            timedElapsed = 0f;
            timedDuration = Mathf.Max(0.4f, durationSec);
        }

        private void CancelTimedPowAction()
        {
            timedKind = TimedPowActionKind.None;
            timedTarget = null;
            timedElapsed = 0f;
            timedDuration = 0f;
        }

        private void TickTimedPowAction(CombatBrain player)
        {
            if (timedKind == TimedPowActionKind.None) return;
            if (timedTarget == null || !timedTarget.Alive || timedTarget.Captive == CombatBrain.Captivity.None)
            {
                CancelTimedPowAction();
                return;
            }
            float dist = Vector3.Distance(TacticalCombatManager.SafePos(player), TacticalCombatManager.SafePos(timedTarget));
            if (dist > 3.8f || Input.GetKeyDown(KeyCode.Escape))
            {
                BattleDirector.Instance?.Notice?.Invoke(Loc("Действие прервано (слишком далеко от пленного)", "Action cancelled (too far from prisoner)"));
                CancelTimedPowAction();
                return;
            }

            timedElapsed += Time.deltaTime;
            if (timedElapsed >= timedDuration)
            {
                CombatBrain doneTarget = timedTarget;
                TimedPowActionKind doneKind = timedKind;
                CancelTimedPowAction();
                if (doneKind == TimedPowActionKind.BindHands)
                    TacticalCombatManager.Instance?.ExecutePowAction(doneTarget, PowAction.BindHands);
                else if (doneKind == TimedPowActionKind.Interrogate)
                    TacticalCombatManager.Instance?.ExecutePowAction(doneTarget, PowAction.Interrogate);
            }
        }

        private Vector3 GetResolvedTargetWorldPos()
        {
            if (targetBrain != null && targetBrain.Alive)
                return TacticalCombatManager.SafePos(targetBrain);
            if (targetVehicle != null)
                return targetVehicle.Body != null ? targetVehicle.Body.position : targetVehicle.transform.position;
            return targetAimPoint;
        }

        // =========================================================================
        //  ACTION EXECUTION
        // =========================================================================
        private void ExecuteAction(RadialActionId action)
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Possessed == null || !dir.Possessed.Alive) return;
            CombatBrain player = dir.Possessed;
            TacticalCombatManager tac = TacticalCombatManager.Instance;

            switch (action)
            {
                // --- Prisoner (strongly typed PowAction enum!) ---
                case RadialActionId.PowFollow:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.Follow);
                    break;
                case RadialActionId.PowKneel:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.Kneel);
                    break;
                case RadialActionId.PowProne:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.Prone);
                    break;
                case RadialActionId.PowDisarm:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.Disarm);
                    break;
                case RadialActionId.PowToRear:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.ToRear);
                    break;
                case RadialActionId.PowRelease:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.Release);
                    break;
                case RadialActionId.PowInterrogate:
                    if (targetBrain != null)
                    {
                        float d = Vector3.Distance(TacticalCombatManager.SafePos(player), TacticalCombatManager.SafePos(targetBrain));
                        if (d <= 3.6f) BeginTimedPowAction(TimedPowActionKind.Interrogate, targetBrain, 1.6f);
                        else dir.Notice?.Invoke(Loc("Подойдите ближе (<3.5м) для допроса пленного!", "Move closer (<3.5m) to interrogate prisoner!"));
                    }
                    break;
                case RadialActionId.PowBindHands:
                    if (targetBrain != null)
                    {
                        float d = Vector3.Distance(TacticalCombatManager.SafePos(player), TacticalCombatManager.SafePos(targetBrain));
                        if (d <= 3.6f) BeginTimedPowAction(TimedPowActionKind.BindHands, targetBrain, 2.4f);
                        else dir.Notice?.Invoke(Loc("Подойдите ближе (<3.5м), чтобы связать руки!", "Move closer (<3.5m) to bind hands!"));
                    }
                    break;
                case RadialActionId.PowBandage:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.BandagePrisoner);
                    break;
                case RadialActionId.PowGroupAllKneel:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.GroupAllKneel);
                    break;
                case RadialActionId.PowGroupAllFollow:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.GroupAllFollow);
                    break;

                // --- Armed Enemy & Surrender Dialogue ---
                case RadialActionId.EnemyDemandSurrender:
                    if (tac != null && targetBrain != null) tac.TryDemandSurrenderFromPlayer(targetBrain, SurrenderDemandKind.Standard);
                    break;
                case RadialActionId.SurrenderDropWeapon:
                    if (tac != null && targetBrain != null) tac.TryDemandSurrenderFromPlayer(targetBrain, SurrenderDemandKind.DropWeapon);
                    break;
                case RadialActionId.SurrenderWarningShot:
                    if (tac != null && targetBrain != null) tac.TryDemandSurrenderFromPlayer(targetBrain, SurrenderDemandKind.WarningShot);
                    break;
                case RadialActionId.SurrenderPromiseMercy:
                    if (tac != null && targetBrain != null) tac.TryDemandSurrenderFromPlayer(targetBrain, SurrenderDemandKind.PromiseMercy);
                    break;
                case RadialActionId.EnvBlindShoutSurrender:
                    tac?.TryBlindShoutSurrenderFromPlayer();
                    break;
                case RadialActionId.EnemySuppressOrder:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.SuppressPoint, GetResolvedTargetWorldPos(), targetBrain, focusFire: false);
                    break;
                case RadialActionId.EnemyFlankOrder:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.FlankPoint, GetResolvedTargetWorldPos(), targetBrain, focusFire: false);
                    break;
                case RadialActionId.EnemyFocusFire:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.SuppressPoint, GetResolvedTargetWorldPos(), targetBrain, focusFire: true);
                    break;
                case RadialActionId.EnemyThrowFlash:
                    FlashbangSystem.TryThrowPlayerFlashbang();
                    break;
                case RadialActionId.EnemyMortarStrike:
                    TacticalSupportSystem.Instance?.RequestSupportAtWorldPos(RadioSupportKind.MortarStrike, GetResolvedTargetWorldPos());
                    break;
                case RadialActionId.EnemySmokeScreen:
                    TacticalSupportSystem.Instance?.RequestSupportAtWorldPos(RadioSupportKind.SmokeBarrage, GetResolvedTargetWorldPos());
                    break;
                case RadialActionId.EnemyReconScan:
                    TacticalSupportSystem.Instance?.RequestSupportAtWorldPos(RadioSupportKind.ReconScan, GetResolvedTargetWorldPos());
                    break;
                case RadialActionId.EnemyAirSupport:
                    if (AirSupportSystem.Instance != null && AirSupportSystem.Instance.SpawnGunship(player.Team, GetResolvedTargetWorldPos()))
                    {
                        TacticalPingSystem.Instance?.PlacePingAtWorld(
                            GetResolvedTargetWorldPos() + Vector3.up * 1.4f,
                            TacticalPingKind.EnemyContact, "CAS", 16f, false);
                        dir.Notice?.Invoke(Loc("Вертолёт CAS Ми-24П вызван в сектор цели!", "CAS gunship Mi-24P called to target sector!"));
                    }
                    else
                    {
                        dir.Notice?.Invoke(Loc("Авиаподдержка уже в воздухе или недоступна", "Air support already active or unavailable"));
                    }
                    break;
                case RadialActionId.EnemyLaunchFpv:
                    TacticalPingSystem.Instance?.PlacePingAtWorld(
                        GetResolvedTargetWorldPos() + Vector3.up * 1.4f,
                        activeContext == RadialContextKind.HostileVehicle ? TacticalPingKind.ArmorThreat : TacticalPingKind.EnemyContact,
                        "FPV ЦЕЛЬ", 20f, true);
                    FpvDroneSystem.Instance?.LaunchFpvDrone();
                    break;

                // --- Direct Unit Orders (single ally / fireteam) & Squad Orders ---
                case RadialActionId.AllyUnitFollow:
                    if (tac != null && targetBrain != null) tac.IssuePlayerUnitOrder(targetBrain, PlayerSquadOrderKind.FollowMe);
                    break;
                case RadialActionId.AllyUnitHold:
                    if (tac != null && targetBrain != null) tac.IssuePlayerUnitOrder(targetBrain, PlayerSquadOrderKind.HoldSector, targetAimPoint);
                    break;
                case RadialActionId.AllyUnitSuppress:
                    if (tac != null && targetBrain != null) tac.IssuePlayerUnitOrder(targetBrain, PlayerSquadOrderKind.SuppressPoint, targetAimPoint);
                    break;
                case RadialActionId.AllyFollow:
                case RadialActionId.EnvSquadFollow:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.FollowMe);
                    break;
                case RadialActionId.AllyHold:
                case RadialActionId.EnvSquadHold:
                case RadialActionId.VehSquadHold:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.HoldSector);
                    break;
                case RadialActionId.AllyTreat:
                {
                    PlayerInput inp = player.Input;
                    inp.MedicAt = Time.time;
                    player.Input = inp;
                    dir.Notice?.Invoke(Loc("Оказание помощи союзнику...", "Treating wounded ally..."));
                    break;
                }
                case RadialActionId.AllyDragBody:
                    if (PhysicalDragAndCrawlSystem.Instance != null)
                    {
                        ArenaTarget dragTgt = targetBrain != null ? targetBrain.Body : null;
                        PhysicalDragAndCrawlSystem.Instance.ToggleDrag(dragTgt);
                    }
                    break;
                case RadialActionId.AllySuppress:
                case RadialActionId.EnvSquadSuppress:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.SuppressPoint);
                    break;
                case RadialActionId.AllyFlank:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.FlankPoint);
                    break;
                case RadialActionId.AllyFreeRoam:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.FreeRoam);
                    break;

                // --- Door Context ---
                case RadialActionId.DoorOpenToggle:
                    ExecuteDoorOpenToggle(dir);
                    break;
                case RadialActionId.DoorBreachKick:
                case RadialActionId.EnvBreachDoor:
                    TacticalWeaponFeelSystem.Instance?.TryBreachDoorAhead();
                    break;
                case RadialActionId.DoorPeekCheck:
                    ExecuteDoorPeekCheck(dir, player);
                    break;
                case RadialActionId.DoorOrderBreach:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.HoldSector);
                    TacticalPingSystem.Instance?.PlacePingAtWorld(targetAimPoint + Vector3.up * 0.8f, TacticalPingKind.MoveRally, "ШТУРМ ДВЕРИ", 14f, true);
                    break;

                // --- Tactical Ping (IDEA-009) ---
                case RadialActionId.CommonPingTarget:
                    ExecuteContextPing();
                    break;

                // --- Vehicle ---
                case RadialActionId.VehEnterOrExit:
                {
                    PlayerInput inp = player.Input;
                    inp.UseAt = Time.time;
                    player.Input = inp;
                    break;
                }
                case RadialActionId.VehEnterDriver:
                {
                    PlayerInput inp = player.Input;
                    if (player.Body != null && player.Body.Vehicle != null)
                    {
                        inp.SeatTo = 0;
                        inp.SeatAt = Time.time;
                    }
                    else
                    {
                        inp.UseAt = Time.time;
                    }
                    player.Input = inp;
                    break;
                }
                case RadialActionId.VehUnstick:
                {
                    if (targetVehicle != null)
                    {
                        Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
                        Vector3 pushDir = cam != null ? cam.transform.forward : player.transform.forward;
                        pushDir.y = 0f;
                        if (pushDir.sqrMagnitude < 0.01f) pushDir = Vector3.forward;
                        targetVehicle.Unstick(pushDir.normalized);
                        dir.Notice?.Invoke(Loc("Техника вытолкнута!", "Vehicle unstuck!"));
                    }
                    break;
                }

                // --- Ground Weapon ---
                case RadialActionId.WpnPickup:
                    if (targetWeapon != null) WeaponDropPickupSystem.PickupWorldWeapon(player, targetWeapon);
                    break;
                case RadialActionId.WpnScavengeAmmo:
                    if (targetWeapon != null && WeaponDropPickupSystem.TryScavengeAmmo(player, targetWeapon, out int taken))
                    {
                        string cal = targetWeapon.Def != null ? targetWeapon.Def.Caliber : "";
                        dir.Notice?.Invoke(Loc($"Забрано боеприпасов ({cal}): +{taken} патр.", $"Scavenged ammo ({cal}): +{taken}"));
                    }
                    break;
                case RadialActionId.WpnDropHeld:
                case RadialActionId.EnvDropWeapon:
                    if (player.Body != null && player.Body.Armed && player.Body.Rifle != null)
                    {
                        CarriedRifle held = player.Body.Rifle;
                        Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
                        Vector3 fwd = cam != null ? cam.transform.forward : player.transform.forward;
                        string wName = held.Def != null ? held.Def.Name : Loc("Оружие", "Weapon");
                        if (WeaponDropPickupSystem.DropWeaponToWorld(player, held, fwd * 2.6f + Vector3.up * 0.9f, autoSwitchNext: true))
                            dir.Notice?.Invoke(Loc($"Выброшено: {wName}", $"Dropped: {wName}"));
                    }
                    break;
                case RadialActionId.WpnWorkbench:
                    ModUI.Instance?.OpenWorkbenchFromRadial();
                    break;

                // --- Self & Tactical Page 2 ---
                case RadialActionId.EnvSelfBandage:
                {
                    PlayerInput inp = player.Input;
                    inp.BandageAt = Time.time;
                    player.Input = inp;
                    dir.Notice?.Invoke(Loc("Самопомощь: перевязка...", "Self-aid: bandaging..."));
                    break;
                }
                case RadialActionId.EnvCallMedic:
                    player.CallMedic();
                    dir.Notice?.Invoke(Loc("Вызван медик!", "Medic called!"));
                    break;
                case RadialActionId.EnvCycleAmmo:
                    WeaponAmmoSystem.Instance?.CyclePlayerAmmoVariant();
                    break;
                case RadialActionId.EnvRadioFlare:
                    TacticalSupportSystem.Instance?.RequestSupportAtAim(RadioSupportKind.IlluminationFlare);
                    break;
                case RadialActionId.EnvCycleWeather:
                    DynamicWeatherAndAcousticsSystem.Instance?.CycleWeather();
                    break;
            }
        }

        private void ExecuteDoorOpenToggle(BattleDirector dir)
        {
            if (targetDoor == null) return;
            int id = targetDoor.GetInstanceID();
            bool wasOpen = openedDoorIds.Contains(id);
            float yaw = wasOpen ? -78f : 78f;
            targetDoor.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * targetDoor.transform.rotation;
            if (wasOpen) openedDoorIds.Remove(id);
            else openedDoorIds.Add(id);
            dir.Notice?.Invoke(wasOpen ? Loc("Дверь тихо закрыта", "Door closed quietly") : Loc("Дверь тихо приоткрыта", "Door opened quietly"));
        }

        private void ExecuteDoorPeekCheck(BattleDirector dir, CombatBrain player)
        {
            Vector3 probePos = targetDoor != null ? targetDoor.transform.position : targetAimPoint;
            int hostiles = 0;
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || !b.Alive || b.Team == player.Team || b.Captive != CombatBrain.Captivity.None) continue;
                if (Vector3.Distance(TacticalCombatManager.SafePos(b), probePos) <= 8.5f) hostiles++;
            }
            if (hostiles > 0)
            {
                dir.Notice?.Invoke(Loc($"Проверка двери: за дверью слышно движение ({hostiles} пр.)!", $"Door check: movement heard behind door ({hostiles} hostile)!"));
                TacticalPingSystem.Instance?.PlacePingAtWorld(probePos + Vector3.up * 1.1f, TacticalPingKind.EnemyContact, "ЗА ДВЕРЬЮ", 10f, true);
            }
            else
            {
                dir.Notice?.Invoke(Loc("Проверка двери: за дверью тихо.", "Door check: quiet behind door."));
            }
        }

        private void ExecuteContextPing()
        {
            var ping = TacticalPingSystem.Instance;
            if (ping == null) return;
            if (targetBrain != null && targetBrain.Alive)
            {
                Vector3 p = TacticalCombatManager.SafePos(targetBrain) + Vector3.up * 1.4f;
                TacticalPingKind k = targetBrain.Captive != CombatBrain.Captivity.None
                    ? TacticalPingKind.MoveRally
                    : (activeContext == RadialContextKind.ArmedEnemy ? TacticalPingKind.EnemyContact : TacticalPingKind.MedicNeeded);
                ping.PlacePingAtWorld(p, k, activeContext == RadialContextKind.Prisoner ? "ПЛЕННЫЙ" : null, 18f, true);
                return;
            }
            if (targetVehicle != null)
            {
                Vector3 vp = (targetVehicle.Body != null ? targetVehicle.Body.position : targetVehicle.transform.position) + Vector3.up * 2.0f;
                ping.PlacePingAtWorld(vp, TacticalPingKind.ArmorThreat, "ТЕХНИКА", 18f, true);
                return;
            }
            ping.PlacePingAtAim();
        }
    }
}
