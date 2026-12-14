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
        // ---------------- v2.4.0 BONE FRACTURES, POSE ARBITER, PERFORATION, 3D AUDIO & SQUAD INTEL ----------------

        private static void TestBoneFracturesKneeFemurArmsJawRibs()
        {
            // 1. Left Knee shatter (proximal shin / patella)
            var anat = new AnatomyModel();
            var kneeBones = AnatomyModel.TraceBones(AnatomicalRegion.Shin, new SimVec3(0f, 0.185f, 0.12f), new SimVec3(0f, 0.185f, -0.12f), sideIndex: 0, impactEnergy: 1.3f);
            Assert((kneeBones & BoneFractureFlags.LeftKneeJoint) != 0, $"Expected LeftKneeJoint, got {kneeBones}");
            var kneeOut = anat.ApplyOrganDamage(AnatomicalOrgan.None, 1.3f, kneeBones);
            Assert(kneeOut.BoneShatteredNow && kneeOut.KneeShatteredNow && kneeOut.ImmediateCollapse, "Shattered knee must trigger immediate collapse & KneeShatteredNow!");
            Assert(anat.AnyKneeShattered && anat.LeftLegOrKneeBroken && !anat.GetSnapshot().CanSprint && anat.GetSnapshot().MoveSpeedMult <= 0.36f,
                "Shattered knee must disable sprint and cause severe permanent limp!");

            // 2. Left & Right Arm fractures tracked independently
            var armBonesR = AnatomyModel.TraceBones(AnatomicalRegion.Forearm, new SimVec3(0f, 0.02f, 0.08f), new SimVec3(0f, 0.02f, -0.08f), sideIndex: 1, impactEnergy: 1.1f);
            Assert((armBonesR & BoneFractureFlags.RightHumerusForearm) != 0, "Expected RightHumerusForearm");
            anat.ApplyOrganDamage(AnatomicalOrgan.None, 1.1f, armBonesR);
            Assert(anat.RightArmBroken && !anat.LeftArmBroken, "Only right arm should be broken!");

            // 3. Lower Jaw / Mouth fracture -> MouthJawDamaged + CannotShoutClearWords
            var anatJaw = new AnatomyModel();
            var jawOrg = AnatomyModel.TraceOrgans(AnatomicalRegion.Head, new SimVec3(0f, -0.052f, 0.14f), new SimVec3(0f, -0.052f, 0.01f));
            var jawBone = AnatomyModel.TraceBones(AnatomicalRegion.Head, new SimVec3(0f, -0.052f, 0.14f), new SimVec3(0f, -0.052f, 0.01f), 0, 1.1f);
            var jawOut = anatJaw.ApplyOrganDamage(jawOrg, 1.1f, jawBone);
            Assert(anatJaw.MouthJawDamaged && jawOut.CannotShoutClearWords && !jawOut.InstantFatal, "Jaw/mouth hit must block speech without instant brain death!");

            // 4. Rib cage fracture + lung puncture -> CannotShoutLoudly + wind knocked out
            var anatRib = new AnatomyModel();
            var ribBone = AnatomyModel.TraceBones(AnatomicalRegion.Chest, new SimVec3(0f, 0.02f, 0.14f), new SimVec3(0f, 0.02f, 0.04f), 0, 1.2f);
            var ribOut = anatRib.ApplyOrganDamage(AnatomicalOrgan.LeftLung, 1.2f, ribBone);
            Assert((ribBone & BoneFractureFlags.RibCageSternum) != 0 && anatRib.LungDamaged && ribOut.CannotShoutLoudly,
                "Rib/lung hit must puncture lung and block loud shouting!");
        }

        private static void TestPoseArbiterPhasedBoneAgonyAndZeroOverlap()
        {
            var arb = new PoseArbiterModel();
            arb.NotifyBoneShattered(nowSec: 10.0f, limbSide: 0, isLegOrKnee: true);

            // Phase 1 (t = 11.0s, age = 1.0s): CollapseAndScream overrides active bandaging & surrender!
            var p1 = arb.Evaluate(11.0f, new PoseArbiterInput
            {
                IsPerformingSelfAid = true,
                IsSurrenderedOrCaptive = true,
                IsOnGround = true,
                InjurySeverity = 0.45f,
                LeftLegBroken = true,
                ActiveBoneAgony = arb.IsBoneAgonyActive(11.0f),
                BoneAgonyAgeSec = arb.BoneAgonyAge(11.0f),
                BoneAgonyLimbSide = arb.BoneFractureSide
            });
            Assert(p1.WinningState == ExclusivePoseState.BoneFractureAgony && p1.BonePhase == BoneAgonyPhase.CollapseAndScream,
                $"Expected BoneFractureAgony/CollapseAndScream, got {p1.WinningState}/{p1.BonePhase}");
            Assert(p1.RequestBoneScreamVoice && p1.CancelActiveSelfAid && p1.ClearSurrenderHands && p1.BlockAimingAndFiring,
                "Phase 1 knee agony must scream, cancel overlapping self-aid/surrender, and block firing!");

            // Phase 2 (t = 14.2s, age = 4.2s): WritheAndDragToCover (no duplicate scream!)
            var p2 = arb.Evaluate(14.2f, new PoseArbiterInput
            {
                IsOnGround = true,
                InjurySeverity = 0.45f,
                LeftLegBroken = true,
                ActiveBoneAgony = arb.IsBoneAgonyActive(14.2f),
                BoneAgonyAgeSec = arb.BoneAgonyAge(14.2f),
                BoneAgonyLimbSide = arb.BoneFractureSide
            });
            Assert(p2.WinningState == ExclusivePoseState.BoneFractureAgony && p2.BonePhase == BoneAgonyPhase.WritheAndDragToCover && !p2.RequestBoneScreamVoice,
                $"Expected WritheAndDragToCover without duplicate scream, got {p2.BonePhase}");

            // Phase 3 (t = 17.0s, age = 7.0s): Acute bone shock over -> SelfAidBandaging cleanly allowed!
            var p3 = arb.Evaluate(17.0f, new PoseArbiterInput
            {
                IsPerformingSelfAid = true,
                IsOnGround = true,
                InjurySeverity = 0.45f,
                LeftLegBroken = true,
                ActiveBoneAgony = arb.IsBoneAgonyActive(17.0f),
                BoneAgonyAgeSec = arb.BoneAgonyAge(17.0f),
                BoneAgonyLimbSide = arb.BoneFractureSide
            });
            Assert(p3.WinningState == ExclusivePoseState.SelfAidBandaging && !p3.CancelActiveSelfAid,
                $"After 6.2s acute agony, soldier must transition cleanly to SelfAidBandaging (got {p3.WinningState})");
        }

        private static void TestInstinctiveDefensiveHandShieldingWithBrokenArms()
        {
            var arb = new PoseArbiterModel();

            // 1. Both arms intact: downed wounded soldier sees enemy aiming at him at 9m -> shields with BOTH hands!
            var both = arb.Evaluate(20f, new PoseArbiterInput
            {
                IsOnGround = true,
                InjurySeverity = 0.55f,
                EnemyAimingDirectlyAtMe = true,
                NearestEnemyDist = 9.0f,
                IsPerformingSelfAid = true
            });
            Assert(both.WinningState == ExclusivePoseState.DefensiveHandShield, $"Expected DefensiveHandShield, got {both.WinningState}");
            Assert(both.UseLeftArm && both.UseRightArm && both.ForceTwoHands && both.TriggerNativeGroundCower && both.CancelActiveSelfAid,
                "Both intact arms must shield together and interrupt bandaging!");

            // 2. Left arm broken: shields ONLY with RIGHT arm; left arm forced limp!
            var leftBroken = arb.Evaluate(22f, new PoseArbiterInput
            {
                IsKneelingOrCrippled = true,
                InjurySeverity = 0.55f,
                LeftArmBroken = true,
                EnemyApproachingClose = true,
                NearestEnemyDist = 5.2f
            });
            Assert(leftBroken.WinningState == ExclusivePoseState.DefensiveHandShield, "Should still shield with intact right arm");
            Assert(!leftBroken.UseLeftArm && leftBroken.UseRightArm && !leftBroken.ForceTwoHands && leftBroken.LeftArmForceLimp && !leftBroken.RightArmForceLimp,
                "Broken left arm must NEVER be raised to shield!");

            // 3. Right arm broken: shields ONLY with LEFT arm; right arm forced limp!
            var rightBroken = arb.Evaluate(24f, new PoseArbiterInput
            {
                IsOnGround = true,
                InjurySeverity = 0.55f,
                RightArmBroken = true,
                EnemyAimingDirectlyAtMe = true,
                NearestEnemyDist = 6.0f
            });
            Assert(rightBroken.UseLeftArm && !rightBroken.UseRightArm && !rightBroken.ForceTwoHands && rightBroken.RightArmForceLimp,
                "Broken right arm must NEVER be raised to shield!");

            // 4. Both arms broken: neither arm used, both forced limp!
            var bothBroken = arb.Evaluate(26f, new PoseArbiterInput
            {
                IsOnGround = true,
                InjurySeverity = 0.65f,
                LeftArmBroken = true,
                RightArmBroken = true,
                EnemyAimingDirectlyAtMe = true,
                NearestEnemyDist = 4.0f
            });
            Assert(!bothBroken.UseLeftArm && !bothBroken.UseRightArm && !bothBroken.ForceTwoHands && bothBroken.LeftArmForceLimp && bothBroken.RightArmForceLimp,
                "When both arms are broken, neither arm may shield!");
        }

        private static void TestThroughAndThroughBodyPerforationEscalation()
        {
            var tracker = new WoundClusterTracker();
            SimVec3 spot = new SimVec3(0.01f, 0.03f, 0.11f);
            SimVec3 dir = new SimVec3(0f, 0f, -1f);

            // Armor plate block never perforates flesh
            var blocked = tracker.RecordImpact(AnatomicalRegion.Chest, 0, spot, dir, 2.2f, stoppedByArmor: true);
            var blockedSpec = DeformationModel.ComputeImpactDeformation(AnatomicalRegion.Chest, 2.2f, false, true, false, in blocked);
            Assert(!blockedSpec.PunchThroughHole, "Armor-stopped hit must never punch a through-hole!");

            // 3 unarmored rifle hits in same chest spot escalate: SurfaceEntry -> DeepTornCrater -> ThroughPerforation!
            var h1 = tracker.RecordImpact(AnatomicalRegion.Chest, 0, spot, dir, 1.25f, stoppedByArmor: false);
            var h2 = tracker.RecordImpact(AnatomicalRegion.Chest, 0, spot + new SimVec3(0.01f, -0.01f, 0f), dir, 1.25f, stoppedByArmor: false);
            var h3 = tracker.RecordImpact(AnatomicalRegion.Chest, 0, spot + new SimVec3(-0.01f, 0.01f, 0f), dir, 1.25f, stoppedByArmor: false);

            Assert(h1.Stage == PerforationStage.SurfaceEntry, $"Hit 1 expected SurfaceEntry, got {h1.Stage}");
            Assert(h2.Stage == PerforationStage.DeepTornCrater, $"Hit 2 expected DeepTornCrater, got {h2.Stage}");
            Assert(h3.Stage == PerforationStage.ThroughPerforation, $"Hit 3 expected ThroughPerforation, got {h3.Stage}");

            var spec3 = DeformationModel.ComputeImpactDeformation(AnatomicalRegion.Chest, 1.25f, false, false, true, in h3);
            Assert(spec3.PunchThroughHole && spec3.ThroughHoleRadiusMeters >= 0.025f && spec3.ThroughHoleRadiusMeters <= 0.060f,
                $"Expected valid through-hole radius 2.5..6.0cm, got {spec3.ThroughHoleRadiusMeters:0.000}m");

            // Single .50 BMG / 4-gauge KS-23 blast (6.2 kJ) punches through immediately on 1st hit!
            var bmg = tracker.RecordImpact(AnatomicalRegion.Pelvis, 0, new SimVec3(0f, 0f, 0.10f), dir, 6.2f, stoppedByArmor: false);
            Assert(bmg.Stage == PerforationStage.ThroughPerforation, ".50 BMG / KS-23 blast must perforate on first unarmored torso hit!");
        }

        private static void TestVocalPhysiologyMouthLungThroatAnd40m3dAcoustics()
        {
            var vd = new VoiceDirectorModel();

            // 1. Mouth/Jaw wound blocks clear tactical words, transmutes pain/pleas into MouthMuffledGroan!
            var mouthOrder = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 701, Category = VoiceCategory.SquadContactCallout, DistanceToListener = 10f,
                NowSec = 10f, MouthDamaged = true, VariantCount = 8, Seed = 1
            });
            var mouthPain = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 702, Category = VoiceCategory.PleadMercy, DistanceToListener = 10f,
                NowSec = 10f, MouthDamaged = true, VariantCount = 8, Seed = 2
            });
            Assert(!mouthOrder.Approved && mouthOrder.RejectReason == "mouth_damaged_cannot_articulate",
                "Mouth-wounded soldier must NOT articulate tactical callouts!");
            Assert(mouthPain.Approved && mouthPain.EffectiveCategory == VoiceCategory.MouthMuffledGroan && mouthPain.CategoryTransmuted,
                "Mouth-wounded plea must transmute to MouthMuffledGroan!");

            // 2. Lung puncture blocks loud shouting & halves volume/range, transmutes scream into LungWheezeCough!
            var lungShout = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 703, Category = VoiceCategory.CommanderNoSurrender, DistanceToListener = 10f,
                NowSec = 12f, LungDamaged = true, VariantCount = 7, Seed = 3
            });
            var lungScream = vd.TryRequest(new VoiceRequest
            {
                SpeakerId = 704, Category = VoiceCategory.BoneShatterScream, DistanceToListener = 10f,
                NowSec = 12f, LungDamaged = true, VariantCount = 8, Seed = 4
            });
            Assert(!lungShout.Approved, "Punctured lung must block loud tactical shouting!");
            Assert(lungScream.Approved && lungScream.EffectiveCategory == VoiceCategory.LungWheezeCough && lungScream.VolumeMultiplier <= 0.50f && lungScream.RangeMultiplier <= 0.50f,
                "Punctured lung scream must become quiet breathless LungWheezeCough!");

            // 3. True 3D spatial acoustics: 1.2m vs 40m vs wall-occluded vs beyond max range!
            var nearAc = VoiceDirectorModel.Compute3dVoiceAcoustics(VoiceCategory.PainHit, 1.2f, wallOccluded: false);
            var far40Ac = VoiceDirectorModel.Compute3dVoiceAcoustics(VoiceCategory.PainHit, 40.0f, wallOccluded: false);
            var wall20Ac = VoiceDirectorModel.Compute3dVoiceAcoustics(VoiceCategory.PainHit, 20.0f, wallOccluded: true);
            var beyondAc = VoiceDirectorModel.Compute3dVoiceAcoustics(VoiceCategory.ThroatChoke, 45.0f, wallOccluded: false);

            Assert(nearAc.DirectGain >= 0.90f && nearAc.LowPassCutoffHz > 15000f, $"1.2m voice should be crisp & loud (gain={nearAc.DirectGain:0.00})");
            Assert(far40Ac.DirectGain < 0.035f && far40Ac.LowPassCutoffHz < 3900f && far40Ac.PropagationDelaySec > 0.10f,
                $"40m voice MUST sound distant (<3.5% gain, air low-pass), got gain={far40Ac.DirectGain:0.000}, lpf={far40Ac.LowPassCutoffHz:0}Hz");
            Assert(wall20Ac.LowPassCutoffHz <= 920f, $"Wall-occluded voice must muffle <=920Hz, got {wall20Ac.LowPassCutoffHz:0}Hz");
            Assert(beyondAc.DirectGain == 0f, $"Beyond max audible distance gain must reach exact 0, got {beyondAc.DirectGain}");

            // 4. POW player voice commands: articulate, high priority, crisp 3D close range
            var powCats = new[]
            {
                VoiceCategory.PowDemandSurrender, VoiceCategory.PowCmdFollow, VoiceCategory.PowCmdKneel,
                VoiceCategory.PowCmdProne, VoiceCategory.PowCmdDisarm, VoiceCategory.PowCmdRear, VoiceCategory.PowCmdRelease
            };
            for (int i = 0; i < powCats.Length; i++)
            {
                var cat = powCats[i];
                Assert(VoiceDirectorModel.GetPriority(cat) >= 85, $"{cat} priority must >= 85");
                Assert(VoiceDirectorModel.IsArticulateSpeechCategory(cat), $"{cat} must be articulate speech");
                var cmdDec = vd.TryRequest(new VoiceRequest
                {
                    SpeakerId = 800 + i, Category = cat, DistanceToListener = 1.0f,
                    NowSec = 80f + i, VariantCount = 2, Seed = i
                });
                Assert(cmdDec.Approved && cmdDec.EffectiveCategory == cat, $"{cat} must approve cleanly");
            }
        }

        private static void TestSquadTacticalIntelFuzzyShareDecayAndDistraction()
        {
            var spotter = new SquadIntelModel();
            var mateA = new SquadIntelModel();
            var mateB = new SquadIntelModel();

            SimVec3 matePos = new SimVec3(0f, 0f, 0f);
            SimVec3 actualEnemy = new SimVec3(28f, 0f, 14f);

            // Muted spotter (shot in throat/mouth) CANNOT shout squad callout!
            Assert(!spotter.TryEmitSpotCallout(new SpotCalloutInput
            {
                SpotterId = 50, SpotterPos = matePos, EnemyActualPos = actualEnemy, NowSec = 10f,
                SpotterAlive = true, SpotterConscious = true, EnemyCurrentlyVisible = true, ThroatDamaged = true
            }, out _), "Throat-wounded soldier cannot call out enemy direction!");
            Assert(spotter.TryEmitSpotCallout(new SpotCalloutInput
            {
                SpotterId = 50, SpotterPos = matePos, EnemyActualPos = actualEnemy, NowSec = 10f,
                SpotterAlive = true, SpotterConscious = true, EnemyCurrentlyVisible = true
            }, out float vocalRange) && vocalRange >= 30f, "Healthy spotter should emit 38m callout!");

            mateA.ReceiveSquadCallout(1, matePos, actualEnemy, enemyCount: 3, receiverStress01: 0.4f, receiverComposure01: 0.6f, nowSec: 10f, deterministicSeed: 777);
            mateB.ReceiveSquadCallout(1, matePos, actualEnemy, enemyCount: 3, receiverStress01: 0.2f, receiverComposure01: 0.7f, nowSec: 10f, deterministicSeed: 888);

            float errA = (mateA.CurrentReport.EstimatedPos - actualEnemy).Magnitude;
            Assert(mateA.CurrentReport.Active && errA > 0.5f && errA <= mateA.CurrentReport.UncertaintyRadiusM + 0.05f,
                $"Callout must be approximate/fuzzy (err={errA:0.00}m, maxR={mateA.CurrentReport.UncertaintyRadiusM:0.00}m), never exact wallhack!");

            // MateA takes suppressive fire 1.5s later -> IMMEDIATELY forgets stale verbal report to focus on survival!
            var afterFire = mateA.StepMemory(0.2f, 11.5f, matePos, hasDirectVisualEnemy: false, tookHitOrHeavySuppression: true, heardCloserThreat: false, hasClearLineOfSightToReportedSpot: false);
            Assert(!afterFire.Active && !mateA.CurrentReport.Active, "Taking heavy suppression/hit must immediately clear stale verbal report!");

            // MateB checks the reported sector visually for 2.4s and sees nobody -> forgets cleanly without endless fixation!
            for (int i = 0; i < 6; i++)
            {
                mateB.StepMemory(0.45f, 11f + i * 0.45f, matePos, false, false, false, hasClearLineOfSightToReportedSpot: true);
            }
            Assert(!mateB.CurrentReport.Active, "Clearing the reported sector visually for >2.2s must clear the report!");
        }

        private static void TestPuppetAntiOscillationAvoidAndTargetHysteresis()
        {
            var nav = new SquadIntelModel();

            // Jittering perpendicular dot product across [-0.19 .. +0.19] MUST keep a locked sign without left-right waddling!
            int firstSign = nav.StabilizeAvoidTangentSign(0.08f, nowSec: 5.0f, fallbackInstanceId: 42);
            float[] jitterDots = { -0.14f, 0.17f, -0.05f, 0.19f, -0.18f, 0.02f };
            for (int i = 0; i < jitterDots.Length; i++)
            {
                int s = nav.StabilizeAvoidTangentSign(jitterDots[i], 5.1f + i * 0.1f, 42);
                Assert(s == firstSign, $"Avoid tangent flipped sign inside deadband at step {i} (dot={jitterDots[i]})!");
            }

            // Target hysteresis blocks 10Hz switching between two nearly equidistant visible enemies
            Assert(nav.ShouldAcceptNewTarget(101, 24f, 999f, false, 10.0f), "Initial target lock must succeed");
            Assert(!nav.ShouldAcceptNewTarget(102, 22.5f, 24.0f, currentTargetVisible: true, nowSec: 10.2f),
                "Must NOT thrash to marginally closer enemy 0.2s after locking a visible target!");
            Assert(nav.ShouldAcceptNewTarget(103, 4.5f, 24.0f, currentTargetVisible: true, nowSec: 10.3f),
                "MUST switch immediately when a point-blank (<8m) threat rushes in!");
        }

    }
}
