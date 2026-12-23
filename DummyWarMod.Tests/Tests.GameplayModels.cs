using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestAmmoScavengeModelIdea008()
        {
            // 1. Caliber normalization across Latin/Cyrillic symbols + cross-rifle compatibility
            var ak74 = AmmoScavengeModel.ResolveGroup("ak74", "5.45×39 мм", 30, false, false);
            var aks74u = AmmoScavengeModel.ResolveGroup("aks74u", "5.45х39 mm", 30, false, false);
            var rpk74 = AmmoScavengeModel.ResolveGroup("rpk74", "5.45x39", 45, false, true);
            Assert(ak74 == AmmoCompatGroup.Rifle545 && aks74u == AmmoCompatGroup.Rifle545 && rpk74 == AmmoCompatGroup.Rifle545,
                "AK-74, AKS-74U and RPK-74M must share Rifle545 group");
            Assert(AmmoScavengeModel.AreCompatible(ak74, rpk74), "5.45 rifles must be compatible");

            var asval = AmmoScavengeModel.ResolveGroup("asval", "9×39 мм", 20, false, false);
            var vss = AmmoScavengeModel.ResolveGroup("vss", "9x39 mm", 10, false, false);
            var vec45 = AmmoScavengeModel.ResolveGroup("custom45", ".45 ACP", 25, false, false);
            Assert(asval == AmmoCompatGroup.Subsonic9x39 && AmmoScavengeModel.AreCompatible(asval, vss),
                "AS Val and VSS must share Subsonic9x39");
            Assert(vec45 == AmmoCompatGroup.Smg45Acp && !AmmoScavengeModel.AreCompatible(ak74, vec45),
                ".45 ACP must map to Smg45Acp without colliding with 5.45");

            // 2. Belt-fed MGs stay strictly separate from box-fed rifles; launchers excluded
            var svd = AmmoScavengeModel.ResolveGroup("svd", "7.62×54R мм", 10, false, false);
            var pkm = AmmoScavengeModel.ResolveGroup("pkm", "7.62×54R мм", 100, false, true);
            var m4 = AmmoScavengeModel.ResolveGroup("m4", "5.56x45", 30, false, false);
            var m249 = AmmoScavengeModel.ResolveGroup("m249", "5.56x45", 100, false, true);
            var rpg = AmmoScavengeModel.ResolveGroup("rpg7", "85 мм", 1, true, false);
            Assert(svd == AmmoCompatGroup.Rifle762x54R && pkm == AmmoCompatGroup.Belt762x54R && !AmmoScavengeModel.AreCompatible(svd, pkm),
                "Belt-fed PKM must NOT share mags with box-fed SVD");
            Assert(m4 == AmmoCompatGroup.Rifle556 && m249 == AmmoCompatGroup.Belt556 && !AmmoScavengeModel.AreCompatible(m4, m249),
                "Belt-fed M249 must NOT share mags with M4");
            Assert(rpg == AmmoCompatGroup.None && !AmmoScavengeModel.AreCompatible(rpg, rpg),
                "Launchers must never scavenge");

            // 3. Exact transfer, mag-cap clamping, 8-mag spare cap, and zero infinite-ammo exploit
            var taken = new List<int>();
            var donorSpares = new List<int> { 45, 0, 28, 30 };
            var plan = AmmoScavengeModel.PlanTransfer(
                ak74, rpk74, receiverMagCap: 30, receiverCurrentSpareCount: 6, receiverBoxMagazine: true,
                donorLoadedRounds: 40, donorSpareMags: donorSpares, outAddedMags: taken);
            Assert(plan.CanScavenge, "Receiver with 6/8 mags must be able to scavenge 2 mags");
            Assert(plan.MagazinesAdded == 2 && taken.Count == 2, $"Expected 2 mags capped at 8 total, got {plan.MagazinesAdded}");
            Assert(taken[0] == 30 && taken[1] == 28, $"Expected [30, 28] clamped to AK-74 cap, got [{taken[0]}, {taken[1]}]");
            Assert(plan.DonorSpareRemoved == 2 && plan.DonorRemainingRounds == 40, "Loaded donor rounds remain untouched when slots filled by spares");

            // 4. Full receiver (8/8 spare mags) cannot hoard more
            var fullPlan = AmmoScavengeModel.PlanTransfer(
                ak74, aks74u, receiverMagCap: 30, receiverCurrentSpareCount: 8, receiverBoxMagazine: true,
                donorLoadedRounds: 30, donorSpareMags: new List<int> { 30 }, outAddedMags: taken);
            Assert(!fullPlan.CanScavenge && fullPlan.TotalRoundsTaken == 0, "8/8 spare mags cap must block hoarding");

            // 5. Stripping loaded mag from donor with empty spares leaves donor at 0 (no repeat exploit)
            var stripLoaded = AmmoScavengeModel.PlanTransfer(
                ak74, aks74u, receiverMagCap: 30, receiverCurrentSpareCount: 2, receiverBoxMagazine: true,
                donorLoadedRounds: 24, donorSpareMags: new List<int> { 0 }, outAddedMags: taken);
            Assert(stripLoaded.CanScavenge && stripLoaded.TotalRoundsTaken == 24 && stripLoaded.DonorRemainingRounds == 0,
                "Loaded rounds must be stripped cleanly and leave donor at 0");
            var secondTry = AmmoScavengeModel.PlanTransfer(
                ak74, aks74u, receiverMagCap: 30, receiverCurrentSpareCount: 3, receiverBoxMagazine: true,
                donorLoadedRounds: stripLoaded.DonorRemainingRounds, donorSpareMags: new List<int> { 0 }, outAddedMags: taken);
            Assert(!secondTry.CanScavenge, "Already drained donor gun must yield 0 rounds on repeat");
        }

        private static void TestFlashbangModelIdea011()
        {
            // 1. Solid wall (LOS == false) strictly protects soldier even at 1.5m
            var behindWall = GrenadeDisciplineModel.EvaluateFlashbangImpact(1.5f, 1.0f, hasLineOfSight: false);
            Assert(!behindWall.Affected && behindWall.BlindDurationSec == 0f && !behindWall.TriggerHandShield,
                "Solid wall must completely block flashbang");

            // 2. Outside 10.5m radius or invalid/NaN distance -> unaffected
            var tooFar = GrenadeDisciplineModel.EvaluateFlashbangImpact(10.6f, 1.0f, hasLineOfSight: true);
            var nanDist = GrenadeDisciplineModel.EvaluateFlashbangImpact(float.NaN, 1.0f, hasLineOfSight: true);
            var negDist = GrenadeDisciplineModel.EvaluateFlashbangImpact(-1.0f, 1.0f, hasLineOfSight: true);
            Assert(!tooFar.Affected && !nanDist.Affected && !negDist.Affected,
                "Out-of-range, NaN or negative distance must return unaffected");

            // 3. Direct close look vs turned away vs edge of room
            var directClose = GrenadeDisciplineModel.EvaluateFlashbangImpact(2.0f, 0.95f, hasLineOfSight: true);
            var turnedAway = GrenadeDisciplineModel.EvaluateFlashbangImpact(2.0f, -0.85f, hasLineOfSight: true);
            var farLooking = GrenadeDisciplineModel.EvaluateFlashbangImpact(9.0f, 0.90f, hasLineOfSight: true);
            Assert(directClose.Affected && directClose.TriggerHandShield, "Close direct flash must blind and trigger eye-shielding");
            Assert(directClose.BlindDurationSec > turnedAway.BlindDurationSec && directClose.AimPenaltyDeg > turnedAway.AimPenaltyDeg,
                "Looking directly into flash must blind longer & degrade aim more than turning away");
            Assert(directClose.BlindDurationSec > farLooking.BlindDurationSec,
                "Closer flash must blind longer than far flash");
            Assert(directClose.BlindDurationSec >= 1.6f && directClose.BlindDurationSec <= 5.0f,
                $"Blind duration must stay within [1.6..5.0]s, got {directClose.BlindDurationSec}");
            Assert(directClose.AimPenaltyDeg >= 4.0f && directClose.AimPenaltyDeg <= 11.5f,
                $"Aim penalty must stay within [4..11.5] deg, got {directClose.AimPenaltyDeg}");

            // 4. NaN lookDot falls back cleanly without producing NaN outputs
            var nanLook = GrenadeDisciplineModel.EvaluateFlashbangImpact(3.0f, float.NaN, hasLineOfSight: true);
            Assert(nanLook.Affected && !float.IsNaN(nanLook.BlindDurationSec) && !float.IsNaN(nanLook.PlayerFlashAlpha),
                "NaN lookDot must never corrupt flashbang outputs");
        }

        private static void TestAnatomyTissueAndPenetrationCollateral()
        {
            // 1. Tissue property hierarchy: bone costs/deflects/transfers more than soft flesh; major vessels spray hardest
            TissueSpec flesh = AnatomyTissueModel.ForKind(TissueKind.SoftFlesh);
            TissueSpec bone = AnatomyTissueModel.ForKind(TissueKind.CorticalBone);
            TissueSpec skull = AnatomyTissueModel.ForKind(TissueKind.SkullBone);
            TissueSpec aorta = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.Aorta);
            TissueSpec carotid = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.CarotidArtery);
            Assert(bone.PenetrationCost > flesh.PenetrationCost && bone.ImpulseMultiplier > flesh.ImpulseMultiplier && bone.BoneDeflectionMaxDeg > 5f,
                "Cortical bone must have higher penetrationCost, impulseMultiplier, and deflection than soft flesh");
            Assert(skull.BoneDeflectionMaxDeg > bone.BoneDeflectionMaxDeg, "Skull must have stronger curved deflection than flat bone");
            Assert(aorta.Bleed.IsArterial && aorta.Bleed.WallSplatterMultiplier >= 2.0f && carotid.Bleed.WallSplatterMultiplier >= 2.0f,
                "Major arterial vessels must carry >= 2.0x wall splatter profile");

            // 2. Initial penetration power ordering across calibers & pellets
            float p9mm = BallisticPenetrationModel.ComputeInitialPenetrationPower(0.008f, 360f, false, false);
            float p545 = BallisticPenetrationModel.ComputeInitialPenetrationPower(0.0038f, 880f, false, false);
            float p762r = BallisticPenetrationModel.ComputeInitialPenetrationPower(0.0096f, 830f, false, false);
            float p50bmg = BallisticPenetrationModel.ComputeInitialPenetrationPower(0.043f, 890f, false, false);
            float pellet = BallisticPenetrationModel.ComputeInitialPenetrationPower(0.0035f, 390f, false, true);
            Assert(pellet < p9mm && p9mm < p545 && p545 < p762r && p762r < p50bmg,
                $"Expected penetration power hierarchy pellet({pellet:0.00}) < 9mm({p9mm:0.00}) < 5.45({p545:0.00}) < 7.62R({p762r:0.00}) < .50({p50bmg:0.00})");

            // 3. Rifle 5.45/7.62R pierces target #1 and retains enough power to pierce target #2 (collateral!)
            TissueSpec chestSoft = AnatomyTissueModel.ForRegionBase(AnatomicalRegion.Chest);
            var hit1 = BallisticPenetrationModel.EvaluateTissuePass(new PenetrationStepInput
            {
                RemainingPower = p762r,
                IncomingSpeedMps = 830f,
                IncomingEnergy = 3.30f,
                Direction = new SimVec3(0f, 0f, 1f),
                HitNormal = new SimVec3(0.45f, 0f, -0.89f),
                Tissue = bone, // Passes through bone too!
                ThicknessScale = 1.0f,
                Seed01 = 0.75f
            });
            Assert(hit1.BulletExited && !hit1.BulletStopped, "7.62x54R must exit target #1 for collateral");
            Assert(hit1.DeflectedByBone && hit1.DeflectionDeg >= 1.5f && hit1.DeflectionDeg <= bone.BoneDeflectionMaxDeg,
                $"Bone pass must deflect bullet within [1.5..{bone.BoneDeflectionMaxDeg}] deg, got {hit1.DeflectionDeg}");
            Assert(hit1.EnergyLost > 0.1f && hit1.EnergyLost < 3.30f, "Exiting bullet must only dump partial lost energy");

            // Target #2 (collateral hit using remaining power/speed/energy & deflected exit direction!)
            var hit2 = BallisticPenetrationModel.EvaluateTissuePass(new PenetrationStepInput
            {
                RemainingPower = hit1.RemainingPower,
                IncomingSpeedMps = hit1.RemainingSpeedMps,
                IncomingEnergy = hit1.RemainingEnergy,
                Direction = hit1.ExitDirection,
                HitNormal = new SimVec3(0f, 0f, -1f),
                Tissue = chestSoft,
                ThicknessScale = 1.0f,
                Seed01 = 0.5f
            });
            Assert(hit2.BulletExited && hit2.RemainingSpeedMps >= BallisticPenetrationModel.MinExitSpeedMps,
                "7.62x54R must be capable of piercing collateral target #2 cleanly");

            // 4. Low-power buckshot pellet stops inside target #1 and dumps 100% energy
            var pelletStop = BallisticPenetrationModel.EvaluateTissuePass(new PenetrationStepInput
            {
                RemainingPower = pellet,
                IncomingSpeedMps = 390f,
                IncomingEnergy = 0.45f,
                Direction = new SimVec3(0f, 0f, 1f),
                HitNormal = new SimVec3(0f, 0f, -1f),
                Tissue = chestSoft,
                ThicknessScale = 1.0f,
                Seed01 = 0.5f
            });
            Assert(pelletStop.BulletStopped && !pelletStop.BulletExited && Math.Abs(pelletStop.EnergyLost - 0.45f) < 1e-4f,
                "Stopped pellet must dump 100% of remaining energy into the body");

            // 5. NaN safety
            var nanRes = BallisticPenetrationModel.EvaluateTissuePass(new PenetrationStepInput
            {
                RemainingPower = float.NaN,
                IncomingSpeedMps = float.NaN,
                IncomingEnergy = float.NaN,
                Direction = new SimVec3(0f, 0f, 1f),
                Tissue = bone
            });
            Assert(nanRes.BulletStopped && !float.IsNaN(nanRes.EnergyLost), "NaN inputs must stop safely without NaN outputs");
        }

        private static void TestBackfaceFreeExitAndWallSplatter()
        {
            // 1. Backface-free analytical OBB exit (front Z=-0.12 -> exit Z=+0.12 along +Z)
            bool okBox = BallisticPenetrationModel.TryComputeLocalBoxExit(
                new SimVec3(0f, 0f, -0.12f), new SimVec3(0f, 0f, 1f),
                new SimVec3(0f, 0f, 0f), new SimVec3(0.16f, 0.22f, 0.12f),
                out SimVec3 exitB, out SimVec3 nrmB, out float chordB);
            Assert(okBox && Math.Abs(exitB.Z - 0.12f) < 0.01f && nrmB.Z > 0.9f && chordB > 0.20f,
                $"Analytical OBB exit failed: z={exitB.Z:0.000}, nz={nrmB.Z:0.00}, chord={chordB:0.000}");

            // 2. Backface-free analytical Sphere exit
            bool okSph = BallisticPenetrationModel.TryComputeLocalSphereExit(
                new SimVec3(0f, 0f, -0.09f), new SimVec3(0f, 0f, 1f),
                new SimVec3(0f, 0f, 0f), 0.09f,
                out SimVec3 exitS, out SimVec3 nrmS, out float chordS);
            Assert(okSph && exitS.Z > 0.08f && nrmS.Z > 0.9f && chordS > 0.16f,
                $"Analytical Sphere exit failed: z={exitS.Z:0.000}, chord={chordS:0.000}");

            // 3. Wall blood splatter ray strictly within [1.5 .. 3.0] m, scales with vessel + oblique angle
            BleedProfile softBleed = AnatomyTissueModel.ForKind(TissueKind.SoftFlesh).Bleed;
            BleedProfile vesselBleed = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.CarotidArtery).Bleed;

            var softPerp = BallisticPenetrationModel.EvaluateWallSplatter(1.0f, 1.2f, 1.0f, in softBleed, hitMajorVessel: false);
            var softGrazing = BallisticPenetrationModel.EvaluateWallSplatter(1.0f, 1.2f, 0.40f, in softBleed, hitMajorVessel: false);
            var vesselSpray = BallisticPenetrationModel.EvaluateWallSplatter(1.8f, 1.2f, 0.95f, in vesselBleed, hitMajorVessel: true);

            Assert(softPerp.MaxRayDistanceM >= 1.5f && softPerp.MaxRayDistanceM <= 3.0f,
                $"Soft splatter ray must stay in [1.5..3.0]m, got {softPerp.MaxRayDistanceM}");
            Assert(vesselSpray.MaxRayDistanceM >= 2.4f && vesselSpray.MaxRayDistanceM <= 3.0f,
                $"Major vessel splatter ray must reach [2.4..3.0]m, got {vesselSpray.MaxRayDistanceM}");
            Assert(softGrazing.TangentStretch > 2.0f && Math.Abs(softPerp.TangentStretch - 1.0f) < 1e-4f,
                $"Oblique wall hit must elongate splatter along tangent, got {softGrazing.TangentStretch:0.00}");
            Assert(vesselSpray.ArterialBrightRed && vesselSpray.BaseSizeM > softPerp.BaseSizeM * 1.25f,
                "Major vessel exit must spawn brighter arterial and larger wall splatter");

            // 4. Physical flight delay, parabolic gravity drop, vertical wall gravity drips & drying curve
            var farWall = BallisticPenetrationModel.EvaluateWallSplatter(1.8f, 2.4f, 0.95f, in vesselBleed, hitMajorVessel: true);
            Assert(vesselSpray.FlightDelaySec > 0.01f && farWall.FlightDelaySec > vesselSpray.FlightDelaySec,
                "Farther wall must have longer droplet flight delay");
            Assert(farWall.GravityDropM > vesselSpray.GravityDropM && farWall.GravityDropM <= 0.34f,
                "Farther wall splatter must drop slightly lower under gravity");
            Assert(vesselSpray.DripCount >= 2 && vesselSpray.DripMaxLengthM > softPerp.DripMaxLengthM,
                "Arterial vessel hit must produce >= 2 longer vertical gravity drips");
            float dEarly = BallisticPenetrationModel.EvaluateDripRunoffProgress01(1.0f, 5.0f);
            float dLate = BallisticPenetrationModel.EvaluateDripRunoffProgress01(4.0f, 5.0f);
            float dEnd = BallisticPenetrationModel.EvaluateDripRunoffProgress01(5.0f, 5.0f);
            Assert(dEarly > 0.30f && dLate > dEarly && Math.Abs(dEnd - 1.0f) < 1e-4f,
                "Viscous gravity drip must flow fastest initially and settle cleanly at 1.0");
            float dryFresh = BallisticPenetrationModel.EvaluateBloodDrying01(0f);
            float dryMid = BallisticPenetrationModel.EvaluateBloodDrying01(14f);
            float dryOld = BallisticPenetrationModel.EvaluateBloodDrying01(35f);
            Assert(dryFresh == 0f && dryMid > 0.45f && dryMid < 0.55f && dryOld == 1f,
                "Blood drying curve must smoothly oxidize from 0 to 1 over ~28s");
        }

        private static void TestBallisticImpulseAndLocalFlinch()
        {
            // 1. Stopped bullet delivers STRICTLY MORE impulse (100% transfer) than through-and-through exit!
            var stopped = BallisticHitReactionModel.EvaluateImpactAndFlinch(
                AnatomicalRegion.Chest, incomingEnergy: 2.0f, energyLost: 2.0f, tissueImpulseMultiplier: 1.0f, bulletStopped: true, targetAlive: true);
            var exited = BallisticHitReactionModel.EvaluateImpactAndFlinch(
                AnatomicalRegion.Chest, incomingEnergy: 2.0f, energyLost: 0.70f, tissueImpulseMultiplier: 1.0f, bulletStopped: false, targetAlive: true);
            Assert(Math.Abs(stopped.EnergyTransferRatio - 1.0f) < 1e-4f && exited.EnergyTransferRatio < 0.50f,
                "Stopped bullet must transfer 100%, exiting bullet only lost fraction");
            Assert(stopped.LinearImpulseNs > exited.LinearImpulseNs * 1.25f,
                $"Stopped impulse ({stopped.LinearImpulseNs:0.0}) must substantially exceed exiting impulse ({exited.LinearImpulseNs:0.0})");

            // 2. Bone tissue multiplier increases kinetic impulse over soft flesh
            var boneHit = BallisticHitReactionModel.EvaluateImpactAndFlinch(
                AnatomicalRegion.Thigh, 2.0f, 1.1f, AnatomyTissueModel.ForKind(TissueKind.CorticalBone).ImpulseMultiplier, false, true);
            var fleshHit = BallisticHitReactionModel.EvaluateImpactAndFlinch(
                AnatomicalRegion.Thigh, 2.0f, 1.1f, AnatomyTissueModel.ForKind(TissueKind.SoftFlesh).ImpulseMultiplier, false, true);
            Assert(boneHit.LinearImpulseNs > fleshHit.LinearImpulseNs, "Bone impact must transfer more impulse than soft flesh");

            // 3. Live local flinch is strictly angle-bounded per region and disabled on dead targets
            var liveHead = BallisticHitReactionModel.EvaluateImpactAndFlinch(AnatomicalRegion.Head, 5.0f, 5.0f, 1.48f, true, targetAlive: true);
            var deadHead = BallisticHitReactionModel.EvaluateImpactAndFlinch(AnatomicalRegion.Head, 5.0f, 5.0f, 1.48f, true, targetAlive: false);
            Assert(liveHead.ApplyLocalFlinch && liveHead.FlinchTargetAngleDeg <= 18.0f && liveHead.FlinchDurationSec <= 0.36f,
                $"Live head flinch must stay capped <=18 deg, got {liveHead.FlinchTargetAngleDeg}");
            Assert(!deadHead.ApplyLocalFlinch && deadHead.LinearImpulseNs > liveHead.LinearImpulseNs,
                "Dead target must not trigger live spring flinch and should receive unattenuated ragdoll impulse");
        }

        private static void TestExpandedAnatomyVesselsAndJoints()
        {
            // 1. Verify all 5 new vessels in AnatomyTissueModel (arterial vs venous bleeding + wall splatter)
            TissueSpec subclavian = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.SubclavianArtery);
            TissueSpec iliac = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.IliacArtery);
            TissueSpec popliteal = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.PoplitealArtery);
            TissueSpec radial = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.RadialArtery);
            TissueSpec venaCava = AnatomyTissueModel.ForOrgan(AnatomicalOrgan.VenaCava);
            Assert(subclavian.Kind == TissueKind.MajorVessel && subclavian.Bleed.IsArterial && subclavian.Bleed.BaseRateMlPerSec >= 45f,
                "SubclavianArtery must be high-pressure arterial MajorVessel");
            Assert(iliac.Kind == TissueKind.MajorVessel && iliac.Bleed.IsArterial && iliac.Bleed.BaseRateMlPerSec >= 50f,
                "IliacArtery must be catastrophic arterial MajorVessel");
            Assert(popliteal.Kind == TissueKind.MajorVessel && popliteal.Bleed.IsArterial && popliteal.Bleed.BaseRateMlPerSec >= 32f,
                "PoplitealArtery must be arterial MajorVessel behind knee");
            Assert(radial.Kind == TissueKind.MajorVessel && radial.Bleed.IsArterial && radial.Bleed.BaseRateMlPerSec >= 18f,
                "RadialArtery must be arterial forearm vessel");
            Assert(venaCava.Kind == TissueKind.MajorVessel && !venaCava.Bleed.IsArterial && venaCava.Bleed.IsInternal && venaCava.Bleed.BaseRateMlPerSec >= 48f,
                "VenaCava must be massive internal venous MajorVessel");

            // 2. Verify Elbow/Ankle joints use JointCartilage and Scapula uses CorticalBone
            TissueSpec elbowSpec = AnatomyTissueModel.ForBone(BoneFractureFlags.LeftElbowJoint);
            TissueSpec ankleSpec = AnatomyTissueModel.ForBone(BoneFractureFlags.RightAnkleJoint);
            TissueSpec scapulaSpec = AnatomyTissueModel.ForBone(BoneFractureFlags.Scapula);
            Assert(elbowSpec.Kind == TissueKind.JointCartilage && ankleSpec.Kind == TissueKind.JointCartilage,
                "Elbow and ankle joints must map to JointCartilage");
            Assert(scapulaSpec.Kind == TissueKind.CorticalBone && scapulaSpec.BoneDeflectionMaxDeg >= 10f,
                "Scapula must map to CorticalBone with realistic bone deflection");

            // 3. Verify 3D ray tracing finds new vessels & joints in AnatomyModel
            AnatomicalOrgan chestVessels = AnatomyModel.TraceOrgans(AnatomicalRegion.Chest,
                new SimVec3(-0.10f, 0.135f, -0.10f), new SimVec3(-0.10f, 0.135f, 0.12f));
            Assert((chestVessels & AnatomicalOrgan.SubclavianArtery) != 0, "SubclavianArtery ray trace failed");

            AnatomicalOrgan vcHit = AnatomyModel.TraceOrgans(AnatomicalRegion.Chest,
                new SimVec3(0.024f, -0.04f, -0.14f), new SimVec3(0.024f, -0.04f, 0.12f));
            Assert((vcHit & AnatomicalOrgan.VenaCava) != 0, "VenaCava ray trace failed");

            AnatomicalOrgan iliacHit = AnatomyModel.TraceOrgans(AnatomicalRegion.Pelvis,
                new SimVec3(-0.055f, -0.03f, -0.12f), new SimVec3(-0.055f, -0.03f, 0.12f));
            Assert((iliacHit & AnatomicalOrgan.IliacArtery) != 0, "IliacArtery ray trace failed");

            AnatomicalOrgan popHit = AnatomyModel.TraceOrgans(AnatomicalRegion.Shin,
                new SimVec3(0f, 0.16f, -0.10f), new SimVec3(0f, 0.16f, 0.08f));
            Assert((popHit & AnatomicalOrgan.PoplitealArtery) != 0, "PoplitealArtery ray trace failed");

            AnatomicalOrgan radHit = AnatomyModel.TraceOrgans(AnatomicalRegion.Forearm,
                new SimVec3(0f, -0.02f, -0.06f), new SimVec3(0f, -0.02f, 0.08f));
            Assert((radHit & AnatomicalOrgan.RadialArtery) != 0, "RadialArtery ray trace failed");

            BoneFractureFlags scapBone = AnatomyModel.TraceBones(AnatomicalRegion.Chest,
                new SimVec3(0.105f, 0.065f, -0.15f), new SimVec3(0.105f, 0.065f, -0.04f), sideIndex: 1, impactEnergy: 1.0f);
            Assert((scapBone & BoneFractureFlags.Scapula) != 0, "Scapula bone ray trace failed");

            BoneFractureFlags elbowBone = AnatomyModel.TraceBones(AnatomicalRegion.Forearm,
                new SimVec3(0f, 0.15f, -0.08f), new SimVec3(0f, 0.15f, 0.08f), sideIndex: 0, impactEnergy: 1.0f);
            Assert((elbowBone & BoneFractureFlags.LeftElbowJoint) != 0, "LeftElbowJoint ray trace failed");

            BoneFractureFlags ankleBone = AnatomyModel.TraceBones(AnatomicalRegion.Shin,
                new SimVec3(0f, -0.18f, -0.08f), new SimVec3(0f, -0.18f, 0.08f), sideIndex: 1, impactEnergy: 1.0f);
            Assert((ankleBone & BoneFractureFlags.RightAnkleJoint) != 0, "RightAnkleJoint ray trace failed");

            // 4. Verify clinical consequences in ApplyOrganDamage
            var anat = new AnatomyModel();
            var iliacOut = anat.ApplyOrganDamage(AnatomicalOrgan.IliacArtery, 1.5f);
            Assert(iliacOut.ImmediateCollapse && iliacOut.ExtraInternalBleedMlPerSec > 45f,
                "IliacArtery hit must cause immediate collapse and massive hemorrhage");

            var elbowOut = anat.ApplyOrganDamage(AnatomicalOrgan.None, 1.2f, BoneFractureFlags.RightElbowJoint);
            Assert(elbowOut.DropWeapon && anat.RightArmBroken && elbowOut.BoneShatteredNow,
                "RightElbowJoint fracture must mark RightArmBroken and drop weapon");

            var ankleOut = anat.ApplyOrganDamage(AnatomicalOrgan.None, 1.2f, BoneFractureFlags.LeftAnkleJoint);
            Assert(ankleOut.ImmediateCollapse && anat.LeftLegOrKneeBroken,
                "LeftAnkleJoint fracture must collapse soldier and mark LeftLegOrKneeBroken");
        }

        private static void TestBallisticDismembermentAndStumpPulse()
        {
            // 1. .50 BMG single shot severs half-leg (Shin), forearm, thigh, and head cleanly
            var bmgShin = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Shin, impactEnergy: 8.5f, cumulativeHitsOnLimb: 1, boneShattered: true, alreadyDead: false, rng01: 0.10f);
            Assert(bmgShin.ShouldSever && bmgShin.ThrowSpeed >= 2.0f && bmgShin.ArterialBleedRate >= 30f,
                "50 BMG hit on Shin must sever half-leg with arterial bleed and launch speed");

            var bmgHead = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Head, impactEnergy: 8.5f, cumulativeHitsOnLimb: 1, boneShattered: true, alreadyDead: false, rng01: 0.10f);
            Assert(bmgHead.ShouldSever && bmgHead.ArterialBleedRate >= 70f,
                "50 BMG direct head hit must be capable of ballistic head dismemberment");

            // 2. Concentrated rifle fire on Shin (half-leg): 1st/2nd hits do NOT sever, 3rd+ shattered bone hit severs!
            var rifleHit1 = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Shin, impactEnergy: 1.45f, cumulativeHitsOnLimb: 1, boneShattered: true, alreadyDead: false, rng01: 0.01f);
            var rifleHit2 = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Shin, impactEnergy: 1.45f, cumulativeHitsOnLimb: 2, boneShattered: true, alreadyDead: false, rng01: 0.01f);
            var rifleHit3NoBone = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Shin, impactEnergy: 1.45f, cumulativeHitsOnLimb: 3, boneShattered: false, alreadyDead: false, rng01: 0.01f);
            var rifleHit3Bone = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Shin, impactEnergy: 1.45f, cumulativeHitsOnLimb: 3, boneShattered: true, alreadyDead: false, rng01: 0.05f);
            var rifleHit7Bone = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Shin, impactEnergy: 1.80f, cumulativeHitsOnLimb: 7, boneShattered: true, alreadyDead: false, rng01: 0.05f);
            Assert(!rifleHit1.ShouldSever && !rifleHit2.ShouldSever && !rifleHit3NoBone.ShouldSever && !rifleHit3Bone.ShouldSever && rifleHit7Bone.ShouldSever,
                "Concentrated 5.45/7.62 hits on Shin must NOT sever on 3 hits, and must require >=7 hits with shattered bone before tearing half-leg off");

            // 3. Chest & Pelvis are strictly protected + NaN safety
            var chestAttempt = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Chest, impactEnergy: 50f, cumulativeHitsOnLimb: 10, boneShattered: true, alreadyDead: false, rng01: 0f);
            var pelvisAttempt = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Pelvis, impactEnergy: 50f, cumulativeHitsOnLimb: 10, boneShattered: true, alreadyDead: false, rng01: 0f);
            var nanAttempt = DismembermentModel.EvaluateBallisticDismemberment(
                AnatomicalRegion.Shin, impactEnergy: float.NaN, cumulativeHitsOnLimb: 5, boneShattered: true, alreadyDead: false, rng01: float.NaN);
            Assert(!chestAttempt.ShouldSever && !pelvisAttempt.ShouldSever && !nanAttempt.ShouldSever,
                "Chest, Pelvis, and NaN inputs must never dismember");

            // 4. Live systolic arterial pulse from amputated stump: beats while alive, drops with blood loss, 0 on death or tourniquet!
            // Systolic peak around cycle = 0.14 => timeSec = 0.14 / 1.92 ~= 0.073s
            float peakFull = DismembermentModel.EvaluateStumpArterialPulse(0.073f, remainingBlood01: 0.95f, tourniquetApplied: false, isDead: false);
            float peakLowBlood = DismembermentModel.EvaluateStumpArterialPulse(0.073f, remainingBlood01: 0.35f, tourniquetApplied: false, isDead: false);
            float diastolic = DismembermentModel.EvaluateStumpArterialPulse(0.32f, remainingBlood01: 0.95f, tourniquetApplied: false, isDead: false);
            float withTourniquet = DismembermentModel.EvaluateStumpArterialPulse(0.073f, remainingBlood01: 0.95f, tourniquetApplied: true, isDead: false);
            float whenDead = DismembermentModel.EvaluateStumpArterialPulse(0.073f, remainingBlood01: 0.95f, tourniquetApplied: false, isDead: true);
            float bledOut = DismembermentModel.EvaluateStumpArterialPulse(0.073f, remainingBlood01: 0.10f, tourniquetApplied: false, isDead: false);

            Assert(peakFull > 0.75f && peakLowBlood > 0.25f && peakLowBlood < peakFull,
                $"Stump systolic pulse must peak strong and weaken with blood loss (full={peakFull:0.00}, low={peakLowBlood:0.00})");
            Assert(diastolic < peakFull * 0.25f,
                $"Diastolic trough ({diastolic:0.00}) must be far lower than systolic jet peak ({peakFull:0.00})");
            Assert(withTourniquet == 0f && whenDead == 0f && bledOut == 0f,
                "Stump arterial jets must stop completely (0) on tourniquet, death, or exsanguination");
        }

        private static void TestAshfrontKneeBucklePoolsAndFootprints()
        {
            // 1. Standing CNS & Thoracic deaths produce weighted knee-buckle crouch-fold kinematics; prone/low does NOT
            var standCns = DeathPhysicsModel.EvaluateKneeBuckleKinematics(DeathProfileKind.InstantCnsCollapse, hitDirForwardDot: 0.1f, pelvisHeightAboveFeetM: 0.92f);
            var standBackShot = DeathPhysicsModel.EvaluateKneeBuckleKinematics(DeathProfileKind.ThoracicAgonyCrumple, hitDirForwardDot: 0.85f, pelvisHeightAboveFeetM: 0.92f);
            var standFrontShot = DeathPhysicsModel.EvaluateKneeBuckleKinematics(DeathProfileKind.ThoracicAgonyCrumple, hitDirForwardDot: -0.85f, pelvisHeightAboveFeetM: 0.92f);
            var alreadyProne = DeathPhysicsModel.EvaluateKneeBuckleKinematics(DeathProfileKind.InstantCnsCollapse, hitDirForwardDot: 0f, pelvisHeightAboveFeetM: 0.25f);
            var nanHeight = DeathPhysicsModel.EvaluateKneeBuckleKinematics(DeathProfileKind.InstantCnsCollapse, float.NaN, float.NaN);

            Assert(standCns.ApplyBuckle && standCns.PelvisDropSpeed >= 0.70f && standCns.KneeForwardPop >= 0.85f,
                $"Standing CNS death must trigger strong knee-buckle & pelvis drop (drop={standCns.PelvisDropSpeed:0.00}, knee={standCns.KneeForwardPop:0.00})");
            Assert(standBackShot.ChestForwardFold > standFrontShot.ChestForwardFold * 1.4f,
                "Shot from behind must drive deeper forward chest fold than frontal shot");
            Assert(!alreadyProne.ApplyBuckle && !nanHeight.ApplyBuckle,
                "Prone/low or NaN pelvis height must cleanly skip standing knee-buckle");

            // 2. Expanding death blood pool smoothly grows from startDiameterM to maxDiameterM
            float p0 = BallisticPenetrationModel.EvaluateDeathPoolDiameterM(0f, 8f, 0.18f, 0.84f);
            float pEarly = BallisticPenetrationModel.EvaluateDeathPoolDiameterM(2f, 8f, 0.18f, 0.84f);
            float pMid = BallisticPenetrationModel.EvaluateDeathPoolDiameterM(5f, 8f, 0.18f, 0.84f);
            float pEnd = BallisticPenetrationModel.EvaluateDeathPoolDiameterM(8f, 8f, 0.18f, 0.84f);
            float pNan = BallisticPenetrationModel.EvaluateDeathPoolDiameterM(float.NaN, 8f, 0.18f, 0.84f);
            Assert(Math.Abs(p0 - 0.18f) < 1e-4f && pEarly > 0.40f && pMid > pEarly && Math.Abs(pEnd - 0.84f) < 1e-4f && Math.Abs(pNan - 0.18f) < 1e-4f,
                $"Death blood pool expansion invalid: p0={p0:0.00}, p2={pEarly:0.00}, p5={pMid:0.00}, p8={pEnd:0.00}");

            // 3. Bloody boot footprints fade monotonically across 5 steps and zero out past maxSteps
            float fp0 = BallisticPenetrationModel.EvaluateFootprintAlpha(0, 5, 0.80f);
            float fp2 = BallisticPenetrationModel.EvaluateFootprintAlpha(2, 5, 0.80f);
            float fp4 = BallisticPenetrationModel.EvaluateFootprintAlpha(4, 5, 0.80f);
            float fpOut = BallisticPenetrationModel.EvaluateFootprintAlpha(5, 5, 0.80f);
            Assert(fp0 > 0.75f && fp2 < fp0 && fp4 > 0.10f && fp4 < fp2 && fpOut == 0f,
                $"Bloody footprint alpha curve invalid: {fp0:0.00} -> {fp2:0.00} -> {fp4:0.00} -> {fpOut:0.00}");
        }

        private static void TestSurrenderOverhaulHesitationDominoAndCrossfire()
        {
            // 1. Flashbang / domino surrender / repeated Y shout realistically breaks borderline soldiers!
            var baseInput = new SurrenderInput
            {
                Morale = 36f, Suppression = 0.25f, NearbyArmedAllies = 1, NearbyVisibleEnemies = 1,
                NearestEnemyDist = 14f, DirectDemandShouted = true, AimedAtByEnemy = true,
                MatchElapsedSec = 25f, Archetype = BotArchetype.Disciplined
            };
            var firstEval = PrisonerModel.EvaluateSurrender(in baseInput);
            Assert(!firstEval.ShouldSurrender && PrisonerModel.ShouldEnterSurrenderHesitation(in baseInput, in firstEval),
                $"Borderline disciplined soldier under Y demand should hesitate first (score={firstEval.SurrenderScore:0.00})");

            var flashedInput = baseInput;
            flashedInput.IsFlashedOrConcussed = true;
            Assert(PrisonerModel.EvaluateSurrender(in flashedInput).ShouldSurrender,
                "Flashed/concussed soldier under close Y demand must surrender immediately");

            var dominoInput = baseInput;
            dominoInput.NearbySurrenderedAllies = 2;
            dominoInput.DirectDemandCount = 2;
            Assert(PrisonerModel.EvaluateSurrender(in dominoInput).ShouldSurrender,
                "Domino surrendered allies + 2nd Y demand must break borderline soldier into surrender");

            // 2. Hesitation resolution: holds briefly, breaks on 2nd demand, bold archetype can snap-fire if unguarded!
            var holdEarly = PrisonerModel.EvaluateHesitationOutcome(BotArchetype.Disciplined, 0.40f, 32f, 0.3f, demandCount: 1, aimedAtClose: true, isFlashed: false, unarmedOrDry: false, rng01: 0.5f);
            var secondShout = PrisonerModel.EvaluateHesitationOutcome(BotArchetype.Disciplined, 0.45f, 32f, 0.3f, demandCount: 2, aimedAtClose: true, isFlashed: false, unarmedOrDry: false, rng01: 0.9f);
            var snapBack = PrisonerModel.EvaluateHesitationOutcome(BotArchetype.Aggressive, 2.30f, 45f, 0.1f, demandCount: 1, aimedAtClose: false, isFlashed: false, unarmedOrDry: false, rng01: 0.95f);
            Assert(holdEarly.Action == HesitationAction.KeepHesitating && secondShout.Action == HesitationAction.ComplySurrender && snapBack.Action == HesitationAction.DesperateSnapFire,
                $"Hesitation transitions invalid: early={holdEarly.Action}, 2nd={secondShout.Action}, snap={snapBack.Action}");

            // 3. Prisoner postures: drop weapon -> auto-kneel when captor close -> duck prone under crossfire -> limp on escort!
            var dropPhase = PrisonerModel.EvaluatePrisonerPosture(PrisonerCommand.None, 0.1f, false, timeSinceSurrender: 0.25f, captorDist: 6f, legInjured: false, armBroken: false, PerfidyState.None);
            var autoKneel = PrisonerModel.EvaluatePrisonerPosture(PrisonerCommand.None, 0.1f, false, timeSinceSurrender: 3.5f, captorDist: 5f, legInjured: false, armBroken: false, PerfidyState.None);
            var crossfire = PrisonerModel.EvaluatePrisonerPosture(PrisonerCommand.HoldHere, 0.78f, true, timeSinceSurrender: 4.0f, captorDist: 8f, legInjured: false, armBroken: false, PerfidyState.None);
            var limpEscort = PrisonerModel.EvaluatePrisonerPosture(PrisonerCommand.FollowEscort, 0.1f, false, timeSinceSurrender: 5.0f, captorDist: 6f, legInjured: true, armBroken: false, PerfidyState.None);
            var healthyEscort = PrisonerModel.EvaluatePrisonerPosture(PrisonerCommand.FollowEscort, 0.1f, false, timeSinceSurrender: 5.0f, captorDist: 6f, legInjured: false, armBroken: false, PerfidyState.None);
            Assert(dropPhase.Phase == SurrenderPhase.DroppingWeapon && dropPhase.HandsUp, "First 0.65s must be DroppingWeapon hands-up");
            Assert(autoKneel.Phase == SurrenderPhase.KneelingCompliant && autoKneel.Kneel && autoKneel.HandsBehindHead, "Waiting captive near captor must naturally kneel with hands behind head");
            Assert(crossfire.Phase == SurrenderPhase.DuckingCrossfire && crossfire.Prone, "Captive under heavy crossfire/blast must drop prone instead of standing stiffly");
            Assert(limpEscort.SpeedMult < healthyEscort.SpeedMult * 0.70f, "Leg-injured captive must visibly limp slower under escort");

            // 4. Kneeling & prone commands significantly impede fake-surrender ambush!
            var standAmbush = new PerfidyAmbushInput
            {
                FakeDurationSec = 2.4f, CaptorDist = 8f, CaptorAimAngleAwayDeg = 60f, CaptorAlive = true,
                HasConcealedWeapon = true, CurrentPosture = PrisonerCommand.HoldHere
            };
            var proneAmbush = standAmbush;
            proneAmbush.CurrentPosture = PrisonerCommand.LieProne;
            Assert(PrisonerModel.ShouldTriggerFakeSurrenderAmbush(in standAmbush) && !PrisonerModel.ShouldTriggerFakeSurrenderAmbush(in proneAmbush),
                "Prone posture must prevent premature fake-surrender ambush that succeeds while standing");

            // 5. Anti-mid-firefight sudden surrender + 2.6..3.8s combat-momentum POW execution grace + personal % + instant ally rescue!
            var midFight = new SurrenderInput
            {
                Morale = 5f, Suppression = 0.9f, InjurySeverity = 0.6f, NearbyArmedAllies = 0,
                NearbyVisibleEnemies = 3, NearestEnemyDist = 8f, DirectDemandShouted = false,
                AimedAtByEnemy = true, MatchElapsedSec = 40f, Archetype = BotArchetype.Coward,
                InActiveFirefight = true
            };
            Assert(!PrisonerModel.EvaluateSurrender(in midFight).ShouldSurrender,
                "Armed soldier must NOT suddenly surrender mid-gunfight while actively being shot at");
            Assert(!PrisonerModel.CountsAsPowExecution(true, PerfidyState.None, secondsSinceSurrender: 0.5f, wasInActiveFirefight: true)
                && !PrisonerModel.CountsAsPowExecution(true, PerfidyState.None, secondsSinceSurrender: 3.0f, wasInActiveFirefight: true)
                && PrisonerModel.CountsAsPowExecution(true, PerfidyState.None, secondsSinceSurrender: 4.2f, wasInActiveFirefight: true),
                "Combat-momentum grace window must prevent unfair 'killed POW' flag during active gunfire");

            float pCoward = PrisonerModel.ComputePersonalSurrenderChance(new BotTraits { Archetype = BotArchetype.Coward, Courage = 0.2f, SelfPreservation = 0.9f, BaseTrust = 0.8f });
            float pStoic = PrisonerModel.ComputePersonalSurrenderChance(new BotTraits { Archetype = BotArchetype.Stoic, Courage = 0.85f, SelfPreservation = 0.3f, BaseTrust = 0.35f });
            Assert(pCoward > pStoic * 1.6f, $"Personal surrender willingness must vary widely per personality ({pCoward:0.00} vs {pStoic:0.00})");

            // Even Coward drops hands immediately when allies win the sector & captor is dead!
            var sectorWon = PrisonerModel.EvaluatePrisonerLiberation(new PrisonerLiberationInput
            {
                Archetype = BotArchetype.Coward,
                CaptorAlive = false,
                ActiveGuardsWithin10mWithLos = 0,
                CloseEnemiesWithin16m = 0,
                NearbyArmedAlliesWithin24m = 2,
                UnguardedSeconds = 0.45f,
                RecentlySurrenderedWithoutCaptor = true
            });
            Assert(sectorWon.ShouldLiberate && sectorWon.Reason == "allies_won_sector_liberation",
                $"Captive surrounded by victorious allies must drop hands immediately (got {sectorWon.ShouldLiberate}/{sectorWon.Reason})");
        }

        private static void TestRagdollPhysicsOverhaul()
        {
            var chest = RagdollPhysicsModel.GetSegmentSpec(RagdollSegmentKind.Chest);
            var pelvis = RagdollPhysicsModel.GetSegmentSpec(RagdollSegmentKind.Pelvis);
            var hand = RagdollPhysicsModel.GetSegmentSpec(RagdollSegmentKind.Hand);
            var foot = RagdollPhysicsModel.GetSegmentSpec(RagdollSegmentKind.Foot);

            float totalMass = RagdollPhysicsModel.ComputeTotalBalancedMassKg();
            Assert(totalMass >= 74f && totalMass <= 84f, $"Balanced total body mass must stay realistic (74..84kg), got {totalMass:0.0}kg");
            Assert(chest.MassKg / pelvis.MassKg <= 1.35f, $"Chest/Pelvis ratio must lower CoM (<=1.35), got {chest.MassKg / pelvis.MassKg:0.00}");
            Assert(chest.MassKg / hand.MassKg <= 12.0f, $"Max PhysX mass ratio Chest/Hand must be <=12:1 to prevent jitter, got {chest.MassKg / hand.MassKg:0.0}");
            Assert(foot.MassKg >= 2.0f, $"Foot mass must be >=2.0kg for stable ground anchor, got {foot.MassKg:0.0}");
            Assert(chest.LimitSpring > 100f && chest.LimitDamper > 15f && chest.ProjectionAngle <= 6f,
                "Joints must have compliant limit spring/damper and tight angular projection");

            // Living anti-sway active when standing still & grounded
            var idleSway = RagdollPhysicsModel.EvaluateLivingAntiSway(
                isDead: false, isGrounded: true, canStand: true, isProne: false,
                supportStrength: 0.95f, requestedHorizSpeed: 0f, secondsSinceImpact: 5f, staggerMagnitude: 0f, balanceError: 0.08f);
            Assert(idleSway.Active && idleSway.ChestAngularDampFactor > 0.08f, "Idle standing ragdoll must receive anti-sway stabilization");

            // Must yield IMMEDIATELY upon bullet hit so impact feels snappy!
            var hitSway = RagdollPhysicsModel.EvaluateLivingAntiSway(
                isDead: false, isGrounded: true, canStand: true, isProne: false,
                supportStrength: 0.95f, requestedHorizSpeed: 0f, secondsSinceImpact: 0.15f, staggerMagnitude: 0f, balanceError: 0.08f);
            Assert(!hitSway.Active, "Anti-sway MUST immediately yield for 0.65s after a hit");

            // Must yield when airborne/staggered/dead
            var airSway = RagdollPhysicsModel.EvaluateLivingAntiSway(
                isDead: false, isGrounded: false, canStand: true, isProne: false,
                supportStrength: 0.2f, requestedHorizSpeed: 2f, secondsSinceImpact: 5f, staggerMagnitude: 0f, balanceError: 0.1f);
            Assert(!airSway.Active, "Anti-sway must NOT activate when airborne");

            // Corpse settling: fast drop at t=0.5s, calm settling at t=4.5s, wakes cleanly if disturbed
            var falling = RagdollPhysicsModel.EvaluateCorpseSettling(0.5f, 2.5f, 3.0f, 15f, recentlyDisturbed: false);
            var settled = RagdollPhysicsModel.EvaluateCorpseSettling(4.5f, 0.05f, 0.08f, 15f, recentlyDisturbed: false);
            var kicked = RagdollPhysicsModel.EvaluateCorpseSettling(4.5f, 0.05f, 0.08f, 15f, recentlyDisturbed: true);

            Assert(!falling.AllowSleep && falling.AngularDrag < settled.AngularDrag,
                "Falling corpse must stay lively during initial drop and settle progressively later");
            Assert(settled.AllowSleep && settled.PassiveJointDamper > falling.PassiveJointDamper * 2f,
                "Calm corpse after 4.5s should have smooth passive ligament damping and allow natural sleep");
            Assert(!kicked.AllowSleep && kicked.AngularDrag < settled.AngularDrag,
                "Disturbed/shot corpse must instantly release settling damping");
        }

        private static void TestContextualRadialInteraction()
        {
            // 1. All 6 contexts return non-empty tailored sector sets (4..6 sectors)
            RadialContextKind[] kinds = {
                RadialContextKind.Prisoner, RadialContextKind.ArmedEnemy, RadialContextKind.Ally,
                RadialContextKind.Vehicle, RadialContextKind.GroundWeapon, RadialContextKind.Environment
            };
            foreach (var k in kinds)
            {
                var st = new RadialContextState
                {
                    Kind = k, TargetWounded = true, PlayerInVehicle = false, VehicleFlipped = true,
                    PlayerArmed = true, CanScavengeAmmo = true, HasFlashbang = true, PlayerWounded = true
                };
                var sectors = RadialInteractionModel.BuildSectors(in st);
                Assert(sectors.Count >= 4 && sectors.Count <= 6, $"Context {k} expected 4..6 sectors, got {sectors.Count}");
                Assert(!string.IsNullOrEmpty(RadialInteractionModel.ContextBadgeRu(k)), $"Context {k} missing Russian badge");
            }

            // 2. Deadzone & clockwise angle selection for 4 and 6 sectors
            Assert(RadialInteractionModel.SelectSectorIndex(0f, 0f, 6) == -1, "Origin must stay in deadzone");
            Assert(RadialInteractionModel.SelectSectorIndex(10f, 10f, 6) == -1, "Inside 30px deadzone must return -1");
            Assert(RadialInteractionModel.SelectSectorIndex(0f, 80f, 4) == 0, "12 o'clock must select sector 0");
            Assert(RadialInteractionModel.SelectSectorIndex(80f, 0f, 4) == 1, "3 o'clock must select sector 1 (4-way)");
            Assert(RadialInteractionModel.SelectSectorIndex(0f, -80f, 4) == 2, "6 o'clock must select sector 2 (4-way)");
            Assert(RadialInteractionModel.SelectSectorIndex(-80f, 0f, 4) == 3, "9 o'clock must select sector 3 (4-way)");
            Assert(RadialInteractionModel.SelectSectorIndex(0f, -80f, 6) == 3, "6 o'clock must select sector 3 (6-way)");

            // 3. Quick-tap reflex vs hold+drag
            Assert(RadialInteractionModel.ShouldTreatAsQuickTap(0.11f, 4f), "Short tap with minimal mouse move must trigger quick-tap");
            Assert(!RadialInteractionModel.ShouldTreatAsQuickTap(0.35f, 4f), "Long hold must not trigger quick-tap");
            Assert(!RadialInteractionModel.ShouldTreatAsQuickTap(0.11f, 60f), "Fast flick with cursor move must use selected sector");
            Assert(RadialInteractionModel.GetQuickTapAction(RadialContextKind.ArmedEnemy) == RadialActionId.EnemyDemandSurrender,
                "Quick-tap on armed enemy must demand surrender");

            // 4. Slow-mo never unpauses paused game and clamps bounds
            Assert(Math.Abs(RadialInteractionModel.ComputeSlowMoScale(0.25f, 1.0f, false) - 0.25f) < 0.001f, "Slow-mo should apply 0.25x during active play");
            Assert(Math.Abs(RadialInteractionModel.ComputeSlowMoScale(0.25f, 0.0f, true) - 0.0f) < 0.001f, "Slow-mo must NEVER unpause a paused game");
            Assert(RadialInteractionModel.ComputeSlowMoScale(0.01f, 1.0f, false) >= RadialInteractionModel.MinSlowMoScale, "Slow-mo must clamp >= MinSlowMoScale");
        }

        private static void TestDynamicBloodAndDamageOverhaul()
        {
            // 1. Wound depth classification: superficial vs penetrating vs severe vs catastrophic
            var graze = DynamicBloodDamageModel.ClassifyWoundDepth(0.55f, 0.22f, false, false, false, false, false);
            var pen = DynamicBloodDamageModel.ClassifyWoundDepth(0.85f, 0.85f, false, false, false, false, false);
            var sev = DynamicBloodDamageModel.ClassifyWoundDepth(1.35f, 0.90f, true, true, false, false, false);
            var cat = DynamicBloodDamageModel.ClassifyWoundDepth(3.60f, 0.95f, true, true, true, true, false);
            Assert(graze == WoundDepthClass.Superficial, $"Glancing shot must classify as Superficial, got {graze}");
            Assert(pen == WoundDepthClass.Penetrating, $"Direct non-exiting hit must classify as Penetrating, got {pen}");
            Assert(sev == WoundDepthClass.SeverePerforating, $"Arterial exit must classify as SeverePerforating, got {sev}");
            Assert(cat == WoundDepthClass.Catastrophic, $"Heavy caliber bone-shattering hit must classify as Catastrophic, got {cat}");

            // 2. Dynamic bleeding pressure drops with blood loss & freezes on bandage
            var freshArt = DynamicBloodDamageModel.EvaluateDynamicBleed(WoundDepthClass.SeverePerforating, true, 0.05f, 0.3f, 0.25f, false, false);
            var lowPresArt = DynamicBloodDamageModel.EvaluateDynamicBleed(WoundDepthClass.SeverePerforating, true, 0.75f, 0.8f, 0.25f, false, false);
            var bandaged = DynamicBloodDamageModel.EvaluateDynamicBleed(WoundDepthClass.SeverePerforating, true, 0.20f, 0.3f, 0.25f, false, true);
            Assert(freshArt.BloodPressure01 > lowPresArt.BloodPressure01, "Blood pressure must decrease with blood loss");
            Assert(bandaged.InstantRate < freshArt.InstantRate * 0.1f, "Bandaging must sharply suppress bleed rate");

            // 3. Clothing soak grows over time and stops when bandaged
            float d0 = DynamicBloodDamageModel.ComputeClothingSoakDiameterM(WoundDepthClass.SeverePerforating, 0f, 0.8f, false);
            float d15 = DynamicBloodDamageModel.ComputeClothingSoakDiameterM(WoundDepthClass.SeverePerforating, 15f, 0.8f, false);
            float dBand = DynamicBloodDamageModel.ComputeClothingSoakDiameterM(WoundDepthClass.SeverePerforating, 15f, 0.8f, true);
            Assert(d15 > d0 * 2.0f, $"Clothing blood soak should expand organically over 15s ({d0:0.000} -> {d15:0.000})");
            Assert(Math.Abs(dBand - d0) < 0.001f, "Bandaged wound must stop clothing soak growth");

            // 4. Moving drip trail active when bleeding & moving
            float dripFast = DynamicBloodDamageModel.ComputeDripTrailIntervalSec(0.85f, 2.8f, 0.25f);
            float dripMinor = DynamicBloodDamageModel.ComputeDripTrailIntervalSec(0.08f, 2.8f, 0.10f);
            Assert(dripFast > 0.2f && dripFast < 1.5f, $"Active bleeder moving must drip onto floor, got {dripFast:0.00}s");
            Assert(dripMinor <= 0f, "Minor superficial bleed should not leave heavy drip trail");

            // 5. Non-scripted physical variation across seeds & hit sides
            var rxLeft = DynamicBloodDamageModel.ComputeNonScriptedReaction(WoundDepthClass.SeverePerforating, 1.4f, 0.8f, -0.8f, 0.76f, 2.5f, -0.5f, 0.1f, 0.1f, 0, 101);
            var rxRight = DynamicBloodDamageModel.ComputeNonScriptedReaction(WoundDepthClass.SeverePerforating, 1.4f, 0.8f, 0.8f, 0.76f, 2.5f, -0.5f, 0.1f, 0.1f, 0, 202);
            Assert(rxLeft.TorqueSpinYaw < 0f && rxRight.TorqueSpinYaw > 0f, "Left vs right hit must spin torso in opposite physical directions");
            Assert(Math.Abs(rxLeft.SprayConeAngleDeg - rxRight.SprayConeAngleDeg) > 0.01f, "Different seeds must produce non-identical spray geometry");

            // 6. Progressive deterioration stages
            var detAdr = DynamicBloodDamageModel.EvaluateDeterioration(0.25f, 0.30f, 1, 1.0f);
            var detWeak = DynamicBloodDamageModel.EvaluateDeterioration(0.35f, 0.30f, 1, 6.0f);
            var detCrit = DynamicBloodDamageModel.EvaluateDeterioration(0.82f, 0.75f, 3, 12.0f);
            Assert(detAdr.Stage == DeteriorationStage.AdrenalineSurge, $"Expected AdrenalineSurge early, got {detAdr.Stage}");
            Assert(detWeak.Stage == DeteriorationStage.Weakening && detWeak.MoveSpeedScale < 1f, $"Expected Weakening later, got {detWeak.Stage}");
            Assert(detCrit.Stage == DeteriorationStage.CriticalCollapse && detCrit.ShouldBuckleKnees, "Severe blood loss must reach CriticalCollapse");
        }

        private static void TestStructuralAnatomyAndDismemberment()
        {
            // 1. Single rifle hit on forearm fractures/destroys joint -> flail limb, NOT instant sever
            var arm = LimbSegmentIntegrity.CreateIntact();
            var st1 = AnatomicalStructureModel.ApplyStructuralImpact(ref arm, AnatomicalRegion.Forearm, ImpactDamageKind.BallisticRifle, 1.35f, hitJoint: true, isPointBlank: false);
            Assert(st1 == LimbStructuralState.JointDestroyedFlail || st1 == LimbStructuralState.Fractured,
                $"Single rifle hit on forearm joint should fracture/flail, not instant sever (got {st1})");
            var fxFlail = AnatomicalStructureModel.EvaluateRemainingBodyEffect(AnatomicalRegion.Forearm, LimbStructuralState.JointDestroyedFlail);
            Assert(fxFlail.DropHeldWeapon && fxFlail.ReleaseJointMotor, "Destroyed arm joint must drop weapon & release joint motor");

            // 2. Cumulative follow-up rifle hits shred remaining soft tissue -> eventual sever
            LimbStructuralState stCum = st1;
            for (int i = 0; i < 4 && stCum != LimbStructuralState.Severed; i++)
                stCum = AnatomicalStructureModel.ApplyStructuralImpact(ref arm, AnatomicalRegion.Forearm, ImpactDamageKind.BallisticRifle, 1.35f, hitJoint: true, isPointBlank: false);
            Assert(stCum == LimbStructuralState.Severed, "Cumulative hits on damaged forearm must eventually sever");

            // 3. Heavy .50 BMG on shin severs immediately
            var shin = LimbSegmentIntegrity.CreateIntact();
            var stHeavy = AnatomicalStructureModel.ApplyStructuralImpact(ref shin, AnatomicalRegion.Shin, ImpactDamageKind.BallisticHeavy, 4.2f, hitJoint: false, isPointBlank: false);
            Assert(stHeavy == LimbStructuralState.Severed, $"Heavy .50 BMG on shin should sever immediately, got {stHeavy}");

            // 4. Torso/Pelvis never sever via limb model
            var chest = LimbSegmentIntegrity.CreateIntact();
            var stChest = AnatomicalStructureModel.ApplyStructuralImpact(ref chest, AnatomicalRegion.Chest, ImpactDamageKind.BallisticHeavy, 5.0f, hitJoint: false, isPointBlank: true);
            Assert(stChest == LimbStructuralState.Intact, "Chest must never sever via limb dismemberment");
        }

        private static void TestWeaponBallisticsDatabaseAndAmmoVariants()
        {
            // 1. Resolve diverse calibers & verify energy hierarchy (.50 BMG > .338 > 7.62x54R > 5.45 > 9x19)
            var c50 = WeaponBallisticsDatabase.ResolveCaliber(".50 BMG");
            var c338 = WeaponBallisticsDatabase.ResolveCaliber(".338 Lapua");
            var c762r = WeaponBallisticsDatabase.ResolveCaliber("7.62×54R");
            var c545 = WeaponBallisticsDatabase.ResolveCaliber("5.45×39 мм");
            var c9 = WeaponBallisticsDatabase.ResolveCaliber("9×19 Parabellum");

            float e50 = WeaponBallisticsDatabase.ComputeMuzzleEnergyJoules(c50.BulletMassKg, c50.MuzzleVelocityMs);
            float e338 = WeaponBallisticsDatabase.ComputeMuzzleEnergyJoules(c338.BulletMassKg, c338.MuzzleVelocityMs);
            float e762r = WeaponBallisticsDatabase.ComputeMuzzleEnergyJoules(c762r.BulletMassKg, c762r.MuzzleVelocityMs);
            float e545 = WeaponBallisticsDatabase.ComputeMuzzleEnergyJoules(c545.BulletMassKg, c545.MuzzleVelocityMs);
            float e9 = WeaponBallisticsDatabase.ComputeMuzzleEnergyJoules(c9.BulletMassKg, c9.MuzzleVelocityMs);

            Assert(e50 > e338 && e338 > e762r && e762r > e545 && e545 > e9,
                $"Energy hierarchy violated: .50={e50:0}, .338={e338:0}, 7.62R={e762r:0}, 5.45={e545:0}, 9mm={e9:0}");

            // 2. Ammo variants alter penetration, tissue trauma, velocity, loudness & drop coherently
            var fmj = WeaponBallisticsDatabase.ApplyAmmoVariant(in c545, AmmoVariantKind.FMJ);
            var ap = WeaponBallisticsDatabase.ApplyAmmoVariant(in c545, AmmoVariantKind.AP);
            var hp = WeaponBallisticsDatabase.ApplyAmmoVariant(in c545, AmmoVariantKind.HP);
            var sub = WeaponBallisticsDatabase.ApplyAmmoVariant(in c545, AmmoVariantKind.Subsonic);
            var tr = WeaponBallisticsDatabase.ApplyAmmoVariant(in c545, AmmoVariantKind.Tracer);

            Assert(ap.ArmorPenetration > fmj.ArmorPenetration && fmj.ArmorPenetration > hp.ArmorPenetration,
                "AP must penetrate better than FMJ, and FMJ better than HP");
            Assert(hp.TissueTrauma > fmj.TissueTrauma && fmj.TissueTrauma > ap.TissueTrauma,
                "HP must cause more tissue trauma than FMJ and AP");
            Assert(sub.MuzzleVelocityMs <= 315f && sub.LoudnessMultiplier < 0.7f && sub.DropAt200mMeters > fmj.DropAt200mMeters * 3f,
                "Subsonic must stay <=315 m/s, be much quieter, and have steeper 200m drop");
            Assert(tr.TracerEvery == 1, "Tracer variant must trace every round");

            // 3. Mechanism-aware recoil scales inversely with weapon mass
            float recHeavy = WeaponBallisticsDatabase.ComputeRecoilFactor(c762r.BulletMassKg, c762r.MuzzleVelocityMs, 8.5f, WeaponMechanismKind.GasPiston);
            float recLight = WeaponBallisticsDatabase.ComputeRecoilFactor(c762r.BulletMassKg, c762r.MuzzleVelocityMs, 3.8f, WeaponMechanismKind.BoltAction);
            Assert(recLight > recHeavy * 1.5f, "Lighter bolt-action rifle must kick harder than heavy gas-piston MG");
        }

        private static void TestNativeRustBridgePerformanceAndAccuracy()
        {
            // 1. Radial mesh deformation pushes center vertices inward & lifts rim
            float[] verts = new float[]
            {
                0f, 0f, 0f,      // center (hit)
                0.01f, 0f, 0f,   // inside crater
                0.045f, 0f, 0f,  // inside rim (r=0.04, outer=0.055)
                1.0f, 0f, 0f     // far untouched
            };
            int moved = NativeRustBridge.DeformMeshVertices(verts, 4, 0f, 0f, 0f, 0f, 0f, -1f, 0.04f, 0.015f, 0.004f, 1.38f);
            Assert(moved == 3, $"Expected 3 moved vertices, got {moved}");
            Assert(verts[2] < -0.014f, $"Center vertex should be pushed inward, got z={verts[2]}");
            Assert(verts[8] > 0.001f, $"Rim vertex should lift outward, got z={verts[8]}");
            Assert(Math.Abs(verts[11]) < 1e-6f, "Far vertex must remain untouched");

            // 2. Transonic ballistic step reduces speed and applies gravity drop
            float[] pos = new float[] { 0f, 10f, 0f };
            float[] vel = new float[] { 0f, 0f, 360f };
            float[] dk = new float[] { 0.0012f };
            NativeRustBridge.BatchBallisticStep(pos, vel, dk, 1, 0.1f, 9.81f);
            Assert(vel[2] < 360f && vel[1] < -0.9f && pos[2] > 30f, "Ballistic step must apply drag & gravity");

            // 3. Multi-threaded 64-soldier nearest threat & ally count
            const int N = 64;
            float[] pxz = new float[N * 2];
            int[] teams = new int[N];
            byte[] alive = new byte[N];
            int[] outIdx = new int[N];
            float[] outDsq = new float[N];
            int[] outAllies = new int[N];
            for (int i = 0; i < N; i++)
            {
                teams[i] = i % 2;
                alive[i] = 1;
                pxz[i * 2] = i * 2.0f;
                pxz[i * 2 + 1] = 0f;
            }
            NativeRustBridge.BatchNearestThreats(pxz, teams, alive, N, 10f * 10f, outIdx, outDsq, outAllies);
            Assert(outIdx[0] == 1 && Math.Abs(outDsq[0] - 4f) < 0.01f, "Nearest enemy of soldier 0 must be soldier 1 at distSq=4");
            Assert(outAllies[0] >= 2, "Soldier 0 should count nearby teammates within 10m");
        }

        private static void TestDragCrawlAndWeaponFeelModels()
        {
            var pull = DragAndCrawlModel.EvaluateDragPull(1.9f, 0f, 78f, true, true);
            Assert(!pull.ShouldRelease && pull.ForceNewtons > 400f && pull.PlayerSpeedMultiplier < 0.75f,
                "Valid body drag should exert spring force and slow carrier");
            var release = DragAndCrawlModel.EvaluateDragPull(4.0f, 0f, 78f, true, true);
            Assert(release.ShouldRelease, "Drag tether > 3.25m must auto-release");

            var crawl = DragAndCrawlModel.EvaluateWoundedCrawl(true, true, true, 0.25f, 0.35f, 1.0f);
            Assert(crawl.Active && crawl.ForwardPullForce > 50f, "Wounded leg-fractured soldier should crawl");

            var bipod = TacticalWeaponFeelModel.EvaluateWeaponMount(true, 0.6f, true, 0.1f);
            var ledge = TacticalWeaponFeelModel.EvaluateWeaponMount(true, 0.6f, false, 0.1f);
            Assert(bipod.Kind == WeaponMountKind.BipodSupport && bipod.RecoilMultiplier < ledge.RecoilMultiplier && ledge.RecoilMultiplier < 0.5f,
                "Bipod & ledge mounts must significantly dampen recoil");
            Assert(TacticalWeaponFeelModel.IsEmergencyDoubleTapReload(0.25f) && !TacticalWeaponFeelModel.IsEmergencyDoubleTapReload(0.8f),
                "Double-tap R window check");
            Assert(TacticalWeaponFeelModel.DescribeMagFullnessRu(30, 30).Contains("полон"), "Full mag label check");
            var breach = TacticalWeaponFeelModel.EvaluateDoorBreach(2800f, true, false);
            Assert(breach.ShouldBreach && breach.ShouldShatter, "Close shotgun blast must shatter door");
        }

        private static void TestTacticalSupportWeatherAndSquadCampaign()
        {
            var mortar = TacticalSupportModel.GetSpec(RadioSupportKind.MortarStrike);
            Assert(mortar.SalvoCount >= 3 && mortar.DelaySec >= 3.5f, "Mortar strike must have multi-shell salvo & warning delay");
            Assert(TacticalSupportModel.ShouldAiPopTacticalSmoke(true, false, 0.5f, 0f), "AI should pop smoke under fire during CASEVAC");

            var indoor = AtmosphereWeatherModel.EvaluateAcoustics(true, 3);
            var outdoor = AtmosphereWeatherModel.EvaluateAcoustics(false, 0);
            Assert(indoor.Environment == AcousticEnvironment.IndoorCQB && indoor.ResonanceGain > outdoor.ResonanceGain,
                "Indoor CQB acoustics must boost resonance vs outdoor");
            var rain = AtmosphereWeatherModel.GetWeatherProfile(WeatherMode.Rain);
            Assert(rain.BloodWashRateMultiplier > 2.0f && rain.RainIntensity01 > 0.5f, "Rain must wash blood faster");

            var roster = SquadCampaignModel.CreateDefaultRoster();
            Assert(roster.Members.Count == 6, "Default campaign squad has 6 members");
            SquadCampaignModel.RecordMissionOutcome(roster, true, 5, 15);
            Assert(roster.CompletedMissions == 1 && roster.TotalLosses == 1, "Mission outcome must record win & 1 KIA");
            int rec = SquadCampaignModel.RecruitReplacements(roster, 42);
            Assert(rec == 1 && roster.Members[5].Alive, "Replacement recruitment must refill KIA slot");
        }

        private static void TestDeepPhysiologyClinicalAndRustBatch()
        {
            // 1. Limb tourniquet anatomy validation & hemostasis
            var st = HemodynamicsState.CreateHealthy();
            DeepPhysiologyModel.RegisterTrauma(ref st, AnatomicalRegion.Thigh, true, 48f, false, true, false, SpinalInjuryLevel.None, 0.55f);
            Assert(!DeepPhysiologyModel.ApplyFieldTreatment(ref st, FieldTreatmentKind.Tourniquet, AnatomicalRegion.Chest, true),
                "Tourniquet must be rejected on Chest/Torso");
            Assert(!DeepPhysiologyModel.ApplyFieldTreatment(ref st, FieldTreatmentKind.Tourniquet, AnatomicalRegion.Head, true),
                "Tourniquet must be rejected on Head");
            Assert(DeepPhysiologyModel.ApplyFieldTreatment(ref st, FieldTreatmentKind.Tourniquet, AnatomicalRegion.Thigh, true),
                "Tourniquet must succeed on Thigh");
            Assert(st.LimbBleedMlPerSec < 2.5f, "Tourniquet must stop >95% of femoral limb bleed");

            // 2. ATLS 4-stage hemorrhagic shock progression & IV Saline infusion recovery
            var shockSt = HemodynamicsState.CreateHealthy();
            DeepPhysiologyModel.RegisterTrauma(ref shockSt, AnatomicalRegion.Chest, true, 65f, false, false, false, SpinalInjuryLevel.None, 0.4f);
            PhysiologyOutput shockOut = default;
            for (int i = 0; i < 45; i++) shockOut = DeepPhysiologyModel.Step(ref shockSt, 1.0f);
            Assert(shockSt.Shock >= ShockStage.Stage2_Decompensated && shockSt.SystolicBp < 105f && shockSt.HeartRateBpm > 105f,
                "Severe torso bleed must drive ATLS shock, hypotension & compensatory tachycardia");
            Assert(DeepPhysiologyModel.ApplyFieldTreatment(ref shockSt, FieldTreatmentKind.HemostaticPacking, AnatomicalRegion.Chest, true),
                "Hemostatic packing must succeed on torso");
            Assert(DeepPhysiologyModel.ApplyFieldTreatment(ref shockSt, FieldTreatmentKind.SalineInfusion, AnatomicalRegion.Chest, true),
                "Saline infusion must succeed");
            float volBeforeIv = shockSt.BloodVolumeMl;
            for (int i = 0; i < 10; i++) DeepPhysiologyModel.Step(ref shockSt, 1.0f);
            Assert(shockSt.BloodVolumeMl > volBeforeIv, "Hemostatic packing + IV saline must recover blood volume");

            // 3. Open/tension pneumothorax SpO2 drop + Chest Seal recovery
            var lungSt = HemodynamicsState.CreateHealthy();
            DeepPhysiologyModel.RegisterTrauma(ref lungSt, AnatomicalRegion.Chest, false, 6f, true, false, false, SpinalInjuryLevel.None, 0.35f);
            for (int i = 0; i < 8; i++) DeepPhysiologyModel.Step(ref lungSt, 1.0f);
            float o2BeforeSeal = lungSt.SpO2Percent;
            Assert(o2BeforeSeal < 82f, "Unsealed pneumothorax must drop SpO2 significantly");
            Assert(DeepPhysiologyModel.ApplyFieldTreatment(ref lungSt, FieldTreatmentKind.ChestSeal, AnatomicalRegion.Chest, false),
                "ChestSeal must apply to pneumothorax");
            for (int i = 0; i < 6; i++) DeepPhysiologyModel.Step(ref lungSt, 1.0f);
            Assert(lungSt.SpO2Percent > o2BeforeSeal + 8f, "ChestSeal must restore SpO2");

            // 4. Spinal cord injury tiers & hand tendon weapon drop
            var spineLow = HemodynamicsState.CreateHealthy();
            DeepPhysiologyModel.RegisterTrauma(ref spineLow, AnatomicalRegion.Pelvis, true, 5f, false, false, false, SpinalInjuryLevel.ThoracicLumbar_T1_L5, 0.4f);
            var outLow = DeepPhysiologyModel.Step(ref spineLow, 0.2f);
            Assert(outLow.LegsParalyzed && !outLow.ArmsParalyzed && !outLow.IsFatal, "T1-L5 injury must paralyze legs without instant death");

            var spineHigh = HemodynamicsState.CreateHealthy();
            DeepPhysiologyModel.RegisterTrauma(ref spineHigh, AnatomicalRegion.Head, true, 5f, false, false, false, SpinalInjuryLevel.CervicalHigh_C1_C4, 0.5f);
            var outHigh = DeepPhysiologyModel.Step(ref spineHigh, 0.2f);
            Assert(outHigh.LegsParalyzed && outHigh.ArmsParalyzed && outHigh.IsFatal, "C1-C4 injury must cause immediate fatal arrest");

            var handSt = HemodynamicsState.CreateHealthy();
            DeepPhysiologyModel.RegisterTrauma(ref handSt, AnatomicalRegion.Hand, true, 8f, false, false, true, SpinalInjuryLevel.None, 0.45f);
            var outHand = DeepPhysiologyModel.Step(ref handSt, 0.2f);
            Assert(outHand.MustDropWeapon, "Severed right-hand tendon must force weapon drop");

            // 5. NativeRustBridge.BatchStepPhysiology batch execution (32 soldiers)
            const int n = 32;
            float[] blood = new float[n];
            float[] bleed = new float[n];
            float[] pneumo = new float[n];
            byte[] sealedArr = new byte[n];
            byte[] infArr = new byte[n];
            float[] pain = new float[n];
            float[] sys = new float[n];
            float[] hr = new float[n];
            float[] spo2 = new float[n];
            byte[] shock = new byte[n];
            for (int i = 0; i < n; i++)
            {
                blood[i] = 5000f;
                bleed[i] = i % 2 == 0 ? 55f : 0f;
                pneumo[i] = i % 4 == 0 ? 0.7f : 0f;
                sealedArr[i] = 0;
                infArr[i] = (byte)(i == 1 ? 1 : 0);
                pain[i] = 0.35f;
                sys[i] = 120f;
                hr[i] = 72f;
                spo2[i] = 99f;
            }
            for (int step = 0; step < 30; step++)
            {
                NativeRustBridge.BatchStepPhysiology(blood, bleed, pneumo, sealedArr, infArr, pain, sys, hr, spo2, shock, n, 0.5f);
            }
            Assert(blood[0] < 4450f && shock[0] >= 1 && spo2[0] < 70f,
                $"BatchStepPhysiology must advance bleed, shock stage & pneumothorax SpO2 drop accurately (got blood={blood[0]:0.0}, shock={shock[0]}, spo2={spo2[0]:0.0})");
            Assert(blood[1] >= 4999f && shock[1] == 0 && spo2[1] >= 98f,
                "BatchStepPhysiology must keep healthy/infused soldiers stable");
        }

    }
}
