using System;
using System.IO;
using System.Text.RegularExpressions;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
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

            Assert(tac480p.GradeX_Contrast > tacNative.GradeX_Contrast + 0.05f && tac480p.UpscaleCrispBoost > 0.05f,
                "Low 3D render scale must lift micro-contrast to counter bilinear softness");
            Assert(body.GradeY_Saturation < cine.GradeY_Saturation && body.WbB > cine.WbB,
                "ColdBodycam must be cooler & less saturated than CinematicContrast");
            Assert(van.UpscaleCrispBoost == 0f && Math.Abs(van.GradeX_Contrast - 1.50f) < 0.001f,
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
            Assert(!float.IsNaN(fuzzGrade.GradeX_Contrast) && !float.IsNaN(fuzzGrade.BloomIntensity), "PostGrade NaN/Inf guard failed");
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
