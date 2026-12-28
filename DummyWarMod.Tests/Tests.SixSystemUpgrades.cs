using System;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestSixSystemUpgradesContracts()
        {
            // 1. Realistic weapon thermal accumulation (suppressor glows ~60 shots, barrel ~100-120 shots, 1 mag = 0 glow)
            var thermal = default(WeaponThermalState);
            for (int i = 0; i < 30; i++)
                GraphicsVfxModel.StepWeaponThermal(ref thermal, 1, MuzzleDeviceClass.Suppressor, false, false, 0.10f);
            Assert(GraphicsVfxModel.EvaluateWeaponHeatGlow(MuzzleDeviceClass.Suppressor, thermal.SuppressorTemp01).Intensity == 0f,
                $"1 mag (30 shots) suppressor must NOT glow (temp={thermal.SuppressorTemp01:0.000})");
            Assert(GraphicsVfxModel.EvaluateWeaponHeatGlow(MuzzleDeviceClass.MuzzleBrakeDtk, thermal.BarrelTemp01).Intensity == 0f,
                $"1 mag (30 shots) barrel must NOT glow (temp={thermal.BarrelTemp01:0.000})");

            // Continue to 70 consecutive shots (~7s sustained fire)
            for (int i = 0; i < 40; i++)
                GraphicsVfxModel.StepWeaponThermal(ref thermal, 1, MuzzleDeviceClass.Suppressor, false, false, 0.10f);
            var supGlow70 = GraphicsVfxModel.EvaluateWeaponHeatGlow(MuzzleDeviceClass.Suppressor, thermal.SuppressorTemp01);
            var barGlow70 = GraphicsVfxModel.EvaluateWeaponHeatGlow(MuzzleDeviceClass.MuzzleBrakeDtk, thermal.BarrelTemp01);
            Assert(supGlow70.Intensity > 0f && supGlow70.Intensity < 0.4f,
                $"~70 sustained shots suppressor should begin faint dark-cherry glow (temp={thermal.SuppressorTemp01:0.000}, int={supGlow70.Intensity:0.000})");
            Assert(barGlow70.Intensity == 0f,
                $"~70 sustained shots barrel should NOT glow yet (temp={thermal.BarrelTemp01:0.000})");

            // Continue to 140 consecutive shots (~14s continuous fire)
            for (int i = 0; i < 70; i++)
                GraphicsVfxModel.StepWeaponThermal(ref thermal, 1, MuzzleDeviceClass.Suppressor, false, false, 0.10f);
            var barGlow140 = GraphicsVfxModel.EvaluateWeaponHeatGlow(MuzzleDeviceClass.MuzzleBrakeDtk, thermal.BarrelTemp01);
            var supGlow140 = GraphicsVfxModel.EvaluateWeaponHeatGlow(MuzzleDeviceClass.Suppressor, thermal.SuppressorTemp01);
            Assert(barGlow140.Intensity > 0f && supGlow140.Intensity <= 1.55f,
                $"140 sustained shots barrel should glow subtly and suppressor stay <=1.55 (b={thermal.BarrelTemp01:0.00}, s={thermal.SuppressorTemp01:0.00})");

            // Cooling down 25s clears barrel glow
            for (int i = 0; i < 50; i++)
                GraphicsVfxModel.StepWeaponThermal(ref thermal, 0, MuzzleDeviceClass.Suppressor, false, false, 0.50f);
            Assert(GraphicsVfxModel.EvaluateWeaponHeatGlow(MuzzleDeviceClass.MuzzleBrakeDtk, thermal.BarrelTemp01).Intensity == 0f,
                $"Barrel must cool below glow threshold after 25s (temp={thermal.BarrelTemp01:0.00})");

            // 2. Hold-C 3rd-person rear-view mirror camera state machine
            var rv = default(RearViewHoldState);
            var tapDown = RearViewCameraModel.Step(ref rv, new RearViewInput { Enabled = true, IsThirdPersonAllowed = true, KeyDown = true, KeyHeld = true, DeltaSec = 0.05f });
            Assert(!tapDown.Active && tapDown.SuppressVanillaRestDown && !tapDown.EmitShortTapRest, "Initial C press must suppress Rest and pend hold");
            var tapUp = RearViewCameraModel.Step(ref rv, new RearViewInput { Enabled = true, IsThirdPersonAllowed = true, KeyHeld = false, DeltaSec = 0.05f });
            Assert(!tapUp.Active && tapUp.EmitShortTapRest, "Short C tap (<0.20s) must emit vanilla weapon Rest");

            // Hold >= 0.20s activates rear view
            RearViewCameraModel.Step(ref rv, new RearViewInput { Enabled = true, IsThirdPersonAllowed = true, KeyDown = true, KeyHeld = true, DeltaSec = 0.10f });
            var held = RearViewCameraModel.Step(ref rv, new RearViewInput { Enabled = true, IsThirdPersonAllowed = true, KeyHeld = true, DeltaSec = 0.15f });
            Assert(held.Active && held.Blend01 > 0f, "Holding C >= 0.20s in 3rd-person must activate RearView");

            // Aim/Fire cancels immediately
            var aimCancel = RearViewCameraModel.Step(ref rv, new RearViewInput { Enabled = true, IsThirdPersonAllowed = true, KeyHeld = true, AimOrFirePressed = true, DeltaSec = 0.02f });
            Assert(!aimCancel.Active && aimCancel.Blend01 == 0f, "Aim/Fire must immediately cancel RearView");

            // 1st-person or Alt+C must never activate
            var fp = RearViewCameraModel.Step(ref rv, new RearViewInput { Enabled = true, IsThirdPersonAllowed = false, KeyDown = true, KeyHeld = true, DeltaSec = 0.25f });
            var altC = RearViewCameraModel.Step(ref rv, new RearViewInput { Enabled = true, IsThirdPersonAllowed = true, AltHeld = true, KeyDown = true, KeyHeld = true, DeltaSec = 0.25f });
            Assert(!fp.Active && !fp.SuppressVanillaRestDown && !altC.Active && !altC.SuppressVanillaRestDown, "1st-person & Alt+C must NOT trigger RearView");
            var pose = RearViewCameraModel.ComputeRearPose(45f, 10f, false);
            Assert(Math.Abs(pose.RearYawDeg - 225f) < 0.01f && pose.BackDistanceM >= 2.0f, "Rear pose must look 180 deg behind");

            // 3. Multi-target X-Ray selection & 4-path ring buffer
            Assert(XRaySelectionModel.ComputeCandidateScore(26f, 1f, false, true, 25f) < 0f, "Targets beyond 25m must be excluded");
            Assert(XRaySelectionModel.ComputeCandidateScore(5f, 1f, false, true, 25f) > XRaySelectionModel.ComputeCandidateScore(15f, 0f, true, false, 25f),
                "Closer living injured target in front must score higher");

            var anat = new AnatomyModel();
            for (int i = 0; i < 6; i++)
            {
                var p = new AnatomyPath
                {
                    Region = AnatomicalRegion.Chest,
                    Side = 0,
                    Entry = new SimVec3(0f, i * 0.01f, 0.1f),
                    End = new SimVec3(0f, i * 0.01f, -0.1f),
                    Organs = AnatomicalOrgan.LeftLung
                };
                anat.ApplyPath(in p, 1.5f);
            }
            Assert(anat.PathCount == 6 && anat.RecentPathCount == AnatomyModel.MaxStoredPaths, "Ring buffer must retain latest 4 paths while counting all 6");
            Assert(Math.Abs(anat.GetRecentPath(0).Entry.Y - 0.05f) < 0.001f, "Newest stored path must match 6th shot");

            // 4. Honest anatomical lethality
            var cheekOrgans = AnatomyModel.TraceOrgans(AnatomicalRegion.Head, new SimVec3(0.06f, -0.05f, 0.12f), new SimVec3(0.06f, -0.05f, 0.05f));
            Assert((cheekOrgans & AnatomicalOrgan.Brain) == 0, "Jaw/cheek graze must NOT strike Brain");
            var cheekDecision = AnatomyModel.EvaluateAnatomicalDeathRules(AnatomicalRegion.Head, cheekOrgans, BoneFractureFlags.JawMandible, 1.5f);
            Assert(cheekDecision.SuppressVanillaBrainDeath && cheekDecision.SuppressVanillaTraumaDeath, "Jaw/cheek miss must suppress instant Brain/Trauma death");

            var brainOrgans = AnatomyModel.TraceOrgans(AnatomicalRegion.Head, new SimVec3(0f, 0.06f, 0.10f), new SimVec3(0f, 0.06f, -0.10f));
            var brainDecision = AnatomyModel.EvaluateAnatomicalDeathRules(AnatomicalRegion.Head, brainOrgans, BoneFractureFlags.SkullCranium, 1.5f);
            Assert((brainOrgans & AnatomicalOrgan.Brain) != 0 && !brainDecision.SuppressVanillaBrainDeath, "Brain hit must remain lethal");

            var footDecision = AnatomyModel.EvaluateAnatomicalDeathRules(AnatomicalRegion.Foot, AnatomicalOrgan.None, BoneFractureFlags.None, 2.0f);
            Assert(footDecision.SuppressVanillaTraumaDeath && footDecision.ClampLimbTrauma, "Limb shots must NOT cause abstract HP trauma death");

            var heartOut = new AnatomyModel().ApplyOrganDamage(AnatomicalOrgan.Heart, 1.8f);
            Assert(heartOut.IsCriticalCardiovascular && heartOut.ImmediateCollapse && heartOut.HeartFailDelaySec > 0f, "Heart hit must trigger cardiovascular collapse");

            // Heavy .50 BMG cavitation in chest damages nearby organs even off-center
            var cavPath = AnatomyTissueModel.TracePath(AnatomicalRegion.Chest, new SimVec3(-0.02f, 0.02f, 0.12f), new SimVec3(-0.02f, 0.02f, -0.12f), 0, 6.0f);
            Assert((cavPath.Organs & (AnatomicalOrgan.Heart | AnatomicalOrgan.Aorta | AnatomicalOrgan.LeftLung)) != 0,
                "Heavy .50 BMG cavitation in chest must damage vital organs");

            // 5. Close-quarters point-blank firing model
            Assert(CloseQuartersFireModel.ComputeRetractMeters(0.30f, 0.65f, false, false) > 0.10f, "Rifle must retract in point-blank contact");
            Assert(CloseQuartersFireModel.ComputeRetractMeters(3.0f, 0.65f, false, false) == 0f, "Rifle must NOT retract at normal distance");
            Assert(CloseQuartersFireModel.ShouldRelaxShootAngle(true, 0.45f, 120f, -0.5f), "Player point-blank angle > 35 deg must be relaxed");
            Assert(CloseQuartersFireModel.ShouldStartBulletAtChamber(0.22f, 0.55f), "Bullet must spawn at chamber when barrel intersects enemy");
            Assert(!CloseQuartersFireModel.ShouldStartBulletAtChamber(1.50f, 0.55f), "Normal distant target must keep muzzle spawn");
            var wallNear = CloseQuartersFireModel.EvaluateWallPushClamp(0.45f, enemyWithinCqbRange: true, isPistol: false);
            Assert(wallNear.MaxPitchDeg <= 15f && wallNear.MaxBackSlideM >= 0.20f, "Wall pitch-up must soften near CQB enemy");

            // 6. Corpse intangibility budget default = 60s
            var bDefault = PhysicsAiLodModel.ComputeBudget(20, 1, 0f);
            Assert(Math.Abs(bDefault.CorpseStaticAfterSec - 60f) < 0.01f, $"Expected default CorpseStaticAfterSec = 60s, got {bDefault.CorpseStaticAfterSec}");
        }
    }
}
