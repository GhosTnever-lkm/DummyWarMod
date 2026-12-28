using System;
using BepInEx.Configuration;
using DummyWarMod.Diagnostics;
using UnityEngine;

namespace DummyWarMod
{
    public static class ModConfig
    {
        // --- Hotkeys (100% English, zero conflicts with vanilla Keys.Defaults) ---
        public static ConfigEntry<int> KeybindLayoutVersion;
        public static ConfigEntry<KeyCode> MenuKey;
        public static ConfigEntry<KeyCode> WorkbenchKey;
        public static ConfigEntry<KeyCode> AutopilotKey;
        public static ConfigEntry<KeyCode> FlashlightKey;
        public static ConfigEntry<KeyCode> LaserKey;
        public static ConfigEntry<KeyCode> ThermalModeKey;
        public static ConfigEntry<KeyCode> PrisonerCommandKey;
        public static ConfigEntry<KeyCode> SquadCommandKey;
        public static ConfigEntry<KeyCode> DropWeaponKey;
        public static ConfigEntry<KeyCode> PickupWeaponKey;
        public static ConfigEntry<KeyCode> XRayToggleKey;
        public static ConfigEntry<bool> EnableEnhancedLean;
        public static ConfigEntry<bool> LeanToggleMode;
        public static ConfigEntry<float> LeanSpeedMultiplier;
        public static ConfigEntry<float> LeanDepthMultiplier;

        // --- Tactical Combat & AI Overhaul ---
        public static ConfigEntry<bool> EnableSuppressionOverhaul;
        public static ConfigEntry<bool> EnableMoraleSystem;
        public static ConfigEntry<bool> EnableMedicalOverhaul;
        public static ConfigEntry<bool> EnablePrisonerOverhaul;
        public static ConfigEntry<bool> HumanePrisonerEscort;
        public static ConfigEntry<bool> EnableTacticalCoordination;
        public static ConfigEntry<bool> EnablePlayerSquadCommands;
        public static ConfigEntry<bool> EnableBallisticsOverhaul;
        public static ConfigEntry<bool> EnablePhysicalAnatomyBallistics;
        public static ConfigEntry<bool> EnableAntiStuckAndNavFixes;
        public static ConfigEntry<bool> EnableRealisticLethality;
        public static ConfigEntry<bool> EnableHitReactionsAndSmartBandage;
        public static ConfigEntry<bool> EnableDetailedWoundAnimations;
        public static ConfigEntry<bool> EnableFakeSurrenderPerfidy;
        public static ConfigEntry<bool> EnableDeepAnatomy;
        public static ConfigEntry<bool> EnableBodyDeformation;
        public static ConfigEntry<bool> EnableBlastDismemberment;
        public static ConfigEntry<bool> EnableEnhancedDeathPhysics;
        public static ConfigEntry<bool> EnableRagdollPhysicsOverhaul;
        public static ConfigEntry<bool> EnableDynamicBloodAndDamage;
        public static ConfigEntry<bool> EnableStructuralAnatomyOverhaul;
        public static ConfigEntry<bool> EnableFriendlyDeserterResponse;
        public static ConfigEntry<bool> EnableEnhancedTracers;
        public static ConfigEntry<int> TracerFrequencyBoost; // 1 = Vanilla, 2 = Enhanced (~50% + player), 3 = High (~75%)
        public static ConfigEntry<bool> EnableMaterialImpactVfx;
        public static ConfigEntry<bool> EnableVoiceOverhaul;
        public static ConfigEntry<float> VoiceVolume;
        public static ConfigEntry<bool> VoiceLazyLoad;

        // --- Camera, Weapons & Civilians ---
        public static ConfigEntry<bool> EnableGunCamera;
        public static ConfigEntry<int> GunCameraMount; // 0 = Top Rail, 1 = Side Barrel, 2 = Under Barrel
        public static ConfigEntry<int> LabyrinthSeed;
        public static ConfigEntry<bool> EnableLooseProps;
        public static ConfigEntry<bool> ShowHitDirection;
        public static ConfigEntry<bool> ShowFormationWindHud;
        public static ConfigEntry<bool> EnableSideCamera;
        public static ConfigEntry<int> SideCameraSide; // 1 = Right, -1 = Left
        public static ConfigEntry<bool> SideCameraBodycamEffect;
        public static ConfigEntry<bool> EnableRearViewCamera;
        public static ConfigEntry<bool> EnableWeaponDropPickup;
        public static ConfigEntry<bool> EnableContextualRadialMenu;
        public static ConfigEntry<bool> ShowRadialTargetHint;
        public static ConfigEntry<bool> EnableRadialSlowMo;
        public static ConfigEntry<float> RadialSlowMoScale;
        public static ConfigEntry<string> UiLanguage;
        public static ConfigEntry<string> RadialQuickTapEnemy;
        public static ConfigEntry<string> RadialQuickTapPrisoner;
        public static ConfigEntry<string> RadialQuickTapAlly;
        public static ConfigEntry<string> RadialQuickTapDoor;
        public static ConfigEntry<string> RadialQuickTapEnvironment;
        public static ConfigEntry<bool> RadialOnboardingShown;
        public static ConfigEntry<int> MapOptimizationLevel; // 0 = Off, 1 = Balanced (No Far Smoke), 2 = Aggressive (Max FPS)
        public static ConfigEntry<int> LightingMode;         // 0 = Day, 1 = Dusk/Twilight, 2 = Night

        // --- Large-Scale Physics & AI LOD ---
        public static ConfigEntry<bool> EnablePhysicsAiLod;
        public static ConfigEntry<int> MaxActiveRagdolls;
        public static ConfigEntry<int> MaxActiveCorpses;
        public static ConfigEntry<int> RamLimitMb;

        // --- 3D Render Scale (Sharp UI!) ---
        public static ConfigEntry<float> RenderScale;          // 0.25 .. 1.00 (1.0 = native)
        public static ConfigEntry<int> RenderTargetHeight;     // 0 = use RenderScale%, else fixed 3D vertical height e.g. 360, 480, 540, 720, 900
        public static ConfigEntry<int> UpscaleFilter;          // 0 = Bilinear (smooth), 1 = Point (crisp pixel)
        public static ConfigEntry<bool> KeepNativeUiResolution;// Default TRUE: screen & UI ALWAYS stay at native monitor resolution (crisp text!), lower resolutions scale ONLY 3D!

        // --- Scope & Post-Processing ---
        public static ConfigEntry<int> ScopeResolution;        // 192..1024 (presets: 256, 384, 512, 768, 1024)
        public static ConfigEntry<bool> ScopeMsaa;             // false = faster PiP scope
        public static ConfigEntry<int> UltraLookMode;          // 0 = Vanilla, 1 = Fast (Color Only), 2 = Off, 3 = Smart (Micro-Bloom + Crisp)
        public static ConfigEntry<bool> EnableOneShotSkyReflections;
        public static ConfigEntry<bool> EnableAtmosphericVolumetrics;
        public static ConfigEntry<bool> EnableFirstPersonPolish;
        public static ConfigEntry<int> ColorGradingProfile;    // 0 = TacticalRealism, 1 = CinematicContrast, 2 = ColdBodycam, 3 = Vanilla

        // --- Shadows & Lighting ---
        public static ConfigEntry<int> ShadowMode;             // 0 = Off, 1 = Hard, 2 = Soft, 3 = Vanilla
        public static ConfigEntry<float> ShadowDistance;       // 0 .. 180 (-1 = Vanilla)
        public static ConfigEntry<int> ShadowCascades;         // 0, 2, 4 (-1 = Vanilla)
        public static ConfigEntry<bool> DisableDynamicLights;  // Muzzle/Fire/NearLamp point lights
        public static ConfigEntry<bool> DisableReflectionProbe;// Stops Atmosphere realtime cubemap probes

        // --- Geometry & Rendering ---
        public static ConfigEntry<int> MsaaLevel;              // 0, 2, 4
        public static ConfigEntry<float> LodBias;              // 0.35 .. 1.5
        public static ConfigEntry<bool> WeaponModelLod;
        public static ConfigEntry<float> FarClipPlane;         // 200 .. 1500 (0 = Vanilla)
        public static ConfigEntry<float> DetailDistanceScale;  // 0.25 .. 1.25 (scales Detail.Near)
        public static ConfigEntry<bool> HideGrassAndWeeds;     // Hides small ground grass/weeds/leaves
        public static ConfigEntry<bool> EnablePbrArenaMaterials; // 128x128 normal maps + rain wetness + Contact AO on mod arenas

        // --- Blood, Gore & Particles ---
        public static ConfigEntry<int> BloodFieldAtlas;        // 0 = Off, 1024, 2048, 4096
        public static ConfigEntry<int> BloodSimDivisor;        // 1 = Vanilla, 2 = Half, 4 = Quarter, 0 = Off
        public static ConfigEntry<float> BloodDropletScale;    // 0 .. 1.0
        public static ConfigEntry<int> FleshDamageMode;        // 0 = Off, 1 = Light (throttled), 2 = Full
        public static ConfigEntry<int> FootprintThrottle;      // 0 = Off, 1 = Vanilla, 4 = 4x slower
        public static ConfigEntry<float> ShellCasingRate;      // 0 .. 1.0
        public static ConfigEntry<float> ImpactEffectsRate;    // 0.2 .. 1.0
        public static ConfigEntry<bool> DisableDecorVfx;       // Birds, distant smoke, room dust, distant war
        public static ConfigEntry<int> VfxQualityMode;         // 0 = AutoZeroLoss, 1 = UltraRealism, 2 = LightFast, 3 = VanillaOff
        public static ConfigEntry<bool> EnablePersistentBattleScars; // GPU-instanced blast scorch marks & expanded shot decals

        // --- CPU: Physics, Ragdolls & AI ---
        public static ConfigEntry<int> RagdollSolverPreset;    // 0 = Vanilla (48/12), 1 = Balanced (24/6->10/3), 2 = Performance (16/4->6/2), 3 = UltraFPS (10/2->4/1)
        public static ConfigEntry<int> PhysicsTickHz;          // 50 (Vanilla), 40, 33
        public static ConfigEntry<int> DistantAiThrottle;      // 0 = Vanilla, 1 = Balanced, 2 = Aggressive
        public static ConfigEntry<bool> FastCorpseCleanup;     // Aggressively freezes/statics corpses faster
        public static ConfigEntry<int> CorpseDurationMigrationVersion;
        public static ConfigEntry<float> CorpseTangibleDurationSec; // Seconds corpses remain tangible (with colliders) before becoming intangible static (default 60s = 1 min)
        public static ConfigEntry<bool> ShowPerfHud;           // Compact live FPS/ms/Res HUD

        // --- Autopilot Bot ---
        public static ConfigEntry<int> BotSkillPreset;         // 0 = Tactical, 1 = Pro (Recommended), 2 = Ace
        public static ConfigEntry<bool> BotAutoHeal;
        public static ConfigEntry<bool> BotAutoGrenades;
        public static ConfigEntry<bool> BotAntiDrone;
        public static ConfigEntry<bool> BotPlayObjectives;
        public static ConfigEntry<bool> BotShowStatusHud;

        // --- Weapons ---
        public static ConfigEntry<bool> AutoApplySavedAttachments;
        public static ConfigEntry<int> DefaultThermalPalette;  // 0 = WhiteHot, 1 = BlackHot, 2 = IronAmber
        public static ConfigEntry<int> WeaponJamMode;          // 0 = Off, 1 = Rare, 2 = Realism

        public static event Action OnOptimizationChanged;
        private static ConfigFile configFile;
        private static bool configPersistenceEnabled = true;

        public static void Init(ConfigFile cfg, bool persist = true)
        {
            configFile = cfg;
            configPersistenceEnabled = persist;
            bool prevSave = cfg.SaveOnConfigSet;
            cfg.SaveOnConfigSet = false;
            try
            {
                BindAll(cfg);
            }
            finally
            {
                cfg.SaveOnConfigSet = configPersistenceEnabled && prevSave;
                SafeSave(cfg);
            }
        }

        private static void SafeSave(ConfigFile cfg)
        {
            if (cfg == null || !configPersistenceEnabled) return;
            try { cfg.Save(); }
            catch (Exception ex) { Plugin.Log?.LogWarning($"[Config] Deferred save skipped (file busy): {ex.Message}"); }
        }

        private static void BindAll(ConfigFile cfg)
        {
            KeybindLayoutVersion = cfg.Bind("Hotkeys", "KeybindLayoutVersion", 0, "Internal hotkey layout migration version (3 = conflict-free English letter layout without F-keys)");
            MenuKey = cfg.Bind("Hotkeys", "ModMenuKey", KeyCode.P, "Open Mod Menu: Optimization, Combat, Test Lab & Hotkeys (P)");
            WorkbenchKey = cfg.Bind("Hotkeys", "WeaponWorkbenchKey", KeyCode.O, "Open Arsenal, Weapon Modding, Healing & Spawn Menu (O)");
            AutopilotKey = cfg.Bind("Hotkeys", "AutopilotToggleKey", KeyCode.L, "Toggle Smart Autopilot Bot ON/OFF (L)");
            FlashlightKey = cfg.Bind("Hotkeys", "FlashlightToggleKey", KeyCode.J, "Toggle attached Tactical Flashlight (J)");
            LaserKey = cfg.Bind("Hotkeys", "LaserToggleKey", KeyCode.K, "Toggle attached Tactical Laser / IR (K)");
            ThermalModeKey = cfg.Bind("Hotkeys", "ThermalPaletteKey", KeyCode.I, "Cycle Thermal Scope palette: White-Hot / Black-Hot / Amber (I)");
            PrisonerCommandKey = cfg.Bind("Hotkeys", "PrisonerCommandKey", KeyCode.Y, "Demand enemy surrender / open prisoner command menu (Y)");
            SquadCommandKey = cfg.Bind("Hotkeys", "SquadCommandKey", KeyCode.U, "Open player squad tactical command menu (U — free, no conflict with T SlowMotion)");
            DropWeaponKey = cfg.Bind("Hotkeys", "DropWeaponKey", KeyCode.M, "Drop / throw currently held weapon onto the ground (M)");
            PickupWeaponKey = cfg.Bind("Controls", "PickupWeaponKey", KeyCode.T, "Dedicated weapon/supply pickup key (default T; set None to follow game Use key unless conflicting with Lean Q/E)");
            XRayToggleKey = cfg.Bind("Features", "XRayToggleKey", KeyCode.F11, "Toggle multi-target Anatomy X-Ray (nearest 8 living & dead soldiers within 25m)");
            EnableEnhancedLean = cfg.Bind("Controls", "EnableEnhancedLean", true, "Responsive, deeper tactical peeking/leaning (Q/E) in 1st & 3rd person with wall SphereCast safety and zero ADS optic parallax");
            LeanToggleMode = cfg.Bind("Controls", "LeanToggleMode", false, "Toggle Q/E lean mode instead of Hold (auto-resets on sprint/prone/vehicle)");
            LeanSpeedMultiplier = cfg.Bind("Controls", "LeanSpeedMultiplier", 1.0f, new ConfigDescription("Lean transition speed multiplier (0.5 = slower, 1.0 = ~0.13s crisp peek, 2.0 = ultra fast)", new AcceptableValueRange<float>(0.5f, 2.0f)));
            LeanDepthMultiplier = cfg.Bind("Controls", "LeanDepthMultiplier", 1.0f, new ConfigDescription("Lean peek depth multiplier (0.5 = subtle, 1.0 = ~45-50cm / 30 deg torso / 14 deg roll, 1.4 = deep)", new AcceptableValueRange<float>(0.5f, 1.4f)));

            // One-time migration to v3 clean English letter-only layout (no F-keys, zero vanilla conflicts)
            if (KeybindLayoutVersion.Value < 3)
            {
                MenuKey.Value = KeyCode.P;
                WorkbenchKey.Value = KeyCode.O;
                AutopilotKey.Value = KeyCode.L;
                FlashlightKey.Value = KeyCode.J;
                LaserKey.Value = KeyCode.K;
                ThermalModeKey.Value = KeyCode.I;
                PrisonerCommandKey.Value = KeyCode.Y;
                SquadCommandKey.Value = KeyCode.U;
                DropWeaponKey.Value = KeyCode.M;
                KeybindLayoutVersion.Value = 3;
            }

            EnableSuppressionOverhaul = cfg.Bind("Tactics", "EnableSuppressionOverhaul", true, "Realistic suppression: soldiers fear incoming fire, flinch, seek cover and pin prone");
            EnableMoraleSystem = cfg.Bind("Tactics", "EnableMoraleSystem", true, "Unit & squad morale: casualties, flanking and commander loss cause panic and retreat");
            EnableMedicalOverhaul = cfg.Bind("Tactics", "EnableMedicalOverhaul", true, "Differentiated wounds (arterial/venous/fracture/concussion), triage and buddy CASEVAC evacuation");
            EnablePrisonerOverhaul = cfg.Bind("Tactics", "EnablePrisonerOverhaul", true, "Realistic morale-driven surrender, prisoner capture, and player/AI escort");
            HumanePrisonerEscort = cfg.Bind("Tactics", "HumanePrisonerEscort", true, "Captors reliably escort surrendered prisoners to rear POW points instead of random execution");
            EnableTacticalCoordination = cfg.Bind("Tactics", "EnableTacticalCoordination", true, "Squad roles (Base of Fire, Flank Left/Right, Assault), killzone avoidance and CaptureMode fixes");
            EnablePlayerSquadCommands = cfg.Bind("Tactics", "EnablePlayerSquadCommands", true, "Enable quick player tactical squad commands (Follow, Hold, Suppress, Flank, Free)");
            EnableBallisticsOverhaul = cfg.Bind("Tactics", "EnableBallisticsOverhaul", true, "Transonic drag, distance energy drop, obstacle material penetration and enhanced ricochets");
            EnablePhysicalAnatomyBallistics = cfg.Bind("Tactics", "EnablePhysicalAnatomyBallistics", true, "Child AnatomyLayer trigger hitboxes (organs/bones/vessels), bone deflection, collateral penetration, energy-lost flinch & pooled exit wall blood decals");
            EnableAntiStuckAndNavFixes = cfg.Bind("Tactics", "EnableAntiStuckAndNavFixes", true, "SpatialGrid O(1) avoidance/cover, wider NavMesh sampling, dynamic path budget and anti-stuck recovery");
            EnableRealisticLethality = cfg.Bind("Tactics", "EnableRealisticLethality", true, "Realistic armor penetration & torso lethality (SVD 7.62x54R drops/kills in 1-2 torso shots instead of 4-5!)");
            EnableHitReactionsAndSmartBandage = cfg.Bind("Tactics", "EnableHitReactionsAndSmartBandage", true, "Individual personality hit reactions + forbid bots from bandaging in open fields under fire");
            EnableDetailedWoundAnimations = cfg.Bind("Tactics", "EnableDetailedWoundAnimations", true, "Procedural hit/wound animations: spinal paralysis, eyes/face, heart, femoral artery, neck, gut, chest, kidney, pelvis, arm, concussion");
            EnableFakeSurrenderPerfidy = cfg.Bind("Tactics", "EnableFakeSurrenderPerfidy", true, "Cunning/Fanatic POWs can fake surrender and ambush if not disarmed via [4]");
            EnableDeepAnatomy = cfg.Bind("Tactics", "EnableDeepAnatomy", true, "20-organ 3D anatomical simulation (spinal cord paralysis without instant death, trachea, lungs, heart, liver, spleen, kidneys, eyes, jaw, vessels)");
            EnableBodyDeformation = cfg.Bind("Tactics", "EnableBodyDeformation", true, "Localized realistic 3D bullet wound deformation, entry/exit markers, through-holes and armor dents");
            EnableBlastDismemberment = cfg.Bind("Tactics", "EnableBlastDismemberment", true, "Realistic close-range explosion dismemberment with severed limbs, 3D stumps, bone ends and arterial spray");
            EnableEnhancedDeathPhysics = cfg.Bind("Tactics", "EnableEnhancedDeathPhysics", true, "Hit-zone kinetic impulse and anatomical death profiles (CNS instant collapse, fencing spasm, thoracic crumple)");
            EnableRagdollPhysicsOverhaul = cfg.Bind("Tactics", "EnableRagdollPhysicsOverhaul", true, "Balanced ragdoll mass/CoM, compliant joint limit springs, living anti-sway stabilization & progressive corpse settling");
            EnableDynamicBloodAndDamage = cfg.Bind("BloodAndVFX", "EnableDynamicBloodAndDamage", true, "Dynamic wound depth classification, expanding clothing blood soak, moving drip trails, non-scripted physical hit torque & progressive deterioration");
            EnableStructuralAnatomyOverhaul = cfg.Bind("Tactics", "EnableStructuralAnatomyOverhaul", true, "Independent bone/joint vs soft-tissue integrity: rifle hits shatter joints into flail limbs while heavy calibers/cumulative trauma sever cleanly");
            EnableFriendlyDeserterResponse = cfg.Bind("Tactics", "EnableFriendlyDeserterResponse", true, "Allies react to surrendering comrades (commanders shout stop; fanatics/vengeful can shoot deserters with squad morale consequences)");
            EnableEnhancedTracers = cfg.Bind("BloodAndVFX", "EnableEnhancedTracers", true, "More frequent and clearly visible bullet tracers in CQB and daylight");
            TracerFrequencyBoost = cfg.Bind("BloodAndVFX", "TracerFrequencyBoost", 2, new ConfigDescription("Tracer frequency: 1 = Vanilla, 2 = Enhanced (every 2nd round + player), 3 = High", new AcceptableValueRange<int>(1, 3)));
            EnableMaterialImpactVfx = cfg.Bind("BloodAndVFX", "EnableMaterialImpactVfx", true, "Lightweight pooled surface impact puffs/clods/sparks/splinters by material (dirt, concrete, metal, wood, glass)");
            EnableVoiceOverhaul = cfg.Bind("Audio", "EnableVoiceOverhaul", true, "Realistic Russian battlefield voices & organic physiological audio (throat choking, lung coughing, spinal shock, pleas, medic calls, commander shouts) with strict anti-spam");
            VoiceVolume = cfg.Bind("Audio", "VoiceVolume", 0.92f, new ConfigDescription("Master volume multiplier for mod combat voices & physiological sounds", new AcceptableValueRange<float>(0f, 1.5f)));
            VoiceLazyLoad = cfg.Bind("Audio", "VoiceLazyLoad", true, "Decode rare/optional voice banks on demand (keeps RAM low on 8GB machines even with 500+ WAV files)");

            EnableGunCamera = cfg.Bind("Features", "EnableGunCamera", true, "Add Weapon-Mounted Gun Cam mode to the V camera cycle");
            GunCameraMount = cfg.Bind("Features", "GunCameraMount", 0, new ConfigDescription("Gun Cam mount position: 0 = Receiver Rail, 1 = Side Barrel, 2 = Under Barrel", new AcceptableValueRange<int>(0, 2)));
            ShowFormationWindHud = cfg.Bind("Features", "ShowFormationWindHud", true, "Show the top strip with squad formation and wind (plus heading when the game compass is off)");
            ShowHitDirection = cfg.Bind("Features", "ShowHitDirection", true, "Show an arc around the crosshair towards the source of incoming hits");
            EnableLooseProps = cfg.Bind("Features", "EnableLooseProps", true, "Loose boxes, canisters and barrels on mod arenas that react to bullets, explosions and soldiers");
            LabyrinthSeed = cfg.Bind("Features", "LabyrinthSeed", 0, new ConfigDescription("Labyrinth layout number (0 = new random layout every launch)", new AcceptableValueRange<int>(0, 99999)));
            EnableSideCamera = cfg.Bind("Features", "EnableSideCamera", true, "Add Side Shoulder Camera mode to the V camera cycle (Alt+V swaps Right/Left)");
            SideCameraSide = cfg.Bind("Features", "SideCameraSide", 1, new ConfigDescription("Side Shoulder Camera side: 1 = Right, -1 = Left", new AcceptableValueList<int>(-1, 1)));
            SideCameraBodycamEffect = cfg.Bind("Features", "SideCameraBodycamEffect", false, "Enable HelmetCam/Bodycam filter & REC overlay inside Side Camera (false = clean crisp image)");
            EnableRearViewCamera = cfg.Bind("Features", "EnableRearViewCamera", true, "Hold C in 3rd-person view to look behind (short tap C still rests weapon)");
            EnableWeaponDropPickup = cfg.Bind("Features", "EnableWeaponDropPickup", true, "Drop current weapon (M) and pick up ANY dropped weapon on the ground (T / PickupWeaponKey, never conflicts with Lean E/Q)");
            EnableContextualRadialMenu = cfg.Bind("Features", "EnableContextualRadialMenu", true, "Contextual Radial Interaction Menu (Hold Y) for prisoners, enemies, allies, doors, vehicles, weapons & tactics");
            ShowRadialTargetHint = cfg.Bind("Features", "ShowRadialTargetHint", true, "Show compact [Y] contextual target hint below crosshair when aiming at enemies, vehicles, prisoners, allies, or doors");
            EnableRadialSlowMo = cfg.Bind("Features", "EnableRadialSlowMo", true, "Enable tactical slow-motion while the Y radial menu is open (disable for fast real-time combat)");
            RadialSlowMoScale = cfg.Bind("Features", "RadialSlowMoScale", 0.10f, new ConfigDescription("Tactical slow-motion time scale while holding Y radial menu (0.05 = ultra slow-mo, 0.10 = deep slow-mo, 1.0 = off)", new AcceptableValueRange<float>(0.05f, 1.0f)));
            UiLanguage = cfg.Bind("Features", "UiLanguage", "ru", "Radial interaction menu language: 'ru' or 'en'");
            RadialQuickTapEnemy = cfg.Bind("RadialQuickTap", "ArmedEnemy", "Default", "Quick-tap Y action on ArmedEnemy (Default, EnemyDemandSurrender, SurrenderDropWeapon, SurrenderWarningShot, SurrenderPromiseMercy, EnemyThrowFlash, CommonPingTarget)");
            RadialQuickTapPrisoner = cfg.Bind("RadialQuickTap", "Prisoner", "Default", "Quick-tap Y action on Prisoner (Default, PowFollow, PowKneel, PowDisarm, PowInterrogate, PowBindHands, PowBandage)");
            RadialQuickTapAlly = cfg.Bind("RadialQuickTap", "Ally", "Default", "Quick-tap Y action on Ally (Default, AllyUnitFollow, AllyUnitHold, AllyTreat, AllyDragBody, AllyFollow)");
            RadialQuickTapDoor = cfg.Bind("RadialQuickTap", "Door", "Default", "Quick-tap Y action on Door (Default, DoorOpenToggle, DoorBreachKick, DoorPeekCheck, EnemyThrowFlash)");
            RadialQuickTapEnvironment = cfg.Bind("RadialQuickTap", "Environment", "Default", "Quick-tap Y action on Environment (Default, EnvBlindShoutSurrender, CommonPingTarget, EnvSquadFollow, EnvSquadHold, EnvSelfBandage)");
            RadialOnboardingShown = cfg.Bind("Features", "RadialOnboardingShown", false, "Whether the one-time tactical Y radial menu onboarding tip has been shown to the player");
            // Smoothly upgrade legacy 0.25f default to deeper 0.10f slow-mo so players have plenty of time to choose on Hold Y
            if (Mathf.Abs(RadialSlowMoScale.Value - 0.25f) < 0.005f)
            {
                RadialSlowMoScale.Value = 0.10f;
            }
            MapOptimizationLevel = cfg.Bind("Rendering", "MapOptimizationLevel", 1, new ConfigDescription("Map Optimization: 0 = Off, 1 = Balanced (remove distant smoke/ash/birds/room dust + tiny shadows), 2 = Aggressive (also cull distant city/panorama clutter/grass)", new AcceptableValueRange<int>(0, 2)));
            LightingMode = cfg.Bind("Rendering", "LightingMode", 0, new ConfigDescription("Battlefield lighting preset: 0 = Day, 1 = Dusk/Twilight, 2 = Night", new AcceptableValueRange<int>(0, 2)));

            EnablePhysicsAiLod = cfg.Bind("LargeScaleOpt", "EnablePhysicsAiLod", true, "Dynamic distance & crowd-based PhysX ragdoll LOD, AI tick throttling and active object budgets");
            MaxActiveRagdolls = cfg.Bind("LargeScaleOpt", "MaxActiveRagdolls", 0, new ConfigDescription("Max near/mid active dynamic ragdolls (0 = Auto scale by preset & RAM)", new AcceptableValueRange<int>(0, 250)));
            MaxActiveCorpses = cfg.Bind("LargeScaleOpt", "MaxActiveCorpses", 0, new ConfigDescription("Max kept corpses on map before fast cleanup (0 = Auto scale by preset & RAM)", new AcceptableValueRange<int>(0, 250)));
            RamLimitMb = cfg.Bind("LargeScaleOpt", "RamLimitMb", 2200, new ConfigDescription("Soft RAM watchdog limit in MB (triggers aggressive debris/corpse/blood trim)", new AcceptableValueRange<int>(800, 16384)));

            RenderScale = cfg.Bind("RenderScale", "Scale3D", 1.0f, new ConfigDescription("3D render scale (0.25 - 1.0). UI stays crisp at native resolution!", new AcceptableValueRange<float>(0.25f, 1.0f)));
            RenderTargetHeight = cfg.Bind("RenderScale", "TargetHeight3D", 0, new ConfigDescription("Fixed 3D vertical resolution (0=Use Scale%, 360, 480, 540, 720, 900). UI stays native!", new AcceptableValueRange<int>(0, 2160)));
            UpscaleFilter = cfg.Bind("RenderScale", "UpscaleFilter", 0, new ConfigDescription("0 = Bilinear (smooth), 1 = Point (sharp retro)", new AcceptableValueRange<int>(0, 1)));
            KeepNativeUiResolution = cfg.Bind("RenderScale", "KeepNativeUiResolution", true, "Keep display & UI at full native monitor resolution (e.g. 1920x1080) so text NEVER blurs; lower resolutions in Graphics settings scale ONLY 3D!");

            ScopeResolution = cfg.Bind("ScopeAndPost", "ScopeResolution", 512, new ConfigDescription("PiP scope RenderTexture size (192..1024; presets: 256, 384, 512, 768, 1024)", new AcceptableValueRange<int>(192, 1024)));
            ScopeMsaa = cfg.Bind("ScopeAndPost", "ScopeMsaa", false, "Enable 2x MSAA on PiP scopes (off = faster)");
            UltraLookMode = cfg.Bind("ScopeAndPost", "UltraLookMode", 4, new ConfigDescription("0 = Vanilla (SSAO+Bloom), 1 = Fast (Color Only), 2 = Off, 3 = Smart Micro-Bloom, 4 = SSAO Lite + Micro-Bloom (quarter resolution, adaptive)", new AcceptableValueRange<int>(0, 4)));
            EnableOneShotSkyReflections = cfg.Bind("ScopeAndPost", "EnableOneShotSkyReflections", true, "One sky-only 128px reflection capture per map/time/weather change; no periodic combat updates");
            EnableAtmosphericVolumetrics = cfg.Bind("ScopeAndPost", "EnableAtmosphericVolumetrics", true, "Low-cost flashlight cones, airborne dust, embers and sky halo");
            EnableFirstPersonPolish = cfg.Bind("ScopeAndPost", "EnableFirstPersonPolish", true, "Player weapon micro-normal/heat, peripheral visor droplets and Gen-3 NVG mask");
            ColorGradingProfile = cfg.Bind("ScopeAndPost", "ColorGradingProfile", 0, new ConfigDescription("Color grading preset: 0 = Tactical Realism, 1 = Cinematic Contrast, 2 = Cold Bodycam, 3 = Vanilla", new AcceptableValueRange<int>(0, 3)));

            ShadowMode = cfg.Bind("Shadows", "ShadowMode", 3, new ConfigDescription("0 = Off, 1 = Hard, 2 = Soft, 3 = Vanilla", new AcceptableValueRange<int>(0, 3)));
            ShadowDistance = cfg.Bind("Shadows", "ShadowDistance", -1f, new ConfigDescription("Shadow draw distance in meters (-1 = Vanilla, 0 = Off, 20..180)", new AcceptableValueRange<float>(-1f, 180f)));
            ShadowCascades = cfg.Bind("Shadows", "ShadowCascades", -1, new ConfigDescription("Shadow cascades (-1 = Vanilla, 0, 2, 4)", new AcceptableValueList<int>(-1, 0, 2, 4)));
            DisableDynamicLights = cfg.Bind("Shadows", "DisableDynamicLights", false, "Disable muzzle flash lights, flickering fire lights and near lamps");
            DisableReflectionProbe = cfg.Bind("Shadows", "DisableReflectionProbe", true, "Stop expensive realtime sky ReflectionProbe updates");

            MsaaLevel = cfg.Bind("Rendering", "MsaaLevel", 0, new ConfigDescription("Hardware MSAA (0, 2, 4)", new AcceptableValueList<int>(0, 2, 4)));
            LodBias = cfg.Bind("Rendering", "LodBias", 1.0f, new ConfigDescription("Mesh LOD bias", new AcceptableValueRange<float>(0.35f, 1.5f)));
            WeaponModelLod = cfg.Bind("Rendering", "WeaponModelLod", true, "Distance levels for weapon and attachment models: full detail up close, lighter copies on far soldiers (more FPS, same look)");
            FarClipPlane = cfg.Bind("Rendering", "FarClipPlane", 0f, new ConfigDescription("Camera far clip plane in meters (0 = Vanilla, 200..1500)", new AcceptableValueRange<float>(0f, 1500f)));
            DetailDistanceScale = cfg.Bind("Rendering", "DetailDistanceScale", 0.85f, new ConfigDescription("Scales visual detail & face/kit culling distance", new AcceptableValueRange<float>(0.25f, 1.25f)));
            HideGrassAndWeeds = cfg.Bind("Rendering", "HideGrassAndWeeds", false, "Hide small ground grass, weeds and leaves for extra FPS");
            EnablePbrArenaMaterials = cfg.Bind("Rendering", "EnablePbrArenaMaterials", true, "128x128 procedural PBR normal maps, rain wetness and GPU-instanced Contact AO on custom arenas");

            BloodFieldAtlas = cfg.Bind("BloodAndVFX", "BloodFieldAtlas", 2048, new ConfigDescription("Ground blood fluid atlas size on map load (0=Off, 1024, 2048, 4096)", new AcceptableValueList<int>(0, 1024, 2048, 4096)));
            BloodSimDivisor = cfg.Bind("BloodAndVFX", "BloodSimDivisor", 2, new ConfigDescription("Blood fluid GPU sim tick divisor (0=Off, 1=Every tick, 2=Half, 4=Quarter)", new AcceptableValueList<int>(0, 1, 2, 4)));
            BloodDropletScale = cfg.Bind("BloodAndVFX", "BloodDropletScale", 0.8f, new ConfigDescription("Blood droplet emission multiplier", new AcceptableValueRange<float>(0f, 1f)));
            FleshDamageMode = cfg.Bind("BloodAndVFX", "FleshDamageMode", 2, new ConfigDescription("0 = Off, 1 = Throttled, 2 = Full", new AcceptableValueRange<int>(0, 2)));
            FootprintThrottle = cfg.Bind("BloodAndVFX", "FootprintThrottle", 4, new ConfigDescription("Bloody footprint polling divisor (0=Off, 1=Vanilla, 4=4x lighter)", new AcceptableValueRange<int>(0, 16)));
            ShellCasingRate = cfg.Bind("BloodAndVFX", "ShellCasingRate", 0.8f, new ConfigDescription("Spent shell casing spawn rate", new AcceptableValueRange<float>(0f, 1f)));
            ImpactEffectsRate = cfg.Bind("BloodAndVFX", "ImpactEffectsRate", 1.0f, new ConfigDescription("Bullet impact VFX density", new AcceptableValueRange<float>(0.2f, 1f)));
            DisableDecorVfx = cfg.Bind("BloodAndVFX", "DisableDecorVfx", false, "Disable ambient birds, distant smoke columns, room dust, distant war VFX");
            VfxQualityMode = cfg.Bind("BloodAndVFX", "VfxQualityMode", 0, new ConfigDescription("Zero-Loss VFX Governor: 0 = Auto (Zero FPS Loss), 1 = Ultra Realism, 2 = Light, 3 = Vanilla Off", new AcceptableValueRange<int>(0, 3)));
            EnablePersistentBattleScars = cfg.Bind("BloodAndVFX", "EnablePersistentBattleScars", true, "GPU-instanced blast scorch craters, ash marks and expanded bullet impact decal capacity");

            RagdollSolverPreset = cfg.Bind("CPU", "RagdollSolverPreset", 1, new ConfigDescription("0 = Vanilla (48/12), 1 = Balanced (24/6->10/3), 2 = Performance (16/4->6/2), 3 = UltraFPS (10/2->4/1)", new AcceptableValueRange<int>(0, 3)));
            PhysicsTickHz = cfg.Bind("CPU", "PhysicsTickHz", 50, new ConfigDescription("Physics tick rate Hz (50 = Vanilla, 40 = Lighter, 33 = Potato CPU)", new AcceptableValueRange<int>(30, 60)));
            DistantAiThrottle = cfg.Bind("CPU", "DistantAiThrottle", 1, new ConfigDescription("0 = Vanilla, 1 = Balanced distant AI throttle, 2 = Aggressive distant AI throttle", new AcceptableValueRange<int>(0, 2)));
            FastCorpseCleanup = cfg.Bind("CPU", "FastCorpseCleanup", false, "Freeze & convert dead bodies to static faster");
            CorpseDurationMigrationVersion = cfg.Bind("CPU", "CorpseDurationMigrationVersion", 0, "Internal migration version for CorpseTangibleDurationSec (1 = 60s default)");
            CorpseTangibleDurationSec = cfg.Bind("CPU", "CorpseTangibleDurationSec", 60f, new ConfigDescription("How long dead bodies remain tangible (with colliders) before becoming intangible (seconds; default 60 = 1 min)", new AcceptableValueRange<float>(10f, 900f)));
            if (CorpseDurationMigrationVersion.Value < 1)
            {
                if (Mathf.Abs(CorpseTangibleDurationSec.Value - 30f) < 0.5f || Mathf.Abs(CorpseTangibleDurationSec.Value - 180f) < 0.5f)
                    CorpseTangibleDurationSec.Value = 60f;
                CorpseDurationMigrationVersion.Value = 1;
            }
            ShowPerfHud = cfg.Bind("CPU", "ShowPerfHud", true, "Show compact FPS / FrameTime / 3D vs UI resolution HUD");

            BotSkillPreset = cfg.Bind("Autopilot", "SkillPreset", 1, new ConfigDescription("0 = Tactical, 1 = Pro (Recommended), 2 = Ace", new AcceptableValueRange<int>(0, 2)));
            BotAutoHeal = cfg.Bind("Autopilot", "AutoHeal", true, "Bot automatically uses bandages/tourniquets/injectors when injured");
            BotAutoGrenades = cfg.Bind("Autopilot", "AutoGrenades", true, "Bot throws grenades at enemies behind cover");
            BotAntiDrone = cfg.Bind("Autopilot", "AntiDrone", true, "Bot prioritizes shooting down incoming FPV and Bomber drones");
            BotPlayObjectives = cfg.Bind("Autopilot", "PlayObjectives", true, "Bot pushes/defends Capture Points and flanks enemies");
            BotShowStatusHud = cfg.Bind("Autopilot", "ShowStatusHud", true, "Show compact Auto-Bot tactical status banner");

            AutoApplySavedAttachments = cfg.Bind("Weapons", "AutoApplySavedAttachments", true, "Automatically equip saved weapon attachments on player weapons");
            DefaultThermalPalette = cfg.Bind("Weapons", "DefaultThermalPalette", 0, new ConfigDescription("0 = White-Hot, 1 = Black-Hot, 2 = Iron Amber", new AcceptableValueRange<int>(0, 2)));
            WeaponJamMode = cfg.Bind("Weapons", "WeaponJamMode", 1, new ConfigDescription("Weapon overheating & rare mechanical jam mode: 0 = Off, 1 = Rare, 2 = Realism", new AcceptableValueRange<int>(0, 2)));
        }

        public static void NotifyOptimizationChanged()
        {
            Action handlers = OnOptimizationChanged;
            if (handlers == null) return;
            Delegate[] list = handlers.GetInvocationList();
            for (int i = 0; i < list.Length; i++)
            {
                try
                {
                    ((Action)list[i])();
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("ModConfig.NotifyOptimizationChanged", ex);
                }
            }
        }

        public static void ApplyPreset(int preset)
        {
            // 0 = Vanilla, 1 = Balanced (Beautiful + Fast), 2 = 480p Crisp UI, 3 = Ultra Performance (Max FPS)
            if (preset < 0 || preset > 3) return;

            bool prevSave = configFile != null && configFile.SaveOnConfigSet;
            if (configFile != null) configFile.SaveOnConfigSet = false;
            try
            {
                switch (preset)
            {
                case 0: // Vanilla
                    RenderScale.Value = 1.0f;
                    RenderTargetHeight.Value = 0;
                    UpscaleFilter.Value = 0;
                    ScopeResolution.Value = 1024;
                    ScopeMsaa.Value = true;
                    UltraLookMode.Value = 0;
                    EnableOneShotSkyReflections.Value = false;
                    EnableAtmosphericVolumetrics.Value = false;
                    EnableFirstPersonPolish.Value = false;
                    ShadowMode.Value = 3;
                    ShadowDistance.Value = -1f;
                    ShadowCascades.Value = -1;
                    DisableDynamicLights.Value = false;
                    DisableReflectionProbe.Value = false;
                    MsaaLevel.Value = 2;
                    LodBias.Value = 1.25f;
                    FarClipPlane.Value = 0f;
                    DetailDistanceScale.Value = 1.0f;
                    HideGrassAndWeeds.Value = false;
                    BloodFieldAtlas.Value = 4096;
                    BloodSimDivisor.Value = 1;
                    BloodDropletScale.Value = 1.0f;
                    FleshDamageMode.Value = 2;
                    FootprintThrottle.Value = 1;
                    ShellCasingRate.Value = 1.0f;
                    ImpactEffectsRate.Value = 1.0f;
                    DisableDecorVfx.Value = false;
                    MapOptimizationLevel.Value = 0;
                    RagdollSolverPreset.Value = 0;
                    PhysicsTickHz.Value = 50;
                    DistantAiThrottle.Value = 0;
                    FastCorpseCleanup.Value = false;
                    break;

                case 1: // Balanced (High FPS + Looks great!)
                    RenderScale.Value = 0.80f;
                    RenderTargetHeight.Value = 0;
                    UpscaleFilter.Value = 0;
                    ScopeResolution.Value = 512;
                    ScopeMsaa.Value = false;
                    UltraLookMode.Value = 4;
                    EnableOneShotSkyReflections.Value = true;
                    EnableAtmosphericVolumetrics.Value = true;
                    EnableFirstPersonPolish.Value = true;
                    VfxQualityMode.Value = 0;
                    ShadowMode.Value = 1; // Hard shadows (much faster, crisp)
                    ShadowDistance.Value = 65f;
                    ShadowCascades.Value = 2;
                    DisableDynamicLights.Value = false;
                    DisableReflectionProbe.Value = true;
                    MsaaLevel.Value = 0;
                    LodBias.Value = 0.9f;
                    FarClipPlane.Value = 600f;
                    DetailDistanceScale.Value = 0.75f;
                    HideGrassAndWeeds.Value = false;
                    BloodFieldAtlas.Value = 2048;
                    BloodSimDivisor.Value = 2;
                    BloodDropletScale.Value = 0.75f;
                    FleshDamageMode.Value = 1;
                    FootprintThrottle.Value = 4;
                    ShellCasingRate.Value = 0.7f;
                    ImpactEffectsRate.Value = 0.85f;
                    DisableDecorVfx.Value = true;
                    MapOptimizationLevel.Value = 1;
                    RagdollSolverPreset.Value = 1;
                    PhysicsTickHz.Value = 50;
                    DistantAiThrottle.Value = 1;
                    FastCorpseCleanup.Value = false;
                    break;

                case 2: // 480p Crisp UI (Exact user request: 480p 3D, razor sharp UI, great FPS!)
                    RenderScale.Value = 1.0f;
                    RenderTargetHeight.Value = 480;
                    UpscaleFilter.Value = 0;
                    ScopeResolution.Value = 384;
                    ScopeMsaa.Value = false;
                    UltraLookMode.Value = 2;
                    VfxQualityMode.Value = 2;
                    EnableOneShotSkyReflections.Value = false;
                    EnableAtmosphericVolumetrics.Value = false;
                    EnableFirstPersonPolish.Value = false;
                    ShadowMode.Value = 1;
                    ShadowDistance.Value = 45f;
                    ShadowCascades.Value = 0;
                    DisableDynamicLights.Value = true;
                    DisableReflectionProbe.Value = true;
                    MsaaLevel.Value = 0;
                    LodBias.Value = 0.75f;
                    FarClipPlane.Value = 450f;
                    DetailDistanceScale.Value = 0.65f;
                    HideGrassAndWeeds.Value = false;
                    BloodFieldAtlas.Value = 1024;
                    BloodSimDivisor.Value = 4;
                    BloodDropletScale.Value = 0.5f;
                    FleshDamageMode.Value = 1;
                    FootprintThrottle.Value = 0;
                    ShellCasingRate.Value = 0.4f;
                    ImpactEffectsRate.Value = 0.65f;
                    DisableDecorVfx.Value = true;
                    MapOptimizationLevel.Value = 1;
                    RagdollSolverPreset.Value = 2;
                    PhysicsTickHz.Value = 50;
                    DistantAiThrottle.Value = 2;
                    FastCorpseCleanup.Value = true;
                    break;

                case 3: // Ultra Performance (Maximum possible FPS)
                    RenderScale.Value = 1.0f;
                    RenderTargetHeight.Value = 360;
                    UpscaleFilter.Value = 0;
                    ScopeResolution.Value = 256;
                    ScopeMsaa.Value = false;
                    UltraLookMode.Value = 2;
                    VfxQualityMode.Value = 2;
                    EnableOneShotSkyReflections.Value = false;
                    EnableAtmosphericVolumetrics.Value = false;
                    EnableFirstPersonPolish.Value = false;
                    ShadowMode.Value = 0; // Shadows off
                    ShadowDistance.Value = 0f;
                    ShadowCascades.Value = 0;
                    DisableDynamicLights.Value = true;
                    DisableReflectionProbe.Value = true;
                    MsaaLevel.Value = 0;
                    LodBias.Value = 0.5f;
                    FarClipPlane.Value = 320f;
                    DetailDistanceScale.Value = 0.35f;
                    HideGrassAndWeeds.Value = true;
                    BloodFieldAtlas.Value = 0;
                    BloodSimDivisor.Value = 0;
                    BloodDropletScale.Value = 0.25f;
                    FleshDamageMode.Value = 0;
                    FootprintThrottle.Value = 0;
                    ShellCasingRate.Value = 0.15f;
                    ImpactEffectsRate.Value = 0.4f;
                    DisableDecorVfx.Value = true;
                    MapOptimizationLevel.Value = 2;
                    RagdollSolverPreset.Value = 3;
                    PhysicsTickHz.Value = 40;
                    DistantAiThrottle.Value = 2;
                    FastCorpseCleanup.Value = true;
                    break;
                }
            }
            finally
            {
                if (configFile != null)
                {
                    configFile.SaveOnConfigSet = configPersistenceEnabled && prevSave;
                    SafeSave(configFile);
                }
            }

            NotifyOptimizationChanged();
        }
    }
}
