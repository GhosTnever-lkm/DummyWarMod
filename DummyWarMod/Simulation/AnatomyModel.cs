using System;

namespace DummyWarMod.Simulation
{
    public enum AnatomicalRegion
    {
        Head = 0,
        Chest = 1,
        Pelvis = 2,
        Thigh = 3,
        Shin = 4,
        UpperArm = 5,
        Forearm = 6,
        Hand = 7,
        Foot = 8
    }

    [Flags]
    public enum AnatomicalOrgan
    {
        None = 0,
        Brain = 1 << 0,
        Eyes = 1 << 1,
        Jaw = 1 << 2,
        Trachea = 1 << 3,
        CarotidArtery = 1 << 4,
        CervicalSpine = 1 << 5,
        ThoracicSpine = 1 << 6,
        LumbarSpine = 1 << 7,
        Heart = 1 << 8,
        LeftLung = 1 << 9,
        RightLung = 1 << 10,
        Diaphragm = 1 << 11,
        Aorta = 1 << 12,
        Liver = 1 << 13,
        Spleen = 1 << 14,
        StomachGut = 1 << 15,
        Kidneys = 1 << 16,
        PelvisBone = 1 << 17,
        FemoralArtery = 1 << 18,
        FemurOrKnee = 1 << 19,
        BrachialArtery = 1 << 20,
        ArmShoulderBone = 1 << 21,
        SubclavianArtery = 1 << 22,
        IliacArtery = 1 << 23,
        PoplitealArtery = 1 << 24,
        RadialArtery = 1 << 25,
        VenaCava = 1 << 26
    }

    [Flags]
    public enum BoneFractureFlags
    {
        None = 0,
        SkullCranium = 1 << 0,
        JawMandible = 1 << 1,
        CervicalVertebrae = 1 << 2,
        ThoracicVertebrae = 1 << 3,
        LumbarVertebrae = 1 << 4,
        RibCageSternum = 1 << 5,
        PelvicGirdle = 1 << 6,
        LeftShoulderClavicle = 1 << 7,
        RightShoulderClavicle = 1 << 8,
        LeftHumerusForearm = 1 << 9,
        RightHumerusForearm = 1 << 10,
        LeftFemurShaft = 1 << 11,
        RightFemurShaft = 1 << 12,
        LeftKneeJoint = 1 << 13,
        RightKneeJoint = 1 << 14,
        LeftTibiaShin = 1 << 15,
        RightTibiaShin = 1 << 16,
        LeftElbowJoint = 1 << 17,
        RightElbowJoint = 1 << 18,
        LeftAnkleJoint = 1 << 19,
        RightAnkleJoint = 1 << 20,
        Scapula = 1 << 21
    }

    public struct OrganHitOutcome
    {
        public AnatomicalOrgan HitOrgans;
        public BoneFractureFlags HitBones;
        public bool BoneShatteredNow;
        public bool KneeShatteredNow;
        public bool JawMouthHitNow;
        public bool LungHitNow;
        public bool RibsHitNow;
        public bool InstantFatal;
        public bool ImmediateCollapse;
        public bool ParalyzeLegs;
        public bool ParalyzeArms;
        public bool ParalyzeBreathing;
        public bool Blinded;
        public bool CannotShoutClearWords; // Trachea / Carotid / Jaw -> wheezing/gurgling/muffled only!
        public bool CannotShoutLoudly;     // Punctured lung / wind knocked out -> short quiet gasps only!
        public bool DropWeapon;
        public bool IsCriticalCardiovascular;
        public float HeartFailDelaySec;
        public float ExtraInternalBleedMlPerSec;
        public float ExtraHypoxiaRate;
        public float ShockBurst;
        public float MoveSpeedCap;
        public bool TriggerLimbBoneKink;
        public string PrimaryOrganRu;
    }

    public struct AnatomySnapshot
    {
        public AnatomicalOrgan AllInjuries;
        public BoneFractureFlags AllFractures;
        public bool LegsParalyzed;
        public bool ArmsParalyzed;
        public bool BreathingParalyzed;
        public bool Blinded;
        public bool ThroatDamaged;
        public bool MouthJawDamaged;
        public bool LungDamaged;
        public bool BothLungsCollapsed;
        public bool WindKnockedOut;
        public bool LeftArmBroken;
        public bool RightArmBroken;
        public bool LeftLegOrKneeBroken;
        public bool RightLegOrKneeBroken;
        public bool AnyKneeShattered;
        public bool HeartStruck;
        public bool SpineDamaged;
        public float ExtraInternalBleedRate;
        public float MoveSpeedMult;
        public float AimSwayMult;
        public float ReloadSpeedMult;
        public bool CanSprint;
        public bool CanThrowGrenade;
        public string LastOrganRu;
    }

    /// <summary>
    /// Pure 3D anatomical ray-through-body organ & skeletal bone intersection + physiological consequence model.
    /// Calibrated to DummyWar's RagdollBody HitZone local coordinates (+Y up, +Z forward, +X right).
    /// Supports 20 distinct organs + 17 explicit bone/joint structures (knees, femurs, tibias, humerus/forearms,
    /// clavicles, ribs/sternum, mandible/jaw, pelvis, vertebrae) with realistic vocal & motor deficits.
    /// </summary>
    public struct AnatomicalDeathDecision
    {
        public bool SuppressVanillaBrainDeath;
        public bool SuppressVanillaTraumaDeath;
        public bool ClampLimbTrauma;
    }

    public static class XRaySelectionModel
    {
        public const float DefaultRangeM = 25f;
        public const float ReleaseRangeM = 27f;
        public const int DefaultMaxTargets = 8;

        public static float ComputeCandidateScore(float distanceM, float forwardDot, bool isDead, bool isInjured, float maxRangeM)
        {
            float d = SimMath.Sanitize(distanceM, 999f);
            float maxR = maxRangeM > 0f ? maxRangeM : DefaultRangeM;
            if (d < 0f || d > maxR) return -1f;
            float fwd = SimMath.Clamp(SimMath.Sanitize(forwardDot, 0f), -1f, 1f);
            float distScore = (1f - d / maxR) * 100f;
            float viewScore = SimMath.Max(0f, fwd) * 20f;
            float injuredBonus = isInjured ? 12f : 0f;
            float deadPenalty = isDead ? -2f : 0f;
            return distScore + viewScore + injuredBonus + deadPenalty;
        }
    }

    public sealed class AnatomyModel
    {
        public const int MaxStoredPaths = 4;
        private readonly AnatomyPath[] recentPaths = new AnatomyPath[MaxStoredPaths];
        private int recentHead;

        public AnatomyPath LastPath { get; private set; }
        public int PathCount { get; private set; }
        public int RecentPathCount { get; private set; }
        private float gripShock;
        private float strideShock;

        public AnatomyPath GetRecentPath(int indexFromNewest)
        {
            if (indexFromNewest < 0 || indexFromNewest >= RecentPathCount) return default;
            int slot = (recentHead - 1 - indexFromNewest + MaxStoredPaths * 4) % MaxStoredPaths;
            return recentPaths[slot];
        }

        public static AnatomicalDeathDecision EvaluateAnatomicalDeathRules(
            AnatomicalRegion region,
            AnatomicalOrgan hitOrgans,
            BoneFractureFlags hitBones,
            float energy)
        {
            float e = SimMath.Sanitize(energy);
            bool isLimb = region == AnatomicalRegion.Thigh
                || region == AnatomicalRegion.Shin
                || region == AnatomicalRegion.Foot
                || region == AnatomicalRegion.UpperArm
                || region == AnatomicalRegion.Forearm
                || region == AnatomicalRegion.Hand;

            bool hasBrainOrHighSpine = (hitOrgans & (AnatomicalOrgan.Brain | AnatomicalOrgan.CervicalSpine)) != 0
                || (hitBones & BoneFractureFlags.CervicalVertebrae) != 0;
            bool hasLethalInternal = (hitOrgans & (AnatomicalOrgan.Brain
                | AnatomicalOrgan.Heart
                | AnatomicalOrgan.Aorta
                | AnatomicalOrgan.VenaCava
                | AnatomicalOrgan.CervicalSpine
                | AnatomicalOrgan.LeftLung
                | AnatomicalOrgan.RightLung
                | AnatomicalOrgan.Liver)) != 0;

            return new AnatomicalDeathDecision
            {
                SuppressVanillaBrainDeath = region == AnatomicalRegion.Head && !hasBrainOrHighSpine,
                SuppressVanillaTraumaDeath = isLimb || (!hasLethalInternal && e < 4.8f),
                ClampLimbTrauma = isLimb
            };
        }

        public OrganHitOutcome ApplyPath(in AnatomyPath path, float energy)
        {
            energy = SimMath.Sanitize(energy);
            if (energy <= 0f || SimMath.Sanitize((path.End - path.Entry).SqrMagnitude) <= 0f) return default;
            LastPath = path;
            recentPaths[recentHead] = path;
            recentHead = (recentHead + 1) % MaxStoredPaths;
            if (RecentPathCount < MaxStoredPaths) RecentPathCount++;
            PathCount++;
            float shock = SimMath.Clamp01(energy * 0.48f);
            if (path.Region == AnatomicalRegion.Forearm || path.Region == AnatomicalRegion.Hand || path.Region == AnatomicalRegion.UpperArm)
                gripShock = SimMath.Clamp01(gripShock + shock * (path.Side == 1 ? 1f : 0.75f));
            if (path.Region == AnatomicalRegion.Shin || path.Region == AnatomicalRegion.Thigh || path.Region == AnatomicalRegion.Foot)
                strideShock = SimMath.Clamp01(strideShock + shock);
            return ApplyOrganDamage(path.Organs, energy, path.Fractures);
        }

        public AnatomicalOrgan Injuries { get; private set; }
        public BoneFractureFlags Fractures { get; private set; }
        public bool LegsParalyzed { get; private set; }
        public bool ArmsParalyzed { get; private set; }
        public bool BreathingParalyzed { get; private set; }
        public bool Blinded { get; private set; }
        public bool ThroatDamaged { get; private set; }
        public bool MouthJawDamaged { get; private set; }
        public bool LungDamaged { get; private set; }
        public float WindKnockedOutSec { get; private set; }
        public float ExtraInternalBleedRate { get; private set; }
        public string LastOrganRu { get; private set; } = "";

        public bool LeftArmBroken => ArmsParalyzed
            || (Fractures & (BoneFractureFlags.LeftShoulderClavicle | BoneFractureFlags.LeftHumerusForearm | BoneFractureFlags.LeftElbowJoint)) != 0;

        public bool RightArmBroken => ArmsParalyzed
            || (Fractures & (BoneFractureFlags.RightShoulderClavicle | BoneFractureFlags.RightHumerusForearm | BoneFractureFlags.RightElbowJoint)) != 0;

        public bool LeftLegOrKneeBroken => LegsParalyzed
            || (Fractures & (BoneFractureFlags.LeftKneeJoint | BoneFractureFlags.LeftFemurShaft | BoneFractureFlags.LeftTibiaShin | BoneFractureFlags.LeftAnkleJoint | BoneFractureFlags.PelvicGirdle)) != 0;

        public bool RightLegOrKneeBroken => LegsParalyzed
            || (Fractures & (BoneFractureFlags.RightKneeJoint | BoneFractureFlags.RightFemurShaft | BoneFractureFlags.RightTibiaShin | BoneFractureFlags.RightAnkleJoint | BoneFractureFlags.PelvicGirdle)) != 0;

        public bool AnyKneeShattered => (Fractures & (BoneFractureFlags.LeftKneeJoint | BoneFractureFlags.RightKneeJoint)) != 0;

        public void Reset()
        {
            LastPath = default;
            recentHead = 0;
            RecentPathCount = 0;
            for (int i = 0; i < MaxStoredPaths; i++) recentPaths[i] = default;
            PathCount = 0;
            gripShock = strideShock = 0f;
            Injuries = AnatomicalOrgan.None;
            Fractures = BoneFractureFlags.None;
            LegsParalyzed = false;
            ArmsParalyzed = false;
            BreathingParalyzed = false;
            Blinded = false;
            ThroatDamaged = false;
            MouthJawDamaged = false;
            LungDamaged = false;
            WindKnockedOutSec = 0f;
            ExtraInternalBleedRate = 0f;
            LastOrganRu = "";
        }

        public void Step(float dt)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f) return;
            gripShock = SimMath.Max(0f, gripShock - dt * 0.12f);
            strideShock = SimMath.Max(0f, strideShock - dt * 0.16f);
            if (float.IsNaN(WindKnockedOutSec) || float.IsInfinity(WindKnockedOutSec) || WindKnockedOutSec < 0f) WindKnockedOutSec = 0f;
            if (float.IsNaN(ExtraInternalBleedRate) || float.IsInfinity(ExtraInternalBleedRate) || ExtraInternalBleedRate < 0f) ExtraInternalBleedRate = 0f;
            if (WindKnockedOutSec > 0f)
            {
                WindKnockedOutSec = SimMath.Max(0f, WindKnockedOutSec - dt);
            }
        }

        /// <summary>
        /// Traces explicit skeletal bones & joints (knees, femurs, tibias, humerus, radius/ulna, jaw/mouth, ribs, clavicles, pelvis).
        /// sideIndex: 0 = left limb, 1 = right limb.
        /// </summary>
        public static BoneFractureFlags TraceBones(AnatomicalRegion region, SimVec3 localA, SimVec3 localB, int sideIndex = 0, float impactEnergy = 1.0f)
        {
            impactEnergy = SimMath.Sanitize(impactEnergy);
            BoneFractureFlags bones = BoneFractureFlags.None;
            if (float.IsNaN(impactEnergy) || float.IsInfinity(impactEnergy) || impactEnergy < 0.35f) return bones;

            switch (region)
            {
                case AnatomicalRegion.Head:
                    // Lower jaw / mandible / mouth cavity
                    if (Ellipsoid(localA, localB, new SimVec3(0f, -0.052f, 0.068f), new SimVec3(0.062f, 0.038f, 0.054f)))
                        bones |= BoneFractureFlags.JawMandible;
                    if (impactEnergy >= 0.85f && Ellipsoid(localA, localB, new SimVec3(0f, 0.052f, -0.010f), new SimVec3(0.088f, 0.078f, 0.098f)))
                        bones |= BoneFractureFlags.SkullCranium;
                    if (Capsule(localA, localB, new SimVec3(0f, -0.110f, -0.036f), new SimVec3(0f, -0.050f, -0.034f), 0.025f))
                        bones |= BoneFractureFlags.CervicalVertebrae;
                    break;

                case AnatomicalRegion.Chest:
                    // Sternum & anterior/lateral rib cage
                    if (impactEnergy >= 0.70f && (
                        Capsule(localA, localB, new SimVec3(0f, -0.09f, 0.092f), new SimVec3(0f, 0.13f, 0.088f), 0.042f) ||
                        Ellipsoid(localA, localB, new SimVec3(-0.115f, 0.02f, 0.02f), new SimVec3(0.055f, 0.11f, 0.085f)) ||
                        Ellipsoid(localA, localB, new SimVec3(0.115f, 0.02f, 0.02f), new SimVec3(0.055f, 0.11f, 0.085f))))
                    {
                        bones |= BoneFractureFlags.RibCageSternum;
                    }
                    // Left & Right Clavicles / Shoulder Girdle
                    if (impactEnergy >= 0.65f && Capsule(localA, localB, new SimVec3(-0.03f, 0.145f, 0.05f), new SimVec3(-0.185f, 0.155f, 0.01f), 0.032f))
                        bones |= BoneFractureFlags.LeftShoulderClavicle;
                    if (impactEnergy >= 0.65f && Capsule(localA, localB, new SimVec3(0.03f, 0.145f, 0.05f), new SimVec3(0.185f, 0.155f, 0.01f), 0.032f))
                        bones |= BoneFractureFlags.RightShoulderClavicle;
                    if (Capsule(localA, localB, new SimVec3(0f, -0.190f, -0.100f), new SimVec3(0f, 0.160f, -0.095f), 0.028f))
                        bones |= BoneFractureFlags.ThoracicVertebrae;
                    if (impactEnergy >= 0.65f && (
                        Ellipsoid(localA, localB, new SimVec3(-0.105f, 0.065f, -0.095f), new SimVec3(0.055f, 0.085f, 0.024f)) ||
                        Ellipsoid(localA, localB, new SimVec3(0.105f, 0.065f, -0.095f), new SimVec3(0.055f, 0.085f, 0.024f))))
                        bones |= BoneFractureFlags.Scapula;
                    break;

                case AnatomicalRegion.Pelvis:
                    if (impactEnergy >= 0.75f && Ellipsoid(localA, localB, new SimVec3(0f, -0.075f, 0f), new SimVec3(0.158f, 0.062f, 0.098f)))
                        bones |= BoneFractureFlags.PelvicGirdle;
                    if (Capsule(localA, localB, new SimVec3(0f, -0.110f, -0.095f), new SimVec3(0f, 0.145f, -0.092f), 0.028f))
                        bones |= BoneFractureFlags.LumbarVertebrae;
                    break;

                case AnatomicalRegion.Thigh:
                    // Distal femur / Patella / Knee joint (bottom of thigh: y in [-0.28, -0.12])
                    if (Ellipsoid(localA, localB, new SimVec3(0f, -0.195f, 0.012f), new SimVec3(0.056f, 0.078f, 0.058f)))
                    {
                        bones |= (sideIndex == 0) ? BoneFractureFlags.LeftKneeJoint : BoneFractureFlags.RightKneeJoint;
                    }
                    // Femur shaft
                    else if (impactEnergy >= 0.65f && Capsule(localA, localB, new SimVec3(0f, 0.22f, 0f), new SimVec3(0f, -0.14f, 0f), 0.032f))
                    {
                        bones |= (sideIndex == 0) ? BoneFractureFlags.LeftFemurShaft : BoneFractureFlags.RightFemurShaft;
                    }
                    break;

                case AnatomicalRegion.Shin:
                    // Proximal tibia / Patella / Knee joint (top of shin: y in [+0.11, +0.27])
                    if (Ellipsoid(localA, localB, new SimVec3(0f, 0.185f, 0.012f), new SimVec3(0.054f, 0.078f, 0.056f)))
                    {
                        bones |= (sideIndex == 0) ? BoneFractureFlags.LeftKneeJoint : BoneFractureFlags.RightKneeJoint;
                    }
                    // Ankle joint (bottom of shin: y in [-0.26, -0.16])
                    if (Ellipsoid(localA, localB, new SimVec3(0f, -0.205f, 0.004f), new SimVec3(0.044f, 0.046f, 0.048f)))
                    {
                        bones |= (sideIndex == 0) ? BoneFractureFlags.LeftAnkleJoint : BoneFractureFlags.RightAnkleJoint;
                    }
                    // Tibia / Fibula shaft
                    else if (impactEnergy >= 0.55f && Capsule(localA, localB, new SimVec3(0f, 0.12f, 0.005f), new SimVec3(0f, -0.20f, 0f), 0.028f))
                    {
                        bones |= (sideIndex == 0) ? BoneFractureFlags.LeftTibiaShin : BoneFractureFlags.RightTibiaShin;
                    }
                    break;

                case AnatomicalRegion.UpperArm:
                    if (Ellipsoid(localA, localB, new SimVec3(0f, -0.165f, 0f), new SimVec3(0.044f, 0.046f, 0.044f)))
                        bones |= (sideIndex == 0) ? BoneFractureFlags.LeftElbowJoint : BoneFractureFlags.RightElbowJoint;
                    else if (impactEnergy >= 0.50f && Capsule(localA, localB, new SimVec3(0f, 0.18f, 0f), new SimVec3(0f, -0.16f, 0f), 0.028f))
                        bones |= (sideIndex == 0) ? BoneFractureFlags.LeftHumerusForearm : BoneFractureFlags.RightHumerusForearm;
                    break;

                case AnatomicalRegion.Forearm:
                    if (Ellipsoid(localA, localB, new SimVec3(0f, 0.150f, 0f), new SimVec3(0.042f, 0.046f, 0.042f)))
                        bones |= (sideIndex == 0) ? BoneFractureFlags.LeftElbowJoint : BoneFractureFlags.RightElbowJoint;
                    else if (impactEnergy >= 0.45f && Capsule(localA, localB, new SimVec3(0f, 0.14f, 0f), new SimVec3(0f, -0.17f, 0f), 0.026f))
                        bones |= (sideIndex == 0) ? BoneFractureFlags.LeftHumerusForearm : BoneFractureFlags.RightHumerusForearm;
                    break;

                case AnatomicalRegion.Hand:
                    if (impactEnergy >= 0.45f && Capsule(localA, localB, new SimVec3(0f, 0.16f, 0f), new SimVec3(0f, -0.17f, 0f), 0.026f))
                        bones |= (sideIndex == 0) ? BoneFractureFlags.LeftHumerusForearm : BoneFractureFlags.RightHumerusForearm;
                    break;
            }

            return bones;
        }

        /// <summary>
        /// Traces a bullet ray segment (in HitZone local coordinates) through all anatomical organs inside that body part.
        /// sideIndex: 0 = left limb, 1 = right limb.
        /// </summary>
        public static AnatomicalOrgan TraceOrgans(AnatomicalRegion region, SimVec3 localA, SimVec3 localB, int sideIndex = 0, float extraRadius = 0f)
        {
            AnatomicalOrgan hit = AnatomicalOrgan.None;
            float cav = SimMath.Clamp(SimMath.Sanitize(extraRadius), 0f, 0.06f);
            SimVec3 cavV = new SimVec3(cav, cav, cav);

            switch (region)
            {
                case AnatomicalRegion.Head:
                    // Refined cranial vault + brainstem so cheek, nose, jaw & outer ear misses never falsely strike Brain.
                    if (Ellipsoid(localA, localB, new SimVec3(0f, 0.056f, -0.014f), new SimVec3(0.076f, 0.066f, 0.086f) + cavV))
                        hit |= AnatomicalOrgan.Brain;
                    if (Capsule(localA, localB, new SimVec3(0f, -0.052f, -0.036f), new SimVec3(0f, 0.008f, -0.028f), 0.024f + cav))
                        hit |= AnatomicalOrgan.Brain;
                    if (Ellipsoid(localA, localB, new SimVec3(0f, 0.018f, 0.082f), new SimVec3(0.068f, 0.028f, 0.035f)))
                        hit |= AnatomicalOrgan.Eyes;
                    // Lower jaw / mouth / oral cavity
                    if (Ellipsoid(localA, localB, new SimVec3(0f, -0.052f, 0.068f), new SimVec3(0.062f, 0.038f, 0.054f)))
                        hit |= AnatomicalOrgan.Jaw;
                    if (Capsule(localA, localB, new SimVec3(0f, -0.105f, 0.030f), new SimVec3(0f, -0.055f, 0.038f), 0.028f))
                        hit |= AnatomicalOrgan.Trachea;
                    if (Capsule(localA, localB, new SimVec3(0f, -0.110f, -0.036f), new SimVec3(0f, -0.050f, -0.034f), 0.024f + cav * 0.5f))
                        hit |= AnatomicalOrgan.CervicalSpine;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        if (Capsule(localA, localB, new SimVec3(s * 0.036f, -0.110f, 0.016f), new SimVec3(s * 0.036f, -0.048f, 0.018f), 0.018f + cav * 0.4f))
                            hit |= AnatomicalOrgan.CarotidArtery;
                    }
                    break;

                case AnatomicalRegion.Chest:
                    if (Capsule(localA, localB, new SimVec3(0f, 0.160f, -0.045f), new SimVec3(0f, 0.310f, -0.030f), 0.024f + cav * 0.5f))
                        hit |= AnatomicalOrgan.CervicalSpine;
                    if (Capsule(localA, localB, new SimVec3(0f, -0.190f, -0.100f), new SimVec3(0f, 0.160f, -0.095f), 0.028f + cav * 0.5f))
                        hit |= AnatomicalOrgan.ThoracicSpine;
                    if (Capsule(localA, localB, new SimVec3(0f, 0.125f, 0.028f), new SimVec3(0f, 0.300f, 0.024f), 0.024f))
                        hit |= AnatomicalOrgan.Trachea;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        if (Capsule(localA, localB, new SimVec3(s * 0.036f, 0.165f, 0.020f), new SimVec3(s * 0.036f, 0.300f, 0.015f), 0.018f + cav * 0.4f))
                            hit |= AnatomicalOrgan.CarotidArtery;
                    }
                    if (Ellipsoid(localA, localB, new SimVec3(-0.035f, -0.005f, 0.045f), new SimVec3(0.058f, 0.066f, 0.056f) + cavV))
                        hit |= AnatomicalOrgan.Heart;
                    if (Capsule(localA, localB, new SimVec3(-0.012f, -0.180f, -0.055f), new SimVec3(-0.012f, 0.065f, -0.050f), 0.018f + cav * 0.6f))
                        hit |= AnatomicalOrgan.Aorta;
                    if (Capsule(localA, localB, new SimVec3(0.024f, -0.175f, -0.042f), new SimVec3(0.024f, 0.085f, -0.036f), 0.018f + cav * 0.6f))
                        hit |= AnatomicalOrgan.VenaCava;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        if (Capsule(localA, localB, new SimVec3(s * 0.025f, 0.130f, 0.022f), new SimVec3(s * 0.175f, 0.140f, 0.005f), 0.018f))
                            hit |= AnatomicalOrgan.SubclavianArtery;
                    }
                    if (Ellipsoid(localA, localB, new SimVec3(-0.100f, 0.035f, -0.010f), new SimVec3(0.072f, 0.125f, 0.090f) + cavV))
                        hit |= AnatomicalOrgan.LeftLung;
                    if (Ellipsoid(localA, localB, new SimVec3(0.100f, 0.035f, -0.010f), new SimVec3(0.075f, 0.130f, 0.090f) + cavV))
                        hit |= AnatomicalOrgan.RightLung;
                    if (Ellipsoid(localA, localB, new SimVec3(0f, -0.105f, 0.005f), new SimVec3(0.155f, 0.025f, 0.090f)))
                        hit |= AnatomicalOrgan.Diaphragm;
                    if (Ellipsoid(localA, localB, new SimVec3(0.075f, -0.155f, 0.022f), new SimVec3(0.092f, 0.052f, 0.080f) + cavV))
                        hit |= AnatomicalOrgan.Liver;
                    if (Ellipsoid(localA, localB, new SimVec3(-0.105f, -0.150f, -0.010f), new SimVec3(0.050f, 0.045f, 0.055f) + cavV))
                        hit |= AnatomicalOrgan.Spleen;
                    if (Ellipsoid(localA, localB, new SimVec3(-0.035f, -0.165f, 0.035f), new SimVec3(0.065f, 0.048f, 0.060f) + cavV))
                        hit |= AnatomicalOrgan.StomachGut;
                    break;

                case AnatomicalRegion.Pelvis:
                    if (Capsule(localA, localB, new SimVec3(0f, -0.110f, -0.095f), new SimVec3(0f, 0.145f, -0.092f), 0.028f + cav * 0.5f))
                        hit |= AnatomicalOrgan.LumbarSpine;
                    if (Capsule(localA, localB, new SimVec3(0f, -0.055f, -0.055f), new SimVec3(0f, 0.135f, -0.060f), 0.018f + cav * 0.6f))
                        hit |= AnatomicalOrgan.Aorta;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        if (Ellipsoid(localA, localB, new SimVec3(s * 0.078f, 0.085f, -0.058f), new SimVec3(0.036f, 0.055f, 0.034f) + cavV))
                            hit |= AnatomicalOrgan.Kidneys;
                    }
                    if (Ellipsoid(localA, localB, new SimVec3(0f, 0.020f, 0.040f), new SimVec3(0.135f, 0.095f, 0.082f) + cavV))
                        hit |= AnatomicalOrgan.StomachGut;
                    if (Ellipsoid(localA, localB, new SimVec3(0f, -0.085f, 0f), new SimVec3(0.155f, 0.055f, 0.095f)))
                        hit |= AnatomicalOrgan.PelvisBone;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        if (Capsule(localA, localB, new SimVec3(s * 0.030f, 0.045f, -0.020f), new SimVec3(s * 0.085f, -0.085f, 0.028f), 0.018f + cav * 0.4f))
                            hit |= AnatomicalOrgan.IliacArtery;
                        if (Capsule(localA, localB, new SimVec3(s * 0.062f, 0.005f, 0.040f), new SimVec3(s * 0.100f, -0.120f, 0.065f), 0.018f + cav * 0.4f))
                            hit |= AnatomicalOrgan.FemoralArtery;
                    }
                    break;

                case AnatomicalRegion.Thigh:
                    {
                        float inner = (sideIndex == 0) ? 1f : -1f;
                        if (Capsule(localA, localB, new SimVec3(inner * 0.028f, 0.20f, 0.028f), new SimVec3(inner * 0.016f, -0.13f, 0f), 0.030f))
                            hit |= AnatomicalOrgan.FemoralArtery;
                        if (Capsule(localA, localB, new SimVec3(0f, 0.21f, 0f), new SimVec3(0f, -0.24f, 0.01f), 0.032f))
                            hit |= AnatomicalOrgan.FemurOrKnee;
                    }
                    break;

                case AnatomicalRegion.Shin:
                    if (Capsule(localA, localB, new SimVec3(0f, 0.24f, 0.01f), new SimVec3(0f, -0.22f, 0f), 0.028f))
                        hit |= AnatomicalOrgan.FemurOrKnee;
                    if (Capsule(localA, localB, new SimVec3(0f, 0.25f, -0.028f), new SimVec3(0f, 0.08f, -0.032f), 0.020f))
                        hit |= AnatomicalOrgan.PoplitealArtery;
                    break;

                case AnatomicalRegion.UpperArm:
                    {
                        float inner = (sideIndex == 0) ? 1f : -1f;
                        if (Capsule(localA, localB, new SimVec3(inner * 0.028f, 0.15f, 0.012f), new SimVec3(inner * 0.026f, -0.16f, 0.010f), 0.018f))
                            hit |= AnatomicalOrgan.BrachialArtery;
                        if (Capsule(localA, localB, new SimVec3(0f, 0.16f, 0f), new SimVec3(0f, -0.16f, 0f), 0.024f))
                            hit |= AnatomicalOrgan.ArmShoulderBone;
                    }
                    break;

                case AnatomicalRegion.Forearm:
                case AnatomicalRegion.Hand:
                    if (Capsule(localA, localB, new SimVec3(0f, 0.12f, 0.024f), new SimVec3(0f, -0.18f, 0.026f), 0.017f))
                        hit |= AnatomicalOrgan.RadialArtery;
                    if (Capsule(localA, localB, new SimVec3(0f, 0.15f, 0f), new SimVec3(0f, -0.16f, 0f), 0.022f))
                        hit |= AnatomicalOrgan.ArmShoulderBone;
                    break;
            }

            return hit;
        }

        /// <summary>
        /// Applies anatomical organ + skeletal bone damage and returns immediate clinical/behavioral consequences.
        /// </summary>
        public OrganHitOutcome ApplyOrganDamage(AnatomicalOrgan hit, float impactEnergy, BoneFractureFlags bones = BoneFractureFlags.None)
        {
            impactEnergy = SimMath.Sanitize(impactEnergy);
            var res = new OrganHitOutcome
            {
                HitOrgans = hit,
                HitBones = bones,
                MoveSpeedCap = 1.0f,
                PrimaryOrganRu = ""
            };
            if (hit == AnatomicalOrgan.None && bones == BoneFractureFlags.None) return res;

            BoneFractureFlags newlyBroken = bones & ~Fractures;
            Injuries |= hit;
            Fractures |= bones;
            float safeEnergy = (float.IsNaN(impactEnergy) || float.IsInfinity(impactEnergy) || impactEnergy < 0f) ? 1.0f : impactEnergy;
            float eScale = SimMath.Clamp(0.65f + safeEnergy * 0.22f, 0.6f, 2.2f);

            if ((hit & AnatomicalOrgan.Brain) != 0)
            {
                res.InstantFatal = true;
                res.ImmediateCollapse = true;
                res.DropWeapon = true;
                res.CannotShoutClearWords = true;
                res.ShockBurst = 1.0f;
                res.PrimaryOrganRu = "Головной мозг";
            }

            if ((hit & AnatomicalOrgan.CervicalSpine) != 0 || (bones & BoneFractureFlags.CervicalVertebrae) != 0)
            {
                LegsParalyzed = true;
                ArmsParalyzed = true;
                BreathingParalyzed = true;
                ThroatDamaged = true;
                res.ImmediateCollapse = true;
                res.ParalyzeLegs = true;
                res.ParalyzeArms = true;
                res.ParalyzeBreathing = true;
                res.DropWeapon = true;
                res.CannotShoutClearWords = true;
                res.ExtraHypoxiaRate += 0.055f;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.90f);
                res.MoveSpeedCap = 0f;
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Шейный спинной мозг (Тетраплегия)";
            }

            if ((hit & (AnatomicalOrgan.ThoracicSpine | AnatomicalOrgan.LumbarSpine)) != 0
                || (bones & (BoneFractureFlags.ThoracicVertebrae | BoneFractureFlags.LumbarVertebrae)) != 0)
            {
                LegsParalyzed = true;
                res.ImmediateCollapse = true;
                res.ParalyzeLegs = true;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.72f);
                res.ExtraInternalBleedMlPerSec += 9f * eScale;
                res.MoveSpeedCap = 0f;
                if (res.PrimaryOrganRu.Length == 0)
                    res.PrimaryOrganRu = ((hit & AnatomicalOrgan.ThoracicSpine) != 0 || (bones & BoneFractureFlags.ThoracicVertebrae) != 0)
                        ? "Грудной спинной мозг (Паралич ног)"
                        : "Поясничный спинной мозг (Паралич ног)";
            }

            if ((hit & AnatomicalOrgan.CarotidArtery) != 0)
            {
                ThroatDamaged = true;
                res.DropWeapon = true;
                res.CannotShoutClearWords = true;
                res.ExtraInternalBleedMlPerSec += 68f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.85f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.15f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Сонная артерия (Шея)";
            }

            if ((hit & AnatomicalOrgan.Trachea) != 0)
            {
                ThroatDamaged = true;
                res.DropWeapon = true;
                res.CannotShoutClearWords = true;
                res.ExtraHypoxiaRate += 0.032f;
                res.ExtraInternalBleedMlPerSec += 18f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.78f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.22f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Трахея / Гортань (Удушье)";
            }

            if ((hit & AnatomicalOrgan.Heart) != 0)
            {
                res.ImmediateCollapse = true;
                res.IsCriticalCardiovascular = true;
                if (safeEnergy >= 4.8f) res.InstantFatal = true;
                res.HeartFailDelaySec = safeEnergy >= 2.8f ? 1.5f : 2.8f;
                res.ExtraInternalBleedMlPerSec += 85f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.92f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.25f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Сердце";
            }

            if ((hit & AnatomicalOrgan.Aorta) != 0)
            {
                res.ImmediateCollapse = true;
                res.IsCriticalCardiovascular = true;
                if (safeEnergy >= 5.2f) res.InstantFatal = true;
                float delay = safeEnergy >= 2.8f ? 2.0f : 3.5f;
                res.HeartFailDelaySec = res.HeartFailDelaySec > 0f ? SimMath.Min(res.HeartFailDelaySec, delay) : delay;
                res.ExtraInternalBleedMlPerSec += 72f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.85f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.30f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Аорта";
            }

            if ((hit & AnatomicalOrgan.VenaCava) != 0)
            {
                res.ImmediateCollapse = true;
                res.IsCriticalCardiovascular = true;
                if (res.HeartFailDelaySec <= 0f) res.HeartFailDelaySec = 4.5f;
                res.ExtraInternalBleedMlPerSec += 56f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.80f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.34f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Полая вена";
            }

            if ((hit & AnatomicalOrgan.SubclavianArtery) != 0)
            {
                res.DropWeapon = true;
                res.ExtraInternalBleedMlPerSec += 54f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.78f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.32f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Подключичная артерия";
            }

            if ((hit & AnatomicalOrgan.IliacArtery) != 0)
            {
                res.ImmediateCollapse = true;
                res.ExtraInternalBleedMlPerSec += 58f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.82f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.16f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Подвздошная артерия (Таз)";
            }

            if ((hit & AnatomicalOrgan.Eyes) != 0)
            {
                Blinded = true;
                res.Blinded = true;
                res.DropWeapon = true;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.82f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.35f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Глаза (Ослепление)";
            }

            // MOUTH / MANDIBLE / JAW WOUND: Cannot speak words at all -> muffled groans only!
            if ((hit & AnatomicalOrgan.Jaw) != 0 || (bones & BoneFractureFlags.JawMandible) != 0)
            {
                MouthJawDamaged = true;
                Fractures |= BoneFractureFlags.JawMandible;
                res.JawMouthHitNow = true;
                res.BoneShatteredNow = true;
                res.CannotShoutClearWords = true;
                res.ExtraInternalBleedMlPerSec += 15f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.68f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.55f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Раздроблена челюсть / Рот (Речь невозможна)";
            }

            // LUNG / PNEUMOTHORAX: Cannot shout loudly, coughing blood, reduced stamina & speed!
            if ((hit & (AnatomicalOrgan.LeftLung | AnatomicalOrgan.RightLung)) != 0)
            {
                LungDamaged = true;
                res.LungHitNow = true;
                res.CannotShoutLoudly = true;
                bool both = (Injuries & AnatomicalOrgan.LeftLung) != 0 && (Injuries & AnatomicalOrgan.RightLung) != 0;
                res.ExtraInternalBleedMlPerSec += (both ? 26f : 12f) * eScale;
                res.ExtraHypoxiaRate += both ? 0.040f : 0.014f;
                res.ShockBurst = SimMath.Max(res.ShockBurst, both ? 0.80f : 0.54f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, both ? 0.25f : 0.50f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = both ? "Оба лёгких (Пневмоторакс)" : "Пробито лёгкое (Пневмоторакс)";
            }

            if ((hit & AnatomicalOrgan.Diaphragm) != 0 || (bones & BoneFractureFlags.RibCageSternum) != 0)
            {
                WindKnockedOutSec = SimMath.Max(WindKnockedOutSec, 4.8f);
                res.CannotShoutLoudly = true;
                if ((bones & BoneFractureFlags.RibCageSternum) != 0)
                {
                    res.RibsHitNow = true;
                    res.BoneShatteredNow = true;
                }
                res.ExtraHypoxiaRate += (hit & AnatomicalOrgan.Diaphragm) != 0 ? 0.020f : 0.006f;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.58f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.45f);
                if (res.PrimaryOrganRu.Length == 0)
                    res.PrimaryOrganRu = (hit & AnatomicalOrgan.Diaphragm) != 0 ? "Диафрагма (Сбито дыхание)" : "Перелом рёбер / Грудины";
            }

            if ((hit & AnatomicalOrgan.Liver) != 0)
            {
                res.ExtraInternalBleedMlPerSec += 28f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.64f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.45f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Печень";
            }

            if ((hit & AnatomicalOrgan.Spleen) != 0)
            {
                res.ExtraInternalBleedMlPerSec += 24f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.60f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.48f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Селезёнка";
            }

            if ((hit & AnatomicalOrgan.Kidneys) != 0)
            {
                res.ExtraInternalBleedMlPerSec += 18f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.68f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.42f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Почки";
            }

            if ((hit & AnatomicalOrgan.StomachGut) != 0)
            {
                res.ExtraInternalBleedMlPerSec += 11f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.58f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.48f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Желудок / Кишечник";
            }

            if ((hit & AnatomicalOrgan.PelvisBone) != 0 || (bones & BoneFractureFlags.PelvicGirdle) != 0)
            {
                Fractures |= BoneFractureFlags.PelvicGirdle;
                res.BoneShatteredNow = true;
                res.ImmediateCollapse = true;
                res.ExtraInternalBleedMlPerSec += 22f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.76f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.12f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Раздроблен таз";
            }

            if ((hit & AnatomicalOrgan.FemoralArtery) != 0)
            {
                res.ImmediateCollapse = true;
                res.ExtraInternalBleedMlPerSec += 48f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.78f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.14f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Бедренная артерия";
            }

            if ((hit & AnatomicalOrgan.PoplitealArtery) != 0)
            {
                res.ImmediateCollapse = true;
                res.ExtraInternalBleedMlPerSec += 38f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.70f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.18f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = "Подколенная артерия";
            }

            // KNEE JOINT SHATTER: Immediate collapse, bone-agony scream, clutch knee, then bandage, permanent severe limp!
            if ((bones & (BoneFractureFlags.LeftKneeJoint | BoneFractureFlags.RightKneeJoint)) != 0)
            {
                res.KneeShatteredNow = true;
                res.BoneShatteredNow = true;
                res.ImmediateCollapse = true;
                res.TriggerLimbBoneKink = true;
                res.ExtraInternalBleedMlPerSec += 8f * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, 0.74f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, 0.24f);
                if (res.PrimaryOrganRu.Length == 0)
                    res.PrimaryOrganRu = (bones & BoneFractureFlags.LeftKneeJoint) != 0
                        ? "Пробито левое колено!"
                        : "Пробито правое колено!";
            }
            else if ((hit & AnatomicalOrgan.FemurOrKnee) != 0
                || (bones & (BoneFractureFlags.LeftFemurShaft | BoneFractureFlags.RightFemurShaft | BoneFractureFlags.LeftTibiaShin | BoneFractureFlags.RightTibiaShin | BoneFractureFlags.LeftAnkleJoint | BoneFractureFlags.RightAnkleJoint)) != 0)
            {
                bool isFemur = (bones & (BoneFractureFlags.LeftFemurShaft | BoneFractureFlags.RightFemurShaft)) != 0;
                bool isAnkle = (bones & (BoneFractureFlags.LeftAnkleJoint | BoneFractureFlags.RightAnkleJoint)) != 0;
                bool isTibia = (bones & (BoneFractureFlags.LeftTibiaShin | BoneFractureFlags.RightTibiaShin)) != 0;
                res.BoneShatteredNow = true;
                res.ImmediateCollapse = isFemur || isAnkle || safeEnergy >= 1.15f;
                res.TriggerLimbBoneKink = true;
                res.ExtraInternalBleedMlPerSec += (isFemur ? 12f : 6f) * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, isFemur ? 0.70f : 0.56f);
                res.MoveSpeedCap = SimMath.Min(res.MoveSpeedCap, isFemur ? 0.22f : (isAnkle ? 0.26f : 0.32f));
                if (res.PrimaryOrganRu.Length == 0)
                    res.PrimaryOrganRu = isFemur ? "Перелом бедренной кости" : (isAnkle ? "Разбит голеностоп" : (isTibia ? "Перелом голени" : "Перелом кости ноги"));
            }

            if ((hit & (AnatomicalOrgan.BrachialArtery | AnatomicalOrgan.RadialArtery)) != 0)
            {
                bool radial = (hit & AnatomicalOrgan.RadialArtery) != 0;
                res.DropWeapon = true;
                res.ExtraInternalBleedMlPerSec += (radial ? 22f : 28f) * eScale;
                res.ShockBurst = SimMath.Max(res.ShockBurst, radial ? 0.54f : 0.62f);
                if (res.PrimaryOrganRu.Length == 0) res.PrimaryOrganRu = radial ? "Лучевая артерия (Предплечье)" : "Плечевая артерия";
            }

            if ((hit & AnatomicalOrgan.ArmShoulderBone) != 0
                || (bones & (BoneFractureFlags.LeftHumerusForearm | BoneFractureFlags.RightHumerusForearm | BoneFractureFlags.LeftShoulderClavicle | BoneFractureFlags.RightShoulderClavicle | BoneFractureFlags.LeftElbowJoint | BoneFractureFlags.RightElbowJoint | BoneFractureFlags.Scapula)) != 0)
            {
                bool rightArmHit = (bones & (BoneFractureFlags.RightHumerusForearm | BoneFractureFlags.RightShoulderClavicle | BoneFractureFlags.RightElbowJoint)) != 0;
                bool leftArmHit = (bones & (BoneFractureFlags.LeftHumerusForearm | BoneFractureFlags.LeftShoulderClavicle | BoneFractureFlags.LeftElbowJoint)) != 0;
                bool elbow = (bones & (BoneFractureFlags.LeftElbowJoint | BoneFractureFlags.RightElbowJoint)) != 0;
                bool scapula = (bones & BoneFractureFlags.Scapula) != 0 && !rightArmHit && !leftArmHit;
                res.BoneShatteredNow = true;
                // Right arm broken always drops held weapon; left arm broken drops heavy 2H rifles (handled in runtime if !Pistol)
                res.DropWeapon = !scapula && (rightArmHit || (hit & AnatomicalOrgan.ArmShoulderBone) != 0);
                res.TriggerLimbBoneKink = !scapula;
                res.ShockBurst = SimMath.Max(res.ShockBurst, elbow ? 0.64f : 0.54f);
                if (res.PrimaryOrganRu.Length == 0)
                    res.PrimaryOrganRu = scapula ? "Перелом лопатки" : (elbow ? "Разбит локтевой сустав" : (rightArmHit ? "Перелом правой руки" : (leftArmHit ? "Перелом левой руки" : "Перелом кости руки")));
            }

            if (newlyBroken != BoneFractureFlags.None)
            {
                res.BoneShatteredNow = true;
            }

            ExtraInternalBleedRate = SimMath.Min(160f, ExtraInternalBleedRate + res.ExtraInternalBleedMlPerSec);
            if (!string.IsNullOrEmpty(res.PrimaryOrganRu))
                LastOrganRu = res.PrimaryOrganRu;

            return res;
        }

        /// <summary>
        /// Allows external physics fractures (e.g. vanilla ArenaTarget.BreakBone) to sync directly into AnatomyModel!
        /// </summary>
        public void RecordExternalLimbFracture(AnatomicalRegion region, int sideIndex, bool nearKnee = false)
        {
            switch (region)
            {
                case AnatomicalRegion.Thigh:
                    Fractures |= nearKnee
                        ? (sideIndex == 0 ? BoneFractureFlags.LeftKneeJoint : BoneFractureFlags.RightKneeJoint)
                        : (sideIndex == 0 ? BoneFractureFlags.LeftFemurShaft : BoneFractureFlags.RightFemurShaft);
                    break;
                case AnatomicalRegion.Shin:
                case AnatomicalRegion.Foot:
                    Fractures |= nearKnee
                        ? (sideIndex == 0 ? BoneFractureFlags.LeftKneeJoint : BoneFractureFlags.RightKneeJoint)
                        : (sideIndex == 0 ? BoneFractureFlags.LeftTibiaShin : BoneFractureFlags.RightTibiaShin);
                    break;
                case AnatomicalRegion.UpperArm:
                case AnatomicalRegion.Forearm:
                case AnatomicalRegion.Hand:
                    Fractures |= sideIndex == 0 ? BoneFractureFlags.LeftHumerusForearm : BoneFractureFlags.RightHumerusForearm;
                    break;
                case AnatomicalRegion.Pelvis:
                    Fractures |= BoneFractureFlags.PelvicGirdle;
                    break;
                case AnatomicalRegion.Head:
                    Fractures |= BoneFractureFlags.JawMandible;
                    MouthJawDamaged = true;
                    break;
            }
        }

        public AnatomySnapshot GetSnapshot()
        {
            bool bothLungs = (Injuries & AnatomicalOrgan.LeftLung) != 0 && (Injuries & AnatomicalOrgan.RightLung) != 0;
            bool spine = (Injuries & (AnatomicalOrgan.CervicalSpine | AnatomicalOrgan.ThoracicSpine | AnatomicalOrgan.LumbarSpine)) != 0
                || (Fractures & (BoneFractureFlags.CervicalVertebrae | BoneFractureFlags.ThoracicVertebrae | BoneFractureFlags.LumbarVertebrae)) != 0;
            bool leftLegBrk = LeftLegOrKneeBroken;
            bool rightLegBrk = RightLegOrKneeBroken;
            bool leftArmBrk = LeftArmBroken;
            bool rightArmBrk = RightArmBroken;

            float moveMult = 1f;
            if (LegsParalyzed) moveMult = 0f;
            else if (leftLegBrk && rightLegBrk) moveMult = 0.06f;
            else if ((Injuries & (AnatomicalOrgan.PelvisBone | AnatomicalOrgan.FemoralArtery)) != 0 || (Fractures & BoneFractureFlags.PelvicGirdle) != 0) moveMult = 0.14f;
            else if (AnyKneeShattered) moveMult = 0.24f;
            else if (leftLegBrk || rightLegBrk || (Injuries & AnatomicalOrgan.FemurOrKnee) != 0) moveMult = 0.34f;
            else if (bothLungs || (Injuries & AnatomicalOrgan.Diaphragm) != 0) moveMult = 0.34f;
            else if (LungDamaged || (Injuries & (AnatomicalOrgan.Liver | AnatomicalOrgan.Spleen | AnatomicalOrgan.Kidneys | AnatomicalOrgan.StomachGut)) != 0) moveMult = 0.52f;
            else if ((Fractures & BoneFractureFlags.RibCageSternum) != 0) moveMult = 0.68f;

            float aimSway = 1f;
            if (Blinded) aimSway = 6.0f;
            else if (leftArmBrk && rightArmBrk) aimSway = 5.5f;
            else if (rightArmBrk) aimSway = 4.0f;
            else if (leftArmBrk || (Injuries & (AnatomicalOrgan.ArmShoulderBone | AnatomicalOrgan.BrachialArtery)) != 0) aimSway = 2.8f;
            else if (LungDamaged || WindKnockedOutSec > 0f) aimSway = 2.3f;

            if ((Injuries & AnatomicalOrgan.RadialArtery) != 0) aimSway = SimMath.Max(aimSway, 1.7f);
            aimSway = SimMath.Max(aimSway, 1f + 1.5f * gripShock);
            moveMult = SimMath.Min(moveMult, 1f - 0.35f * strideShock);
            float reloadMult = (leftArmBrk || rightArmBrk) ? 0.45f : (LungDamaged ? 0.82f : 1.0f);
            bool canSprint = !LegsParalyzed && !leftLegBrk && !rightLegBrk && !bothLungs && !LungDamaged && WindKnockedOutSec <= 0f;
            bool canThrowGrenade = !rightArmBrk && !ArmsParalyzed;

            return new AnatomySnapshot
            {
                AllInjuries = Injuries,
                AllFractures = Fractures,
                LegsParalyzed = LegsParalyzed,
                ArmsParalyzed = ArmsParalyzed,
                BreathingParalyzed = BreathingParalyzed,
                Blinded = Blinded,
                ThroatDamaged = ThroatDamaged,
                MouthJawDamaged = MouthJawDamaged,
                LungDamaged = LungDamaged,
                BothLungsCollapsed = bothLungs,
                WindKnockedOut = WindKnockedOutSec > 0f,
                LeftArmBroken = leftArmBrk,
                RightArmBroken = rightArmBrk,
                LeftLegOrKneeBroken = leftLegBrk,
                RightLegOrKneeBroken = rightLegBrk,
                AnyKneeShattered = AnyKneeShattered,
                HeartStruck = (Injuries & AnatomicalOrgan.Heart) != 0,
                SpineDamaged = spine,
                ExtraInternalBleedRate = (float.IsNaN(ExtraInternalBleedRate) || float.IsInfinity(ExtraInternalBleedRate)) ? 0f : ExtraInternalBleedRate,
                MoveSpeedMult = moveMult,
                AimSwayMult = aimSway,
                ReloadSpeedMult = reloadMult,
                CanSprint = canSprint,
                CanThrowGrenade = canThrowGrenade,
                LastOrganRu = LastOrganRu
            };
        }

        private static bool Ellipsoid(SimVec3 a, SimVec3 b, SimVec3 c, SimVec3 r)
        {
            if (float.IsNaN(r.X) || float.IsNaN(r.Y) || float.IsNaN(r.Z)
                || float.IsInfinity(r.X) || float.IsInfinity(r.Y) || float.IsInfinity(r.Z)
                || r.X <= 1e-6f || r.Y <= 1e-6f || r.Z <= 1e-6f) return false;
            var a2 = new SimVec3((a.X - c.X) / r.X, (a.Y - c.Y) / r.Y, (a.Z - c.Z) / r.Z);
            var b2 = new SimVec3((b.X - c.X) / r.X, (b.Y - c.Y) / r.Y, (b.Z - c.Z) / r.Z);
            float d = SegmentPointDist(a2, b2, SimVec3.Zero);
            return !float.IsNaN(d) && !float.IsInfinity(d) && d <= 1.0f;
        }

        private static bool Capsule(SimVec3 a, SimVec3 b, SimVec3 c0, SimVec3 c1, float radius)
        {
            if (float.IsNaN(radius) || float.IsInfinity(radius) || radius < 0f) return false;
            float d = SegmentSegmentDist(a, b, c0, c1);
            return !float.IsNaN(d) && !float.IsInfinity(d) && d <= radius;
        }

        private static float SegmentPointDist(SimVec3 a, SimVec3 b, SimVec3 p)
        {
            SimVec3 ab = b - a;
            float sqr = ab.SqrMagnitude;
            float t = sqr > 1e-8f ? SimMath.Clamp01(SimVec3.Dot(p - a, ab) / sqr) : 0f;
            return (a + ab * t - p).Magnitude;
        }

        private static float SegmentSegmentDist(SimVec3 p1, SimVec3 q1, SimVec3 p2, SimVec3 q2)
        {
            SimVec3 u = q1 - p1;
            SimVec3 v = q2 - p2;
            SimVec3 w = p1 - p2;
            float a = u.SqrMagnitude;
            float c = v.SqrMagnitude;
            float e = SimVec3.Dot(v, w);

            if (a < 1e-8f && c < 1e-8f) return w.Magnitude;
            float s, t;
            if (a < 1e-8f)
            {
                s = 0f;
                t = SimMath.Clamp01(e / c);
            }
            else
            {
                float d = SimVec3.Dot(u, w);
                if (c < 1e-8f)
                {
                    t = 0f;
                    s = SimMath.Clamp01(-d / a);
                }
                else
                {
                    float b = SimVec3.Dot(u, v);
                    float denom = a * c - b * b;
                    s = denom > 1e-8f ? SimMath.Clamp01((b * e - d * c) / denom) : 0f;
                    t = (b * s + e) / c;
                    if (t < 0f)
                    {
                        t = 0f;
                        s = SimMath.Clamp01(-d / a);
                    }
                    else if (t > 1f)
                    {
                        t = 1f;
                        s = SimMath.Clamp01((b - d) / a);
                    }
                }
            }
            return (p1 + u * s - (p2 + v * t)).Magnitude;
        }
    }
}
