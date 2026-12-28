using System;
using System.IO;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestShadowOffVisualsAndHudContracts()
        {
            // 1. EvaluatePostGrade shadowsDisabled calibration
            var tacOn = GraphicsVfxModel.EvaluatePostGrade(ColorGradingProfileId.TacticalRealism, 0.80f, 0, WeatherMode.Clear, shadowsDisabled: false);
            var tacOff = GraphicsVfxModel.EvaluatePostGrade(ColorGradingProfileId.TacticalRealism, 0.80f, 0, WeatherMode.Clear, shadowsDisabled: true);
            Assert(tacOff.BloomThreshold > tacOn.BloomThreshold + 0.15f, "Shadows-off must raise bloom threshold to stop milky haze");
            Assert(tacOff.BloomSoftKnee <= 0.20f, "Shadows-off must tighten bloom soft-knee");
            Assert(tacOff.BloomIntensity < tacOn.BloomIntensity * 0.70f, "Shadows-off must damp bloom intensity");
            Assert(tacOff.GradeY_Contrast > tacOn.GradeY_Contrast, "Shadows-off must boost true DXBC contrast (.y)");
            Assert(tacOff.GradeY_Contrast >= GraphicsVfxModel.ZeroBlackLiftContrast, "Shadows-off contrast must keep pure black floor >= 1.042");
            Assert(tacOff.GradeX_Exposure < tacOn.GradeX_Exposure, "Shadows-off must slightly lower exposure (.x)");

            // Verify no non-Vanilla profile or weather/time ever drops contrast below ZeroBlackLiftContrast (no milky grey floor!)
            foreach (ColorGradingProfileId prof in new[] { ColorGradingProfileId.TacticalRealism, ColorGradingProfileId.CinematicContrast, ColorGradingProfileId.ColdBodycam })
                foreach (int lm in new[] { 0, 1, 2 })
                    foreach (WeatherMode w in new[] { WeatherMode.Clear, WeatherMode.Overcast, WeatherMode.Rain, WeatherMode.HeavyFog })
                    {
                        var g = GraphicsVfxModel.EvaluatePostGrade(prof, 0.80f, lm, w, shadowsDisabled: false);
                        Assert(g.GradeY_Contrast >= GraphicsVfxModel.ZeroBlackLiftContrast,
                            $"{prof} lm={lm} w={w} dropped GradeY_Contrast={g.GradeY_Contrast:0.000} below {GraphicsVfxModel.ZeroBlackLiftContrast}");
                    }

            var vanOn = GraphicsVfxModel.EvaluatePostGrade(ColorGradingProfileId.Vanilla, 1.0f, 0, WeatherMode.Clear, shadowsDisabled: false);
            Assert(Math.Abs(vanOn.GradeX_Exposure - 1.50f) < 0.001f && vanOn.UpscaleCrispBoost == 0f, "Vanilla grading unchanged when shadows are on");

            // 2. EvaluateShadowOffLightingScale
            var scaleOn = GraphicsVfxModel.EvaluateShadowOffLightingScale(false);
            var scaleOff = GraphicsVfxModel.EvaluateShadowOffLightingScale(true);
            Assert(scaleOn.SunIntensityScale == 1f && scaleOn.AmbientIntensityScale == 1f && scaleOn.ReflectionIntensityScale == 1f, "Normal lighting scale must be 1.0");
            Assert(scaleOff.SunIntensityScale < 0.96f && scaleOff.AmbientIntensityScale < 0.90f && scaleOff.ReflectionIntensityScale < 0.78f, "Shadows-off must gently dial back direct/ambient/reflection washout");

            // 3. Runtime source guards
            string modDir = FindModSourceDirectory();
            string optPatches = File.ReadAllText(Path.Combine(modDir, "Optimization", "OptimizationPatches.cs"));
            Assert(optPatches.Contains("m.SetTexture(\"_BloomLow\", rtQ0)") && optPatches.Contains("Graphics.Blit(rtE, rtQ1, m, 4)"),
                "Pass 4 must pass higher-res rtQ0 to _BloomLow and blit lower-res rtE (matching vanilla UltraLook)");
            Assert(optPatches.Contains("HelmetCam hc =") && !optPatches.Contains("m.SetFloat(PropBodyCam, 1f);"),
                "_BodyCam must reflect actual HelmetCam state, never flip on bloom fallback");

            string optMgr = File.ReadAllText(Path.Combine(modDir, "Optimization", "OptimizationManager.cs"));
            Assert(optMgr.Contains("ModConfig.UltraLookMode.Value != 4 && main.depthTextureMode != DepthTextureMode.None"),
                "OptimizationManager must NOT clobber Mode 4 SSAO DepthTextureMode.Depth");

            string gov = File.ReadAllText(Path.Combine(modDir, "Optimization", "PerformanceGovernorSystem.cs"));
            Assert(gov.Contains("shadowsOff ? 0f : CurrentDecision.ShadowDistanceMeters"),
                "PerformanceGovernorSystem must preserve ShadowMode == 0");

            string sqHud = File.ReadAllText(Path.Combine(modDir, "Tactics", "SquadTacticsExtSystem.cs"));
            Assert(!sqHud.Contains("Screen.width * 0.5f - 220f, 6f"),
                "SquadTacticsExtSystem must not overlap vanilla Alpha scoreboard at top-center y=6");
        }

        private static void TestArsenalUiModelContracts()
        {
            // Scroll clamping & NaN/Inf safety
            Assert(ArsenalUiModel.ClampScrollOffsetY(250f, 1200f, 474f) == 250f, "Valid scroll offset preserved");
            Assert(ArsenalUiModel.ClampScrollOffsetY(2000f, 1200f, 474f) == 726f, "Overshoot clamped to maxScroll");
            Assert(ArsenalUiModel.ClampScrollOffsetY(-40f, 1200f, 474f) == 0f, "Negative clamped to 0");
            Assert(ArsenalUiModel.ClampScrollOffsetY(120f, 300f, 474f) == 0f, "Content shorter than viewport clamps to 0");
            Assert(ArsenalUiModel.ClampScrollOffsetY(float.NaN, float.PositiveInfinity, 474f) == 0f, "NaN/Inf sanitized to 0");

            // Stat deltas
            var recGood = ArsenalUiModel.FormatStatDelta(0.72f, 1.00f, lowerIsBetter: true, asPercent: true);
            Assert(recGood.Text == "-28%" && recGood.Sentiment == 1, "Lower recoil is positive sentiment (-28%)");
            var recBad = ArsenalUiModel.FormatStatDelta(1.15f, 1.00f, lowerIsBetter: true, asPercent: true);
            Assert(recBad.Text == "+15%" && recBad.Sentiment == -1, "Higher recoil is negative sentiment (+15%)");
            var magGood = ArsenalUiModel.FormatStatDelta(45f, 30f, lowerIsBetter: false, asPercent: false);
            Assert(magGood.Text == "+15" && magGood.Sentiment == 1, "Bigger mag is positive sentiment (+15)");
            var same = ArsenalUiModel.FormatStatDelta(1.0f, 1.0f, lowerIsBetter: true, asPercent: true);
            Assert(same.Text == "" && same.Sentiment == 0, "Equal stats produce empty delta");

            // Installed count & category dot badges
            Assert(ArsenalUiModel.CountInstalledMods(0, 0, 0, 0, 0, 0, 0, 0, 0, 0) == 0, "Stock counts 0 mods");
            Assert(ArsenalUiModel.CountInstalledMods(2, 1, 0, 0, 0, 0, 1, 0, 2, 0) == 4, "Counts non-stock slots accurately");
            Assert(ArsenalUiModel.IsCategoryModded(ArsenalModCategory.Optic, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0), "Optic modded badge");
            Assert(!ArsenalUiModel.IsCategoryModded(ArsenalModCategory.Muzzle, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0), "Muzzle unmodded");
            Assert(ArsenalUiModel.IsCategoryModded(ArsenalModCategory.Tactical, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0), "Tactical badge tracks flashlight");

            // Weapon class filtering
            Assert(ArsenalUiModel.MatchesWeaponFilter(ArsenalWeaponFilter.Smg, "mp7", false, false, false, false, false), "mp7 matches SMG");
            Assert(ArsenalUiModel.MatchesWeaponFilter(ArsenalWeaponFilter.Smg, "p90", false, false, false, false, false), "p90 matches SMG");
            Assert(!ArsenalUiModel.MatchesWeaponFilter(ArsenalWeaponFilter.Assault, "mp5sd", false, false, false, false, false), "SMG excluded from Assault");
            Assert(ArsenalUiModel.MatchesWeaponFilter(ArsenalWeaponFilter.Assault, "hk416", false, false, false, false, false), "hk416 matches Assault");
            Assert(ArsenalUiModel.MatchesWeaponFilter(ArsenalWeaponFilter.Pistol, "g19", false, false, false, false, true), "g19 matches Pistol");
            Assert(ArsenalUiModel.MatchesWeaponFilter(ArsenalWeaponFilter.Launcher, "rpg7", true, false, false, false, false), "rpg7 matches Launcher");

            // Scroll persistence wired into all menus
            string modDir = FindModSourceDirectory();
            string modUi = File.ReadAllText(Path.Combine(modDir, "UI", "ModUI.cs"));
            Assert(modUi.Contains("CaptureScrollY") && modUi.Contains("RestoreScrollY") && modUi.Contains("BuildStickyModsHeader"),
                "ModUI must preserve scroll and render sticky mods header");
            string loadout = File.ReadAllText(Path.Combine(modDir, "UI", "OperatorLoadoutUI.cs"));
            Assert(loadout.Contains("savedScrollOffsets") && loadout.Contains("RestoreScrollY"),
                "OperatorLoadoutUI must preserve scroll offsets across rebuilds");
            string settings = File.ReadAllText(Path.Combine(modDir, "Optimization", "SettingsTabInjector.cs"));
            Assert(settings.Contains("savedOptScrollY") && settings.Contains("RestoreScrollY"),
                "SettingsTabInjector must preserve scroll offset on preset clicks");
        }

        private static void TestBotLocomotionStabilityModelContracts()
        {
            // 1. Transient single-leg grace support
            var supEarly = BotLocomotionStabilityModel.EvaluateTransientSupport(false, false, false, false, 0.03f, 2.0f, 0.92f, 0.90f, 0.92f);
            var supLate = BotLocomotionStabilityModel.EvaluateTransientSupport(false, false, false, false, 0.12f, 2.0f, 0.92f, 0.90f, 0.92f);
            var supExpired = BotLocomotionStabilityModel.EvaluateTransientSupport(false, false, false, false, 0.20f, 2.0f, 0.92f, 0.90f, 0.92f);
            var supAfterHit = BotLocomotionStabilityModel.EvaluateTransientSupport(false, false, false, false, 0.03f, 0.10f, 0.92f, 0.90f, 0.92f);
            var supTilted = BotLocomotionStabilityModel.EvaluateTransientSupport(false, false, false, false, 0.03f, 2.0f, 0.40f, 0.90f, 0.92f);
            Assert(supEarly.Active && supLate.Active && supEarly.SupportScale01 > supLate.SupportScale01, "Transient support active and decays smoothly within grace window");
            Assert(!supExpired.Active && !supAfterHit.Active && !supTilted.Active, "Transient support yields after grace, on impact, or on severe tilt");

            // 2. Balance damping
            var dampStand = BotLocomotionStabilityModel.EvaluateBalanceDamping(false, false, 1.0f, 2.0f, 0.2f, 0.1f);
            var dampHit = BotLocomotionStabilityModel.EvaluateBalanceDamping(false, false, 1.0f, 0.15f, 0.2f, 0.1f);
            Assert(dampStand.Active && dampStand.SlerpDamperMult > 1.45f, "Standing bot gets near-critical damper boost");
            Assert(!dampHit.Active, "Balance damping yields immediately after bullet hit");

            // 3. Yaw turn limits
            var botStrafe = BotLocomotionStabilityModel.EvaluateHeadingTurnLimit(true, true, false, false, 90f);
            var playerStrafe = BotLocomotionStabilityModel.EvaluateHeadingTurnLimit(true, true, false, true, 90f);
            Assert(botStrafe.MaxYawDegPerSec <= 220f && botStrafe.TurnSpeedSlowdown01 < 0.95f, "AI bots cap yaw turn rate and slow into sharp turns");
            Assert(playerStrafe.MaxYawDegPerSec > 500f && playerStrafe.TurnSpeedSlowdown01 == 1f, "Player yaw stays uncapped");

            // 4. Facing hysteresis deadzone & slew rate
            float hold = BotLocomotionStabilityModel.EvaluateFacingHysteresis(10f, 14f, 0.05f, false, 30f, false);
            Assert(Math.Abs(hold - 10f) < 0.001f, "Small stationary yaw delta inside 6-deg deadzone must hold steady");
            float slewIdle = BotLocomotionStabilityModel.EvaluateFacingHysteresis(0f, 120f, 0.1f, false, 30f, false);
            float slewUrgent = BotLocomotionStabilityModel.EvaluateFacingHysteresis(0f, 120f, 0.1f, true, 8f, false);
            Assert(slewIdle > 10f && slewIdle < 15f && slewUrgent > slewIdle, "Facing slew rate is smooth and faster for close visible threat");

            // 5. Obstacle avoid side commit
            Assert(BotLocomotionStabilityModel.EvaluateAvoidSideCommit(-1f, 1f, 0.20f) == 1f, "Committed side holds during commit window");
            Assert(BotLocomotionStabilityModel.EvaluateAvoidSideCommit(-1f, 1f, 0f) == -1f, "Desired side applies once commit expires");

            // 6. Missed step catch
            Assert(BotLocomotionStabilityModel.ShouldCatchMissedStep(false, 2.0f, 0.9f, 0.9f, 0.85f, 0.4f, 2.0f), "Healthy turning bot rescued from false missed step");
            Assert(!BotLocomotionStabilityModel.ShouldCatchMissedStep(false, 0.2f, 0.9f, 0.9f, 0.85f, 0.4f, 2.0f), "Never catches immediately after bullet hit");
            Assert(!BotLocomotionStabilityModel.ShouldCatchMissedStep(false, 2.0f, 0.2f, 0.9f, 0.85f, 0.4f, 2.0f), "Never catches with injured leg");

            // 7. Living solver floor & anti-sway extended balance cutoff
            Assert(RagdollPhysicsModel.MinLivingSolverIterations >= 20 && RagdollPhysicsModel.MinLivingSolverVelocityIterations >= 5,
                "Living ragdoll solver floor raised to >=20/5");
            var leanSway = RagdollPhysicsModel.EvaluateLivingAntiSway(false, true, true, false, 1.0f, 0.5f, 2.0f, 0.0f, 0.50f);
            Assert(leanSway.Active, "Anti-sway must remain softly active at balanceError=0.50 instead of snapping off at 0.42");

            // 8. NaN / Inf fuzz guard
            var f1 = BotLocomotionStabilityModel.EvaluateTransientSupport(false, false, false, false, float.NaN, float.PositiveInfinity, float.NaN, float.NaN, float.NaN);
            var f2 = BotLocomotionStabilityModel.EvaluateBalanceDamping(false, false, float.NaN, float.NaN, float.PositiveInfinity, float.NaN);
            float f3 = BotLocomotionStabilityModel.EvaluateFacingHysteresis(float.NaN, float.PositiveInfinity, float.NaN, false, float.NaN, false);
            Assert(!f1.Active && !f2.Active && !float.IsNaN(f3) && !float.IsInfinity(f3), "All BotLocomotionStabilityModel outputs must be NaN/Inf safe");
        }

        private static void TestScopePolishExclusionAndRuntimeGuards()
        {
            // 1. IsPolishableWeaponShader whitelist
            Assert(GraphicsVfxModel.IsPolishableWeaponShader("Standard"), "Standard must be polishable");
            Assert(GraphicsVfxModel.IsPolishableWeaponShader("CombatSandbox/Rifle finish"), "Rifle finish must be polishable");
            Assert(GraphicsVfxModel.IsPolishableWeaponShader("Diffuse"), "Diffuse must be polishable");
            Assert(!GraphicsVfxModel.IsPolishableWeaponShader("CombatSandbox/Scope view"), "Scope view shader must NEVER be cloned");
            Assert(!GraphicsVfxModel.IsPolishableWeaponShader("Sprites/Default"), "Sprites/Default must NEVER be cloned");
            Assert(!GraphicsVfxModel.IsPolishableWeaponShader("Unlit/Color"), "Unlit/Color must NEVER be cloned");
            Assert(!GraphicsVfxModel.IsPolishableWeaponShader("Particles/Standard Unlit"), "Particle shader must NEVER be cloned");
            Assert(!GraphicsVfxModel.IsPolishableWeaponShader(""), "Empty shader must return false");
            Assert(!GraphicsVfxModel.IsPolishableWeaponShader(null), "Null shader must return false");

            // 2. ShouldSkipWeaponPolishRenderer checks
            Assert(GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("Optic", false), "Optic must be skipped");
            Assert(GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("AnyName", true), "Any ScopeSight renderer must be skipped");
            Assert(GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("DW_FlashlightVolume12", false), "DW_ runtime VFX must be skipped");
            Assert(GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("Reticle", false), "Reticle must be skipped");
            Assert(GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("HoloReticle", false), "HoloReticle must be skipped");
            Assert(GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("OkpChevron", false), "OkpChevron must be skipped");
            Assert(GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("RedDot", false), "RedDot must be skipped");
            Assert(GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("LensGlass", false), "LensGlass must be skipped");
            Assert(GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("FiberStrip", false), "FiberStrip must be skipped");
            Assert(GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("TritiumSights", false), "TritiumSights must be skipped");
            Assert(GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("StatusLed", false), "StatusLed must be skipped");
            Assert(GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("StudioEyepieceGlass", false), "StudioEyepieceGlass must be skipped");
            Assert(!GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("Receiver", false), "Receiver must stay polishable");
            Assert(!GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("MainBody", false), "MainBody must stay polishable");
            Assert(!GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("Barrel", false), "Barrel must stay polishable");
            Assert(!GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("ModOptic_Leupold_3_12x", false), "Scope housing must stay polishable");
            Assert(!GraphicsVfxModel.ShouldSkipWeaponPolishRenderer("Part_0", false), "Part_0 must stay polishable");

            // 3. Runtime wiring guards
            string modDir = FindModSourceDirectory();
            string fp = File.ReadAllText(Path.Combine(modDir, "Weapons", "FirstPersonWeaponVisualsSystem.cs"));
            Assert(fp.Contains("ShouldSkipWeaponPolishRenderer") && fp.Contains("IsPolishableWeaponShader")
                && fp.Contains("ScopeSight") && fp.Contains("surface.Clones[m] != surface.Original[m]"),
                "FirstPersonWeaponVisualsSystem must guard ScopeSight, shader whitelist, and Destroy");

            string optPatches = File.ReadAllText(Path.Combine(modDir, "Optimization", "OptimizationPatches.cs"));
            Assert(optPatches.Contains("eyepiece.sharedMaterial = scopeMat") && optPatches.Contains("liveScopeCam.depthTextureMode = DepthTextureMode.None"),
                "OptimizationPatches must self-heal ScopeSight eyepiece material and clear redundant depthTextureMode");

            string refl = File.ReadAllText(Path.Combine(modDir, "Tactics", "TacticalReflectionCache.cs"));
            string diag = File.ReadAllText(Path.Combine(modDir, "Diagnostics", "ModDiagnostics.cs"));
            Assert(refl.Contains("ScopeSightEyepieceRef") && diag.Contains("typeof(ScopeSight), \"eyepiece\"") && diag.Contains("ScopeSightEyepieceRef"),
                "ScopeSight.eyepiece reflection must be cached and audited in ModDiagnostics");

            string builder = File.ReadAllText(Path.Combine(modDir, "Weapons", "CustomWeaponMeshBuilder.cs"));
            Assert(builder.Contains("TryAttachStockDwScope") && builder.Contains("TryLoadAttachmentPieces")
                && builder.Contains("\"vss\"") && builder.Contains("\"awm\"") && builder.Contains("\"m82\"") && builder.Contains("\"dvl10\""),
                "CustomWeaponMeshBuilder must mount calibrated MWP stock scopes on vss, awm, m82, dvl10");
        }
    }
}
