using System;

namespace DummyWarMod.Simulation
{
    public enum WoundDepthClass
    {
        Superficial = 0,       // Grazing / shallow flesh wound / blunt bruise
        Penetrating = 1,       // Deep tissue / lodged round / venous bleed
        SeverePerforating = 2, // Through-and-through / arterial / vital organ
        Catastrophic = 3       // Heavy caliber / point-blank blast / massive trauma
    }

    public enum DeteriorationStage
    {
        Nominal = 0,
        AdrenalineSurge = 1,
        Weakening = 2,
        StaggeringLean = 3,
        CriticalCollapse = 4
    }

    public struct DynamicBleedSnapshot
    {
        public float InstantRate;       // Relative fluid loss/sec
        public float SystolicPulse01;   // 0..1 cardiac arterial surge wave
        public float BloodPressure01;   // 0.15..1.0 remaining arterial pressure
        public float HeartRateBpm;      // 72..155 bpm
        public bool IsArterial;
    }

    public struct NonScriptedReactionResult
    {
        public WoundDepthClass Depth;
        public float LinearImpulseScale;
        public float TorqueSpinYaw;      // Radians/s impulse around vertical spine axis
        public float TorquePitch;        // Forward/backward fold torque
        public float TorqueRoll;         // Lateral tilt torque
        public float AdrenalineDelaySec; // 0..2.2s delay before full collapse on non-CNS hits
        public float SprayConeAngleDeg;  // Organic spray spread
        public float SprayVolumeMult;    // 0.35..2.2x blood droplet multiplier
        public int ExtraSatelliteRays;   // 0..2 extra asymmetric splatter rays onto nearby objects
    }

    public struct DeteriorationSnapshot
    {
        public DeteriorationStage Stage;
        public float PostureLeanFactor;  // 0..1 lean toward wounded side
        public float StabilityPenalty;   // 0..0.65 balance degradation
        public float MoveSpeedScale;     // 0.48..1.0
        public bool ShouldBuckleKnees;
    }

    /// <summary>
    /// Pure-logic model for Block 2: Dynamic Blood & Non-Scripted Physical Damage Overhaul.
    /// Differentiates superficial, penetrating, severe perforating, and catastrophic wounds;
    /// models cardiac systolic arterial bleeding, progressive clothing blood soak expansion,
    /// moving drip trails, multi-factor non-scripted physical hit reactions, and gradual
    /// physiological deterioration under blood loss and shock.
    /// Zero UnityEngine dependencies.
    /// </summary>
    public static class DynamicBloodDamageModel
    {
        /// <summary>
        /// Deterministic hash-based jitter in [-1, 1] from integer seed (never identical scripted reactions).
        /// </summary>
        public static float HashSigned(int seed, int salt)
        {
            unchecked
            {
                uint x = (uint)(seed * 73856093 ^ salt * 19349663 ^ 0x5A17C391);
                x ^= x >> 13;
                x *= 0x5BD1E995u;
                x ^= x >> 15;
                float u = (x & 0xFFFFu) / 65535f; // [0..1]
                return u * 2f - 1f;
            }
        }

        public static WoundDepthClass ClassifyWoundDepth(
            float energy,
            float incidenceAbsDot,
            bool exitedBody,
            bool hitMajorVessel,
            bool hitVitalOrgan,
            bool boneFractured,
            bool armorStopped)
        {
            if (float.IsNaN(energy) || float.IsInfinity(energy)) energy = 0f;
            if (float.IsNaN(incidenceAbsDot) || float.IsInfinity(incidenceAbsDot)) incidenceAbsDot = 0f;
            energy = SimMath.Sanitize(energy); incidenceAbsDot = SimMath.Sanitize(incidenceAbsDot);
            if (armorStopped)
                return WoundDepthClass.Superficial;

            // Catastrophic: heavy caliber / high-energy bone-shattering / massive blast trauma
            if (energy >= 3.2f || (energy >= 2.0f && boneFractured && (hitMajorVessel || exitedBody)))
                return WoundDepthClass.Catastrophic;

            // Severe perforating: through-and-through, major vessel, or vital organ with solid energy
            if (hitMajorVessel || hitVitalOrgan || (exitedBody && energy >= 0.95f) || (boneFractured && energy >= 1.15f))
                return WoundDepthClass.SeverePerforating;

            // Superficial graze: shallow glancing angle or very low residual energy
            if (incidenceAbsDot < 0.34f || energy < 0.42f)
                return WoundDepthClass.Superficial;

            return WoundDepthClass.Penetrating;
        }

        /// <summary>
        /// Evaluates dynamic bleeding with cardiac systolic pulsing and pressure decay as blood is lost.
        /// </summary>
        public static DynamicBleedSnapshot EvaluateDynamicBleed(
            WoundDepthClass depth,
            bool isArterial,
            float bloodLoss01,
            float shock01,
            float elapsedTimeSec,
            bool isDead,
            bool bandaged)
        {
            bloodLoss01 = SimMath.Sanitize(bloodLoss01); shock01 = SimMath.Sanitize(shock01); elapsedTimeSec = SimMath.Sanitize(elapsedTimeSec);
            float loss = SimMath.Clamp01(bloodLoss01);
            float shock = SimMath.Clamp01(shock01);

            if (bandaged)
            {
                return new DynamicBleedSnapshot
                {
                    InstantRate = 0.01f,
                    SystolicPulse01 = 0f,
                    BloodPressure01 = SimMath.Clamp(1f - loss * 0.65f, 0.25f, 1f),
                    HeartRateBpm = 88f + shock * 35f,
                    IsArterial = false
                };
            }

            // Blood pressure drops with blood loss; drops sharply after death (residual venous ooze only)
            float pressure = isDead
                ? SimMath.Clamp(0.22f * (1f - loss * 0.6f), 0.04f, 0.22f)
                : SimMath.Clamp(1f - loss * 0.72f, 0.16f, 1f);

            // Heart rate rises with shock/bleeding up to ~150 bpm, then crashes in terminal blood loss
            float hr = isDead
                ? 0f
                : (loss > 0.82f ? SimMath.Lerp(138f, 48f, (loss - 0.82f) / 0.18f) : 76f + shock * 44f + loss * 34f);

            float pulse = 0f;
            if (!isDead && isArterial && hr > 20f)
            {
                double phase = (elapsedTimeSec * (hr / 60.0)) * Math.PI;
                double s = Math.Abs(Math.Sin(phase));
                pulse = (float)(s * s * s * s) * pressure; // sharp systolic spurt
            }

            float baseRate;
            switch (depth)
            {
                case WoundDepthClass.Superficial: baseRate = 0.08f; break;
                case WoundDepthClass.Penetrating: baseRate = 0.32f; break;
                case WoundDepthClass.SeverePerforating: baseRate = isArterial ? 0.88f : 0.56f; break;
                case WoundDepthClass.Catastrophic: baseRate = isArterial ? 1.25f : 0.85f; break;
                default: baseRate = 0.20f; break;
            }

            float instant = baseRate * pressure * (1f + pulse * 0.65f);
            return new DynamicBleedSnapshot
            {
                InstantRate = instant,
                SystolicPulse01 = pulse,
                BloodPressure01 = pressure,
                HeartRateBpm = hr,
                IsArterial = isArterial && !isDead
            };
        }

        /// <summary>
        /// Computes expanding blood soak patch diameter (meters) on clothing/uniform over time.
        /// Freezes growth immediately when bandaged or after pressure drains.
        /// </summary>
        public static float ComputeClothingSoakDiameterM(
            WoundDepthClass depth,
            float woundAgeSec,
            float bleedRate,
            bool bandaged)
        {
            if (float.IsNaN(woundAgeSec) || float.IsInfinity(woundAgeSec)) woundAgeSec = 0f;
            if (float.IsNaN(bleedRate) || float.IsInfinity(bleedRate)) bleedRate = 0f;
            woundAgeSec = SimMath.Sanitize(woundAgeSec); bleedRate = SimMath.Sanitize(bleedRate);
            float startDiam;
            float maxDiam;
            float growSeconds;
            switch (depth)
            {
                case WoundDepthClass.Superficial:
                    startDiam = 0.045f; maxDiam = 0.095f; growSeconds = 12f; break;
                case WoundDepthClass.Penetrating:
                    startDiam = 0.060f; maxDiam = 0.165f; growSeconds = 18f; break;
                case WoundDepthClass.SeverePerforating:
                    startDiam = 0.080f; maxDiam = 0.235f; growSeconds = 22f; break;
                case WoundDepthClass.Catastrophic:
                    startDiam = 0.105f; maxDiam = 0.290f; growSeconds = 16f; break;
                default:
                    startDiam = 0.050f; maxDiam = 0.120f; growSeconds = 15f; break;
            }

            if (bandaged || woundAgeSec <= 0f)
                return startDiam;

            float rateScale = SimMath.Clamp(0.45f + bleedRate * 0.85f, 0.35f, 1.55f);
            float t = SimMath.Clamp01((woundAgeSec * rateScale) / growSeconds);
            // Smooth logarithmic-style fabric wicking curve (fast initial soak, slow capillary edge spread)
            float eased = 1f - (1f - t) * (1f - t);
            return SimMath.Lerp(startDiam, maxDiam, eased);
        }

        /// <summary>
        /// Interval (seconds) between floor blood drips left behind by a moving bleeding soldier.
        /// Returns <= 0 when wound is too minor or not bleeding enough to drip onto the floor.
        /// </summary>
        public static float ComputeDripTrailIntervalSec(float bleedRate, float moveSpeedMps, float bloodLoss01)
        {
            bleedRate = SimMath.Sanitize(bleedRate); moveSpeedMps = SimMath.Sanitize(moveSpeedMps); bloodLoss01 = SimMath.Sanitize(bloodLoss01);
            if (bleedRate < 0.18f || bloodLoss01 >= 0.96f)
                return 0f;

            float speedFactor = SimMath.Clamp(moveSpeedMps * 0.45f, 0.25f, 1.65f);
            float rateFactor = SimMath.Clamp(bleedRate, 0.18f, 1.40f);
            float interval = 0.95f / (rateFactor * speedFactor);
            return SimMath.Clamp(interval, 0.26f, 2.20f);
        }

        /// <summary>
        /// Computes a multi-factor, physically grounded, non-scripted hit reaction based on impact geometry,
        /// wound depth, target motion, balance state, blood loss, and deterministic organic jitter.
        /// </summary>
        public static NonScriptedReactionResult ComputeNonScriptedReaction(
            WoundDepthClass depth,
            float energy,
            float incidenceAbsDot,
            float hitSideSigned,   // -1 = left side of body, 0 = center, +1 = right side
            float hitHeight01,     // 0 = feet, 0.5 = pelvis, 0.78 = chest, 1.0 = head
            float targetSpeedMps,
            float moveDotShot,     // +1 = running away from shot, -1 = running into shot
            float balanceError,
            float bloodLoss01,
            int priorWounds,
            int seed)
        {
            if (float.IsNaN(energy) || float.IsInfinity(energy)) energy = 0f;
            if (float.IsNaN(incidenceAbsDot) || float.IsInfinity(incidenceAbsDot)) incidenceAbsDot = 0f;
            if (float.IsNaN(hitSideSigned) || float.IsInfinity(hitSideSigned)) hitSideSigned = 0f;
            if (float.IsNaN(moveDotShot) || float.IsInfinity(moveDotShot)) moveDotShot = 0f;
            if (float.IsNaN(bloodLoss01) || float.IsInfinity(bloodLoss01)) bloodLoss01 = 0f;
            energy = SimMath.Sanitize(energy); incidenceAbsDot = SimMath.Sanitize(incidenceAbsDot); hitSideSigned = SimMath.Sanitize(hitSideSigned); moveDotShot = SimMath.Sanitize(moveDotShot); bloodLoss01 = SimMath.Sanitize(bloodLoss01);
            float j1 = HashSigned(seed, 1);
            float j2 = HashSigned(seed, 2);
            float j3 = HashSigned(seed, 3);
            float j4 = HashSigned(seed, 4);

            float depthMult;
            switch (depth)
            {
                case WoundDepthClass.Superficial: depthMult = 0.35f; break;
                case WoundDepthClass.Penetrating: depthMult = 0.78f; break;
                case WoundDepthClass.SeverePerforating: depthMult = 1.15f; break;
                case WoundDepthClass.Catastrophic: depthMult = 1.48f; break;
                default: depthMult = 0.65f; break;
            }

            // Momentum transfer: running INTO a shot absorbs harder stop; off-balance amplifies stumble
            float motionFactor = 1f + SimMath.Clamp(-moveDotShot * targetSpeedMps * 0.08f, -0.22f, 0.28f);
            float balanceFactor = 1f + SimMath.Clamp(balanceError * 0.45f, 0f, 0.45f);
            float linearScale = SimMath.Clamp(depthMult * motionFactor * balanceFactor * (1f + j1 * 0.16f), 0.20f, 1.85f);

            // Off-center hits spin the torso naturally around the vertical axis (flank/shoulder twist)
            float spinYaw = hitSideSigned * (2.6f + energy * 1.4f) * depthMult * (1f + j2 * 0.24f);
            spinYaw = SimMath.Clamp(spinYaw, -9.5f, 9.5f);

            // High hits pitch backward; gut/pelvis hits fold forward; leg hits pitch knees out
            float basePitch = hitHeight01 > 0.72f ? -2.8f : (hitHeight01 > 0.42f ? 2.4f : -1.9f);
            float pitch = basePitch * depthMult * (1f + j3 * 0.25f);
            pitch = SimMath.Clamp(pitch, -6.5f, 6.5f);

            // Lateral roll away from impact side + organic tilt
            float roll = (-hitSideSigned * 1.8f + j4 * 1.2f) * depthMult;
            roll = SimMath.Clamp(roll, -5.5f, 5.5f);

            // Adrenaline delay: fresh fighter with superficial/penetrating non-catastrophic hit can stagger 0.4-1.8s
            float adrenalineDelay = 0f;
            if (depth <= WoundDepthClass.Penetrating && bloodLoss01 < 0.40f && priorWounds <= 1)
            {
                adrenalineDelay = SimMath.Clamp(0.45f + (1f - bloodLoss01) * 0.75f + j1 * 0.35f, 0.20f, 1.85f);
            }
            else if (depth == WoundDepthClass.SeverePerforating && bloodLoss01 < 0.25f && j2 > 0.2f)
            {
                adrenalineDelay = SimMath.Clamp(0.25f + j2 * 0.45f, 0.15f, 0.75f);
            }

            // Blood spray cone & volume vary organically by depth, incidence angle & jitter
            float coneAngle = SimMath.Clamp(14f + (1f - incidenceAbsDot) * 26f + (depth == WoundDepthClass.Catastrophic ? 14f : 0f) + j3 * 6f, 10f, 54f);
            float volMult = SimMath.Clamp(depthMult * (0.85f + j4 * 0.25f), 0.30f, 2.15f);
            int extraRays = depth == WoundDepthClass.Catastrophic ? 2 : (depth == WoundDepthClass.SeverePerforating ? 1 : 0);

            return new NonScriptedReactionResult
            {
                Depth = depth,
                LinearImpulseScale = linearScale,
                TorqueSpinYaw = spinYaw,
                TorquePitch = pitch,
                TorqueRoll = roll,
                AdrenalineDelaySec = adrenalineDelay,
                SprayConeAngleDeg = coneAngle,
                SprayVolumeMult = volMult,
                ExtraSatelliteRays = extraRays
            };
        }

        /// <summary>
        /// Evaluates progressive physiological deterioration from cumulative blood loss, shock, and active wounds.
        /// </summary>
        public static DeteriorationSnapshot EvaluateDeterioration(
            float bloodLoss01,
            float shock01,
            int activeWounds,
            float timeSinceLastHitSec)
        {
            bloodLoss01 = SimMath.Sanitize(bloodLoss01); shock01 = SimMath.Sanitize(shock01); timeSinceLastHitSec = SimMath.Sanitize(timeSinceLastHitSec);
            float loss = SimMath.Clamp01(bloodLoss01);
            float shock = SimMath.Clamp01(shock01);
            float severity = SimMath.Clamp01(loss * 0.72f + shock * 0.28f + Math.Min(activeWounds, 4) * 0.06f);

            if (severity < 0.14f)
            {
                return new DeteriorationSnapshot
                {
                    Stage = DeteriorationStage.Nominal,
                    PostureLeanFactor = 0f,
                    StabilityPenalty = 0f,
                    MoveSpeedScale = 1f,
                    ShouldBuckleKnees = false
                };
            }

            // Early adrenaline surge right after first moderate hit (0..2.8s)
            if (timeSinceLastHitSec >= 0f && timeSinceLastHitSec < 2.8f && loss < 0.45f && severity < 0.58f)
            {
                return new DeteriorationSnapshot
                {
                    Stage = DeteriorationStage.AdrenalineSurge,
                    PostureLeanFactor = 0.12f,
                    StabilityPenalty = 0.08f,
                    MoveSpeedScale = 0.94f,
                    ShouldBuckleKnees = false
                };
            }

            if (severity < 0.44f)
            {
                float t = (severity - 0.14f) / 0.30f;
                return new DeteriorationSnapshot
                {
                    Stage = DeteriorationStage.Weakening,
                    PostureLeanFactor = SimMath.Lerp(0.15f, 0.38f, t),
                    StabilityPenalty = SimMath.Lerp(0.08f, 0.24f, t),
                    MoveSpeedScale = SimMath.Lerp(0.92f, 0.76f, t),
                    ShouldBuckleKnees = false
                };
            }

            if (severity < 0.74f)
            {
                float t = (severity - 0.44f) / 0.30f;
                return new DeteriorationSnapshot
                {
                    Stage = DeteriorationStage.StaggeringLean,
                    PostureLeanFactor = SimMath.Lerp(0.38f, 0.75f, t),
                    StabilityPenalty = SimMath.Lerp(0.24f, 0.48f, t),
                    MoveSpeedScale = SimMath.Lerp(0.76f, 0.56f, t),
                    ShouldBuckleKnees = false
                };
            }

            return new DeteriorationSnapshot
            {
                Stage = DeteriorationStage.CriticalCollapse,
                PostureLeanFactor = 0.92f,
                StabilityPenalty = 0.65f,
                MoveSpeedScale = 0.48f,
                ShouldBuckleKnees = true
            };
        }
    }
}
