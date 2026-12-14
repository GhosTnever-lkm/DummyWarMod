using System;

namespace DummyWarMod.Simulation
{
    public enum ExclusivePoseState
    {
        None = 0,
        ChronicLimbImpairment = 1,
        HitReactionRetreat = 2,
        SelfAidBandaging = 3,
        SurrenderCaptive = 4,
        DefensiveHandShield = 5, // Wounded soldier sees enemy approaching or aiming -> shields face/chest with intact hand(s)!
        BoneFractureAgony = 6,   // Shattered knee/femur/bone: collapses -> clutches knee screaming -> writhes -> bandages!
        SevereOrganClutch = 7,   // Femoral artery / gut / blind face / heart stagger
        NeckArteryClutch = 8,    // Throat / carotid clutch
        SpinalParalysisSprawl = 9,
        DeadOrUnconscious = 10
    }

    public enum BoneAgonyPhase
    {
        None = 0,
        CollapseAndScream = 1,   // 0 .. 2.8s: collapses, clutches shattered knee/bone, screams in agony!
        WritheAndDragToCover = 2,// 2.8 .. 6.0s: rolls/drags on ground trying to get out of fire
        ReadyForSelfAid = 3      // > 6.0s: acute shock subsides -> can apply tourniquet/bandage or shield with hands!
    }

    public struct PoseArbiterInput
    {
        public bool IsDead;
        public bool IsUnconscious;
        public bool IsBeingDragged;
        public bool IsSurrenderedOrCaptive;
        public bool IsPerformingSelfAid;
        public bool IsOnGround;
        public bool IsKneelingOrCrippled;
        public float InjurySeverity;

        // Anatomy & limb integrity
        public bool LegsParalyzed;
        public bool ArmsParalyzed;
        public bool LeftArmBroken;
        public bool RightArmBroken;
        public bool LeftLegBroken;
        public bool RightLegBroken;

        // Active wound states
        public bool NeckWoundActive;
        public WoundAnimKind ActiveWoundKind;
        public float ActiveWoundAgeSec;
        public bool ActiveBoneAgony;
        public float BoneAgonyAgeSec;
        public int BoneAgonyLimbSide; // 0 = left, 1 = right
        public bool ActiveHitReactionMove;

        // Close enemy threat for instinctive defensive hand-shielding!
        public bool EnemyApproachingClose;  // Enemy within ~8.0m with LOS
        public bool EnemyAimingDirectlyAtMe;// Enemy muzzle/aim cone < 17 deg within ~19m with LOS
        public float NearestEnemyDist;
        public bool HoldingFirearmReadyToShootBack;
        public BotArchetype Archetype;
    }

    public struct PoseArbiterOutput
    {
        public ExclusivePoseState WinningState;
        public BoneAgonyPhase BonePhase;
        public bool UseLeftArm;             // Strictly false if LeftArmBroken or ArmsParalyzed!
        public bool UseRightArm;            // Strictly false if RightArmBroken or ArmsParalyzed!
        public bool ForceTwoHands;          // True ONLY when BOTH arms are intact & winning pose wants 2 hands
        public bool LeftArmForceLimp;       // Broken left arm hangs limp (Strength ~ 0.06)
        public bool RightArmForceLimp;      // Broken right arm hangs limp (Strength ~ 0.06)
        public bool TriggerNativeGroundCower;
        public bool ApplyKneelingHandShield;
        public bool CancelActiveSelfAid;
        public bool ClearSurrenderHands;
        public bool BlockAimingAndFiring;
        public bool RequestBoneScreamVoice;
        public bool RequestCowerPleadVoice;
        public float BlendWeight01;
    }

    /// <summary>
    /// Single authoritative procedural pose & reaction arbiter per soldier.
    /// Guarantees ZERO overlapping animations/forces (never pulls hands to wound while surrendering/bandaging/cowering,
    /// never drives a fractured or paralyzed arm, and transitions smoothly through Bone Agony -> Defensive Cower / Self-Aid).
    /// </summary>
    public sealed class PoseArbiterModel
    {
        private ExclusivePoseState lastState;
        private float stateEnteredAt;
        private float boneFractureStartedAt = -100f;
        private int boneFractureSide = -1;
        private bool boneFractureIsLeg;
        private bool screamedForCurrentBone;
        private float nextCowerVoiceAllowedAt;

        public bool IsBoneAgonyActive(float nowSec) => boneFractureStartedAt > -50f && (nowSec - boneFractureStartedAt) < 6.0f;
        public float BoneAgonyAge(float nowSec) => boneFractureStartedAt > -50f ? SimMath.Max(0f, nowSec - boneFractureStartedAt) : 999f;
        public int BoneFractureSide => boneFractureSide;
        public bool BoneFractureIsLeg => boneFractureIsLeg;

        public void Reset()
        {
            lastState = ExclusivePoseState.None;
            stateEnteredAt = 0f;
            boneFractureStartedAt = -100f;
            boneFractureSide = -1;
            boneFractureIsLeg = false;
            screamedForCurrentBone = false;
            nextCowerVoiceAllowedAt = 0f;
        }

        public void NotifyBoneShattered(float nowSec, int limbSide, bool isLegOrKnee)
        {
            nowSec = SimMath.Sanitize(nowSec);
            boneFractureStartedAt = nowSec;
            boneFractureSide = limbSide;
            boneFractureIsLeg = isLegOrKnee;
            screamedForCurrentBone = false;
        }

        public static bool ShouldInstinctivelyShieldWithHands(in PoseArbiterInput inp)
        {
            if (inp.IsDead || inp.IsUnconscious || inp.IsBeingDragged) return false;

            // Must actually be wounded, downed, crippled, or helpless/disarmed with a shattered limb
            bool vulnerable = inp.IsOnGround || inp.IsKneelingOrCrippled || inp.InjurySeverity >= 0.14f
                || inp.LeftLegBroken || inp.RightLegBroken || inp.LegsParalyzed
                || ((inp.LeftArmBroken || inp.RightArmBroken) && !inp.HoldingFirearmReadyToShootBack);
            if (!vulnerable) return false;

            // Must perceive a close approaching enemy or a gun barrel aimed right at him!
            bool threatened = (inp.EnemyAimingDirectlyAtMe && inp.NearestEnemyDist <= 19f)
                || (inp.EnemyApproachingClose && inp.NearestEnemyDist <= 7.8f);
            if (!threatened) return false;

            // Fanatics / Vengeful soldiers who still hold a working gun with an intact right arm keep shooting instead of cowering!
            if (inp.HoldingFirearmReadyToShootBack && !inp.RightArmBroken && !inp.ArmsParalyzed)
            {
                if (inp.Archetype == BotArchetype.Fanatic || inp.Archetype == BotArchetype.Vengeful)
                    return false;
                if (inp.InjurySeverity < 0.42f && !inp.IsOnGround)
                    return false;
            }

            return true;
        }

        public PoseArbiterOutput Evaluate(float nowSec, in PoseArbiterInput inp)
        {
            nowSec = SimMath.Sanitize(nowSec);
            bool leftOk = !inp.ArmsParalyzed && !inp.LeftArmBroken;
            bool rightOk = !inp.ArmsParalyzed && !inp.RightArmBroken;

            var outp = new PoseArbiterOutput
            {
                LeftArmForceLimp = inp.LeftArmBroken || inp.ArmsParalyzed,
                RightArmForceLimp = inp.RightArmBroken || inp.ArmsParalyzed
            };

            // 1. Dead or unconscious -> pure ragdoll gravity, zero procedural forces!
            if (inp.IsDead || inp.IsUnconscious)
            {
                TransitionTo(ExclusivePoseState.DeadOrUnconscious, nowSec);
                outp.WinningState = ExclusivePoseState.DeadOrUnconscious;
                outp.CancelActiveSelfAid = inp.IsPerformingSelfAid;
                outp.ClearSurrenderHands = true;
                outp.BlockAimingAndFiring = true;
                outp.BlendWeight01 = 1f;
                return outp;
            }

            // 2. Spinal Paralysis Sprawl (unless an enemy is aiming point-blank at his face AND he still has working arms — quadriplegics cannot shield!)
            bool cowerThreat = ShouldInstinctivelyShieldWithHands(in inp);
            if (inp.LegsParalyzed && (!cowerThreat || inp.ArmsParalyzed))
            {
                TransitionTo(ExclusivePoseState.SpinalParalysisSprawl, nowSec);
                outp.WinningState = ExclusivePoseState.SpinalParalysisSprawl;
                outp.UseLeftArm = leftOk;
                outp.UseRightArm = rightOk;
                outp.CancelActiveSelfAid = inp.IsPerformingSelfAid;
                outp.ClearSurrenderHands = true;
                outp.BlockAimingAndFiring = !rightOk || inp.ActiveWoundAgeSec < 2.0f;
                outp.BlendWeight01 = ComputeBlend(nowSec);
                return outp;
            }

            // 3. Carotid / Trachea Neck Wound Clutch (life-or-death airway emergency)
            if (inp.NeckWoundActive)
            {
                TransitionTo(ExclusivePoseState.NeckArteryClutch, nowSec);
                outp.WinningState = ExclusivePoseState.NeckArteryClutch;
                outp.UseLeftArm = leftOk;
                outp.UseRightArm = rightOk;
                outp.ForceTwoHands = leftOk && rightOk;
                outp.CancelActiveSelfAid = inp.IsPerformingSelfAid;
                outp.ClearSurrenderHands = true;
                outp.BlockAimingAndFiring = true;
                outp.BlendWeight01 = ComputeBlend(nowSec);
                return outp;
            }

            // 4. Acute Phased Bone Fracture Agony (e.g. shattered knee/femur: falls -> screams clutching knee -> writhes -> ready for bandage/cower!)
            float boneAge = inp.ActiveBoneAgony ? inp.BoneAgonyAgeSec : BoneAgonyAge(nowSec);
            bool inAcuteBoneAgony = (inp.ActiveBoneAgony || IsBoneAgonyActive(nowSec)) && boneAge < 6.0f;
            if (inAcuteBoneAgony)
            {
                // After initial 2.4s collapse-scream, if an enemy aims point-blank at him, instinctive hand-shielding overrides writhing!
                if (boneAge >= 2.4f && cowerThreat && (leftOk || rightOk))
                {
                    // Fall through to DefensiveHandShield below!
                }
                else
                {
                    TransitionTo(ExclusivePoseState.BoneFractureAgony, nowSec);
                    outp.WinningState = ExclusivePoseState.BoneFractureAgony;
                    outp.BonePhase = boneAge < 2.8f ? BoneAgonyPhase.CollapseAndScream : BoneAgonyPhase.WritheAndDragToCover;
                    outp.UseLeftArm = leftOk;
                    outp.UseRightArm = rightOk;
                    outp.ForceTwoHands = leftOk && rightOk && outp.BonePhase == BoneAgonyPhase.CollapseAndScream && boneFractureIsLeg;
                    outp.CancelActiveSelfAid = inp.IsPerformingSelfAid;
                    outp.ClearSurrenderHands = true;
                    outp.BlockAimingAndFiring = outp.BonePhase == BoneAgonyPhase.CollapseAndScream || !rightOk;
                    if (!screamedForCurrentBone)
                    {
                        screamedForCurrentBone = true;
                        outp.RequestBoneScreamVoice = true;
                    }
                    outp.BlendWeight01 = ComputeBlend(nowSec);
                    return outp;
                }
            }

            // 5. Acute Severe Organ Clutch (Eyes blind always covers face; Femoral yields after 3.2s acute shock when soldier
            //    begins self-tourniquet so PoseArbiter does not cancel self-aid forever! Femoral/Heart/Gut/Chest also yield to
            //    instinctive cower shield after 2.6s if aimed at point-blank!)
            bool femoralYieldsToSelfAid = inp.ActiveWoundKind == WoundAnimKind.FemoralLegArtery
                && inp.IsPerformingSelfAid && !inp.IsBeingDragged
                && inp.ActiveWoundAgeSec >= 3.2f && !cowerThreat && (leftOk || rightOk);
            bool criticalOrganClutch = ((inp.ActiveWoundKind == WoundAnimKind.FemoralLegArtery
                                         || inp.ActiveWoundKind == WoundAnimKind.HeartStaggerCollapse)
                                        && (inp.ActiveWoundAgeSec < 2.6f || !cowerThreat)
                                        && !femoralYieldsToSelfAid)
                || inp.ActiveWoundKind == WoundAnimKind.EyesFaceBlind
                || ((inp.ActiveWoundKind == WoundAnimKind.AbdomenGut || inp.ActiveWoundKind == WoundAnimKind.ChestLung
                     || inp.ActiveWoundKind == WoundAnimKind.PelvisCollapse || inp.ActiveWoundKind == WoundAnimKind.KidneyBackSpasm
                     || inp.ActiveWoundKind == WoundAnimKind.HelmetConcussion)
                    && inp.ActiveWoundAgeSec < 2.6f && !cowerThreat);

            if (criticalOrganClutch)
            {
                TransitionTo(ExclusivePoseState.SevereOrganClutch, nowSec);
                outp.WinningState = ExclusivePoseState.SevereOrganClutch;
                outp.UseLeftArm = leftOk;
                outp.UseRightArm = rightOk;
                outp.ForceTwoHands = leftOk && rightOk && (inp.ActiveWoundKind == WoundAnimKind.FemoralLegArtery || inp.ActiveWoundKind == WoundAnimKind.EyesFaceBlind);
                outp.CancelActiveSelfAid = inp.IsPerformingSelfAid;
                outp.ClearSurrenderHands = true;
                outp.BlockAimingAndFiring = outp.ForceTwoHands || !rightOk || inp.ActiveWoundKind == WoundAnimKind.HelmetConcussion;
                outp.BlendWeight01 = ComputeBlend(nowSec);
                return outp;
            }

            // 6. INSTINCTIVE DEFENSIVE HAND-SHIELDING ("прикрывался руками если руки не перебиты")!
            if (cowerThreat)
            {
                TransitionTo(ExclusivePoseState.DefensiveHandShield, nowSec);
                outp.WinningState = ExclusivePoseState.DefensiveHandShield;
                outp.UseLeftArm = leftOk;
                outp.UseRightArm = rightOk;
                outp.ForceTwoHands = leftOk && rightOk;
                outp.TriggerNativeGroundCower = inp.IsOnGround;
                outp.ApplyKneelingHandShield = !inp.IsOnGround && (leftOk || rightOk);
                outp.CancelActiveSelfAid = inp.IsPerformingSelfAid;
                outp.ClearSurrenderHands = true;
                outp.BlockAimingAndFiring = true;
                if (nowSec >= nextCowerVoiceAllowedAt)
                {
                    nextCowerVoiceAllowedAt = nowSec + 5.5f;
                    outp.RequestCowerPleadVoice = true;
                }
                outp.BlendWeight01 = ComputeBlend(nowSec);
                return outp;
            }

            // 7. Surrendered / Captive Pose (respects broken arms — only intact arms raise; paused while physically CASEVAC-dragged!)
            if (inp.IsSurrenderedOrCaptive && !inp.IsBeingDragged)
            {
                TransitionTo(ExclusivePoseState.SurrenderCaptive, nowSec);
                outp.WinningState = ExclusivePoseState.SurrenderCaptive;
                outp.UseLeftArm = leftOk;
                outp.UseRightArm = rightOk;
                outp.CancelActiveSelfAid = inp.IsPerformingSelfAid;
                outp.BlockAimingAndFiring = true;
                outp.BlendWeight01 = ComputeBlend(nowSec);
                return outp;
            }

            // 8. Self-Aid Bandaging / Tourniquet (exclusive: suppresses lingering wound-clutch or hit-reaction movement; cannot self-aid while dragged!)
            if (inp.IsPerformingSelfAid && !inp.IsBeingDragged)
            {
                TransitionTo(ExclusivePoseState.SelfAidBandaging, nowSec);
                outp.WinningState = ExclusivePoseState.SelfAidBandaging;
                outp.BonePhase = BoneAgonyPhase.ReadyForSelfAid;
                outp.UseLeftArm = leftOk;
                outp.UseRightArm = rightOk;
                outp.BlockAimingAndFiring = true;
                outp.BlendWeight01 = ComputeBlend(nowSec);
                return outp;
            }

            // 9. Tactical Hit Reaction Retreat (sprinting/crawling to cover; disabled while dragged)
            if (inp.ActiveHitReactionMove && !inp.IsBeingDragged)
            {
                TransitionTo(ExclusivePoseState.HitReactionRetreat, nowSec);
                outp.WinningState = ExclusivePoseState.HitReactionRetreat;
                outp.UseLeftArm = leftOk;
                outp.UseRightArm = rightOk;
                outp.BlendWeight01 = ComputeBlend(nowSec);
                return outp;
            }

            // 10. Chronic Limb Impairment (broken arm hangs limp, broken knee limps; normal combat continues with intact limbs)
            if (!leftOk || !rightOk || inp.LeftLegBroken || inp.RightLegBroken)
            {
                TransitionTo(ExclusivePoseState.ChronicLimbImpairment, nowSec);
                outp.WinningState = ExclusivePoseState.ChronicLimbImpairment;
                outp.BonePhase = BoneAgonyPhase.ReadyForSelfAid;
                outp.UseLeftArm = leftOk;
                outp.UseRightArm = rightOk;
                if (inp.IsBeingDragged)
                {
                    outp.CancelActiveSelfAid = inp.IsPerformingSelfAid;
                    outp.ClearSurrenderHands = inp.IsSurrenderedOrCaptive;
                    outp.BlockAimingAndFiring = true;
                }
                outp.BlendWeight01 = 1f;
                return outp;
            }

            TransitionTo(ExclusivePoseState.None, nowSec);
            outp.WinningState = ExclusivePoseState.None;
            outp.UseLeftArm = true;
            outp.UseRightArm = true;
            if (inp.IsBeingDragged)
            {
                outp.CancelActiveSelfAid = inp.IsPerformingSelfAid;
                outp.ClearSurrenderHands = inp.IsSurrenderedOrCaptive;
                outp.BlockAimingAndFiring = true;
            }
            outp.BlendWeight01 = 1f;
            return outp;
        }

        private void TransitionTo(ExclusivePoseState next, float nowSec)
        {
            if (lastState != next)
            {
                lastState = next;
                stateEnteredAt = nowSec;
            }
        }

        private float ComputeBlend(float nowSec)
        {
            return SimMath.Clamp01((nowSec - stateEnteredAt) / 0.22f);
        }
    }
}
