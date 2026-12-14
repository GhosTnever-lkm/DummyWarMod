using System;

namespace DummyWarMod.Simulation
{
    public enum ImpactDamageKind
    {
        BallisticSmall = 0,   // Pistol / SMG (9mm, .45)
        BallisticRifle = 1,   // Intermediate / full-power rifle (5.45, 5.56, 7.62)
        BallisticHeavy = 2,   // Anti-materiel / heavy magnum (.338, .50 BMG)
        ShotgunClose = 3,     // Buckshot / 4-gauge close range
        BlastFragment = 4,    // Explosion overpressure & shrapnel
        BluntCrush = 5        // High-mass vehicle / heavy collision
    }

    public enum LimbStructuralState
    {
        Intact = 0,
        Fractured = 1,            // Bone cracked/broken, soft tissue holds, motor weakened
        JointDestroyedFlail = 2,  // Articulation ruined — limb hangs/flails limply with physics
        PartiallyTorn = 3,        // Bone shattered + soft tissue critically shredded, next heavy hit severs
        Severed = 4               // Complete anatomical amputation
    }

    public struct LimbSegmentIntegrity
    {
        public float Bone01;        // 1.0 = intact bone/joint -> 0.0 = shattered
        public float SoftTissue01;  // 1.0 = intact muscle/tendons/skin -> 0.0 = torn through
        public int HitCount;
        public LimbStructuralState State;

        public static LimbSegmentIntegrity CreateIntact()
        {
            return new LimbSegmentIntegrity
            {
                Bone01 = 1f,
                SoftTissue01 = 1f,
                HitCount = 0,
                State = LimbStructuralState.Intact
            };
        }
    }

    public struct RemainingBodyEffect
    {
        public bool DropHeldWeapon;
        public bool CollapseSupportLeg;
        public bool ReleaseJointMotor;   // True when joint is destroyed -> limb flails physically
        public float FlailJointDamper;   // Passive ligament damper on flailing limb
        public float StumpRecoilImpulse; // Counter-impulse transmitted to proximal parent segment
        public float BleedMultiplier;    // 1.0..2.8x bleeding escalation
        public float TraumaShockBurst;   // Immediate shock added to medical state
    }

    /// <summary>
    /// Pure-logic model for Block 3: Structural Anatomy & Impact-Dependent Dismemberment.
    /// Separates bone/joint integrity from soft-tissue/tendon integrity so dismemberment depends
    /// on impact character rather than a single universal threshold:
    /// - Rifle bullets shatter bone -> Fractured / JointDestroyedFlail (limp dangling limb), requiring
    ///   cumulative tissue tearing before full severing.
    /// - Heavy calibers (.50 BMG / .338), close-range shotguns, and blasts shred both bone & soft tissue
    ///   simultaneously for physically plausible immediate or partial amputation.
    /// - Computes coordinated remaining-body physics (weapon drop, leg collapse, flail joint release,
    ///   counter-recoil into proximal stump).
    /// Zero UnityEngine dependencies.
    /// </summary>
    public static class AnatomicalStructureModel
    {
        public static ImpactDamageKind ClassifyImpactKind(float energy, bool isBlast, bool isShotgunClose)
        {
            if (float.IsNaN(energy) || float.IsInfinity(energy)) energy = 0f;
            energy = SimMath.Sanitize(energy);
            if (isBlast) return ImpactDamageKind.BlastFragment;
            if (isShotgunClose) return ImpactDamageKind.ShotgunClose;
            if (energy >= 2.75f) return ImpactDamageKind.BallisticHeavy;
            if (energy >= 0.80f) return ImpactDamageKind.BallisticRifle;
            return ImpactDamageKind.BallisticSmall;
        }

        public static float GetRegionThicknessScale(AnatomicalRegion region)
        {
            switch (region)
            {
                case AnatomicalRegion.Hand:
                case AnatomicalRegion.Foot:
                    return 0.52f;
                case AnatomicalRegion.Forearm:
                case AnatomicalRegion.Shin:
                    return 0.78f;
                case AnatomicalRegion.UpperArm:
                    return 0.95f;
                case AnatomicalRegion.Thigh:
                    return 1.25f;
                case AnatomicalRegion.Head:
                    return 1.15f;
                default:
                    return 1.80f; // Torso/Pelvis never sever via limb model
            }
        }

        public static LimbStructuralState ApplyStructuralImpact(
            ref LimbSegmentIntegrity seg,
            AnatomicalRegion region,
            ImpactDamageKind kind,
            float energy,
            bool hitJoint,
            bool isPointBlank)
        {
            if (float.IsNaN(energy) || float.IsInfinity(energy)) energy = 0f;
            energy = SimMath.Sanitize(energy);
            if (seg.State == LimbStructuralState.Severed)
                return LimbStructuralState.Severed;

            if (!DismembermentModel.CanRegionDismember(region))
            {
                seg.HitCount++;
                return seg.State;
            }

            float thickness = GetRegionThicknessScale(region);
            float e = SimMath.Clamp(energy, 0.1f, 8.0f);
            float boneDmg;
            float tissueDmg;

            switch (kind)
            {
                case ImpactDamageKind.BallisticSmall:
                    boneDmg = (0.18f + e * 0.22f) / thickness;
                    tissueDmg = (0.10f + e * 0.12f) / thickness;
                    break;

                case ImpactDamageKind.BallisticRifle:
                    // High-velocity rifle rounds fracture bone cleanly, but leave soft tissue & tendons mostly intact on hit #1
                    boneDmg = (0.45f + e * 0.24f) / thickness;
                    tissueDmg = (0.18f + e * 0.11f) / thickness;
                    break;

                case ImpactDamageKind.BallisticHeavy:
                    // .338 / .50 BMG shreds BOTH bone and soft tissue via massive temporary cavitation
                    boneDmg = (0.85f + e * 0.22f) / thickness;
                    tissueDmg = (0.68f + e * 0.18f) / thickness;
                    break;

                case ImpactDamageKind.ShotgunClose:
                    boneDmg = (isPointBlank ? 0.95f : 0.65f) / thickness;
                    tissueDmg = (isPointBlank ? 0.88f : 0.55f) / thickness;
                    break;

                case ImpactDamageKind.BlastFragment:
                    boneDmg = (0.72f + e * 0.25f) / thickness;
                    tissueDmg = (0.75f + e * 0.25f) / thickness;
                    break;

                default: // BluntCrush
                    boneDmg = (0.55f + e * 0.15f) / thickness;
                    tissueDmg = (0.12f + e * 0.08f) / thickness;
                    break;
            }

            if (hitJoint)
            {
                // Joint impacts destroy articulation much faster
                boneDmg *= 1.38f;
                tissueDmg *= 1.15f;
            }

            seg.Bone01 = SimMath.Clamp01(seg.Bone01 - boneDmg);
            seg.SoftTissue01 = SimMath.Clamp01(seg.SoftTissue01 - tissueDmg);
            seg.HitCount++;

            // Determine resulting structural state
            if (seg.Bone01 <= 0.05f && seg.SoftTissue01 <= 0.10f)
            {
                seg.State = LimbStructuralState.Severed;
            }
            else if (seg.Bone01 <= 0.12f && seg.SoftTissue01 <= 0.34f)
            {
                seg.State = LimbStructuralState.PartiallyTorn;
            }
            else if ((hitJoint && seg.Bone01 <= 0.35f) || seg.Bone01 <= 0.18f)
            {
                seg.State = LimbStructuralState.JointDestroyedFlail;
            }
            else if (seg.Bone01 <= 0.58f)
            {
                seg.State = LimbStructuralState.Fractured;
            }

            return seg.State;
        }

        public static RemainingBodyEffect EvaluateRemainingBodyEffect(AnatomicalRegion region, LimbStructuralState state)
        {
            bool isArm = region == AnatomicalRegion.UpperArm || region == AnatomicalRegion.Forearm || region == AnatomicalRegion.Hand;
            bool isLeg = region == AnatomicalRegion.Thigh || region == AnatomicalRegion.Shin || region == AnatomicalRegion.Foot;

            switch (state)
            {
                case LimbStructuralState.Fractured:
                    return new RemainingBodyEffect
                    {
                        DropHeldWeapon = isArm && region != AnatomicalRegion.UpperArm,
                        CollapseSupportLeg = isLeg,
                        ReleaseJointMotor = false,
                        FlailJointDamper = 2.0f,
                        StumpRecoilImpulse = 0f,
                        BleedMultiplier = 1.15f,
                        TraumaShockBurst = 0.12f
                    };

                case LimbStructuralState.JointDestroyedFlail:
                    return new RemainingBodyEffect
                    {
                        DropHeldWeapon = isArm,
                        CollapseSupportLeg = isLeg,
                        ReleaseJointMotor = true,
                        FlailJointDamper = 0.35f,
                        StumpRecoilImpulse = 0.8f,
                        BleedMultiplier = 1.45f,
                        TraumaShockBurst = 0.24f
                    };

                case LimbStructuralState.PartiallyTorn:
                    return new RemainingBodyEffect
                    {
                        DropHeldWeapon = isArm,
                        CollapseSupportLeg = isLeg,
                        ReleaseJointMotor = true,
                        FlailJointDamper = 0.15f,
                        StumpRecoilImpulse = 1.6f,
                        BleedMultiplier = 2.05f,
                        TraumaShockBurst = 0.38f
                    };

                case LimbStructuralState.Severed:
                    return new RemainingBodyEffect
                    {
                        DropHeldWeapon = isArm,
                        CollapseSupportLeg = isLeg,
                        ReleaseJointMotor = true,
                        FlailJointDamper = 0f,
                        StumpRecoilImpulse = 2.8f,
                        BleedMultiplier = 2.75f,
                        TraumaShockBurst = 0.55f
                    };

                default:
                    return new RemainingBodyEffect
                    {
                        BleedMultiplier = 1.0f
                    };
            }
        }
    }
}
