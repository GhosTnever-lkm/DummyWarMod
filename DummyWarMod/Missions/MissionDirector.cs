using System;
using System.Collections;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Civilians;
using DummyWarMod.Diagnostics;
using DummyWarMod.Maps;
using DummyWarMod.Optimization;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.Weapons;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Missions
{
    /// <summary>
    /// Live runtime controller for all 14 Tactical Missions across the 6 optimized maps:
    /// - Launches the mission map with recommended LightingMode and custom asymmetric forces
    /// - Spawns hostages, HVT commanders, demolition ammo dumps (interactive [E] + 5s C4 + Detonate),
    ///   pre-wounded CASEVAC VIPs, reinforcement waves, and lightweight 3D objective beacons
    /// - Drives pure MissionModel at 4 Hz and exposes HUD / Victory-Defeat state for ModUI
    /// </summary>
    public sealed class MissionDirector : MonoBehaviour
    {
        public static MissionDirector Instance { get; private set; }

        public static string PendingMissionId { get; private set; }
        private static MissionDefinition customPendingDef;
        public MissionDefinition ActiveDef { get; private set; }
        public MissionRuntimeState State { get; private set; }
        public SecondaryObjectiveState SecondaryState { get; private set; }
        public bool IsMissionActive => ActiveDef != null && State.Status != MissionStatus.NotStarted;
        public bool IsAwaitingStart => placement.IsAwaitingStart;
        public bool IsResultCardVisible => IsMissionActive && !IsAwaitingStart && (State.Status == MissionStatus.Victory || State.Status == MissionStatus.Defeat) && !resultDismissed;
        public string InteractPromptText { get; private set; }

        private sealed class DemoTargetSlot
        {
            public Vector3 WorldPos;
            public GameObject CrateVisual;
            public GameObject BeaconVisual;
            public bool Planted;
            public float FuseRemaining;
            public bool Destroyed;
        }

        private readonly List<CivilianAgent> missionHostages = new List<CivilianAgent>(8);
        private readonly List<CombatBrain> missionWoundedVips = new List<CombatBrain>(4);
        private readonly List<DemoTargetSlot> demoTargets = new List<DemoTargetSlot>(4);
        private readonly List<GameObject> spawnedVisuals = new List<GameObject>(16);

        private CombatBrain hvtBrain;
        private GameObject primaryBeaconObj;
        private Renderer primaryBeaconRend;
        private GameObject extractBeaconObj;
        private GameObject hvtBeaconObj;
        private readonly Renderer[] domZoneRends = new Renderer[3];
        private readonly Vector3[] domZonePos = new Vector3[3];
        private readonly int[] domAScratch = new int[3];
        private readonly int[] domBScratch = new int[3];

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinite(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        private Vector3 primaryZoneWorld;
        private Vector3 extractZoneWorld;
        private readonly MissionPlacement placement = new MissionPlacement();
        private bool resultDismissed;
        private float nextTickAt;
        private float nextDomReinforceAt;
        private float nextGarrisonAt;
        private float waveQuietSec;
        private readonly List<GarrisonSoldier> garrison = new List<GarrisonSoldier>();
        private readonly List<CombatBrain> garrisonMen = new List<CombatBrain>();
        private Material matBeaconAmber;
        private Material matBeaconGreen;
        private Material matBeaconRed;
        private Material matBeaconBlue;
        private Material matDemoCrate;

        public static void LaunchEmptySandbox(MissionMapKind mapKind, int lighting = -1)
        {
            int useLight = lighting >= 0 ? Mathf.Clamp(lighting, 0, 2) : (ModConfig.LightingMode != null ? ModConfig.LightingMode.Value : 0);
            MissionDefinition def = MissionCatalog.CreateEmptySandbox(mapKind, useLight);
            customPendingDef = def;
            PendingMissionId = def.Id;
            BattleSetup.Mode = GameMode.Sandbox;

            if (ModConfig.LightingMode != null)
            {
                ModConfig.LightingMode.Value = useLight;
                ModConfig.NotifyOptimizationChanged();
            }

            PendingArenaKind arena = TestRoomBuilder.ToArenaKind(def.MapKind);
            TestRoomBuilder.LaunchArena(arena, suppressDefaultSquads: true);
        }

        public static void LaunchMission(string missionId)
        {
            customPendingDef = null;
            MissionDefinition def = MissionCatalog.FindById(missionId);
            if (def == null)
            {
                Plugin.Log?.LogWarning($"[Mission] Unknown missionId '{missionId}'");
                return;
            }

            LaunchDefinition(def);
        }

        /// <summary>Loads the map of a campaign battle; its soldiers come from <see cref="SquadCampaignSystem"/>.</summary>
        public static void LaunchCampaignMission(MissionDefinition def)
        {
            customPendingDef = def;
            LaunchDefinition(def);
        }

        private static void LaunchDefinition(MissionDefinition def)
        {
            PendingMissionId = def.Id;
            BattleSetup.Mode = GameMode.Sandbox;

            if (ModConfig.LightingMode != null)
            {
                ModConfig.LightingMode.Value = Mathf.Clamp(def.RecommendedLighting, 0, 2);
                ModConfig.NotifyOptimizationChanged();
            }

            PendingArenaKind arena = TestRoomBuilder.ToArenaKind(def.MapKind);
            TestRoomBuilder.LaunchArena(arena, suppressDefaultSquads: true);
        }

        public static void StopActiveMission()
        {
            customPendingDef = null;
            PendingMissionId = null;
            if (Instance != null) Instance.ResetMissionState();
        }

        public void DismissResultCard()
        {
            resultDismissed = true;
        }

        public void ReplayCurrentMission()
        {
            if (ActiveDef == null) return;
            if (TestRoomBuilder.IsTestRoomActive && TestRoomBuilder.ActiveArenaKind == TestRoomBuilder.ToArenaKind(ActiveDef.MapKind))
            {
                ResetCurrentMissionToSetup();
            }
            else
            {
                LaunchMission(ActiveDef.Id);
            }
        }

        public void LaunchNextMission()
        {
            if (ActiveDef != null)
            {
                MissionDefinition next = MissionCatalog.GetNext(ActiveDef.Id);
                if (next != null) LaunchMission(next.Id);
            }
        }

        public IEnumerator StartMissionForTestLab(string missionId)
        {
            MissionDefinition def = MissionCatalog.FindById(missionId);
            if (def == null) yield break;
            PendingMissionId = null;
            yield return SetupMissionRoutine(def, startImmediately: true);
        }

        public IEnumerator StartCampaignMissionForTestLab(MissionDefinition def, bool startImmediately = true)
        {
            PendingMissionId = null;
            yield return SetupMissionRoutine(def, startImmediately);
        }

        public void WinCampaignBattleForTestLab() => EndCampaignBattle(MissionStatus.Victory, "ЗАДАНИЕ ВЫПОЛНЕНО", "Проверка: победа.");

        private bool CampaignBattleRunning => ActiveDef != null && ActiveDef.IsCampaign && placement.InCombat && State.Status == MissionStatus.Active;

        /// <summary>The player gives up a campaign battle: it is lost, the living come home.</summary>
        public void RetreatFromCampaign() => EndCampaignBattle(MissionStatus.Defeat, "ОТРЯД ОТСТУПИЛ", "Отряд отступил.");

        private void EndCampaignBattle(MissionStatus status, string bannerRu, string reasonRu)
        {
            if (!CampaignBattleRunning) return;
            MissionRuntimeState s = State;
            s.Status = status;
            s.StatusBannerRu = bannerRu;
            s.ResultReasonRu = reasonRu;
            State = s;
            resultDismissed = false;
            SquadCampaignSystem.Instance?.FinishBattle(status == MissionStatus.Victory, SecondaryState.Completed);
        }

        public void BeginMissionCombat(bool possessLead)
        {
            if (!IsMissionActive || !placement.TryStartCombat()) return;
            nextTickAt = Time.time + 0.25f;
            nextDomReinforceAt = Time.time + 22f;

            // Unpause SandboxEditor & restore normal simulation speed!
            SetSandboxHold(false);
            Time.timeScale = 1f;

            // Issue tactical non-lethal flashbangs ("Zarya-2") for CQB/hostage/assault missions
            int fbIssue = (ActiveDef.MapKind == MissionMapKind.CqbRoom
                || ActiveDef.MapKind == MissionMapKind.AssaultHouse
                || ActiveDef.ObjectiveKind == MissionObjectiveKind.HostageRescue) ? 3 : 2;
            FlashbangSystem.SetPlayerFlashbangs(fbIssue);
            FlashbangSystem.ResetFlashOverlay();

            BattleDirector dir = BattleDirector.Instance;
            if (dir != null)
            {
                try { dir.ResetBattleClock(); }
                catch (Exception ex) { ModDiagnostics.LogCaught("MissionDirector.ResetClock", ex); }

                if (ActiveDef.GiveNightGearToAllies)
                {
                    var all = CombatBrain.All;
                    for (int i = 0; i < all.Count; i++)
                    {
                        CombatBrain b = all[i];
                        if (b != null && b.Alive && b.Team == 0) EquipNightGear(b);
                    }
                }

                if (possessLead && !TestLab.TestLabConfig.IsHeadless)
                {
                    CombatBrain lead = FindLeadAlly();
                    if (lead != null && TacticalReflectionCache.DirectorPossess != null)
                    {
                        try { TacticalReflectionCache.DirectorPossess(dir, lead); }
                        catch (Exception ex) { ModDiagnostics.LogCaught("MissionDirector.StartPossess", ex); }
                    }
                }

                if (!TestLab.TestLabConfig.IsHeadless)
                {
                    dir.Notice?.Invoke($"БОЙ НАЧАЛСЯ — {ActiveDef.ObjectiveShortRu}  ({(ActiveDef.IsCampaign ? "" : "F2 — сброс в исходку, ")}{ModConfig.SquadCommandKey.Value} — отряд)");
                }
            }

            Plugin.Log?.LogInfo($"[Mission] Combat STARTED for '{ActiveDef.Id}' (possessLead={possessLead})");
        }

        public void ResetCurrentMissionToSetup()
        {
            if (ActiveDef == null || placement.IsPreparing) return;
            if (ActiveDef.IsCampaign && !IsAwaitingStart)
            {
                BattleDirector.Instance?.Notice?.Invoke($"Бой кампании нельзя переиграть. Отступить можно в меню [{ModConfig.MenuKey.Value}], раздел «Кампания».");
                return;
            }
            StartCoroutine(SetupMissionRoutine(ActiveDef, startImmediately: false, clearField: true));
        }

        /// <summary>Removes all soldiers living and dead, civilians, loose weapons, grenades, smoke and blood.</summary>
        internal static IEnumerator ClearField(BattleDirector dir)
        {
            var all = new List<CombatBrain>(CombatBrain.All);
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null) continue;
                if (dir != null && dir.Host != null && b.Body != null)
                {
                    try { dir.Host.Unregister(b.Body); } catch (Exception ex) { ModDiagnostics.LogCaught("MissionDirector.Unreg", ex); }
                }
                Destroy(b.gameObject);
            }
            CivilianManager.Instance?.ClearAllCivilians();
            yield return null;

            BattlefieldCleanupSystem.CleanupBattlefield(includeDeadBodies: true, includeBlood: true, removeAllDrones: true, showNotice: false);
            TacticalCombatManager.Instance?.ResetAll();
            yield return null;
        }

        private static void SetSandboxHold(bool hold)
        {
            if (SandboxEditor.Instance != null && TacticalReflectionCache.SandboxEditorHold != null)
            {
                try { TacticalReflectionCache.SandboxEditorHold(SandboxEditor.Instance, hold); }
                catch (Exception ex) { ModDiagnostics.LogCaught("MissionDirector.SetSandboxHold", ex); }
            }
            if (!hold && Time.timeScale < 0.01f)
            {
                Time.timeScale = 1f;
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            TestRoomBuilder.OnArenaReady += HandleArenaReady;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            TestRoomBuilder.OnArenaReady -= HandleArenaReady;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ResetMissionState();
            DestroyBeaconMaterials();
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            MissionSceneChange change = MissionPlacement.SceneChange(mode == LoadSceneMode.Single, scene.name);
            if (change == MissionSceneChange.Ignore) return;
            if (change == MissionSceneChange.ResetClearPending)
            {
                customPendingDef = null;
                PendingMissionId = null;
            }
            // The old field is gone, even when no new custom arena is being built.
            // Preserve the queued mission through a loading/battle scene until HandleArenaReady.
            ResetMissionState();
        }

        private void ResetMissionState()
        {
            // Leaving the map in the middle of a campaign battle is a retreat.
            if (CampaignBattleRunning) RetreatFromCampaign();
            placement.Cancel();
            ActiveDef = null;
            State = default;
            SecondaryState = default;
            InteractPromptText = null;
            resultDismissed = false;
            hvtBrain = null;
            nextTickAt = 0f;
            nextDomReinforceAt = 0f;
            waveQuietSec = 0f;
            primaryBeaconObj = null;
            primaryBeaconRend = null;
            extractBeaconObj = null;
            hvtBeaconObj = null;
            for (int i = 0; i < 3; i++) domZoneRends[i] = null;
            missionHostages.Clear();
            missionWoundedVips.Clear();
            demoTargets.Clear();
            for (int i = 0; i < spawnedVisuals.Count; i++)
            {
                if (spawnedVisuals[i] != null) Destroy(spawnedVisuals[i]);
            }
            spawnedVisuals.Clear();
        }

        private void HandleArenaReady(PendingArenaKind arenaKind)
        {
            if (string.IsNullOrEmpty(PendingMissionId) && customPendingDef == null)
            {
                ResetMissionState();
                return;
            }

            MissionDefinition def = customPendingDef ?? MissionCatalog.FindById(PendingMissionId);
            PendingMissionId = null;
            customPendingDef = null;
            if (def == null)
            {
                ResetMissionState();
                return;
            }

            bool startNow = TestLab.TestLabConfig.IsHeadless || def.ObjectiveKind == MissionObjectiveKind.EmptySandbox;
            StartCoroutine(SetupMissionRoutine(def, startImmediately: startNow));
        }

        // Not an iterator: acquire ownership synchronously, before StartCoroutine or any yield.
        private IEnumerator SetupMissionRoutine(MissionDefinition def, bool startImmediately, bool clearField = false)
        {
            ResetMissionState();
            int owner = placement.Begin();
            ActiveDef = def;
            State = MissionModel.CreateInitialState(def);
            return placement.Guard(owner, PlaceMission(def, startImmediately, clearField, owner));
        }

        private IEnumerator PlaceMission(MissionDefinition def, bool startImmediately, bool clearField, int owner)
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null)
            {
                Plugin.Log?.LogWarning("[Mission] BattleDirector.Instance is null during placement.");
                ResetMissionState();
                yield break;
            }
            if (clearField)
            {
                if (dir.Possessed != null)
                {
                    try { dir.Release(); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("MissionDirector.ReleaseOnReset", ex); }
                }
                yield return ClearField(dir);
            }

            EnsureBeaconMaterials();
            SecondaryObjectiveKind sk = MissionModel.SelectSecondaryObjective(def);
            SecondaryState = sk != SecondaryObjectiveKind.None ? MissionModel.StepSecondaryObjective(new SecondaryObjectiveState { Kind = sk }, 0f, false, false, 10f) : default;
            nextTickAt = Time.time + 0.35f;
            nextDomReinforceAt = Time.time + 22f;

            CivilianManager.Instance?.ClearAllCivilians();
            yield return null;

            ConfigureMapAnchors(def);
            yield return SpawnMissionForcesStaggered(dir, def);
            SpawnObjectivePropsAndBeacons(def);
            Optimization.FrameWarmupSystem.Instance?.TriggerWarmup(def.AllyCount + def.EnemyCount);

            TacticalCombatManager.Instance?.RebuildSpatialGrids();
            yield return null;

            placement.Ready(owner);
            if (startImmediately)
            {
                bool possessNow = !TestLab.TestLabConfig.IsHeadless && def.ObjectiveKind == MissionObjectiveKind.EmptySandbox;
                BeginMissionCombat(possessLead: possessNow);
            }
            else
            {
                // Place camera in tactical overview and wait in Setup mode with the green START (F2) button!
                SetSandboxHold(true);
                Vector3 camEye = TestRoomBuilder.RoomOrigin + new Vector3(-24f, 22f, -26f);
                dir.LookFrom(camEye, primaryZoneWorld);
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }

            Plugin.Log?.LogInfo($"[Mission] Ready '{def.Id}' ({def.TitleRu}) on {def.MapKind} | Allies={def.AllyCount}, Enemies={def.EnemyCount}, AwaitingStart={IsAwaitingStart}, Lighting={def.RecommendedLighting}");
        }

        private void ConfigureMapAnchors(MissionDefinition def)
        {
            Vector3 O = TestRoomBuilder.RoomOrigin;
            switch (def.MapKind)
            {
                case MissionMapKind.AssaultHouse:
                    primaryZoneWorld = O + new Vector3(0f, 2.65f, 0f);        // 2nd-floor Command HQ
                    extractZoneWorld = O + new Vector3(-25.0f, 0.05f, 0f);
                    break;
                case MissionMapKind.HighwayCheckpoint:
                    primaryZoneWorld = def.ObjectiveKind == MissionObjectiveKind.AmbushCasevac
                        ? O + new Vector3(0f, 0.05f, 0f)                       // Stalled highway convoy
                        : O + new Vector3(2.0f, 0.05f, 11.2f);                 // 4-room Guardhouse interior
                    extractZoneWorld = O + new Vector3(-28.5f, 0.05f, 0f);
                    break;
                case MissionMapKind.UrbanCrossroads:
                    primaryZoneWorld = def.ObjectiveKind == MissionObjectiveKind.WaveDefense
                        ? O + new Vector3(0f, 0.05f, 0f)                    // Crossroads checkpoint, not HVT hotel
                        : O + new Vector3(17.0f, 2.55f, 13.5f);
                    extractZoneWorld = O + new Vector3(-28.5f, 0.05f, 0f);
                    break;
                case MissionMapKind.WarehouseDepot:
                    primaryZoneWorld = O + new Vector3(0f, 0.05f, 0f);         // Central Hangar
                    extractZoneWorld = O + new Vector3(-26.5f, 0.05f, 0f);     // West Dock
                    domZonePos[0] = O + new Vector3(-22.5f, 0.05f, 0f);
                    domZonePos[1] = O + new Vector3(0f, 0.05f, 0f);
                    domZonePos[2] = O + new Vector3(21.5f, 0.05f, 0f);
                    break;
                case MissionMapKind.TrenchRedoubt:
                    primaryZoneWorld = O + new Vector3(0f, 1.48f, 0f);         // Central Hill Redoubt
                    extractZoneWorld = O + new Vector3(-22.5f, 0.05f, 0f);
                    break;
                case MissionMapKind.Labyrinth:
                    primaryZoneWorld = O + new Vector3(0f, 0.05f, 2.4f);       // Plaza beside the beacon
                    extractZoneWorld = O + new Vector3(-LabyrinthLayout.SpawnX, 0.05f, 0f);
                    break;
                default: // CqbRoom
                    primaryZoneWorld = O + new Vector3(2.0f, 0.05f, 0f);
                    extractZoneWorld = O + new Vector3(-18.0f, 0.05f, 0f);
                    break;
            }
        }

        private IEnumerator SpawnMissionForcesStaggered(BattleDirector dir, MissionDefinition def)
        {
            Vector3 O = TestRoomBuilder.RoomOrigin;
            // A defending bot guards its home point, so in a defence that must be the zone itself, not the yard.
            Vector3 allyHome = def.ObjectiveKind == MissionObjectiveKind.WaveDefense ? primaryZoneWorld : extractZoneWorld;
            Vector3 enemyHome = primaryZoneWorld;
            int batch = FrameWarmupModel.ComputeSpawnBatchSize(
                def.AllyCount + def.EnemyCount,
                ModConfig.RagdollSolverPreset != null ? ModConfig.RagdollSolverPreset.Value : 1,
                TestLab.TestLabConfig.IsHeadless);
            int inFrame = 0;

            SquadCampaignSystem campaign = def.IsCampaign ? SquadCampaignSystem.Instance : null;
            campaign?.BeginPlacement();

            // --- TEAM 0 (PLAYER ALLIES) ---
            for (int i = 0; i < def.AllyCount; i++)
            {
                Vector3 pos = ResolveAllySpawnPos(def, i, O);
                SquadMemberRecord member = campaign?.SoldierForSlot(i);
                CombatBrain.Role role = member != null ? SquadCampaignSystem.DutyFor(member, i) : PickAllyRole(def, i);
                Vector3 obj = def.ObjectiveKind == MissionObjectiveKind.WaveDefense || def.ObjectiveKind == MissionObjectiveKind.AmbushCasevac
                    ? primaryZoneWorld
                    : (def.ObjectiveKind == MissionObjectiveKind.ThreeZoneDomination ? domZonePos[i % 3] : primaryZoneWorld);
                Vector3 toObj = obj - pos;
                toObj.y = 0f;
                float yaw = toObj.sqrMagnitude > 0.25f ? Mathf.Atan2(toObj.x, toObj.z) * 57.29578f : 90f;

                CombatBrain b = SpawnOnNavMesh(dir, 0, pos, role, yaw, obj, allyHome, attack: def.ObjectiveKind != MissionObjectiveKind.WaveDefense);
                if (b != null)
                {
                    if (def.ObjectiveKind == MissionObjectiveKind.WaveDefense)
                    {
                        if (i < ZoneGarrisonModel.GuardsNeeded(def.AllyCount)) GuardZone(b);
                        else
                        {
                            b.HomeBase = b.transform.position;
                            b.HoldRadius = ZoneGarrisonModel.PostRadiusM;
                        }
                    }
                    if (def.GiveDefenseBonus) b.Bravery = Mathf.Clamp01(b.Bravery + 0.15f);
                    if (member != null) campaign.Enlist(b, member);
                    if (def.ObjectiveKind == MissionObjectiveKind.AmbushCasevac && i >= def.AllyCount - def.WoundedVipCount)
                    {
                        missionWoundedVips.Add(b);
                        ApplyPreWoundedVipTrauma(b);
                    }
                }
                if (++inFrame >= batch) { inFrame = 0; yield return null; }
            }

            // --- TEAM 1 (ENEMIES) ---
            for (int i = 0; i < def.EnemyCount; i++)
            {
                SpawnSingleEnemy(dir, def, i, waveNum: 1, O);
                if (++inFrame >= batch) { inFrame = 0; yield return null; }
            }

            // --- HOSTAGES (Mission 03) ---
            if (def.ObjectiveKind == MissionObjectiveKind.HostageRescue && CivilianManager.Instance != null && def.HostageCount > 0)
            {
                Vector3[] hostageSpots =
                {
                    O + new Vector3(1.5f, 0.05f, 3.2f),
                    O + new Vector3(4.5f, 0.05f, -3.2f),
                    O + new Vector3(9.5f, 0.05f, 1.8f),
                    O + new Vector3(-2.5f, 0.05f, -3.6f)
                };
                CivilianKind[] kinds = { CivilianKind.Woman, CivilianKind.Man, CivilianKind.Elderly, CivilianKind.Child };
                for (int h = 0; h < def.HostageCount; h++)
                {
                    Vector3 hp = hostageSpots[h % hostageSpots.Length];
                    if (NavMesh.SamplePosition(hp, out NavMeshHit hit, 3f, -1)) hp = hit.position;
                    CivilianAgent civ = CivilianManager.Instance.SpawnCivilian(kinds[h % kinds.Length], hp);
                    if (civ != null) missionHostages.Add(civ);
                }
            }
        }

        private void SpawnEnemyWave(BattleDirector dir, MissionDefinition def, int count, int waveNum)
        {
            Vector3 O = TestRoomBuilder.RoomOrigin;
            for (int i = 0; i < count; i++)
            {
                SpawnSingleEnemy(dir, def, i, waveNum, O);
            }
        }

        private void SpawnSingleEnemy(BattleDirector dir, MissionDefinition def, int i, int waveNum, Vector3 O)
        {
            Vector3 pos = ResolveEnemySpawnPos(def, i, waveNum, O);
            bool isHvt = def.ObjectiveKind == MissionObjectiveKind.HvtElimination && waveNum == 1 && i == 0;
            CombatBrain.Role role = isHvt ? CombatBrain.Role.Commander : PickEnemyRole(def, i, waveNum);
            Vector3 obj = (def.ObjectiveKind == MissionObjectiveKind.WaveDefense || def.ObjectiveKind == MissionObjectiveKind.AmbushCasevac)
                ? primaryZoneWorld
                : (def.ObjectiveKind == MissionObjectiveKind.ThreeZoneDomination ? domZonePos[i % 3] : (waveNum > 1 ? primaryZoneWorld : pos));
            bool attack = def.ObjectiveKind == MissionObjectiveKind.WaveDefense
                || def.ObjectiveKind == MissionObjectiveKind.AmbushCasevac
                || def.ObjectiveKind == MissionObjectiveKind.ThreeZoneDomination
                || waveNum > 1;
            float yaw = pos.x >= 0f ? -90f : 90f;

            CombatBrain b = SpawnOnNavMesh(dir, 1, pos, role, yaw, obj, primaryZoneWorld, attack);
            if (b != null && isHvt)
            {
                hvtBrain = b;
                b.name = "HVT_Commander";
            }
        }

        private Vector3 ResolveAllySpawnPos(MissionDefinition def, int i, Vector3 O)
        {
            if (def.MapKind == MissionMapKind.Labyrinth)
            {
                LabyrinthLayout.GetSpawn(0, i, out float ax, out float az, out _, out _);
                return O + new Vector3(ax, 0.05f, az);
            }

            if (def.ObjectiveKind == MissionObjectiveKind.WaveDefense && def.MapKind == MissionMapKind.UrbanCrossroads)
                return O + new Vector3((i % 5 - 2) * 2.2f, 0.05f, i < 5 ? -2.5f : 2.5f);

            if (def.ObjectiveKind == MissionObjectiveKind.WaveDefense && def.MapKind == MissionMapKind.AssaultHouse)
            {
                Vector3[] houseDef =
                {
                    O + new Vector3(-2.0f, 2.65f, 0f),
                    O + new Vector3(-8.5f, 2.65f, 7.2f),
                    O + new Vector3(-8.5f, 2.65f, -7.2f),
                    O + new Vector3(8.2f, 2.65f, 3.5f),
                    O + new Vector3(-7.6f, 0.05f, 7.0f),
                    O + new Vector3(-7.6f, 0.05f, -7.0f),
                    O + new Vector3(7.6f, 0.05f, 6.2f),
                    O + new Vector3(2.2f, 0.05f, -1.6f)
                };
                return houseDef[i % houseDef.Length];
            }

            if (def.ObjectiveKind == MissionObjectiveKind.WaveDefense && def.MapKind == MissionMapKind.TrenchRedoubt)
            {
                Vector3[] trenchDef =
                {
                    O + new Vector3(-2.0f, 1.50f, 0f),
                    O + new Vector3(1.8f, 1.50f, 2.2f),
                    O + new Vector3(1.8f, 1.50f, -2.2f),
                    O + new Vector3(-13.8f, 0.05f, 5.2f),
                    O + new Vector3(-13.8f, 0.05f, -5.2f),
                    O + new Vector3(-13.8f, 0.05f, 0f),
                    O + new Vector3(-14.2f, 0.05f, 10.5f),
                    O + new Vector3(-14.2f, 0.05f, -10.5f),
                    O + new Vector3(-8.0f, 0.05f, 15.5f),
                    O + new Vector3(-8.0f, 0.05f, -15.5f)
                };
                return trenchDef[i % trenchDef.Length];
            }

            if (def.ObjectiveKind == MissionObjectiveKind.AmbushCasevac)
            {
                Vector3[] ambushCenter =
                {
                    O + new Vector3(-0.5f, 0.05f, 0.2f),
                    O + new Vector3(0.8f, 0.05f, -0.8f),
                    O + new Vector3(-5.5f, 0.05f, 1.8f),
                    O + new Vector3(5.5f, 0.05f, -1.8f),
                    O + new Vector3(-2.5f, 0.05f, 3.5f),
                    O + new Vector3(2.5f, 0.05f, -3.5f),
                    O + new Vector3(-1.2f, 0.05f, -1.8f),
                    O + new Vector3(1.2f, 0.05f, 1.8f)
                };
                return ambushCenter[i % ambushCenter.Length];
            }

            // Tactical fireteam clusters behind real cover instead of an exposed parade line!
            switch (def.MapKind)
            {
                case MissionMapKind.AssaultHouse:
                {
                    Vector3[] assaultTeams =
                    {
                        O + new Vector3(-24.2f, 0.05f, -0.8f),  // Commander on main driveway
                        O + new Vector3(-23.0f, 0.05f, -5.2f),  // Rifleman behind SW assault truck
                        O + new Vector3(-23.0f, 0.05f, 5.2f),   // Gunner behind NW assault truck
                        O + new Vector3(-17.8f, 0.05f, 13.8f),  // North flank inside Gatehouse doorway
                        O + new Vector3(-25.8f, 0.05f, 9.2f),   // Sniper NW lawn cover
                        O + new Vector3(-25.8f, 0.05f, -2.6f),  // Medic behind main group
                        O + new Vector3(-17.5f, 0.05f, -13.8f), // South flank by Garage doorway
                        O + new Vector3(-25.6f, 0.05f, -9.2f)   // South flank wingman
                    };
                    return assaultTeams[i % assaultTeams.Length];
                }
                case MissionMapKind.HighwayCheckpoint:
                {
                    Vector3[] raidTeams =
                    {
                        O + new Vector3(-25.5f, 0.05f, 2.2f),
                        O + new Vector3(-23.2f, 0.05f, 5.4f),
                        O + new Vector3(-27.0f, 0.05f, -1.8f),
                        O + new Vector3(-24.0f, 0.05f, 10.5f),
                        O + new Vector3(-27.8f, 0.05f, 8.2f),
                        O + new Vector3(-26.8f, 0.05f, 3.8f),
                        O + new Vector3(-22.8f, 0.05f, -8.5f),
                        O + new Vector3(-26.2f, 0.05f, -11.2f)
                    };
                    return raidTeams[i % raidTeams.Length];
                }
                case MissionMapKind.UrbanCrossroads:
                {
                    Vector3[] urbanTeams =
                    {
                        O + new Vector3(-24.8f, 0.05f, -2.2f),
                        O + new Vector3(-22.2f, 0.05f, 4.5f),
                        O + new Vector3(-26.4f, 0.05f, 1.6f),
                        O + new Vector3(-21.5f, 0.05f, 12.8f),
                        O + new Vector3(-26.2f, 0.05f, 15.0f),
                        O + new Vector3(-26.8f, 0.05f, -5.2f),
                        O + new Vector3(-22.0f, 0.05f, -12.4f),
                        O + new Vector3(-25.6f, 0.05f, -14.8f)
                    };
                    return urbanTeams[i % urbanTeams.Length];
                }
                case MissionMapKind.WarehouseDepot:
                {
                    Vector3[] depotTeams =
                    {
                        O + new Vector3(-23.2f, 0.05f, -1.5f),
                        O + new Vector3(-21.0f, 0.05f, 3.8f),
                        O + new Vector3(-25.0f, 0.05f, 1.2f),
                        O + new Vector3(-20.6f, 0.05f, 11.4f),
                        O + new Vector3(-24.8f, 0.05f, 13.6f),
                        O + new Vector3(-25.2f, 0.05f, -4.4f),
                        O + new Vector3(-21.4f, 0.05f, -11.0f),
                        O + new Vector3(-24.8f, 0.05f, -13.5f),
                        O + new Vector3(-22.2f, 0.05f, 7.2f),
                        O + new Vector3(-22.4f, 0.05f, -7.2f),
                        O + new Vector3(-26.2f, 0.05f, 5.5f),
                        O + new Vector3(-26.2f, 0.05f, -8.5f)
                    };
                    return depotTeams[i % depotTeams.Length];
                }
                case MissionMapKind.TrenchRedoubt:
                {
                    Vector3[] trenchAttack =
                    {
                        O + new Vector3(-21.8f, 0.05f, 0.0f),
                        O + new Vector3(-20.2f, 0.05f, 4.2f),
                        O + new Vector3(-23.4f, 0.05f, -3.6f),
                        O + new Vector3(-19.8f, 0.05f, 10.5f),
                        O + new Vector3(-23.6f, 0.05f, 12.8f),
                        O + new Vector3(-23.8f, 0.05f, 1.8f),
                        O + new Vector3(-19.8f, 0.05f, -10.5f),
                        O + new Vector3(-23.4f, 0.05f, -12.8f),
                        O + new Vector3(-21.2f, 0.05f, 7.2f),
                        O + new Vector3(-21.2f, 0.05f, -7.2f),
                        O + new Vector3(-24.4f, 0.05f, 6.0f),
                        O + new Vector3(-24.4f, 0.05f, -6.0f)
                    };
                    return trenchAttack[i % trenchAttack.Length];
                }
                default: // CqbRoom
                {
                    Vector3[] cqbEntry =
                    {
                        O + new Vector3(-18.4f, 0.05f, -1.6f),
                        O + new Vector3(-16.8f, 0.05f, 2.2f),
                        O + new Vector3(-19.4f, 0.05f, 0.8f),
                        O + new Vector3(-17.2f, 0.05f, 7.6f),
                        O + new Vector3(-19.4f, 0.05f, 9.5f),
                        O + new Vector3(-19.2f, 0.05f, -4.4f),
                        O + new Vector3(-17.0f, 0.05f, -8.2f)
                    };
                    return cqbEntry[i % cqbEntry.Length];
                }
            }
        }

        private Vector3 ResolveEnemySpawnPos(MissionDefinition def, int i, int waveNum, Vector3 O)
        {
            if (def.MapKind == MissionMapKind.Labyrinth)
            {
                if (waveNum == 1)
                {
                    // Three guards on the plaza, the rest spread over the corridors around it
                    if (i < 3) return O + new Vector3((i - 1) * 3.4f, 0.05f, i == 1 ? 3.0f : -2.6f);
                    int col = 4 + ((i - 3) * 3) % 8;
                    int row = ((i - 3) & 1) == 0 ? LabyrinthLayout.Rows - 2 : 1;
                    return O + new Vector3(LabyrinthLayout.CellX(col), 0.05f, LabyrinthLayout.CellZ(row));
                }
                LabyrinthLayout.GetSpawn(1, i, out float ex0, out float ez0, out _, out _);
                return O + new Vector3(ex0, 0.05f, ez0);
            }

            if (def.ObjectiveKind == MissionObjectiveKind.WaveDefense && def.MapKind == MissionMapKind.UrbanCrossroads)
            {
                float lane = (i / 4 - 2) * 1.6f;
                switch ((i + waveNum) % 4)
                {
                    case 0: return O + new Vector3(-26f, 0.05f, lane);
                    case 1: return O + new Vector3(26f, 0.05f, lane);
                    case 2: return O + new Vector3(lane, 0.05f, -19f);
                    default: return O + new Vector3(lane, 0.05f, 19f);
                }
            }

            if (def.ObjectiveKind == MissionObjectiveKind.WaveDefense && def.MapKind == MissionMapKind.AssaultHouse)
            {
                bool west = (i & 1) == 0;
                float z = (((i / 2) % 6) / 5f * 2f - 1f) * 14f;
                return O + new Vector3(west ? -23.5f : 23.5f, 0.05f, z);
            }

            if (def.ObjectiveKind == MissionObjectiveKind.AmbushCasevac)
            {
                bool west = (i % 3) == 0;
                bool south = (i % 3) == 2;
                if (south) return O + new Vector3(((i % 5) - 2) * 7.5f, 0.05f, -14.8f);
                return O + new Vector3(west ? -26.5f : 26.5f, 0.05f, (((i / 2) % 5) - 2) * 5.2f);
            }

            if (waveNum == 1)
            {
                switch (def.MapKind)
                {
                    case MissionMapKind.AssaultHouse:
                    {
                        Vector3[] spots =
                        {
                            O + new Vector3(-2.0f, 2.65f, 0f),     // 2F Command HQ
                            O + new Vector3(-8.4f, 2.65f, 7.2f),   // 2F NW Bedroom Post
                            O + new Vector3(-8.4f, 2.65f, -7.2f),  // 2F SW Watch Office
                            O + new Vector3(-10.0f, 2.65f, 0.5f),  // 2F West Sniper Gallery
                            O + new Vector3(8.5f, 2.65f, 3.5f),    // 2F East Landing Cover
                            O + new Vector3(-8.0f, 0.05f, 7.2f),   // 1F NW Living Room
                            O + new Vector3(-8.0f, 0.05f, -7.2f),  // 1F SW Study
                            O + new Vector3(0.0f, 0.05f, 7.2f),    // 1F North Kitchen
                            O + new Vector3(0.0f, 0.05f, -7.2f),   // 1F South Dining
                            O + new Vector3(8.0f, 0.05f, 7.2f),    // 1F NE Comms Room
                            O + new Vector3(8.0f, 0.05f, -7.2f),   // 1F SE Armory
                            O + new Vector3(16.8f, 0.05f, 2.2f)    // East Garden Sandbags
                        };
                        return spots[i % spots.Length];
                    }
                    case MissionMapKind.HighwayCheckpoint:
                    {
                        Vector3[] spots =
                        {
                            O + new Vector3(4.5f, 0.05f, 11.2f),   // Guardhouse Radio/Duty
                            O + new Vector3(-15.5f, 0.05f, 11.2f), // NW Pillbox
                            O + new Vector3(19.0f, 1.70f, 12.3f),  // NE Overwatch Tower
                            O + new Vector3(-2.0f, 0.05f, 11.2f),  // Guardhouse West Room
                            O + new Vector3(-2.0f, 0.05f, 15.2f),  // Guardhouse Barracks
                            O + new Vector3(-14.0f, 0.05f, -12.5f),// SW Service Cafe
                            O + new Vector3(4.2f, 0.05f, -10.0f),  // South Sandbag Trench
                            O + new Vector3(11.5f, 0.05f, 2.2f),   // East Highway Chicane
                            O + new Vector3(16.5f, 0.05f, -2.2f),  // East Highway Rear
                            O + new Vector3(12.5f, 0.05f, -10.2f)  // SE Container Terminal
                        };
                        return spots[i % spots.Length];
                    }
                    case MissionMapKind.UrbanCrossroads:
                    {
                        Vector3[] spots =
                        {
                            O + new Vector3(17.0f, 2.55f, 13.5f),  // 0: HVT Commander in NE 2F Suite!
                            O + new Vector3(10.5f, 2.55f, 10.5f),  // NE 2F Sniper Balcony
                            O + new Vector3(21.0f, 2.55f, 14.5f),  // NE 2F Guard Post
                            O + new Vector3(17.0f, 0.05f, 11.2f),  // NE 1F Reception
                            O + new Vector3(11.5f, 0.05f, 15.5f),  // NE 1F Briefing Room
                            O + new Vector3(17.0f, 0.05f, -13.5f), // SE Bank Hall
                            O + new Vector3(12.5f, 0.05f, -10.5f), // SE Bank Teller
                            O + new Vector3(-17.0f, 0.05f, 13.5f), // NW Market
                            O + new Vector3(-17.0f, 0.05f, -13.5f),// SW Apartments
                            O + new Vector3(4.8f, 0.05f, 0f),      // Center Square East
                            O + new Vector3(0f, 0.05f, 4.8f),      // Center Square North
                            O + new Vector3(23.0f, 0.05f, 0f)      // East Avenue Support
                        };
                        return spots[i % spots.Length];
                    }
                    case MissionMapKind.WarehouseDepot:
                    {
                        if (def.ObjectiveKind == MissionObjectiveKind.ThreeZoneDomination)
                        {
                            float z = ((i % 8) / 7f * 2f - 1f) * 14f;
                            return O + new Vector3(26.0f + (i >= 8 ? 1.6f : 0f), 0.05f, z);
                        }
                        Vector3[] spots =
                        {
                            O + new Vector3(0f, 1.50f, 11.2f),     // North Catwalk Control
                            O + new Vector3(-4.0f, 1.50f, 11.2f),  // North Catwalk West
                            O + new Vector3(-6.5f, 0.05f, 5.5f),   // Hangar NW Ammo Bay
                            O + new Vector3(6.5f, 0.05f, -5.5f),   // Hangar SE Ammo Bay
                            O + new Vector3(2.5f, 0.05f, 0f),      // Central Hangar
                            O + new Vector3(-3.2f, 0.05f, -11.0f), // South Dispatch Office W
                            O + new Vector3(3.2f, 0.05f, -11.0f),  // South Dispatch Office E
                            O + new Vector3(11.5f, 0.05f, 6.5f),   // Hangar East Bay
                            O + new Vector3(21.5f, 0.05f, 1.5f),   // East Yard Sandbags
                            O + new Vector3(22.5f, 0.05f, -10.0f), // East Workshop Room
                            O + new Vector3(22.5f, 0.05f, -15.0f)  // East Office Room
                        };
                        return spots[i % spots.Length];
                    }
                    case MissionMapKind.CqbRoom:
                    {
                        Vector3[] spots =
                        {
                            O + new Vector3(0f, 0.05f, 2.0f),
                            O + new Vector3(6.5f, 0.05f, 5.5f),
                            O + new Vector3(6.5f, 0.05f, -5.5f),
                            O + new Vector3(12.5f, 0.05f, 0f),
                            O + new Vector3(16.0f, 0.05f, 8.0f),
                            O + new Vector3(16.0f, 0.05f, -8.0f),
                            O + new Vector3(0f, 0.05f, 12.0f),
                            O + new Vector3(0f, 0.05f, -11.0f),
                            O + new Vector3(-6.5f, 0.05f, 5.0f),
                            O + new Vector3(-6.5f, 0.05f, -5.0f)
                        };
                        return spots[i % spots.Length];
                    }
                }
            }

            // TrenchRedoubt or reinforcement waves: East perimeter staging strip
            float ex = def.MapKind == MissionMapKind.TrenchRedoubt ? 22.8f : 24.0f;
            float ez = ((i % 10) / 9f * 2f - 1f) * 14f;
            return O + new Vector3(ex, 0.05f, ez);
        }

        private static CombatBrain.Role PickAllyRole(MissionDefinition def, int i)
        {
            if (i == 0) return CombatBrain.Role.Commander;
            if (def.ObjectiveKind == MissionObjectiveKind.AmbushCasevac && (i == 1 || i == 2)) return CombatBrain.Role.Medic;
            if (i == def.AllyCount - 1 || i % 6 == 5) return CombatBrain.Role.Medic;
            if (i % 4 == 2) return CombatBrain.Role.Gunner;
            if (i == 3 && (def.MapKind == MissionMapKind.TrenchRedoubt || def.MapKind == MissionMapKind.UrbanCrossroads)) return CombatBrain.Role.Sniper;
            return CombatBrain.Role.Rifleman;
        }

        private static CombatBrain.Role PickEnemyRole(MissionDefinition def, int i, int waveNum)
        {
            if (i == 0) return CombatBrain.Role.Commander;
            if (i == 1) return CombatBrain.Role.Gunner;
            if (i % 5 == 4) return CombatBrain.Role.Medic;
            if (i == 2 && (def.MapKind == MissionMapKind.AssaultHouse || def.MapKind == MissionMapKind.TrenchRedoubt || def.MapKind == MissionMapKind.UrbanCrossroads || waveNum >= 2))
                return CombatBrain.Role.Sniper;
            return CombatBrain.Role.Rifleman;
        }

        private static CombatBrain SpawnOnNavMesh(BattleDirector dir, int team, Vector3 pos, CombatBrain.Role role, float yaw, Vector3 objective, Vector3 home, bool attack)
        {
            if (NavMesh.SamplePosition(pos, out NavMeshHit hit, 3.5f, -1)) pos = hit.position;
            if (NavMesh.SamplePosition(objective, out NavMeshHit objHit, 4.0f, -1)) objective = objHit.position;
            CombatBrain b = dir.Spawn(team, pos, role, yaw);
            if (b != null)
            {
                b.Objective = objective;
                b.HasObjective = true;
                b.HomeBase = home;
                b.HasHome = true;
                b.Attack = attack;
            }
            return b;
        }

        private static void ApplyPreWoundedVipTrauma(CombatBrain vip)
        {
            if (vip == null || vip.Body == null) return;
            try
            {
                ReconstructionDemo demo = ReconstructionDemo.Instance;
                if (vip.Body.Body != null && demo != null)
                {
                    HitZone leg = (vip.Body.Body.Thighs != null && vip.Body.Body.Thighs.Length > 0) ? vip.Body.Body.Thighs[0] : vip.Body.Body.Chest;
                    if (leg != null)
                    {
                        Vector3 pt = leg.Body != null ? leg.Body.position : vip.transform.position;
                        demo.ApplyShot(leg, pt, Vector3.up, Vector3.right, 0.68f, exits: false);
                        vip.CallMedic();
                    }
                }
                TacticalCombatManager tac = TacticalCombatManager.Instance;
                if (tac != null)
                {
                    SoldierTacticalState st = tac.GetState(vip);
                    st.Medical.InflictWound(WoundZoneKind.Leg, 0.85f, arterial: false, venous: true);
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("MissionDirector.PreWoundVip", ex);
            }
        }

        private static void EquipNightGear(CombatBrain soldier)
        {
            if (soldier == null || soldier.Body == null || soldier.Body.Rifle == null || WeaponModSystem.Instance == null) return;
            try
            {
                CarriedRifle r = soldier.Body.Rifle;
                WeaponAttachmentConfig cfg = WeaponModSystem.Instance.GetConfig(r);
                cfg.Flashlight = (int)FlashlightType.Tactical_SureFire;
                cfg.FlashlightOn = true;
                cfg.Laser = (int)LaserType.IR_Tactical;
                cfg.LaserOn = true;
                if (cfg.Optic == (int)OpticType.Stock)
                {
                    cfg.Optic = (int)OpticType.NVG_1PN93_1_6x;
                }
                WeaponModSystem.Instance.ApplyAttachments(r, cfg, savePreset: false);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("MissionDirector.EquipNightGear", ex);
            }
        }

        private void SpawnObjectivePropsAndBeacons(MissionDefinition def)
        {
            Transform parent = TestRoomBuilder.Instance != null ? TestRoomBuilder.Instance.RoomRootTransform : null;

            if (def.ObjectiveKind == MissionObjectiveKind.ThreeZoneDomination)
            {
                for (int i = 0; i < 3; i++)
                {
                    GameObject b = CreateBeacon($"MissionDomBeacon_{i}", domZonePos[i], matBeaconAmber, parent, 4.5f);
                    domZoneRends[i] = b.GetComponent<Renderer>();
                }
                return;
            }

            if (def.ObjectiveKind == MissionObjectiveKind.DemolitionRaid)
            {
                Vector3 O = TestRoomBuilder.RoomOrigin;
                Vector3[] cachePositions =
                {
                    O + new Vector3(-6.5f, 0.05f, 4.5f),
                    O + new Vector3(6.5f, 0.05f, -4.5f)
                };
                for (int i = 0; i < Math.Min(def.DemolitionTargets, cachePositions.Length); i++)
                {
                    Vector3 wp = cachePositions[i];
                    GameObject crate = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    crate.name = $"MissionAmmoCache_{i}";
                    crate.layer = 0;
                    if (parent != null) crate.transform.SetParent(parent, true);
                    crate.transform.position = wp + new Vector3(0f, 0.52f, 0f);
                    crate.transform.localScale = new Vector3(1.5f, 1.04f, 1.1f);
                    Renderer cr = crate.GetComponent<Renderer>();
                    if (cr != null && matDemoCrate != null) cr.sharedMaterial = matDemoCrate;
                    spawnedVisuals.Add(crate);

                    GameObject beacon = CreateBeacon($"MissionDemoBeacon_{i}", wp, matBeaconAmber, parent, 4.2f);
                    demoTargets.Add(new DemoTargetSlot
                    {
                        WorldPos = wp,
                        CrateVisual = crate,
                        BeaconVisual = beacon
                    });
                }
                extractBeaconObj = CreateBeacon("MissionExtractBeacon", extractZoneWorld, matBeaconGreen, parent, 4.8f);
                extractBeaconObj.SetActive(false);
                return;
            }

            if (def.ObjectiveKind == MissionObjectiveKind.HvtElimination)
            {
                hvtBeaconObj = CreateBeacon("MissionHvtBeacon", primaryZoneWorld, matBeaconRed, parent, 3.6f);
                extractBeaconObj = CreateBeacon("MissionExtractBeacon", extractZoneWorld, matBeaconGreen, parent, 4.8f);
                extractBeaconObj.SetActive(false);
                return;
            }

            // AssaultAndHold, WaveDefense, HostageRescue, AmbushCasevac -> Primary Zone Beacon
            Material startMat = (def.ObjectiveKind == MissionObjectiveKind.WaveDefense || def.ObjectiveKind == MissionObjectiveKind.AmbushCasevac)
                ? matBeaconBlue
                : matBeaconAmber;
            primaryBeaconObj = CreateBeacon("MissionPrimaryBeacon", primaryZoneWorld, startMat, parent, 4.6f);
            primaryBeaconRend = primaryBeaconObj.GetComponent<Renderer>();
        }

        private GameObject CreateBeacon(string name, Vector3 worldPos, Material mat, Transform parent, float height)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            if (parent != null) go.transform.SetParent(parent, true);
            go.transform.position = worldPos + new Vector3(0f, height * 0.5f, 0f);
            go.transform.localScale = new Vector3(0.32f, height * 0.5f, 0.32f);
            Renderer r = go.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
            spawnedVisuals.Add(go);
            return go;
        }

        private void Update()
        {
            if (!IsMissionActive || placement.IsPreparing) return;

            if (IsAwaitingStart)
            {
                InteractPromptText = null;
                // Fallback F2 start if SandboxEditor isn't active on the scene
                if (SandboxEditor.Instance == null && !GameMenu.Blocking && !SandboxEditor.Typing && Input.GetKeyDown(KeyCode.F2))
                {
                    BeginMissionCombat(possessLead: true);
                }
                return;
            }

            // Update HVT tracker beacon smoothly
            if (hvtBeaconObj != null && hvtBrain != null)
            {
                bool activeHvt = hvtBrain.Alive && hvtBrain.Captive == CombatBrain.Captivity.None;
                if (hvtBeaconObj.activeSelf != activeHvt) hvtBeaconObj.SetActive(activeHvt);
                if (activeHvt)
                {
                    Vector3 p = TacticalCombatManager.SafePos(hvtBrain);
                    if (IsFinite(p)) hvtBeaconObj.transform.position = p + new Vector3(0f, 3.0f, 0f);
                }
            }

            // Update demolition fuses & interactive [E] planting every frame when player is active
            if (ActiveDef.ObjectiveKind == MissionObjectiveKind.DemolitionRaid && State.Status == MissionStatus.Active)
            {
                StepDemolitionTargets(ModCameraUtil.SafeClampDt(Time.deltaTime));
            }
            else
            {
                InteractPromptText = null;
            }

            if (State.Status != MissionStatus.Active) return;
            if (Time.time < nextTickAt) return;
            float dt = Mathf.Clamp(Time.time - (nextTickAt - 0.25f), 0.05f, 1.0f);
            nextTickAt = Time.time + 0.25f;

            StepMissionLogic(dt);
        }

        private void StepDemolitionTargets(float dt)
        {
            InteractPromptText = null;
            if (!IsFinite(dt) || dt < 0f) return;
            BattleDirector dir = BattleDirector.Instance;
            bool canInteract = dir != null && dir.Mode == BattleDirector.ViewMode.Possessed && dir.Possessed != null && dir.Possessed.Alive
                && !GameMenu.Blocking && !SandboxEditor.Typing && !UI.ModUI.IsAnyWindowOpen;
            Vector3 playerPos = canInteract ? TacticalCombatManager.SafePos(dir.Possessed) : Vector3.zero;
            bool playerPosFinite = canInteract && IsFinite(playerPos);

            for (int i = 0; i < demoTargets.Count; i++)
            {
                DemoTargetSlot slot = demoTargets[i];
                if (slot.Destroyed) continue;
                bool distOk = playerPosFinite && IsFinite(slot.WorldPos);
                float distSq = distOk ? (playerPos - slot.WorldPos).sqrMagnitude : float.PositiveInfinity;

                if (slot.Planted)
                {
                    slot.FuseRemaining -= dt;
                    if (distOk && distSq < 100f)
                    {
                        InteractPromptText = $"ЗАРЯД УСТАНОВЛЕН — ВЗРЫВ ЧЕРЕЗ {Mathf.Max(0f, slot.FuseRemaining):0.0} с (ОТОЙДИТЕ!)";
                    }
                    if (slot.FuseRemaining <= 0f)
                    {
                        DetonateAmmoCache(slot);
                    }
                }
                else if (distOk && distSq <= 8.41f)
                {
                    string keyLbl = Keys.Label(Keys.Act.Use);
                    string target = ActiveDef.Number == 13 ? "узел связи" : "склад боеприпасов";
                    InteractPromptText = $"[{keyLbl}] Заминировать {target} #{i + 1} (таймер 5 с)";
                    if (Keys.Down(Keys.Act.Use))
                    {
                        slot.Planted = true;
                        slot.FuseRemaining = 5.0f;
                        try { UISound.Click(); } catch (Exception ex) { ModDiagnostics.LogCaught("MissionDirector.PlantClick", ex); }
                        dir.Notice?.Invoke($"Заряд #{i + 1} установлен! 5 секунд до подрыва — в укрытие!");
                    }
                }
            }
        }

        private void DetonateAmmoCache(DemoTargetSlot slot)
        {
            slot.Destroyed = true;
            slot.Planted = false;
            if (slot.CrateVisual != null) { Destroy(slot.CrateVisual); slot.CrateVisual = null; }
            if (slot.BeaconVisual != null) { Destroy(slot.BeaconVisual); slot.BeaconVisual = null; }
            try
            {
                ReconstructionDemo.Instance?.Detonate(slot.WorldPos + Vector3.up * 0.5f, null, 2.8f, 1.0f);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("MissionDirector.DetonateAmmoCache", ex);
            }
            BattleDirector.Instance?.Notice?.Invoke(ActiveDef.Number == 13 ? "Узел связи уничтожен!" : "Склад боеприпасов уничтожен!");
        }

        private void StepMissionLogic(float dt)
        {
            if (ActiveDef == null || !IsFinite(dt) || dt < 0f) return;
            if (CampaignBattleRunning) SquadCampaignSystem.Instance?.TrackBattle();
            var all = CombatBrain.All;
            BattleDirector dir = BattleDirector.Instance;
            CombatBrain player = (dir != null && dir.Mode == BattleDirector.ViewMode.Possessed) ? dir.Possessed : null;

            int aliveAllies = 0, aliveEnemies = 0, capturedEnemies = 0, attackers = 0;
            int alliesPrimary = 0, enemiesPrimary = 0, alliesExtract = 0;
            bool playerInExtract = false;
            Vector3 leadPos = primaryZoneWorld;
            bool haveLead = false;
            float capR = IsFinite(ActiveDef.CaptureRadiusM) ? Mathf.Max(3.5f, ActiveDef.CaptureRadiusM) : 3.5f;
            float extR = IsFinite(ActiveDef.ExtractionRadiusM) ? Mathf.Max(4.5f, ActiveDef.ExtractionRadiusM) : 4.5f;

            Array.Clear(domAScratch, 0, 3);
            Array.Clear(domBScratch, 0, 3);
            int[] domA = domAScratch;
            int[] domB = domBScratch;

            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || !b.Alive) continue;
                bool isCaptive = b.Captive != CombatBrain.Captivity.None;
                Vector3 p = TacticalCombatManager.SafePos(b);
                bool pFinite = IsFinite(p);

                if (b.Team == 0)
                {
                    if (!isCaptive)
                    {
                        aliveAllies++;
                        if (pFinite && (!haveLead || b == player || (player == null && b.Duty == CombatBrain.Role.Commander)))
                        {
                            leadPos = p;
                            haveLead = true;
                        }
                        if (pFinite && IsWithinZone(p, primaryZoneWorld, capR)) alliesPrimary++;
                        if (pFinite && IsWithinZone(p, extractZoneWorld, extR))
                        {
                            alliesExtract++;
                            if (b == player) playerInExtract = true;
                        }
                        if (pFinite && ActiveDef.ObjectiveKind == MissionObjectiveKind.ThreeZoneDomination)
                        {
                            for (int z = 0; z < 3; z++)
                                if (IsWithinZone(p, domZonePos[z], capR)) domA[z]++;
                        }
                    }
                }
                else
                {
                    if (isCaptive)
                    {
                        capturedEnemies++;
                    }
                    else
                    {
                        aliveEnemies++;
                        if (b.Current != CombatBrain.Mode.Down && !(b.Duty == CombatBrain.Role.Medic && b.Current == CombatBrain.Mode.Standby)) attackers++;
                        if (pFinite && IsWithinZone(p, primaryZoneWorld, capR)) enemiesPrimary++;
                        if (pFinite && ActiveDef.ObjectiveKind == MissionObjectiveKind.ThreeZoneDomination)
                        {
                            for (int z = 0; z < 3; z++)
                                if (IsWithinZone(p, domZonePos[z], capR)) domB[z]++;
                        }
                    }
                }
            }

            int aliveHostages = 0, deadHostages = 0;
            for (int i = 0; i < missionHostages.Count; i++)
            {
                CivilianAgent c = missionHostages[i];
                if (c != null && c.Alive) aliveHostages++;
                else deadHostages++;
            }

            int aliveVips = 0, stabVips = 0;
            for (int i = 0; i < missionWoundedVips.Count; i++)
            {
                CombatBrain v = missionWoundedVips[i];
                if (v != null && v.Alive)
                {
                    aliveVips++;
                    SoldierTacticalState vst = TacticalCombatManager.Instance?.GetState(v);
                    if (vst != null && vst.Medical.Stabilized) stabVips++;
                }
            }

            int targetsDestroyed = 0;
            for (int i = 0; i < demoTargets.Count; i++)
            {
                if (demoTargets[i].Destroyed) targetsDestroyed++;
            }

            int z0 = ResolveDomOwner(domA[0], domB[0]);
            int z1 = ResolveDomOwner(domA[1], domB[1]);
            int z2 = ResolveDomOwner(domA[2], domB[2]);
            if (ActiveDef.ObjectiveKind == MissionObjectiveKind.ThreeZoneDomination)
            {
                UpdateDomBeaconColor(0, z0);
                UpdateDomBeaconColor(1, z1);
                UpdateDomBeaconColor(2, z2);
                if (dir != null && Time.time >= nextDomReinforceAt)
                {
                    nextDomReinforceAt = Time.time + 22f;
                    if (aliveAllies > 0 && aliveAllies < 7)
                    {
                        int add = Math.Min(4, ActiveDef.AllyCount - aliveAllies);
                        for (int k = 0; k < add; k++)
                            SpawnOnNavMesh(dir, 0, ResolveAllySpawnPos(ActiveDef, k, TestRoomBuilder.RoomOrigin), CombatBrain.Role.Rifleman, 90f, domZonePos[k % 3], extractZoneWorld, true);
                    }
                    if (aliveEnemies < 7)
                    {
                        int add = Math.Min(4, ActiveDef.EnemyCount - aliveEnemies);
                        SpawnEnemyWave(dir, ActiveDef, add, waveNum: 2);
                    }
                }
            }

            if (ActiveDef.ObjectiveKind == MissionObjectiveKind.WaveDefense && ZoneGarrisonModel.IsWaveBroken(attackers, dt, ref waveQuietSec)) aliveEnemies = 0;

            // Measure lateral displacement from the actual entry-to-objective line.
            // Highway and hotel objectives aren't on the map's centreline.
            Vector3 axis = primaryZoneWorld - extractZoneWorld;
            float advance = (leadPos.x - extractZoneWorld.x) / Mathf.Max(1f, axis.x);
            float offset = leadPos.z - extractZoneWorld.z - axis.z * Mathf.Clamp01(advance);
            bool perimeter = ActiveDef.ObjectiveKind == MissionObjectiveKind.WaveDefense ||
                ActiveDef.ObjectiveKind == MissionObjectiveKind.AmbushCasevac;
            var inp = new MissionTickInput
            {
                Dt = dt,
                ApproachReached = haveLead && advance >= 0.45f,
                Flanking = haveLead && (perimeter ? !IsWithinZone(leadPos, primaryZoneWorld, capR) : Mathf.Abs(offset) >= 5f),
                AliveAllies = aliveAllies,
                AliveEnemies = aliveEnemies,
                CapturedEnemies = capturedEnemies,
                AlliesInPrimaryZone = alliesPrimary,
                EnemiesInPrimaryZone = enemiesPrimary,
                AlliesInExtractZone = alliesExtract,
                PlayerInExtractZone = playerInExtract,
                PlayerAlive = player != null && player.Alive,
                AliveHostages = aliveHostages,
                DeadHostages = deadHostages,
                HvtAlive = hvtBrain != null && hvtBrain.Alive,
                HvtCaptured = hvtBrain != null && hvtBrain.Alive && hvtBrain.Captive != CombatBrain.Captivity.None,
                TargetsDestroyed = targetsDestroyed,
                AliveWoundedVips = aliveVips,
                StabilizedVips = stabVips,
                Zone0Owner = z0,
                Zone1Owner = z1,
                Zone2Owner = z2
            };

            if (ActiveDef.ObjectiveKind == MissionObjectiveKind.WaveDefense && State.Status == MissionStatus.Active) KeepZoneManned(player);

            MissionStatus prevStatus = State.Status;
            MissionResponse previousResponse = State.Response;
            bool prevPrimary = State.PrimaryComplete;
            State = MissionModel.Step(ActiveDef, State, in inp);

            // Step dynamic secondary objective (T10)
            if (SecondaryState.Kind != SecondaryObjectiveKind.None && State.Status == MissionStatus.Active)
            {
                bool prevSecDone = SecondaryState.Completed;
                bool secActive = false, secFailed = false;
                switch (SecondaryState.Kind)
                {
                    case SecondaryObjectiveKind.CapturePrisoner:
                        secActive = capturedEnemies > 0;
                        secFailed = !State.PrimaryComplete && aliveEnemies <= 0 && capturedEnemies <= 0 && State.ElapsedSec >= 5f;
                        break;
                    case SecondaryObjectiveKind.EvacuateWounded:
                        secActive = stabVips > 0 || (alliesExtract > 0 && aliveAllies > 0);
                        secFailed = ActiveDef.WoundedVipCount > 0 && aliveVips <= 0 && State.ElapsedSec >= 3f;
                        break;
                    case SecondaryObjectiveKind.HoldSideSector:
                        secActive = alliesPrimary > enemiesPrimary;
                        break;
                    case SecondaryObjectiveKind.SecureIntel:
                        secActive = alliesPrimary > 0 || State.PrimaryComplete;
                        break;
                }
                SecondaryState = MissionModel.StepSecondaryObjective(SecondaryState, dt, secActive, secFailed, 10f);
                if (!prevSecDone && SecondaryState.Completed)
                    dir?.Notice?.Invoke($"{SecondaryState.StatusRu} (+{SecondaryState.BonusXp} XP)");
            }

            // Spawn reinforcement wave with anti-snowball balancing (T10)
            if (State.Status == MissionStatus.Active && State.SpawnWaveRequested && dir != null && State.WaveSpawnSize > 0)
            {
                float rawMom = 0.5f + (alliesPrimary - enemiesPrimary) * 0.08f + (SecondaryState.Completed ? 0.12f : 0f);
                float mom = IsFinite(rawMom) ? Mathf.Clamp01(rawMom) : 0.5f;
                // Assault counterattacks use their own reserve, not a respawn of the whole garrison.
                int waveSize = MissionModel.ComputeBalancedWaveSize(State.WaveSpawnSize, 1, 0, aliveAllies, Math.Max(1, ActiveDef.AllyCount), mom);
                bool campaignDefense = ActiveDef.IsCampaign && ActiveDef.ObjectiveKind == MissionObjectiveKind.WaveDefense;
                if (ActiveDef.ObjectiveKind == MissionObjectiveKind.WaveDefense) waveQuietSec = 0f;
                if (campaignDefense) waveSize = MissionModel.CampaignDefenseReinforcements(waveSize, attackers);
                if (waveSize > 0)
                    SpawnEnemyWave(dir, ActiveDef, waveSize, State.CurrentWave);
                dir.Notice?.Invoke(campaignDefense
                    ? $"Волна #{State.CurrentWave}: пополнение противника +{waveSize}"
                    : $"ВНИМАНИЕ: Волна #{State.CurrentWave} противника ({waveSize} бойцов) идёт в атаку!");
            }

            if (State.Status == MissionStatus.Active && State.Response != previousResponse && State.Response != MissionResponse.None)
                IssueResponse(dir, leadPos, player, in inp);

            // Activate green extraction beacon as soon as HVT or Demolition primary stage finishes
            if (!prevPrimary && State.PrimaryComplete && extractBeaconObj != null && State.Status == MissionStatus.Active)
            {
                extractBeaconObj.SetActive(true);
                dir?.Notice?.Invoke(aliveEnemies > 0 ? "Отходите к зелёному маяку! Враг перехватывает отход" : "Отходите к зелёному маяку!");
            }

            // Update primary beacon color (green when holding, red when enemy holds)
            if (primaryBeaconRend != null)
            {
                if (alliesPrimary > enemiesPrimary) primaryBeaconRend.sharedMaterial = matBeaconGreen;
                else if (enemiesPrimary > alliesPrimary) primaryBeaconRend.sharedMaterial = matBeaconRed;
                else primaryBeaconRend.sharedMaterial = matBeaconAmber;
            }

            if (prevStatus == MissionStatus.Active && (State.Status == MissionStatus.Victory || State.Status == MissionStatus.Defeat))
            {
                resultDismissed = false;
                if (ActiveDef.IsCampaign) SquadCampaignSystem.Instance?.FinishBattle(State.Status == MissionStatus.Victory, SecondaryState.Completed);
                dir?.Notice?.Invoke(State.StatusBannerRu);
            }
        }

        // Reuse the current garrison. Only redirect on transitions, never chase the player's
        // position every tick or take control of the player, prisoners or HVT.
        private void IssueResponse(BattleDirector dir, Vector3 leadPos, CombatBrain player, in MissionTickInput input)
        {
            Vector3 target = primaryZoneWorld;
            string notice = "Резерв противника усиливает рубеж";
            bool extract = State.Response == MissionResponse.CutOff;
            switch (State.Response)
            {
                case MissionResponse.Reinforce:
                    if (ActiveDef.ObjectiveKind == MissionObjectiveKind.WaveDefense ||
                        ActiveDef.ObjectiveKind == MissionObjectiveKind.AmbushCasevac)
                    {
                        // Attack the far edge of a compact defense rather than piling onto its centre.
                        target.z += (State.CurrentWave % 2 == 0 ? -1f : 1f) * ActiveDef.CaptureRadiusM * 0.75f;
                        notice = "Противник заходит с края периметра";
                    }
                    break;
                case MissionResponse.Intercept:
                    target = leadPos;
                    notice = "Резерв выдвигается на перехват фланга";
                    break;
                case MissionResponse.GuardLastTarget:
                    for (int i = 0; i < demoTargets.Count; i++)
                        if (!demoTargets[i].Destroyed) target = demoTargets[i].WorldPos;
                    notice = "Охрана стягивается к последней цели";
                    break;
                case MissionResponse.CutOff:
                    target = extractZoneWorld;
                    break;
                case MissionResponse.RetakeSector:
                    int zone = input.Zone1Owner == 0 ? 1 : (input.Zone0Owner == 0 ? 0 : 2);
                    target = domZonePos[zone];
                    notice = $"Противник контратакует в секторе {(char)('A' + zone)}";
                    break;
                case MissionResponse.Counterattack:
                    notice = "Противник стягивает силы к цели";
                    break;
            }
            if (NavMesh.SamplePosition(target, out NavMeshHit hit, 3f, -1)) target = hit.position;
            int limit = State.Stage == MissionStage.Secure ? 4 : 2;
            int ordered = 0;
            var all = CombatBrain.All;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                CombatBrain b = all[i];
                if (b == null || !b.Alive || b == player || b == hvtBrain || b.Captive != CombatBrain.Captivity.None) continue;
                if (b.Team == 1 && ordered < limit) ordered++;
                else if (!extract || b.Team != 0) continue;
                b.Objective = target;
                b.HasObjective = true;
                b.Attack = true;
            }
            if (ordered > 0 && !extract) dir?.Notice?.Invoke(notice);
        }

        // Keeps the defended zone manned: the nearest free defender replaces a fallen guard.
        private void KeepZoneManned(CombatBrain player)
        {
            if (Time.time < nextGarrisonAt) return;
            nextGarrisonAt = Time.time + 1.5f;
            garrison.Clear();
            garrisonMen.Clear();
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || !b.Alive || b.Team != 0) continue;
                Vector3 p = TacticalCombatManager.SafePos(b);
                if (!IsFinite(p)) continue;
                bool ordered = Time.time - b.PlayerOrderedAt < 60f;
                // The base game sends a man to attack from the team base when his duty changes in battle.
                if (b.Attack && !ordered && b != player)
                {
                    b.Attack = false;
                    b.HomeBase = p;
                    b.HasHome = true;
                    b.HoldRadius = ZoneGarrisonModel.PostRadiusM;
                }
                garrisonMen.Add(b);
                garrison.Add(new GarrisonSoldier
                {
                    GuardsZone = !b.Attack && b.HasHome && IsWithinZone(b.HomeBase, primaryZoneWorld, 1.5f),
                    Available = b != player && !ordered && b.Captive == CombatBrain.Captivity.None && b.Current != CombatBrain.Mode.Down && b.Fighter,
                    DistanceM = Vector3.Distance(p, primaryZoneWorld)
                });
            }
            int next = ZoneGarrisonModel.PickReplacement(garrison);
            if (next < 0) return;
            CombatBrain man = garrisonMen[next];
            GuardZone(man);
            man.Ordered();
        }

        private void GuardZone(CombatBrain b)
        {
            b.Attack = false;
            b.HomeBase = primaryZoneWorld;
            b.HasHome = true;
            b.HoldRadius = ZoneGarrisonModel.GuardRadius(ActiveDef.CaptureRadiusM);
        }

        private static bool IsWithinZone(Vector3 a, Vector3 b, float radius)
        {
            if (!IsFinite(a) || !IsFinite(b) || !IsFinite(radius) || radius < 0f) return false;
            float dy = Mathf.Abs(a.y - b.y);
            if (dy > 1.8f) return false; // Keeps ground floor & 2nd floor strictly separate!
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return (dx * dx + dz * dz) <= (radius * radius);
        }

        private static float FlatAndVertDist(Vector3 a, Vector3 b)
        {
            if (!IsFinite(a) || !IsFinite(b)) return 999f;
            float dy = Mathf.Abs(a.y - b.y);
            if (dy > 1.8f) return 999f; // Keeps ground floor & 2nd floor strictly separate!
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static int ResolveDomOwner(int a, int b)
        {
            if (a > b) return 0;
            if (b > a) return 1;
            return -1;
        }

        private void UpdateDomBeaconColor(int idx, int owner)
        {
            Renderer r = domZoneRends[idx];
            if (r == null) return;
            r.sharedMaterial = owner == 0 ? matBeaconBlue : (owner == 1 ? matBeaconRed : matBeaconAmber);
        }

        private static CombatBrain FindLeadAlly()
        {
            var all = CombatBrain.All;
            CombatBrain fallback = null;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || !b.Alive || b.Team != 0) continue;
                if (b.Duty == CombatBrain.Role.Commander) return b;
                if (fallback == null) fallback = b;
            }
            return fallback;
        }

        private void EnsureBeaconMaterials()
        {
            Shader sh = Shader.Find("Unlit/Color");
            if (sh == null) sh = Shader.Find("Standard");
            if (sh == null) return;

            Material Make(string n, Color c)
            {
                var m = new Material(sh) { name = n, color = c, hideFlags = HideFlags.HideAndDontSave };
                return m;
            }
            if (matBeaconAmber == null) matBeaconAmber = Make("MissionBeacon_Amber", new Color(0.95f, 0.72f, 0.14f, 1f));
            if (matBeaconGreen == null) matBeaconGreen = Make("MissionBeacon_Green", new Color(0.20f, 0.88f, 0.36f, 1f));
            if (matBeaconRed == null) matBeaconRed = Make("MissionBeacon_Red", new Color(0.92f, 0.22f, 0.20f, 1f));
            if (matBeaconBlue == null) matBeaconBlue = Make("MissionBeacon_Blue", new Color(0.24f, 0.56f, 0.96f, 1f));
            if (matDemoCrate == null) matDemoCrate = Make("MissionDemoCrate", new Color(0.76f, 0.56f, 0.16f, 1f));
        }

        private void DestroyBeaconMaterials()
        {
            void Kill(ref Material m) { if (m != null) { Destroy(m); m = null; } }
            Kill(ref matBeaconAmber);
            Kill(ref matBeaconGreen);
            Kill(ref matBeaconRed);
            Kill(ref matBeaconBlue);
            Kill(ref matDemoCrate);
        }

        // Hook SandboxEditor's native green "▶ СТАРТ (F2)" and "РЕДАКТОР (F2)" buttons
        // so custom tactical missions start & reset seamlessly just like native missions!
        [HarmonyPatch(typeof(SandboxEditor), "StartFight")]
        private static class Patch_SandboxEditor_StartFight_Mission
        {
            private static bool Prefix()
            {
                if (Instance != null && Instance.IsMissionActive)
                {
                    if (Instance.IsAwaitingStart)
                    {
                        Instance.BeginMissionCombat(possessLead: true);
                    }
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(SandboxEditor), "BackToSetup")]
        private static class Patch_SandboxEditor_BackToSetup_Mission
        {
            private static bool Prefix()
            {
                if (Instance != null && Instance.placement.IsPreparing) return false;
                if (Instance != null && Instance.IsMissionActive && !Instance.IsAwaitingStart)
                {
                    Instance.ResetCurrentMissionToSetup();
                    return false;
                }
                return true;
            }
        }
    }
}
