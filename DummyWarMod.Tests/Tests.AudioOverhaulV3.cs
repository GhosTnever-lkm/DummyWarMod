using System;
using System.IO;
using System.Text.RegularExpressions;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestAudioV3SixEnvironmentsAndWallEcho()
        {
            // 1. Corridor: roof + narrow width (L+R <= 5.2m) + elongated axis (F+B >= 14m)
            AcousticProfile corr = AtmosphereWeatherModel.EvaluateDetailedAcoustics(
                true, 3.1f, 12f, 10f, 1.6f, 1.8f, 6, 4, 0);
            Assert(corr.Environment == AcousticEnvironment.Corridor, "Expected Corridor for narrow roofed hallway");
            Assert(corr.EarlyReflectionMs > 0f && corr.EarlyReflectionMs < 35f, "Corridor early reflection should be crisp");
            Assert(corr.FarWetMix01 > corr.BaseWetMix01, "Distant wet mix must exceed close wet mix in Corridor");

            // 2. Indoor Room: roof + tight 4 walls
            AcousticProfile room = AtmosphereWeatherModel.EvaluateDetailedAcoustics(
                true, 3.2f, 4.5f, 4.5f, 4.0f, 4.2f, 8, 2, 0);
            Assert(room.Environment == AcousticEnvironment.IndoorCQB, "Expected IndoorCQB for enclosed room");
            Assert(room.EstimatedRoomRadiusM >= 2.5f && room.EstimatedRoomRadiusM <= 7.0f, "Estimated room radius should match 4m room");

            // 3. Trench: open sky + >= 3 close hard earthen/revetment walls within 4m
            AcousticProfile trench = AtmosphereWeatherModel.EvaluateDetailedAcoustics(
                false, 36f, 3.2f, 3.0f, 1.5f, 1.8f, 5, 4, 0);
            Assert(trench.Environment == AcousticEnvironment.Trench, "Expected Trench for open-sky close-walled dugout");

            // 4. Forest: open sky + >= 3 foliage hits
            AcousticProfile forest = AtmosphereWeatherModel.EvaluateDetailedAcoustics(
                false, 36f, 12f, 18f, 9f, 14f, 1, 0, 4);
            Assert(forest.Environment == AcousticEnvironment.Forest, "Expected Forest with foliage hits");
            Assert(forest.Absorption01 > 0.55f, "Forest foliage must have high acoustic absorption");

            // 5. Urban / SemiEnclosed: open sky + >= 3 building hits within 24m
            AcousticProfile urban = AtmosphereWeatherModel.EvaluateDetailedAcoustics(
                false, 36f, 14f, 20f, 10f, 18f, 4, 0, 0);
            Assert(urban.Environment == AcousticEnvironment.SemiEnclosed, "Expected SemiEnclosed (Urban)");

            // 6. Open Field: open sky, no nearby walls
            AcousticProfile open = AtmosphereWeatherModel.EvaluateDetailedAcoustics(
                false, 36f, 36f, 36f, 36f, 36f, 0, 0, 0);
            Assert(open.Environment == AcousticEnvironment.Outdoor, "Expected Outdoor for open field");
            Assert(open.TailDecaySec >= 2.0f, "Open field tail must ring for >= 2s");

            // Wall slapback echo check outdoors (wall 34.3m away -> 2 * 34.3 / 343 = 0.20s delay!)
            WeaponLoudnessProfile rifle = TacticalAudioModel.GetWeaponLoudnessProfile("akm", false, false, false, false, 715f, 0.0079f);
            GunshotLayerPlan echoPlan = TacticalAudioModel.EvaluateGunshotLayers(8f, in rifle, in open, 1.0f, 1, 34.3f, true);
            Assert(echoPlan.WallEchoGain > 0.12f, "Outdoor wall at 34.3m must produce audible slapback echo");
            Assert(Math.Abs(echoPlan.WallEchoDelaySec - 0.20f) < 0.01f, $"Expected 0.20s slapback delay, got {echoPlan.WallEchoDelaySec:0.000}");
            Assert(echoPlan.BoltMechGain >= 0.35f, "Player own shot must include close bolt mechanics layer");
        }

        private static void TestAudioV3CaliberLoudnessRmsCalibrationAndBurstDucking()
        {
            WeaponLoudnessProfile vss = TacticalAudioModel.GetWeaponLoudnessProfile("vss", false, false, true, true, 295f, 0.0168f);
            WeaponLoudnessProfile supRifle = TacticalAudioModel.GetWeaponLoudnessProfile("ak12", false, false, false, true, 900f, 0.0037f);
            WeaponLoudnessProfile pistol = TacticalAudioModel.GetWeaponLoudnessProfile("g19", true, false, false, false, 385f, 0.0075f);
            WeaponLoudnessProfile ak12 = TacticalAudioModel.GetWeaponLoudnessProfile("ak12", false, false, false, false, 900f, 0.0037f);
            WeaponLoudnessProfile scarh = TacticalAudioModel.GetWeaponLoudnessProfile("scarh", false, false, false, false, 795f, 0.0096f);
            WeaponLoudnessProfile awm = TacticalAudioModel.GetWeaponLoudnessProfile("awm", false, false, true, false, 936f, 0.0162f);
            WeaponLoudnessProfile m82 = TacticalAudioModel.GetWeaponLoudnessProfile("m82", false, false, true, false, 853f, 0.045f);

            // Strict physical loudness hierarchy
            Assert(vss.TargetShotGain < supRifle.TargetShotGain, "Subsonic VSS must be quieter than suppressed supersonic rifle");
            Assert(supRifle.TargetShotGain < pistol.TargetShotGain, "Suppressed rifle must be quieter than unsuppressed 9mm");
            Assert(pistol.TargetShotGain < ak12.TargetShotGain, "9mm pistol must be quieter than 5.45 rifle");
            Assert(ak12.TargetShotGain < scarh.TargetShotGain, "5.45 must be quieter than 7.62x51 SCAR-H");
            Assert(scarh.TargetShotGain < awm.TargetShotGain, "SCAR-H must be quieter than .338 AWM");
            Assert(awm.TargetShotGain < m82.TargetShotGain, ".338 AWM must be quieter than .50 BMG Barrett M82");
            Assert(!vss.HasSupersonicCrack && supRifle.HasSupersonicCrack, "Suppressed supersonic rifle keeps supersonic crack while subsonic VSS does not");

            // RMS compensation fixes real measured WAV inversion:
            // shot_vss_00.wav = -10.1 dBFS (~0.313 RMS), shot_m82_00.wav = -19.2 dBFS (~0.110 RMS)!
            float vssLevel = TacticalAudioModel.ComputeRmsCompensatedShotLevel(0.313f, in vss);
            float m82Level = TacticalAudioModel.ComputeRmsCompensatedShotLevel(0.110f, in m82);
            Assert(m82Level > vssLevel * 4.5f, $"RMS calibration must lift -19dB M82 ({m82Level:0.00}) far above -10dB VSS ({vssLevel:0.00})");

            // 4-class suppressor classification
            Assert(TacticalAudioModel.ClassifySuppressorClass("g19", true, false, 385f, 0.0075f) == SuppressorCaliberClass.Pistol, "G19 -> Pistol suppressor");
            Assert(TacticalAudioModel.ClassifySuppressorClass("vector", false, false, 275f, 0.0149f) == SuppressorCaliberClass.Smg, "Vector -> SMG suppressor");
            Assert(TacticalAudioModel.ClassifySuppressorClass("hk416", false, false, 880f, 0.004f) == SuppressorCaliberClass.Rifle, "HK416 -> Rifle suppressor");
            Assert(TacticalAudioModel.ClassifySuppressorClass("awm", false, true, 936f, 0.0162f) == SuppressorCaliberClass.Sniper, "AWM -> Sniper suppressor");

            // Burst-tail smart ducking & speed-of-sound distant boom
            float firstShotTail = TacticalAudioModel.EvaluateBurstTailScale(1.0f, 1);
            float fourthBurstTail = TacticalAudioModel.EvaluateBurstTailScale(0.08f, 4);
            Assert(firstShotTail == 1.0f, "First shot must get full 1.0x tail");
            Assert(fourthBurstTail <= 0.45f && fourthBurstTail >= 0.35f, $"Consecutive rapid auto tail must duck cleanly, got {fourthBurstTail:0.00}");

            AcousticProfile open = AtmosphereWeatherModel.EvaluateAcoustics(false, 0);
            GunshotLayerPlan farM82 = TacticalAudioModel.EvaluateGunshotLayers(171.5f, in m82, in open, 2.0f, 1, -1f, false);
            Assert(farM82.DistantBoomGain > 0.35f, "Distant .50 BMG at 171.5m must have strong distant low boom");
            Assert(Math.Abs(farM82.DistantBoomDelaySec - 0.50f) < 0.01f, $"171.5m / 343 m/s must delay ~0.50s, got {farM82.DistantBoomDelaySec:0.000}");
            Assert(farM82.BoltMechGain == 0f, "Distant shot must have zero close bolt mechanics layer");
        }

        private static void TestAudioV3PriorityLimiterUnder50BotLoad()
        {
            // Light scene: zero compression
            float lightFar = TacticalAudioModel.ComputePriorityBusGainMultiplier(AudioBusPriority.FarShotOrTail, 1.2f, 2, 5);
            Assert(Math.Abs(lightFar - 1.0f) < 0.001f, "Light load should not compress");

            // Heavy 50-bot firefight (activeWeightedEnergySum = 14.0):
            float heavyVoice = TacticalAudioModel.ComputePriorityBusGainMultiplier(AudioBusPriority.Voice, 14.0f, 12, 18);
            float heavyNear = TacticalAudioModel.ComputePriorityBusGainMultiplier(AudioBusPriority.NearShotOrPlayer, 14.0f, 12, 18);
            float heavyFar = TacticalAudioModel.ComputePriorityBusGainMultiplier(AudioBusPriority.FarShotOrTail, 14.0f, 3, 5);
            float cappedFar = TacticalAudioModel.ComputePriorityBusGainMultiplier(AudioBusPriority.FarShotOrTail, 14.0f, 5, 5);

            Assert(heavyVoice >= 0.72f, $"Voice must remain protected >= 0.72 under heavy load, got {heavyVoice:0.00}");
            Assert(heavyNear >= 0.48f, $"Near player gunfire must stay >= 0.48, got {heavyNear:0.00}");
            Assert(heavyFar <= 0.30f && heavyFar < heavyNear, $"Distant gunfire must duck below near combat ({heavyFar:0.00} vs {heavyNear:0.00})");
            Assert(cappedFar == 0f, "Exceeding tier voice cap for FarShotOrTail must cull cleanly to 0");
        }

        private static void TestAudioV3FootstepsSurfacesGaitsGearRainAndAiHearing()
        {
            // 1. All 11 surfaces classify accurately
            Assert(TacticalAudioModel.ClassifyFootstepSurface("SteelCatwalk_01") == FootstepSurfaceKind.Metal, "Metal surface");
            Assert(TacticalAudioModel.ClassifyFootstepSurface("WoodPlankFloor") == FootstepSurfaceKind.Wood, "Wood surface");
            Assert(TacticalAudioModel.ClassifyFootstepSurface("RainPuddle") == FootstepSurfaceKind.Puddle, "Puddle surface");
            Assert(TacticalAudioModel.ClassifyFootstepSurface("BrokenGlassShards") == FootstepSurfaceKind.Glass, "Glass surface");
            Assert(TacticalAudioModel.ClassifyFootstepSurface("GravelRoad") == FootstepSurfaceKind.Gravel, "Gravel surface");
            Assert(TacticalAudioModel.ClassifyFootstepSurface("TrenchEarth") == FootstepSurfaceKind.Earth, "Earth surface");
            Assert(TacticalAudioModel.ClassifyFootstepSurface("LawnGrass") == FootstepSurfaceKind.Grass, "Grass surface");
            Assert(TacticalAudioModel.ClassifyFootstepSurface("BushFoliage") == FootstepSurfaceKind.Foliage, "Foliage surface");
            Assert(TacticalAudioModel.ClassifyFootstepSurface("HospitalLinoleum") == FootstepSurfaceKind.Linoleum, "Linoleum surface");
            Assert(TacticalAudioModel.ClassifyFootstepSurface("CobbleStoneTile") == FootstepSurfaceKind.Stone, "Stone surface");
            Assert(TacticalAudioModel.ClassifyFootstepSurface("ConcreteSlab") == FootstepSurfaceKind.Concrete, "Concrete surface");

            // 2. All 5 gaits classify accurately
            Assert(TacticalAudioModel.ClassifyGait(1.2f, 0.8f, false, false) == FootstepGaitKind.Crouch, "Crouch gait");
            Assert(TacticalAudioModel.ClassifyGait(3.0f, 0f, false, false) == FootstepGaitKind.Walk, "Walk gait");
            Assert(TacticalAudioModel.ClassifyGait(5.0f, 0f, false, false) == FootstepGaitKind.Sprint, "Sprint gait");
            Assert(TacticalAudioModel.ClassifyGait(2.4f, 0f, true, false) == FootstepGaitKind.WoundedLimp, "WoundedLimp gait");
            Assert(TacticalAudioModel.ClassifyGait(6.2f, 0f, false, true) == FootstepGaitKind.Landing, "Landing gait");

            AcousticProfile open = AtmosphereWeatherModel.EvaluateAcoustics(false, 0);
            AcousticProfile corridor = AtmosphereWeatherModel.EvaluateDetailedAcoustics(true, 3.0f, 14f, 12f, 1.5f, 1.5f, 6, 4, 0);

            // 3. Stealth crouch on grass vs heavy armored sprint on metal!
            FootstepAudioPlan stealthGrass = TacticalAudioModel.EvaluateFootstep(
                FootstepSurfaceKind.Grass, 1.4f, 0.85f, 4f, 14f, false, false, true, false, in open, false);
            FootstepAudioPlan sprintMetalLeft = TacticalAudioModel.EvaluateFootstep(
                FootstepSurfaceKind.Metal, 5.2f, 0f, 4f, 22f, false, false, true, false, in open, false);
            FootstepAudioPlan sprintMetalRight = TacticalAudioModel.EvaluateFootstep(
                FootstepSurfaceKind.Metal, 5.2f, 0f, 4f, 22f, false, false, false, false, in open, false);
            FootstepAudioPlan civWalk = TacticalAudioModel.EvaluateFootstep(
                FootstepSurfaceKind.Concrete, 2.8f, 0f, 4f, 0f, false, false, true, false, in open, false);

            Assert(stealthGrass.AiDetectRadiusM <= 4.0f, $"Crouch on grass must stay stealthy <= 4m, got {stealthGrass.AiDetectRadiusM:0.0}m");
            Assert(sprintMetalLeft.AiDetectRadiusM >= 18.0f, $"Heavy sprint on metal must alert enemies >= 18m, got {sprintMetalLeft.AiDetectRadiusM:0.0}m");
            Assert(sprintMetalLeft.FootGain01 > stealthGrass.FootGain01 * 2.5f, "Sprint on metal must be much louder than crouching on grass");
            Assert(sprintMetalLeft.FootPitch < sprintMetalRight.FootPitch, "Left/right foot alternation must shift pitch organically");
            Assert(sprintMetalLeft.GearRustleGain01 > 0.15f, "Heavy 22kg gear sprint must produce tactical webbing rustle");
            Assert(civWalk.GearRustleGain01 == 0f, "Unarmed civilian (0kg gear) must have zero tactical webbing rustle");

            // 4. Rain wet splash outdoors ONLY (never inside Corridor) + Corridor floor reflection slapback
            FootstepAudioPlan rainOut = TacticalAudioModel.EvaluateFootstep(
                FootstepSurfaceKind.Concrete, 3.2f, 0f, 2f, 14f, false, false, true, true, in open, true);
            FootstepAudioPlan rainIn = TacticalAudioModel.EvaluateFootstep(
                FootstepSurfaceKind.Concrete, 3.2f, 0f, 2f, 14f, false, false, true, true, in corridor, true);

            Assert(rainOut.WetSplashGain01 > 0.10f && rainOut.IndoorReflectGain01 == 0f, "Outdoor rain adds wet splash without room slapback");
            Assert(rainIn.WetSplashGain01 == 0f && rainIn.IndoorReflectGain01 > 0.12f && rainIn.IndoorReflectDelaySec >= 0.014f,
                "Indoor corridor suppresses rain splash and adds floor slapback reflection");
        }

        private static void TestAudioV3CaliberFlybyImpactsCasingsAndExplosions()
        {
            // 1. Flyby calibers + near-ear whip snap (<= 1.85m)
            Assert(BulletAcousticModel.ClassifyCaliber(0.008f, 290f) == BulletCaliberAudioClass.PistolSubsonic, "Subsonic -> PistolSubsonic");
            Assert(BulletAcousticModel.ClassifyCaliber(0.004f, 880f) == BulletCaliberAudioClass.Rifle556, "4g 880m/s -> Rifle556");
            Assert(BulletAcousticModel.ClassifyCaliber(0.0096f, 810f) == BulletCaliberAudioClass.Rifle762, "9.6g -> Rifle762");
            Assert(BulletAcousticModel.ClassifyCaliber(0.0162f, 936f) == BulletCaliberAudioClass.Magnum338, "16.2g -> Magnum338");
            Assert(BulletAcousticModel.ClassifyCaliber(0.045f, 853f) == BulletCaliberAudioClass.AntiMateriel50, "45g -> AntiMateriel50");

            BulletAcousticResult near50 = BulletAcousticModel.EvaluateFlyby(
                new SimVec3(-10f, 1.6f, 0.9f), new SimVec3(10f, 1.6f, 0.9f),
                new SimVec3(0f, 1.6f, 0f), new SimVec3(1f, 0f, 0f), 853f, 0.045f);
            Assert(near50.Kind == BulletPassKind.SupersonicCrack, "50 BMG supersonic crack");
            Assert(near50.CaliberClass == BulletCaliberAudioClass.AntiMateriel50, "50 BMG caliber class");
            Assert(near50.IsNearEarSnap, "0.9m pass must trigger near-ear whip snap!");

            BulletAcousticResult far556 = BulletAcousticModel.EvaluateFlyby(
                new SimVec3(-10f, 1.6f, 3.8f), new SimVec3(10f, 1.6f, 3.8f),
                new SimVec3(0f, 1.6f, 0f), new SimVec3(1f, 0f, 0f), 880f, 0.004f);
            Assert(far556.Kind == BulletPassKind.SupersonicCrack && !far556.IsNearEarSnap, "3.8m pass should crack without near-ear snap");

            // 2. 10-material bullet impact classifier
            Assert(TacticalAudioModel.ClassifyImpactSurface("BrickWall_02") == ImpactSurfaceKind.Brick, "Brick impact");
            Assert(TacticalAudioModel.ClassifyImpactSurface("WoodDoor") == ImpactSurfaceKind.Wood, "Wood impact");
            Assert(TacticalAudioModel.ClassifyImpactSurface("MetalContainer") == ImpactSurfaceKind.Metal, "Metal impact");
            Assert(TacticalAudioModel.ClassifyImpactSurface("WindowGlass") == ImpactSurfaceKind.Glass, "Glass impact");
            Assert(TacticalAudioModel.ClassifyImpactSurface("WaterPool") == ImpactSurfaceKind.Water, "Water impact");
            Assert(TacticalAudioModel.ClassifyImpactSurface("TerrainDirt") == ImpactSurfaceKind.Dirt, "Dirt impact");
            Assert(TacticalAudioModel.ClassifyImpactSurface("ConcretePillar") == ImpactSurfaceKind.Concrete, "Concrete impact");

            // 3. Floor-aware delayed shell casing bounce
            CasingBouncePlan metalCasing = TacticalAudioModel.EvaluateCasingDrop(FootstepSurfaceKind.Metal, 1.2f, false, false, 0.5f);
            CasingBouncePlan grassCasing = TacticalAudioModel.EvaluateCasingDrop(FootstepSurfaceKind.Grass, 1.2f, false, false, 0.5f);
            Assert(metalCasing.FirstBounceDelaySec >= 0.36f && metalCasing.MetallicRing, "Brass on metal rings with 0.36-0.54s drop delay");
            Assert(!grassCasing.MetallicRing && metalCasing.Gain01 > grassCasing.Gain01 * 2.5f, "Metal floor rings louder than grass");

            // 4. Multi-layer explosion (close + debris + distant thunder; STRICTLY zero tinnitus per IDEA-004 [NO]!)
            ExplosionLayerPlan closeBlast = TacticalAudioModel.EvaluateExplosionLayers(10f, 20f, false);
            ExplosionLayerPlan farMortar = TacticalAudioModel.EvaluateExplosionLayers(171.5f, 35f, true);
            Assert(closeBlast.ClosePunchGain > 0.5f && closeBlast.DebrisRainGain > 0.3f, "Close blast needs shockwave + debris rain");
            Assert(!closeBlast.PlayTinnitus && !farMortar.PlayTinnitus, "IDEA-004 [NO]: PlayTinnitus MUST always be false!");
            Assert(farMortar.ClosePunchGain == 0f && farMortar.DistantRumbleGain > 0.2f && Math.Abs(farMortar.DistantRumbleDelaySec - 0.50f) < 0.01f,
                "Far mortar must arrive as speed-of-sound delayed thunder");
        }

        private static void TestAudioV3RuntimeWiringAndStrippedAudioApiGuard()
        {
            string modRoot = FindModSourceDirectory();
            Assert(!string.IsNullOrEmpty(modRoot), "Could not locate DummyWarMod source directory");

            // 1. Verify runtime wiring across all audio v3 files
            string pluginSrc = File.ReadAllText(Path.Combine(modRoot, "Plugin.cs"));
            Assert(pluginSrc.Contains("AddComponent<TacticalAcousticsEngine>()"), "Plugin.cs must register TacticalAcousticsEngine");
            Assert(pluginSrc.Contains("AddComponent<FootstepAudioSystem>()"), "Plugin.cs must register FootstepAudioSystem");
            Assert(pluginSrc.Contains("TacticalAcousticsEngine.SfxRootDir"), "Plugin.cs must configure SfxRootDir");

            string footSrc = File.ReadAllText(Path.Combine(modRoot, "Audio", "FootstepAudioSystem.cs"));
            Assert(footSrc.Contains("nameof(Acoustics.Footstep)"), "FootstepAudioSystem must patch Acoustics.Footstep");
            Assert(footSrc.Contains("ReceiveSquadCallout"), "FootstepAudioSystem must alert CQB AI via SquadIntelModel");

            string wpnSrc = File.ReadAllText(Path.Combine(modRoot, "Audio", "WeaponAudioManager.cs"));
            Assert(wpnSrc.Contains("ComputeRmsCompensatedShotLevel"), "WeaponAudioManager must calibrate loudness by RMS");
            Assert(wpnSrc.Contains("nameof(Acoustics.Gunshot)"), "WeaponAudioManager must hook Acoustics.Gunshot");
            Assert(wpnSrc.Contains("BuildPhasedReloadCues"), "WeaponAudioManager must build 4-phase reload cues");

            string ballSrc = File.ReadAllText(Path.Combine(modRoot, "Tactics", "TacticalPatches.Ballistics.cs"));
            Assert(ballSrc.Contains("PlayMaterialImpact"), "Ballistics patch must trigger 10-material impacts");
            Assert(ballSrc.Contains("PlayMultiLayerExplosion"), "Detonate patch must trigger multi-layer explosions");

            // 2. Hard stripped Unity Audio API guard across ALL .cs files (strip comments so docstrings can explain why!)
            string[] csFiles = Directory.GetFiles(modRoot, "*.cs", SearchOption.AllDirectories);
            string[] forbiddenStrippedAudio =
            {
                "AudioReverbFilter",
                "AudioReverbPreset",
                "AudioReverbZone",
                "AudioEchoFilter",
                "AudioHighPassFilter",
                "reverbZoneMix",
                "OnAudioFilterRead"
            };
            for (int i = 0; i < csFiles.Length; i++)
            {
                string raw = File.ReadAllText(csFiles[i]);
                string noBlockComments = Regex.Replace(raw, @"/\*.*?\*/", "", RegexOptions.Singleline);
                string noLineComments = Regex.Replace(noBlockComments, @"//[^\r\n]*", "");
                for (int k = 0; k < forbiddenStrippedAudio.Length; k++)
                {
                    Assert(!noLineComments.Contains(forbiddenStrippedAudio[k]),
                        $"Stripped Unity Audio API '{forbiddenStrippedAudio[k]}' found in {Path.GetFileName(csFiles[i])}!");
                }
            }
        }
    }
}
