using System;
using System.IO;
using System.Text.RegularExpressions;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestGraphicsSsaoHysteresis()
        {
            var s = new QuarterResSsaoState { Active = true };
            s = GraphicsVfxModel.EvaluateQuarterResSsaoState(s, GovernorTier.Balanced, 28.5f, 14, 0.74f);
            Assert(s.Active, "SSAO must survive a short spike");
            s = GraphicsVfxModel.EvaluateQuarterResSsaoState(s, GovernorTier.Balanced, 28.5f, 14, 0.02f);
            Assert(!s.Active, "SSAO disables after 0.75s overload");
            for (int i = 0; i < 2; i++) s = GraphicsVfxModel.EvaluateQuarterResSsaoState(s, GovernorTier.Balanced, 22.5f, 15, 1f);
            Assert(!s.Active, "Recovery needs full 3s");
            s = GraphicsVfxModel.EvaluateQuarterResSsaoState(s, GovernorTier.Balanced, 22.5f, 16, 1f);
            Assert(s.HeadroomSec == 0f, "16 alive resets recovery");
            for (int i = 0; i < 3; i++) s = GraphicsVfxModel.EvaluateQuarterResSsaoState(s, GovernorTier.Balanced, 22.5f, 15, 1f);
            Assert(s.Active, "Stable headroom restores SSAO");
            s = GraphicsVfxModel.EvaluateQuarterResSsaoState(s, GovernorTier.EmergencyLow, 10f, 0, 0f);
            Assert(!s.Active, "Emergency must be immediate");
            s.Active = true;
            s = GraphicsVfxModel.EvaluateQuarterResSsaoState(s, GovernorTier.Balanced, 20f, 17, 1f);
            Assert(s.Active, "17 alive stays in the hysteresis band");
            s = GraphicsVfxModel.EvaluateQuarterResSsaoState(s, GovernorTier.Balanced, 20f, 18, 0.75f);
            Assert(!s.Active, "18 alive disables SSAO for the measured UHD crowd budget");
            s = GraphicsVfxModel.EvaluateQuarterResSsaoState(s, GovernorTier.Balanced, float.NaN, 0, float.NaN);
            Assert(!float.IsNaN(s.HeadroomSec) && !s.Active, "Non-finite input is safe");
        }

        private static void TestGraphicsQuarterResAndReflectionContracts()
        {
            string dir = FindModSourceDirectory();
            string render = File.ReadAllText(Path.Combine(dir, "Optimization", "OptimizationPatches.cs"));
            Assert(render.Contains("src.width / 4") && render.Contains("src.height / 4")
                && render.Contains("RenderTextureFormat.R8") && render.Contains("Graphics.Blit(src, aoRaw, m, 0)")
                && render.Contains("Graphics.Blit(aoRaw, aoState.History, m, 1)"), "Quarter-res native AO passes");
            Assert(render.Contains("RenderTexture.ReleaseTemporary(aoRaw)") && render.Contains("state.History.Release()"), "AO raw temporary and owned history released");
            string map = File.ReadAllText(Path.Combine(dir, "Optimization", "MapOptimizer.cs"));
            Assert(map.Contains("oneShotSky.cullingMask = 0") && map.Contains("oneShotSky.resolution = 128")
                && map.Contains("ReflectionProbeTimeSlicingMode.IndividualFaces") && map.Contains("ReflectionProbeRefreshMode.ViaScripting"), "Sky-only scripted probe");
            Assert(Regex.Matches(map, @"oneShotSky\.RenderProbe\(").Count == 1, "Only one guarded capture call site");
            Assert(map.Contains("l.transform.rotation = orig.Rotation") && map.Contains("l.shadowStrength = orig.ShadowStrength"), "Original sun state restored");
        }

        private static void TestGraphicsTemporalSsaoCadence()
        {
            Assert(GraphicsVfxModel.GetSsaoRefreshIntervalSec(false) == 0.10f, "Static AO refreshes at 10Hz");
            Assert(GraphicsVfxModel.GetSsaoRefreshIntervalSec(true) == 0.05f, "Moving AO refreshes at 20Hz");
            Assert(!GraphicsVfxModel.ShouldRefreshSsao(false, false, 9f, 0f), "Disabled AO never requests depth");
            Assert(GraphicsVfxModel.ShouldRefreshSsao(true, false, 0f, 99f), "Missing history refreshes immediately");
            Assert(!GraphicsVfxModel.ShouldRefreshSsao(true, true, 1.04f, 1.05f), "Cached frame reuses the image without AO evaluation");
            Assert(GraphicsVfxModel.ShouldRefreshSsao(true, true, 1.05f, 1.05f), "Deadline refresh is inclusive");
            Assert(GraphicsVfxModel.ShouldRefreshSsao(true, true, float.NaN, float.PositiveInfinity), "Non-finite clock cannot trap stale history forever");
            string render = File.ReadAllText(Path.Combine(FindModSourceDirectory(), "Optimization", "OptimizationPatches.cs"));
            Assert(render.Contains("if (state.State.Active) camera.depthTextureMode") && render.Contains("if (aoState.Refresh)")
                && render.Contains("aoState.HistoryValid") && render.Contains("aoState.Displayed++"), "Stable depth and cached AO evaluation are independent from every-frame composite");
        }

        private static void TestGraphicsAtmosphereAndFirstPersonModels()
        {
            Assert(GraphicsVfxModel.EvaluateConeViewFade(0f) == 1f && GraphicsVfxModel.EvaluateConeViewFade(0.65f) == 1f, "Side-on cone remains fully visible");
            Assert(GraphicsVfxModel.EvaluateConeViewFade(1f) == 0f, "End-on cone does not paint a flat disc");
            Assert(GraphicsVfxModel.EvaluateConeViewFade(-1f) == GraphicsVfxModel.EvaluateConeViewFade(1f), "Both ends fade consistently");
            Assert(!float.IsNaN(GraphicsVfxModel.EvaluateConeViewFade(float.NaN)), "Cone view fade sanitizes non-finite input");
            Assert(GraphicsVfxModel.EvaluateAtmosphericVisuals(0, WeatherMode.Clear, false, false).ConeDensity == 0.06f, "Clear day density");
            Assert(GraphicsVfxModel.EvaluateAtmosphericVisuals(1, WeatherMode.Clear, false, false).ConeDensity == 0.26f, "Dusk density");
            Assert(GraphicsVfxModel.EvaluateAtmosphericVisuals(0, WeatherMode.Clear, true, false).DustCount == 56, "CQB dust cap");
            Assert(GraphicsVfxModel.EvaluateAtmosphericVisuals(2, WeatherMode.Rain, false, false).ConeDensity == 0.48f, "Night/rain density");
            Assert(GraphicsVfxModel.EvaluateAtmosphericVisuals(0, WeatherMode.Clear, false, true).ConeDensity == 0.72f, "Smoke density");
            Assert(GraphicsVfxModel.EvaluateAtmosphericVisuals(2, WeatherMode.Rain, false, true, false).DustCount == 0, "Disabled atmosphere");
            Assert(GraphicsVfxModel.EvaluateWeaponHeatGlow(MuzzleDeviceClass.Suppressor, 0.42f).Intensity == 0f, "Suppressor threshold");
            Assert(GraphicsVfxModel.EvaluateWeaponHeatGlow(MuzzleDeviceClass.MuzzleBrakeDtk, 0.48f).Intensity == 0f, "DTK threshold");
            var cherry = GraphicsVfxModel.EvaluateWeaponHeatGlow(MuzzleDeviceClass.Suppressor, 0.62f);
            var orange = GraphicsVfxModel.EvaluateWeaponHeatGlow(MuzzleDeviceClass.Suppressor, 1f);
            Assert(cherry.Intensity > 0f && orange.Intensity > cherry.Intensity && orange.G > cherry.G, "Cherry to orange curve");
            var rain = GraphicsVfxModel.EvaluateVisorDroplets(0.5f, true, false, 0f, false, 1f);
            var roof = GraphicsVfxModel.EvaluateVisorDroplets(0.5f, true, true, 0f, false, 1f);
            var scope = GraphicsVfxModel.EvaluateVisorDroplets(0.5f, true, false, 1f, true, 1f);
            Assert(rain.Wetness > 0.5f && roof.Wetness < 0.5f && roof.Wetness > 0f, "Roof dries gradually");
            Assert(rain.ClearCenterFraction == 0.36f && !scope.Visible, "Sight center/scope remain clean");
            Assert(GraphicsVfxModel.EvaluateCaliberVaporTrail(8.5f, 720f).Enabled, "Heavy supersonic threshold");
            Assert(!GraphicsVfxModel.EvaluateCaliberVaporTrail(8.49f, 900f).Enabled && !GraphicsVfxModel.EvaluateCaliberVaporTrail(12f, 719f).Enabled, "Light/subsonic excluded");
            Assert(!GraphicsVfxModel.EvaluateCaliberVaporTrail(float.NaN, float.PositiveInfinity).Enabled, "Vapor invalid input");
        }

        private static void TestGraphicsWeatherShadowProfiles()
        {
            Assert(MapOptModel.GetLightingProfile(0).SunPitchDeg == -1f, "Day preserves pitch");
            Assert(MapOptModel.GetLightingProfile(1).SunPitchDeg == 15.5f, "Dusk pitch");
            Assert(MapOptModel.GetLightingProfile(2).SunPitchDeg == 34f, "Moon pitch");
            float[] expected = { 0.86f, 0.46f, 0.36f, 0.25f };
            WeatherMode[] weather = { WeatherMode.Clear, WeatherMode.Overcast, WeatherMode.Rain, WeatherMode.HeavyFog };
            for (int i = 0; i < weather.Length; i++)
            {
                Assert(MapOptModel.CombineLightingWithWeather(MapOptModel.GetLightingProfile(0), weather[i]).ShadowStrength == expected[i], "Weather shadow calibration");
                Assert(MapOptModel.CombineLightingWithWeather(MapOptModel.GetLightingProfile(2), weather[i]).ShadowStrength == 0.58f, "Night shadow calibration");
            }
        }

        private static void TestGraphicsAtmosphericRuntimeContracts()
        {
            string dir = FindModSourceDirectory();
            string air = File.ReadAllText(Path.Combine(dir, "Tactics", "AtmosphericVisualsSystem.cs"));
            Assert(air.Contains("const int sides = 12") && air.Contains("CreateParticles(\"DW_CameraDust56\", 56)")
                && air.Contains("Mathf.Clamp(10 + (int)power, 10, 16)"), "Bounded 3D cone / dust / embers");
            Assert(air.Contains("nextHaloProbeAt = now + 0.1f") && air.Contains("Physics.Raycast(camera.transform.position, direction"), "Halo occlusion at 10Hz");
            Assert(air.Contains("Particles/Standard Surface") && air.Contains("Premultiplied vertex-alpha RGB")
                && air.Contains("BlendMode.One") && air.Contains("colors[i] = new Color32(a,"), "Packed-player additive fallback must retain vertex falloff in HDR RGB");
            Assert(air.Contains("SceneManager.sceneLoaded -= OnSceneLoaded") && air.Contains("Destroy(ConeMesh)")
                && air.Contains("Destroy(softTexture)"), "Procedural asset lifetime");
            string lights = File.ReadAllText(Path.Combine(dir, "Weapons", "TacticalModules.cs"));
            Assert(lights.Contains("DW_FlashlightVolume12") && lights.Contains("LaserHdrMultiplier"), "Live tactical attachment integration");
        }

        private static void TestGraphicsFirstPersonRuntimeContracts()
        {
            string dir = FindModSourceDirectory();
            string weapon = File.ReadAllText(Path.Combine(dir, "Weapons", "FirstPersonWeaponVisualsSystem.cs"));
            Assert(weapon.Contains("PlayerSandboxController.GetPlayer()") && weapon.Contains("player.Alive")
                && weapon.Contains("!desired.Held") && weapon.Contains("new Material(original[m])"), "Player-held clone-only scope");
            Assert(weapon.Contains("microNormal.Apply(true, true)") && weapon.Contains("surface.Renderer.sharedMaterials = surface.Original")
                && weapon.Contains("surface.Renderer.SetPropertyBlock(surface.OriginalProperties)"), "Texture upload and exact material/MPB restoration");
            Assert((weapon.Contains("active.Heat") || weapon.Contains("StepWeaponThermal")) && weapon.Contains("ShotEffects.Instance.Wisp(active.EjectionPort"), "Actual rifle heat / ejection-port wisp");
            string visor = File.ReadAllText(Path.Combine(dir, "Audio", "CombatImmersionSystem.cs"));
            Assert(visor.Contains("new VisorDrop[18]") && visor.Contains("ScopeSight.Current.Live")
                && !visor.Contains("new Rect(0, 0, w, 18)"), "Peripheral pool replaces old rain stripe and hides in scopes");
            string nvg = File.ReadAllText(Path.Combine(dir, "Tactics", "NightVisionSystem.cs"));
            Assert(nvg.Contains("new Texture2D(512, 256") && nvg.Contains("new Texture2D(128, 128")
                && nvg.Contains("grainImage.uvRect") && !nvg.Contains("float sideW"), "Procedural binocular mask and live tube grain");
            string bullets = File.ReadAllText(Path.Combine(dir, "Tactics", "BallisticsVfxSystem.cs"));
            Assert(bullets.Contains("new object[6]") && bullets.Contains("lumBoost *= 1.20f")
                && bullets.Contains("startLifetime = spec.LifetimeSec"), "Rate-limited pooled heavy-caliber vapor and HDR tracers");
        }

        private static void TestGraphicsBootstrapAndSettingsContracts()
        {
            string dir = FindModSourceDirectory();
            string plugin = File.ReadAllText(Path.Combine(dir,"Plugin.cs"));
            Assert(plugin.Contains("AddComponent<AtmosphericVisualsSystem>()") && plugin.Contains("AddComponent<FirstPersonWeaponVisualsSystem>()"), "Both runtime systems registered");
            string warmup = File.ReadAllText(Path.Combine(dir,"Optimization","FrameWarmupSystem.cs"));
            Assert(warmup.Contains("AtmosphericVisualsSystem.Instance?.WarmupAssets()")
                && warmup.Contains("FirstPersonWeaponVisualsSystem.Instance?.WarmupAssets()")
                && warmup.Contains("CombatImmersionSystem.Instance?.WarmupVisualAssets()")
                && warmup.Contains("NightVisionSystem.Instance?.WarmupVisualAssets()"), "All graphics assets prewarmed");
            foreach (string path in new[] { Path.Combine(dir,"UI","ModUI.cs"), Path.Combine(dir,"Optimization","SettingsTabInjector.cs") })
            {
                string ui = File.ReadAllText(path);
                Assert(ui.Contains("Mathf.Clamp(ModConfig.UltraLookMode.Value, 0, 4)")
                    && ui.Contains("ModConfig.EnableOneShotSkyReflections.Value")
                    && ui.Contains("ModConfig.EnableAtmosphericVolumetrics.Value")
                    && ui.Contains("ModConfig.EnableFirstPersonPolish.Value"), "Mode 4 and all toggles in both UIs");
            }
            string config = File.ReadAllText(Path.Combine(dir,"ModConfig.cs"));
            Assert(config.Contains("new AcceptableValueRange<int>(0, 4)")
                && config.Contains("UltraLookMode.Value = 4;"), "Balanced preset selects new package");
        }

        private static void TestGraphicsVfxGovernorAndBudgets()
        {
            // 1. AutoZeroLoss keeps full 30m near fidelity while gracefully scaling down under crowd / EmergencyLow
            var autoCalm = GraphicsVfxModel.EvaluateVfxFrameBudget(VfxQualityPreset.AutoZeroLoss, GovernorTier.Balanced, 14f, 20, 1.0f);
            var autoMass = GraphicsVfxModel.EvaluateVfxFrameBudget(VfxQualityPreset.AutoZeroLoss, GovernorTier.Balanced, 18f, 120, 0.8f);
            var autoEmg = GraphicsVfxModel.EvaluateVfxFrameBudget(VfxQualityPreset.AutoZeroLoss, GovernorTier.EmergencyLow, 42f, 60, 0.7f);
            var ultra = GraphicsVfxModel.EvaluateVfxFrameBudget(VfxQualityPreset.UltraRealism, GovernorTier.EmergencyLow, 40f, 120, 1.0f);
            var light = GraphicsVfxModel.EvaluateVfxFrameBudget(VfxQualityPreset.LightFast, GovernorTier.Ultra, 10f, 10, 1.0f);
            var off = GraphicsVfxModel.EvaluateVfxFrameBudget(VfxQualityPreset.VanillaOff, GovernorTier.Ultra, 10f, 10, 1.0f);

            Assert(autoCalm.NearFullFidelityRadiusM >= 29f && autoCalm.AllowQuarterResMicroBloom && autoCalm.ShotMarkCapacity >= 768,
                "AutoZeroLoss calm budget must enable Micro-Bloom and >=768 shot marks");
            Assert(autoMass.MaxVfxDistanceM < autoCalm.MaxVfxDistanceM && autoMass.ShotMarkCapacity <= 512,
                "AutoZeroLoss must tighten distant VFX & mark cap at 120 alive soldiers");
            Assert(!autoEmg.AllowQuarterResMicroBloom && autoEmg.MaxTransientFlashLights == 0 && autoEmg.ParticleCountScale01 < autoMass.ParticleCountScale01,
                "AutoZeroLoss EmergencyLow must disable Micro-Bloom & flash lights");
            Assert(ultra.AllowQuarterResMicroBloom && ultra.ShotMarkCapacity == 1024 && ultra.ScorchDecalCapacity == 256,
                "UltraRealism must keep full Micro-Bloom and 1024/256 decal capacities");
            Assert(!light.AllowQuarterResMicroBloom && light.MaxTransientFlashLights == 0,
                "LightFast must keep Micro-Bloom and flash lights off");
            Assert(off.ParticleCountScale01 == 0f && off.ScorchDecalCapacity == 0 && off.RainSplashInstanceCount == 0,
                "VanillaOff must disable custom VFX budgets");
        }

        private static void TestGraphicsPostGradeWetnessGasAndBlasts()
        {
            // 1. Color grading profiles & upscale crispness compensation
            var tacNative = GraphicsVfxModel.EvaluatePostGrade(ColorGradingProfileId.TacticalRealism, 1.0f, 0, WeatherMode.Clear);
            var tac480p = GraphicsVfxModel.EvaluatePostGrade(ColorGradingProfileId.TacticalRealism, 0.44f, 0, WeatherMode.Clear);
            var cine = GraphicsVfxModel.EvaluatePostGrade(ColorGradingProfileId.CinematicContrast, 1.0f, 0, WeatherMode.Clear);
            var body = GraphicsVfxModel.EvaluatePostGrade(ColorGradingProfileId.ColdBodycam, 1.0f, 0, WeatherMode.Clear);
            var van = GraphicsVfxModel.EvaluatePostGrade(ColorGradingProfileId.Vanilla, 0.50f, 2, WeatherMode.Rain);

            Assert(tac480p.GradeY_Contrast > tacNative.GradeY_Contrast && tac480p.UpscaleCrispBoost > 0.05f,
                "Low 3D render scale must lift true DXBC contrast (.y) to counter bilinear softness");
            Assert(tacNative.GradeY_Contrast >= GraphicsVfxModel.ZeroBlackLiftContrast,
                "TacticalRealism must keep contrast (.y) >= 1.042 to prevent milky black-floor lift");
            Assert(body.GradeZ_Saturation < cine.GradeZ_Saturation && body.WbB > cine.WbB,
                "ColdBodycam must be cooler & less saturated (.z) than CinematicContrast");
            Assert(van.UpscaleCrispBoost == 0f && Math.Abs(van.GradeX_Exposure - 1.50f) < 0.001f,
                "Vanilla color profile must preserve original grading vector");

            // 2. PBR surface rain wetness
            var dryAsph = GraphicsVfxModel.EvaluateSurfaceWetness(PbrSurfaceClass.Asphalt, WeatherMode.Clear, 0.12f);
            var wetAsph = GraphicsVfxModel.EvaluateSurfaceWetness(PbrSurfaceClass.Asphalt, WeatherMode.Rain, 0.12f);
            var wetMetal = GraphicsVfxModel.EvaluateSurfaceWetness(PbrSurfaceClass.Metal, WeatherMode.Rain, 0.25f);
            Assert(dryAsph.AlbedoDarkenMult == 1.0f && dryAsph.WetGlossiness == 0.12f && dryAsph.RainSplashStrength01 == 0f,
                "Clear weather must leave surface dry");
            Assert(wetAsph.AlbedoDarkenMult < 0.85f && wetAsph.WetGlossiness > 0.65f && wetAsph.RainSplashStrength01 >= 0.9f,
                "Rain must darken asphalt and raise glossiness");
            Assert(wetMetal.AlbedoDarkenMult > wetAsph.AlbedoDarkenMult && wetMetal.WetGlossiness > 0.60f,
                "Metal must darken far less than porous asphalt in rain");

            // 3. Muzzle gas signatures (Suppressor vs DTK vs Bare)
            var sup = GraphicsVfxModel.EvaluateMuzzleGas(MuzzleDeviceClass.Suppressor, 2000f, 0.60f, 0.30f, false);
            var dtkProne = GraphicsVfxModel.EvaluateMuzzleGas(MuzzleDeviceClass.MuzzleBrakeDtk, 2400f, 0.20f, 0.25f, false);
            var dtkStand = GraphicsVfxModel.EvaluateMuzzleGas(MuzzleDeviceClass.MuzzleBrakeDtk, 2400f, 0.20f, 1.40f, false);
            Assert(sup.SuppressBrightFlash && sup.SideJetCount == 0 && sup.PortPuffStrength > dtkProne.PortPuffStrength && sup.GroundDustStrength == 0f,
                "Suppressor must suppress bright flash and vent heavily from ejection port");
            Assert(dtkProne.SideJetCount == 2 && dtkProne.GroundDustStrength > 0.6f && dtkStand.GroundDustStrength == 0f,
                "DTK brake must emit 2 side jets and kick ground dust when prone");

            // 4. Blast visual scaling
            var gren = GraphicsVfxModel.EvaluateBlastVisual(3.0f, 1.0f);
            var tank = GraphicsVfxModel.EvaluateBlastVisual(14.0f, 1.0f);
            Assert(tank.ExplosionScale > gren.ExplosionScale && tank.ScorchDiameterM > gren.ScorchDiameterM && tank.DustRingCount >= gren.DustRingCount,
                "Blast visuals must scale monotonically with explosive power");

            // 5. Weather + skybox hemisphere combination
            var day = MapOptModel.GetLightingProfile(0);
            var dayRain = MapOptModel.CombineLightingWithWeather(day, WeatherMode.Rain);
            var night = MapOptModel.GetLightingProfile(2);
            var nightFog = MapOptModel.CombineLightingWithWeather(night, WeatherMode.HeavyFog);
            Assert(dayRain.CloudCover > day.CloudCover && dayRain.SunIntensityMult < day.SunIntensityMult,
                "Rain must increase cloud cover and dim direct sun");
            Assert(nightFog.CloudCover >= 0.90f && nightFog.SkyExposureMult <= night.SkyExposureMult,
                "HeavyFog must push cloud cover near overcast ceiling");

            // 6. Full NaN / Inf fuzz safety
            var fuzzBudget = GraphicsVfxModel.EvaluateVfxFrameBudget((VfxQualityPreset)99, GovernorTier.Balanced, float.NaN, -5, float.PositiveInfinity);
            var fuzzGrade = GraphicsVfxModel.EvaluatePostGrade((ColorGradingProfileId)(-3), float.NaN, 99, WeatherMode.Rain);
            var fuzzWet = GraphicsVfxModel.EvaluateSurfaceWetness((PbrSurfaceClass)42, WeatherMode.Rain, float.NaN);
            var fuzzGas = GraphicsVfxModel.EvaluateMuzzleGas((MuzzleDeviceClass)(-1), float.PositiveInfinity, float.NaN, float.NegativeInfinity, false);
            var fuzzBlast = GraphicsVfxModel.EvaluateBlastVisual(float.NaN, float.PositiveInfinity);
            Assert(!float.IsNaN(fuzzBudget.MaxVfxDistanceM) && !float.IsInfinity(fuzzBudget.ParticleCountScale01), "Budget NaN/Inf guard failed");
            Assert(!float.IsNaN(fuzzGrade.GradeX_Exposure) && !float.IsNaN(fuzzGrade.GradeY_Contrast) && !float.IsNaN(fuzzGrade.BloomIntensity), "PostGrade NaN/Inf guard failed");
            Assert(!float.IsNaN(fuzzWet.AlbedoDarkenMult) && !float.IsNaN(fuzzWet.WetGlossiness), "Wetness NaN/Inf guard failed");
            Assert(!float.IsNaN(fuzzGas.FlashScale) && !float.IsNaN(fuzzGas.HotBarrelWispRateHz), "MuzzleGas NaN/Inf guard failed");
            Assert(!float.IsNaN(fuzzBlast.ExplosionScale) && !float.IsNaN(fuzzBlast.ScorchDiameterM), "BlastVisual NaN/Inf guard failed");
        }

        private static void TestGraphicsStaticEngineGuards()
        {
            string modDir = FindModSourceDirectory();
            string[] allCs = Directory.GetFiles(modDir, "*.cs", SearchOption.AllDirectories);
            var bannedAmbient = new Regex(@"\bRenderSettings\.(ambientSkyColor|ambientEquatorColor|ambientGroundColor)\b", RegexOptions.Compiled);
            for (int i = 0; i < allCs.Length; i++)
            {
                string[] lines = File.ReadAllLines(allCs[i]);
                for (int ln = 0; ln < lines.Length; ln++)
                {
                    string codeOnly = Regex.Replace(lines[ln], @"//.*$", string.Empty);
                    var m = bannedAmbient.Match(codeOnly);
                    Assert(!m.Success, $"Forbidden stripped RenderSettings API `{m.Value}` at {Path.GetFileName(allCs[i])}:{ln + 1}");
                }
            }

            string bvfx = File.ReadAllText(Path.Combine(modDir, "Tactics", "BattlefieldVfxSystem.cs"));
            Assert(bvfx.Contains("SceneManager.sceneLoaded += OnSceneLoaded")
                && bvfx.Contains("SceneManager.sceneLoaded -= OnSceneLoaded")
                && bvfx.Contains("InstancedBatchBucket"),
                "BattlefieldVfxSystem must subscribe/unsubscribe sceneLoaded and use InstancedBatchBucket");
        }
    }
}
