using System;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Logging;
using DummyWarMod.Audio;
using DummyWarMod.Autopilot;
using DummyWarMod.CameraFx;
using DummyWarMod.Civilians;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Maps;
using DummyWarMod.Missions;
using DummyWarMod.Optimization;
using DummyWarMod.Tactics;
using DummyWarMod.Tactics.TerminalBallistics;
using DummyWarMod.TestLab;
using DummyWarMod.UI;
using DummyWarMod.Weapons;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.dummywar.ultimatemod";
        public const string PluginName = "DummyWar Ultimate Pack (Optimization + Arsenal + Bone/Organ Anatomy + Through-Holes + Real Audio + Tactical AI + TestLab)";
        public const string PluginVersion = "2.6.0";

        public static ManualLogSource Log { get; private set; }
        private Harmony harmony;
        private GameObject runtimeHost;
        private TestLabErrorListener errorListener;

        private void Awake()
        {
            Log = Logger;
            try
            {
                // Determine the explicit CLI mode before touching the normal plugin Config.
                // Invalid explicit test requests must be isolated too, then fail in the parser.
                string[] commandLine = Environment.GetCommandLineArgs();
                if (TestLabCliMode.IsAutoRunRequested(commandLine))
                {
                    string transientPath = Path.Combine(Path.GetTempPath(), "DummyWar_TestLab_" + Guid.NewGuid().ToString("N") + ".cfg");
                    var transientConfig = new BepInEx.Configuration.ConfigFile(transientPath, false)
                    {
                        SaveOnConfigSet = false
                    };
                    ModConfig.Init(transientConfig, persist: false);
                    Log.LogInfo("[AI_TEST_LAB] Explicit CLI run: isolated nonpersistent mod configuration initialized (defaults + test overrides).");
                }
                else
                {
                    ModConfig.Init(Config);
                }

                string gameRootDir = Paths.GameRootPath;
                TestLabConfig.ParseCommandLine(gameRootDir, commandLine);

                errorListener = new TestLabErrorListener();
                BepInEx.Logging.Logger.Listeners.Add(errorListener);

                RunStartupStep("Plugin.ValidateStartupReflection", () => ModDiagnostics.ValidateStartupReflection());

                string pluginDir = Path.GetDirectoryName(Info?.Location);
                if (string.IsNullOrEmpty(pluginDir)) pluginDir = Paths.PluginPath;

                string modelsDir = Path.Combine(pluginDir, "Models");
                ObjMeshLoader.ModelsDir = modelsDir;
                ExternalWeaponMeshLoader.AssetsRootDir = Path.Combine(pluginDir, "Assets");
                RunStartupStep("Plugin.InitModelsDir", () =>
                {
                    Directory.CreateDirectory(modelsDir);
                    EnsureModelsReadme(modelsDir);
                });

                string voicesDir = Path.Combine(pluginDir, "Audio", "Voices");
                VoiceSoundManager.VoicesDir = voicesDir;
                RunStartupStep("Plugin.InitVoicesDir", () => Directory.CreateDirectory(voicesDir));

                string sfxDir = Path.Combine(pluginDir, "Audio", "SFX");
                TacticalAcousticsEngine.SfxRootDir = sfxDir;
                RunStartupStep("Plugin.InitSfxDir", () => Directory.CreateDirectory(sfxDir));

                RunStartupStep("Plugin.InitWeaponLoadoutStore", () => WeaponLoadoutStore.Init(Paths.ConfigPath));
                RunStartupStep("Plugin.RegisterCustomWeapons", CustomWeaponRegistry.RegisterAll);

                string weaponsAudioDir = Path.Combine(pluginDir, "Audio", "Weapons");
                WeaponAudioManager.WeaponsDir = weaponsAudioDir;
                RunStartupStep("Plugin.InitWeaponAudio", () =>
                {
                    Directory.CreateDirectory(weaponsAudioDir);
                    WeaponAudioManager.Initialize();
                });

                RunStartupStep("Plugin.RegisterTestRoomMap", TestRoomBuilder.RegisterInSceneFlowMaps);
                RunStartupStep("Plugin.RegisterCustomVehicles", NativeCustomVehiclePatches.EnsureRegisteredInEditor);

                harmony = new Harmony(PluginGuid);
                harmony.PatchAll(typeof(Plugin).Assembly);

                runtimeHost = new GameObject("DummyWarMod_Runtime");
                DontDestroyOnLoad(runtimeHost);
                runtimeHost.hideFlags = HideFlags.HideAndDontSave;

                if (!TestLabConfig.IsHeadless)
                {
                    runtimeHost.AddComponent<RenderScaleSystem>();
                    runtimeHost.AddComponent<WeaponModSystem>();
                    runtimeHost.AddComponent<RangefinderHud>();
                    runtimeHost.AddComponent<WeaponCameraController>();
                    runtimeHost.AddComponent<AutopilotManager>();
                    runtimeHost.AddComponent<ModUI>();
                    runtimeHost.AddComponent<OperatorLoadoutUI>();
                    runtimeHost.AddComponent<ContextualRadialMenu>();
                    runtimeHost.AddComponent<TacticalFieldGuideUI>();
                    runtimeHost.AddComponent<TacticalAcousticsEngine>();
                    runtimeHost.AddComponent<SupersonicCrackSystem>();
                    runtimeHost.AddComponent<BattlefieldVfxSystem>();
                    runtimeHost.AddComponent<AtmosphericVisualsSystem>();
                    runtimeHost.AddComponent<FirstPersonWeaponVisualsSystem>();
                }
                runtimeHost.AddComponent<FootstepAudioSystem>();
                runtimeHost.AddComponent<OptimizationManager>();
                runtimeHost.AddComponent<MapOptimizer>();
                runtimeHost.AddComponent<WeaponDropPickupSystem>();
                runtimeHost.AddComponent<WeaponAmmoSystem>();
                runtimeHost.AddComponent<FlashbangSystem>();
                runtimeHost.AddComponent<BodyDeformationSystem>();
                runtimeHost.AddComponent<LocalFlinchController>();
                runtimeHost.AddComponent<WallBloodDecalPool>();
                runtimeHost.AddComponent<DynamicBloodAndDamageSystem>();
                runtimeHost.AddComponent<AnatomyStructuralSystem>();
                runtimeHost.AddComponent<DeepAnatomyVisualSystem>();
                runtimeHost.AddComponent<DeepPhysiologyRuntime>();
                runtimeHost.AddComponent<SeveredStumpBleederSystem>();
                AnatomyZoneCollider.EnsureLayerIsolation();
                runtimeHost.AddComponent<VoiceSoundManager>();
                runtimeHost.AddComponent<TacticalCombatManager>();
                runtimeHost.AddComponent<CivilianManager>();
                runtimeHost.AddComponent<PlayerSandboxController>();
                runtimeHost.AddComponent<TestRoomBuilder>();
                runtimeHost.AddComponent<MissionDirector>();
                runtimeHost.AddComponent<SquadCampaignSystem>();
                runtimeHost.AddComponent<PhysicalDragAndCrawlSystem>();
                runtimeHost.AddComponent<TacticalWeaponFeelSystem>();
                runtimeHost.AddComponent<TacticalLeanSystem>();
                runtimeHost.AddComponent<UI.HitDirectionHud>();
                runtimeHost.AddComponent<TacticalVehicleSystem>();
                runtimeHost.AddComponent<TacticalMinefieldSystem>();
                runtimeHost.AddComponent<SmokeConcealmentSystem>();
                runtimeHost.AddComponent<TacticalEquipmentSystem>();
                runtimeHost.AddComponent<AdvancedWeaponRealismSystem>();
                runtimeHost.AddComponent<SquadTacticsExtSystem>();
                runtimeHost.AddComponent<CombatImmersionSystem>();
                runtimeHost.AddComponent<PerformanceGovernorSystem>();
                runtimeHost.AddComponent<DummyWarMod.Optimization.FrameWarmupSystem>();
                runtimeHost.AddComponent<AirSupportSystem>();
                runtimeHost.AddComponent<FragmentationRuntimeSystem>();
                runtimeHost.AddComponent<FpvDroneSystem>();
                runtimeHost.AddComponent<FireSpreadSystem>();
                runtimeHost.AddComponent<AtgmSystem>();
                runtimeHost.AddComponent<CombatStaminaSystem>();
                runtimeHost.AddComponent<TacticalMinimapSystem>();
                runtimeHost.AddComponent<AirdropSupplySystem>();
                runtimeHost.AddComponent<TacticalPingSystem>();
                runtimeHost.AddComponent<NightVisionSystem>();
                runtimeHost.AddComponent<UnderbarrelLauncherSystem>();
                runtimeHost.AddComponent<BallisticShieldSystem>();
                runtimeHost.AddComponent<TacticalSupportSystem>();
                runtimeHost.AddComponent<DynamicWeatherAndAcousticsSystem>();
                runtimeHost.AddComponent<DummyWarMod.CameraTools.DirectorCameraSystem>();
                var opSys = runtimeHost.AddComponent<OperatorLoadoutSystem>();
                RunStartupStep("Plugin.InitOperatorLoadout", () => opSys.InitializeStore(Paths.ConfigPath));
                if (!TestLabConfig.IsHeadless)
                {
                    var qbUi = runtimeHost.AddComponent<QuickBattleConstructorUI>();
                    RunStartupStep("Plugin.InitQuickBattlePresets", () => qbUi.InitializePresets(Paths.ConfigPath));
                }
                runtimeHost.AddComponent<TestLabRunner>();

                string reflSummary = ModDiagnostics.ReflectionHealthy
                    ? $"Reflection={ModDiagnostics.VerifiedBindingsCount}/{ModDiagnostics.VerifiedBindingsCount}"
                    : $"Reflection=DEGRADED(crit={ModDiagnostics.CriticalMissingCount},opt={ModDiagnostics.NonCriticalMissingCount})";
                string rustSummary = DummyWarMod.Simulation.NativeRustBridge.IsAvailable
                    ? $"NativeRust=ON(v{DummyWarMod.Simulation.NativeRustBridge.NativeVersion})"
                    : "NativeRust=FALLBACK(C#)";
                Log.LogInfo($"{PluginName} v{PluginVersion} loaded! Headless={TestLabConfig.IsHeadless} AutoTest={TestLabConfig.AutoRunEnabled} {reflSummary} {rustSummary} Lighting={ModConfig.LightingMode.Value} JamMode={ModConfig.WeaponJamMode.Value} | Keys: {ModConfig.MenuKey.Value}=Menu, {ModConfig.WorkbenchKey.Value}=Arsenal/Mods/Cheats, {ModConfig.AutopilotKey.Value}=Autopilot, {ModConfig.PrisonerCommandKey.Value}=Prisoners, {ModConfig.SquadCommandKey.Value}=Squad, V=GunCam, {ModConfig.DropWeaponKey.Value}=DropGun, {ModConfig.PickupWeaponKey.Value}=PickupGun, R=ClearJam, {ModConfig.FlashlightKey.Value}=Light, {ModConfig.LaserKey.Value}=Laser, {ModConfig.ThermalModeKey.Value}=Thermal");
            }
            catch (Exception ex)
            {
                Log.LogError($"Failed to initialize {PluginName}: {ex}");
            }
        }

        private void OnDestroy()
        {
            if (runtimeHost != null)
            {
                try
                {
                    Destroy(runtimeHost);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("Plugin.OnDestroy.RuntimeHost", ex);
                }
                runtimeHost = null;
            }

            if (harmony != null)
            {
                try
                {
                    harmony.UnpatchSelf();
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("Plugin.OnDestroy.Harmony", ex);
                }
                harmony = null;
            }

            if (errorListener != null)
            {
                try
                {
                    BepInEx.Logging.Logger.Listeners.Remove(errorListener);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("Plugin.OnDestroy.ErrorListener", ex);
                }
                errorListener = null;
            }
        }

        private static void RunStartupStep(string stepKey, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught(stepKey, ex);
            }
        }

        private static void EnsureModelsReadme(string modelsDir)
        {
            string readme = Path.Combine(modelsDir, "README.txt");
            if (File.Exists(readme)) return;
            string text =
                "DummyWar Ultimate Mod — Custom .OBJ Attachment Models\r\n" +
                "=====================================================\r\n" +
                "Drop any Wavefront .obj mesh (in meters, barrel pointing along +Z, up along +Y)\r\n" +
                "with one of the names below to override the built-in 3D attachment mesh:\r\n\r\n" +
                "Optics:\r\n" +
                "  optic_tritium.obj, optic_microt2.obj, optic_eotech.obj, optic_okp7.obj,\r\n" +
                "  optic_rmr.obj, optic_acog.obj, optic_razor.obj, optic_pso1.obj,\r\n" +
                "  optic_leupold.obj, optic_nightforce.obj, optic_thermal.obj, optic_nvg.obj\r\n\r\n" +
                "Muzzles:\r\n" +
                "  muzzle_suppressor_socom.obj, muzzle_suppressor_heavy.obj,\r\n" +
                "  muzzle_compensator_dtk.obj, muzzle_flashhider.obj\r\n";
            File.WriteAllText(readme, text, new UTF8Encoding(false));
        }
    }
}
