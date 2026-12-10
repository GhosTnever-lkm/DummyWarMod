using System;

namespace DummyWarMod.Simulation
{
    public enum DeathProfileKind
    {
        InstantCnsCollapse = 0,
        CerebralFencingSpasm = 1,
        ThoracicAgonyCrumple = 2,
        ExsanguinationSlump = 3,
        BlastTraumaCollapse = 4
    }

    public struct DeathPhysicsSpec
    {
        public DeathProfileKind Kind;
        public float DeathFadeSeconds;
        public float SpasmSeconds;
        public bool FencingPosture;
        public int ResidualTwitchCount;
        public float FirstTwitchDelaySeconds;
        public float ResidualReflexWindowSeconds;
        public bool DropWeaponImmediately;
        public float CollapseDownwardBias;
    }

    public struct HitImpulseSpec
    {
        public float LinearImpulseNs;
        public float TorqueImpulseNm;
        public float UpwardBias;
        public float DownwardBuckle;
    }

    public struct KneeBuckleKinematics
    {
        public bool ApplyBuckle;
        public float PelvisDropSpeed;
        public float KneeForwardPop;
        public float ChestForwardFold;
        public float ShotLeanFollow;
        public float UpperBodyCrumpleDamp;
    }

    /// <summary>
    /// Pure simulation model for anatomically grounded death physics profiles and weight-calibrated ballistic
    /// hit impulses (instant CNS "puppet-string cut" collapse, cortical fencing spasm + residual twitches,
    /// progressive thoracic crumple, exsanguination slump, and blast trauma collapse).
    /// </summary>
    public static class DeathPhysicsModel
    {
        public static DeathPhysicsSpec EvaluateDeathProfile(
            AnatomicalRegion lastRegion,
            bool hitBrainstemOrUpperNeck,
            bool hitHeartOrAorta,
            bool bledOut,
            bool fromBlastOrDismember,
            float rng01)
        {
            float u = (float.IsNaN(rng01) || float.IsInfinity(rng01)) ? 0.5f : SimMath.Clamp01(rng01);

            // 1. Close-range blast / traumatic limb dismemberment collapse
            if (fromBlastOrDismember)
            {
                float fade = SimMath.Lerp(0.08f, 0.18f, u);
                int twitches = u < 0.25f ? 1 : 0;
                return new DeathPhysicsSpec
                {
                    Kind = DeathProfileKind.BlastTraumaCollapse,
                    DeathFadeSeconds = fade,
                    SpasmSeconds = 0f,
                    FencingPosture = false,
                    ResidualTwitchCount = twitches,
                    FirstTwitchDelaySeconds = fade + 0.22f,
                    ResidualReflexWindowSeconds = twitches > 0 ? 1.45f : 0f,
                    DropWeaponImmediately = true,
                    CollapseDownwardBias = 0.18f
                };
            }

            // 2. Brainstem / high cervical spine severing -> immediate zero-tone CNS collapse ("strings cut")
            if (hitBrainstemOrUpperNeck)
            {
                return new DeathPhysicsSpec
                {
                    Kind = DeathProfileKind.InstantCnsCollapse,
                    DeathFadeSeconds = 0.04f, // Strictly > 0 to avoid division by zero in ArenaTarget.DriveDeath!
                    SpasmSeconds = 0f,
                    FencingPosture = false,
                    ResidualTwitchCount = 0,
                    FirstTwitchDelaySeconds = 0f,
                    ResidualReflexWindowSeconds = 0f,
                    DropWeaponImmediately = true,
                    CollapseDownwardBias = 0.35f
                };
            }

            // 3. Cranial headshot: either instant lights-out collapse or brief decerebrate fencing spasm + twitches
            if (lastRegion == AnatomicalRegion.Head && !bledOut)
            {
                if (u < 0.52f)
                {
                    return new DeathPhysicsSpec
                    {
                        Kind = DeathProfileKind.InstantCnsCollapse,
                        DeathFadeSeconds = 0.045f,
                        SpasmSeconds = 0f,
                        FencingPosture = false,
                        ResidualTwitchCount = 0,
                        FirstTwitchDelaySeconds = 0f,
                        ResidualReflexWindowSeconds = 0f,
                        DropWeaponImmediately = true,
                        CollapseDownwardBias = 0.32f
                    };
                }

                float sub = SimMath.Clamp01((u - 0.52f) / 0.48f);
                float spasm = SimMath.Lerp(0.24f, 0.46f, sub);
                float fade = SimMath.Lerp(0.18f, 0.30f, sub);
                int twitches = 2 + (sub > 0.65f ? 2 : (sub > 0.30f ? 1 : 0));
                return new DeathPhysicsSpec
                {
                    Kind = DeathProfileKind.CerebralFencingSpasm,
                    DeathFadeSeconds = fade,
                    SpasmSeconds = spasm,
                    FencingPosture = true,
                    ResidualTwitchCount = twitches,
                    FirstTwitchDelaySeconds = spasm + fade + SimMath.Lerp(0.15f, 0.38f, sub),
                    ResidualReflexWindowSeconds = SimMath.Lerp(2.1f, 3.3f, sub),
                    DropWeaponImmediately = true,
                    CollapseDownwardBias = 0.12f
                };
            }

            // 4. Slow progressive bleed-out / hypoxia slump
            if (bledOut)
            {
                float fade = SimMath.Lerp(1.15f, 1.65f, u);
                int twitches = u < 0.20f ? 1 : 0;
                return new DeathPhysicsSpec
                {
                    Kind = DeathProfileKind.ExsanguinationSlump,
                    DeathFadeSeconds = fade,
                    SpasmSeconds = 0f,
                    FencingPosture = false,
                    ResidualTwitchCount = twitches,
                    FirstTwitchDelaySeconds = fade + 0.30f,
                    ResidualReflexWindowSeconds = twitches > 0 ? 1.85f : 0f,
                    DropWeaponImmediately = false,
                    CollapseDownwardBias = 0.08f
                };
            }

            // 5. Thoracic / heart / aorta / lethal torso trauma: progressive 0.70-1.15s crumple fade
            float torsoFade = hitHeartOrAorta
                ? SimMath.Lerp(0.70f, 0.96f, u)
                : SimMath.Lerp(0.78f, 1.15f, u);
            int torsoTwitches = u < 0.32f ? 1 : 0;
            return new DeathPhysicsSpec
            {
                Kind = DeathProfileKind.ThoracicAgonyCrumple,
                DeathFadeSeconds = torsoFade,
                SpasmSeconds = 0f,
                FencingPosture = false,
                ResidualTwitchCount = torsoTwitches,
                FirstTwitchDelaySeconds = torsoFade + 0.25f,
                ResidualReflexWindowSeconds = torsoTwitches > 0 ? 1.65f : 0f,
                DropWeaponImmediately = hitHeartOrAorta && u < 0.55f,
                CollapseDownwardBias = 0.22f
            };
        }

        /// <summary>
        /// Computes realistic weight-calibrated supplementary kinetic impulse (N*s) and rotational torque (N*m)
        /// for the struck bone: crisp head whip, torso stagger twist, or leg knee-buckle without cartoonish launches.
        /// </summary>
        public static HitImpulseSpec EvaluateHitImpulse(AnatomicalRegion region, float bulletEnergy, bool lethalHit)
        {
            float safeEnergy = (float.IsNaN(bulletEnergy) || float.IsInfinity(bulletEnergy)) ? 1.0f : bulletEnergy;
            float e = SimMath.Clamp(safeEnergy, 0.20f, 12.0f);
            float eScale = SimMath.Sqrt(e);
            float lethalMult = lethalHit ? 1.18f : 1.0f;

            float linear;
            float torque;
            float upBias = 0f;
            float downBuckle = 0f;

            switch (region)
            {
                case AnatomicalRegion.Head:
                    // Crisp backward/rotational head snap on 5kg skull (strictly bounded)
                    linear = SimMath.Clamp(2.2f * eScale * lethalMult, 1.2f, 6.8f);
                    torque = SimMath.Clamp(1.15f * eScale * lethalMult, 0.6f, 3.4f);
                    upBias = lethalHit ? 0.10f : 0.05f;
                    break;

                case AnatomicalRegion.Chest:
                    // Heavy 22kg torso stagger + off-center rotational twist
                    linear = SimMath.Clamp(5.2f * eScale * lethalMult, 2.5f, 16.0f);
                    torque = SimMath.Clamp(2.4f * eScale * lethalMult, 1.0f, 7.2f);
                    downBuckle = lethalHit ? 0.12f : 0.04f;
                    break;

                case AnatomicalRegion.Pelvis:
                    // 11kg pelvis knock-back with subtle knee-buckle downward component
                    linear = SimMath.Clamp(4.0f * eScale * lethalMult, 2.0f, 12.5f);
                    torque = SimMath.Clamp(1.6f * eScale * lethalMult, 0.7f, 4.8f);
                    downBuckle = 0.16f;
                    break;

                case AnatomicalRegion.Thigh:
                case AnatomicalRegion.Shin:
                    // Leg sweep & downward knee-buckle under victim's weight
                    linear = SimMath.Clamp(2.8f * eScale * lethalMult, 1.3f, 8.2f);
                    torque = SimMath.Clamp(1.3f * eScale * lethalMult, 0.6f, 4.0f);
                    downBuckle = region == AnatomicalRegion.Thigh ? 0.26f : 0.34f;
                    break;

                case AnatomicalRegion.UpperArm:
                case AnatomicalRegion.Forearm:
                    // Shoulder / elbow twist-back
                    linear = SimMath.Clamp(1.7f * eScale * lethalMult, 0.8f, 5.0f);
                    torque = SimMath.Clamp(0.85f * eScale * lethalMult, 0.4f, 2.5f);
                    break;

                default: // Hand / Foot
                    linear = SimMath.Clamp(0.65f * eScale * lethalMult, 0.3f, 1.9f);
                    torque = SimMath.Clamp(0.32f * eScale * lethalMult, 0.15f, 0.9f);
                    break;
            }

            return new HitImpulseSpec
            {
                LinearImpulseNs = linear,
                TorqueImpulseNm = torque,
                UpwardBias = upBias,
                DownwardBuckle = downBuckle
            };
        }

        /// <summary>
        /// Computes weighted "knee-buckle crouch-fold" kinematics on death (inspired by Ashfront ragdoll weight):
        /// breaks leg support first so both knees flex forward and the pelvis drops vertically into a heavy crumple
        /// before gravity and shot momentum topple the upper torso naturally.
        /// </summary>
        public static KneeBuckleKinematics EvaluateKneeBuckleKinematics(
            DeathProfileKind kind,
            float hitDirForwardDot,
            float pelvisHeightAboveFeetM)
        {
            if (float.IsNaN(pelvisHeightAboveFeetM) || float.IsInfinity(pelvisHeightAboveFeetM) || pelvisHeightAboveFeetM < 0.48f)
            {
                return default;
            }

            float dot = (float.IsNaN(hitDirForwardDot) || float.IsInfinity(hitDirForwardDot))
                ? 0f
                : SimMath.Clamp(hitDirForwardDot, -1f, 1f);
            // Standing full height (~0.85..1.05m) gets full buckle; already crouched (~0.55m) gets scaled buckle
            float standScale = SimMath.Clamp((pelvisHeightAboveFeetM - 0.42f) / 0.48f, 0.30f, 1.0f);

            float pelvisDrop;
            float kneeFwd;
            float chestFold;
            float shotFollow;
            float upperDamp;

            switch (kind)
            {
                case DeathProfileKind.InstantCnsCollapse:
                    pelvisDrop = 0.96f;
                    kneeFwd = 1.15f;
                    chestFold = 0.64f;
                    shotFollow = 0.46f;
                    upperDamp = 0.22f;
                    break;
                case DeathProfileKind.ThoracicAgonyCrumple:
                    pelvisDrop = 0.80f;
                    kneeFwd = 1.28f;
                    chestFold = 0.84f;
                    shotFollow = 0.55f;
                    upperDamp = 0.56f;
                    break;
                case DeathProfileKind.ExsanguinationSlump:
                    pelvisDrop = 0.56f;
                    kneeFwd = 0.88f;
                    chestFold = 0.72f;
                    shotFollow = 0.20f;
                    upperDamp = 0.68f;
                    break;
                case DeathProfileKind.CerebralFencingSpasm:
                    pelvisDrop = 0.42f;
                    kneeFwd = 0.52f;
                    chestFold = 0.25f;
                    shotFollow = 0.35f;
                    upperDamp = 0.30f;
                    break;
                default: // BlastTraumaCollapse
                    pelvisDrop = 0.52f;
                    kneeFwd = 0.62f;
                    chestFold = 0.34f;
                    shotFollow = 0.85f;
                    upperDamp = 0.16f;
                    break;
            }

            // Shot from behind pushes chest into deeper forward fold; shot from front lets knees buckle then topple back/side
            if (dot > 0.20f)
            {
                chestFold *= 1.24f;
            }
            else if (dot < -0.25f)
            {
                chestFold *= 0.62f;
            }

            return new KneeBuckleKinematics
            {
                ApplyBuckle = true,
                PelvisDropSpeed = SimMath.Clamp(pelvisDrop * standScale, 0.18f, 1.25f),
                KneeForwardPop = SimMath.Clamp(kneeFwd * standScale, 0.22f, 1.45f),
                ChestForwardFold = SimMath.Clamp(chestFold * standScale, 0.10f, 1.15f),
                ShotLeanFollow = SimMath.Clamp(shotFollow, 0.10f, 1.0f),
                UpperBodyCrumpleDamp = upperDamp
            };
        }
    }
}
