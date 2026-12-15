using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Civilians;
using DummyWarMod.Diagnostics;
using DummyWarMod.Tactics;
using DummyWarMod.Tactics.TerminalBallistics;
using DummyWarMod.UI;
using DummyWarMod.Weapons;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DummyWarMod.Optimization
{
    public struct BattlefieldCleanupReport
    {
        public int LooseWeapons;
        public int GrenadesAndRockets;
        public int SmokeAndShards;
        public int Drones;
        public int DeadBodies;
        public int DeadCivilians;
        public bool CasingsCleared;
        public bool BloodCleared;

        public int TotalObjects => LooseWeapons + GrenadesAndRockets + SmokeAndShards + Drones + DeadBodies + DeadCivilians;
    }

    /// <summary>
    /// Cleans up battlefield clutter (loose weapons, grenades, levers, rockets, smoke,
    /// glass shards, casings, drones, blood pools/decals, and optionally corpses):
    /// - Automatically runs on SandboxEditor.BackToSetup ("Play again" / F2 reset) & ClearAll,
    ///   preserving instant zero-reload mission restarts without leftover guns or grenades!
    /// - Also exposed as 1-click buttons in the Pause menu (Esc), Arsenal (O), and Mod Menu (P).
    /// </summary>
    public static class BattlefieldCleanupSystem
    {
        private static readonly FieldInfo GlassLooseQueueField = AccessTools.Field(typeof(GlassShard), "loose");
        private static readonly FieldInfo AirDronePilotField = AccessTools.Field(typeof(AirDrone), "<Pilot>k__BackingField");
        private static readonly FieldInfo PauseStatsField = AccessTools.Field(typeof(GameMenu), "pauseStats");

        public static BattlefieldCleanupReport CleanupBattlefield(
            bool includeDeadBodies,
            bool includeBlood,
            bool removeAllDrones,
            bool showNotice = true)
        {
            var report = new BattlefieldCleanupReport();

            try
            {
                // 1. Collect every weapon currently owned by a living soldier so we NEVER delete live gear
                var liveRifles = new HashSet<CarriedRifle>();
                var brains = CombatBrain.All;
                for (int i = 0; i < brains.Count; i++)
                {
                    CombatBrain b = brains[i];
                    if (b == null || !b.Alive) continue;
                    if (b.Primary != null) liveRifles.Add(b.Primary);
                    if (b.Sidearm != null) liveRifles.Add(b.Sidearm);
                    if (b.Launcher != null) liveRifles.Add(b.Launcher);
                    if (b.Body != null && b.Body.Rifle != null) liveRifles.Add(b.Body.Rifle);
                }

                // 2. Remove all loose/dropped weapons on the ground (and weapons left by corpses)
                CarriedRifle[] allRifles = UnityEngine.Object.FindObjectsByType<CarriedRifle>(FindObjectsSortMode.None);
                for (int i = 0; i < allRifles.Length; i++)
                {
                    CarriedRifle r = allRifles[i];
                    if (r == null) continue;
                    if (liveRifles.Contains(r)) continue;
                    if (WeaponDropPickupSystem.IsSlungOnLivingOwner(r)) continue;
                    if ((r.Held || r.Stowed) && r.Owner != null && r.Owner.Brain != null && r.Owner.Brain.Alive)
                        continue;

                    UnityEngine.Object.Destroy(r.gameObject);
                    report.LooseWeapons++;
                }

                // Prune our drop-pickup registry immediately
                var dropped = WeaponDropPickupSystem.WorldDroppedWeapons;
                for (int i = dropped.Count - 1; i >= 0; i--)
                {
                    CarriedRifle r = dropped[i];
                    if (r == null || !liveRifles.Contains(r))
                    {
                        dropped.RemoveAt(i);
                    }
                }

                // 3. Remove thrown/loose grenades (HandGrenade & Grenade), grenade levers, and live rockets
                HandGrenade[] handGrenades = UnityEngine.Object.FindObjectsByType<HandGrenade>(FindObjectsSortMode.None);
                for (int i = 0; i < handGrenades.Length; i++)
                {
                    if (handGrenades[i] == null) continue;
                    UnityEngine.Object.Destroy(handGrenades[i].gameObject);
                    report.GrenadesAndRockets++;
                }

                Grenade[] grenades = UnityEngine.Object.FindObjectsByType<Grenade>(FindObjectsSortMode.None);
                for (int i = 0; i < grenades.Length; i++)
                {
                    if (grenades[i] == null) continue;
                    UnityEngine.Object.Destroy(grenades[i].gameObject);
                    report.GrenadesAndRockets++;
                }

                Rocket[] rockets = UnityEngine.Object.FindObjectsByType<Rocket>(FindObjectsSortMode.None);
                for (int i = 0; i < rockets.Length; i++)
                {
                    if (rockets[i] == null) continue;
                    UnityEngine.Object.Destroy(rockets[i].gameObject);
                    report.GrenadesAndRockets++;
                }

                // Root-level detached grenade spoons ("... lever") & stray SpawnFlash / FleshFragment
                Rigidbody[] rootBodies = UnityEngine.Object.FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
                for (int i = 0; i < rootBodies.Length; i++)
                {
                    Rigidbody rb = rootBodies[i];
                    if (rb == null || rb.transform.parent != null) continue;
                    string n = rb.gameObject.name;
                    if (!string.IsNullOrEmpty(n) && n.EndsWith(" lever", StringComparison.OrdinalIgnoreCase))
                    {
                        UnityEngine.Object.Destroy(rb.gameObject);
                        report.GrenadesAndRockets++;
                    }
                }

                // 4. Remove smoke screens, broken glass shards, flesh fragments & spawn flashes
                SmokeScreen[] smokes = UnityEngine.Object.FindObjectsByType<SmokeScreen>(FindObjectsSortMode.None);
                for (int i = 0; i < smokes.Length; i++)
                {
                    if (smokes[i] == null) continue;
                    UnityEngine.Object.Destroy(smokes[i].gameObject);
                    report.SmokeAndShards++;
                }

                GlassShard[] shards = UnityEngine.Object.FindObjectsByType<GlassShard>(FindObjectsSortMode.None);
                for (int i = 0; i < shards.Length; i++)
                {
                    if (shards[i] == null) continue;
                    UnityEngine.Object.Destroy(shards[i].gameObject);
                    report.SmokeAndShards++;
                }
                if (GlassLooseQueueField != null)
                {
                    try
                    {
                        if (GlassLooseQueueField.GetValue(null) is Queue<GlassShard> q) q.Clear();
                    }
                    catch (Exception ex) { ModDiagnostics.LogCaught("BattlefieldCleanup.GlassQueue", ex); }
                }

                FleshFragment[] frags = UnityEngine.Object.FindObjectsByType<FleshFragment>(FindObjectsSortMode.None);
                for (int i = 0; i < frags.Length; i++)
                {
                    if (frags[i] == null) continue;
                    UnityEngine.Object.Destroy(frags[i].gameObject);
                    report.SmokeAndShards++;
                }

                SpawnFlash[] flashes = UnityEngine.Object.FindObjectsByType<SpawnFlash>(FindObjectsSortMode.None);
                for (int i = 0; i < flashes.Length; i++)
                {
                    if (flashes[i] == null) continue;
                    UnityEngine.Object.Destroy(flashes[i].gameObject);
                    report.SmokeAndShards++;
                }

                // 5. Clear spent casings & dropped magazines
                if (CasingSystem.Instance != null)
                {
                    CasingSystem.Instance.Clear();
                    report.CasingsCleared = true;
                }

                // 6. Drones (AirDrone base covers FPV, Bomber, and Recon drones in one pass!)
                AirDrone[] airDrones = UnityEngine.Object.FindObjectsByType<AirDrone>(FindObjectsSortMode.None);
                for (int i = 0; i < airDrones.Length; i++)
                {
                    if (airDrones[i] == null) continue;
                    if (removeAllDrones || !HasLivingPilot(airDrones[i]))
                    {
                        UnityEngine.Object.Destroy(airDrones[i].gameObject);
                        report.Drones++;
                    }
                }

                // 7. Blood decals, droplets, shot effects, and ground BloodField pools
                if (includeBlood)
                {
                    if (ReconstructionDemo.Instance != null)
                    {
                        ReconstructionDemo.Instance.ClearBlood();
                        report.BloodCleared = true;
                    }
                    if (BloodField.Instance != null)
                    {
                        BloodField.Instance.Reset();
                        report.BloodCleared = true;
                    }
                    WallBloodDecalPool.ClearAllDecalsStatic();
                    LocalFlinchController.Instance?.ClearAll();
                    DynamicBloodAndDamageSystem.Instance?.ClearAll();
                    AnatomyStructuralSystem.Instance?.ClearAll();
                    DeepAnatomyVisualSystem.Instance?.ClearAll();
                    DeepPhysiologyRuntime.Instance?.ClearAll();
                    PhysicalDragAndCrawlSystem.Instance?.ClearAll();
                    TacticalSupportSystem.Instance?.ClearAll();
                }

                // 8. Dead bodies & dead civilians (optional)
                if (includeDeadBodies)
                {
                    BattleDirector dir = BattleDirector.Instance;
                    if (dir != null)
                    {
                        int deadBefore = CountDeadBrains();
                        dir.ClearDead();
                        report.DeadBodies += deadBefore;
                    }

                    // Also remove any orphaned dead ArenaTarget without a CombatBrain (dir.ClearDead handles CombatBrain corpses)
                    ArenaTarget[] targets = UnityEngine.Object.FindObjectsByType<ArenaTarget>(FindObjectsSortMode.None);
                    for (int i = 0; i < targets.Length; i++)
                    {
                        ArenaTarget at = targets[i];
                        if (at == null || at.Brain != null) continue;
                        if (at.Body == null || !at.Body.Dead) continue;
                        if (ReconstructionDemo.Instance != null) ReconstructionDemo.Instance.Unregister(at);
                        UnityEngine.Object.Destroy(at.gameObject);
                        report.DeadBodies++;
                    }

                    // Remove dead civilian ragdolls
                    var civs = CivilianManager.All;
                    for (int i = civs.Count - 1; i >= 0; i--)
                    {
                        CivilianAgent c = civs[i];
                        if (c == null || c.Alive) continue;
                        UnityEngine.Object.Destroy(c.gameObject);
                        report.DeadCivilians++;
                    }
                }

                if (showNotice && BattleDirector.Instance != null)
                {
                    string extra = includeBlood ? " + гильзы/кровь" : " + гильзы";
                    string deadPart = includeDeadBodies ? $", трупы: {report.DeadBodies + report.DeadCivilians}" : "";
                    BattleDirector.Instance.Notice?.Invoke(
                        $"Поле боя очищено: стволы {report.LooseWeapons}, гранаты/ракеты {report.GrenadesAndRockets}, дым/осколки {report.SmokeAndShards}{deadPart}{extra}");
                }

                Plugin.Log?.LogInfo(
                    $"[Cleanup] Battlefield cleaned: weapons={report.LooseWeapons}, grenades/rockets={report.GrenadesAndRockets}, smoke/shards={report.SmokeAndShards}, drones={report.Drones}, dead={report.DeadBodies + report.DeadCivilians}, blood={report.BloodCleared}, casings={report.CasingsCleared}");
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("BattlefieldCleanup.CleanupBattlefield", ex);
            }

            return report;
        }

        private static bool HasLivingPilot(AirDrone drone)
        {
            if (drone == null || AirDronePilotField == null) return false;
            try
            {
                CombatBrain pilot = AirDronePilotField.GetValue(drone) as CombatBrain;
                return pilot != null && pilot.Alive;
            }
            catch
            {
                return false;
            }
        }

        private static int CountDeadBrains()
        {
            int dead = 0;
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b != null && !b.Alive) dead++;
            }
            return dead;
        }

        // Automatically wipe loose weapons, grenades, levers, smoke, drones & ground blood pools
        // whenever the player hits "Play again" / F2 ("Back to setup") or "Clear" in Sandbox/Missions!
        [HarmonyPatch(typeof(SandboxEditor), "BackToSetup")]
        private static class Patch_SandboxEditor_BackToSetup
        {
            private static void Postfix()
            {
                CleanupBattlefield(includeDeadBodies: true, includeBlood: true, removeAllDrones: true, showNotice: false);
                BlastDismembermentPatches.ResetSceneState();
                TacticalCombatManager.Instance?.ResetAll();
                TacticalVehicleSystem.Instance?.ClearAll();
                TacticalMinefieldSystem.Instance?.ClearAll();
                SmokeConcealmentSystem.Instance?.ClearAll();
                TacticalEquipmentSystem.Instance?.ClearAll();
                SquadTacticsExtSystem.Instance?.ClearAll();
                Audio.CombatImmersionSystem.Instance?.ClearAll();
                AirSupportSystem.Instance?.ClearAll();
                FpvDroneSystem.Instance?.ClearAll();
                FireSpreadSystem.Instance?.ClearAll();
                AtgmSystem.Instance?.ClearAll();
                CombatStaminaSystem.Instance?.ClearAll();
                UI.TacticalMinimapSystem.Instance?.ClearAll();
                AirdropSupplySystem.Instance?.ClearAll();
                TacticalPingSystem.Instance?.ClearAll();
                NightVisionSystem.Instance?.ClearAll();
                UnderbarrelLauncherSystem.Instance?.ClearAll();
                BallisticShieldSystem.Instance?.ClearAll();
            }
        }

        [HarmonyPatch(typeof(SandboxEditor), "ClearAll")]
        private static class Patch_SandboxEditor_ClearAll
        {
            private static void Postfix()
            {
                CleanupBattlefield(includeDeadBodies: true, includeBlood: true, removeAllDrones: true, showNotice: false);
                BlastDismembermentPatches.ResetSceneState();
                TacticalCombatManager.Instance?.ResetAll();
                TacticalVehicleSystem.Instance?.ClearAll();
                TacticalMinefieldSystem.Instance?.ClearAll();
                SmokeConcealmentSystem.Instance?.ClearAll();
                TacticalEquipmentSystem.Instance?.ClearAll();
                SquadTacticsExtSystem.Instance?.ClearAll();
                Audio.CombatImmersionSystem.Instance?.ClearAll();
                AirSupportSystem.Instance?.ClearAll();
                FpvDroneSystem.Instance?.ClearAll();
                FireSpreadSystem.Instance?.ClearAll();
                AtgmSystem.Instance?.ClearAll();
                CombatStaminaSystem.Instance?.ClearAll();
                UI.TacticalMinimapSystem.Instance?.ClearAll();
                AirdropSupplySystem.Instance?.ClearAll();
                TacticalPingSystem.Instance?.ClearAll();
                NightVisionSystem.Instance?.ClearAll();
                UnderbarrelLauncherSystem.Instance?.ClearAll();
                BallisticShieldSystem.Instance?.ClearAll();
            }
        }

        // Add a convenient 1-click "Очистить поле боя" button right inside the native Pause menu (Esc)!
        [HarmonyPatch(typeof(GameMenu), "BuildPause")]
        private static class Patch_GameMenu_BuildPause
        {
            private static void Postfix(GameMenu __instance)
            {
                if (__instance == null || PauseStatsField == null) return;
                try
                {
                    Text stats = PauseStatsField.GetValue(__instance) as Text;
                    if (stats == null || stats.transform.parent == null) return;

                    RectTransform side = stats.transform.parent as RectTransform;
                    if (side == null) return;

                    // Give a clean extra bottom strip so Gunsmith & Cleanup buttons never overlap vanilla Pause buttons
                    if (side.sizeDelta.y < 756f)
                    {
                        side.sizeDelta = new Vector2(side.sizeDelta.x, 756f);
                    }

                    if (side.Find("ModCleanBattlefieldBtn") != null) return;

                    Button cleanBtn = TacticalTheme.CreateButton(
                        side,
                        "Очистить поле боя (мусор / стволы)",
                        TacticalButtonStyle.Secondary,
                        () => CleanupBattlefield(includeDeadBodies: true, includeBlood: true, removeAllDrones: false, showNotice: true),
                        14,
                        bold: true,
                        customTextColor: TacticalTheme.AccentBrass,
                        objName: "ModCleanBattlefieldBtn");
                    TacticalTheme.Place((RectTransform)cleanBtn.transform, new Vector2(0.5f, 0f), new Vector2(0f, 22f), new Vector2(390f, 44f));
                    UIKit.ApplyFont(cleanBtn.transform);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("BattlefieldCleanup.PauseButton", ex);
                }
            }
        }
    }
}
