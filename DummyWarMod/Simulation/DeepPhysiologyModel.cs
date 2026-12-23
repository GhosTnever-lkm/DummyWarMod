using System;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// Four clinical stages of hemorrhagic shock (ATLS classification) driven by real blood volume loss.
    /// </summary>
    public enum ShockStage : byte
    {
        None = 0,
        Stage1_Compensated = 1,    // <15% loss (<750 ml): mild tachycardia, hand tremor begins
        Stage2_Decompensated = 2,  // 15-30% loss (750-1500 ml): BP drops, HR 110-135, accuracy/speed fall
        Stage3_Critical = 3,       // 30-40% loss (1500-2000 ml): systolic <80, tunnel vision, collapse risk
        Stage4_Terminal = 4        // >40% loss (>2000 ml): bradycardia, unconsciousness, rapid death
    }

    /// <summary>
    /// Anatomical spinal cord injury level with distinct neurological outcomes.
    /// </summary>
    public enum SpinalInjuryLevel : byte
    {
        None = 0,
        ThoracicLumbar_T1_L5 = 1,  // Paraplegia: legs paralyzed immediately, alive & conscious, can crawl/shoot sidearm
        CervicalLow_C5_C7 = 2,     // Quadriplegia: all 4 limbs paralyzed, conscious & gasping
        CervicalHigh_C1_C4 = 3     // Phrenic/brainstem cutoff: immediate respiratory arrest & instant collapse
    }

    /// <summary>
    /// Field trauma interventions with realistic anatomical restrictions.
    /// </summary>
    public enum FieldTreatmentKind : byte
    {
        Tourniquet = 0,          // ONLY works on limbs (Thigh/Shin/Foot/UpperArm/Forearm/Hand); rejected on Head/Chest/Pelvis
        HemostaticPacking = 1,   // Wound packing for deep junctional/torso/neck/pelvis bleeds (reduces bleed 70-80%)
        ChestSeal = 2,           // Vented occlusive dressing for open/tension pneumothorax (restores SpO2)
        Splint = 3,              // Rigid splint stabilizing fractured limb (removes flail joint wobble)
        Analgesic = 4,           // Morphine/ketamine: dampens pain tremor & neurogenic shock
        SalineInfusion = 5       // IV crystalloid/plasma bolus: restores circulating blood volume & systolic BP
    }

    [Flags]
    public enum LimbMask : byte
    {
        None = 0,
        LeftArm = 1 << 0,
        RightArm = 1 << 1,
        LeftLeg = 1 << 2,
        RightLeg = 1 << 3
    }

    /// <summary>
    /// Zero-GC per-soldier clinical hemodynamics, respiration, neurology &amp; field-treatment state.
    /// </summary>
    public struct HemodynamicsState
    {
        public const float NormalBloodMl = 5000f;

        public float BloodVolumeMl;
        public float SystolicBp;
        public float DiastolicBp;
        public float HeartRateBpm;
        public float SpO2Percent;
        public float PainLevel01;
        public float Consciousness01;

        public float LimbBleedMlPerSec;
        public float TorsoBleedMlPerSec;
        public float PneumothoraxSeverity01;

        public bool ChestSealApplied;
        public bool HemostaticPacked;
        public float AnalgesicRemainingSec;
        public float InfusionRemainingSec;

        public LimbMask TourniquetMask;
        public LimbMask SplintMask;
        public LimbMask OpenFractureMask;
        public bool HandTendonSeveredLeft;
        public bool HandTendonSeveredRight;
        public SpinalInjuryLevel SpinalLevel;
        public ShockStage Shock;

        public static HemodynamicsState CreateHealthy()
        {
            return new HemodynamicsState
            {
                BloodVolumeMl = NormalBloodMl,
                SystolicBp = 120f,
                DiastolicBp = 80f,
                HeartRateBpm = 72f,
                SpO2Percent = 99f,
                PainLevel01 = 0f,
                Consciousness01 = 1f,
                LimbBleedMlPerSec = 0f,
                TorsoBleedMlPerSec = 0f,
                PneumothoraxSeverity01 = 0f,
                ChestSealApplied = false,
                HemostaticPacked = false,
                AnalgesicRemainingSec = 0f,
                InfusionRemainingSec = 0f,
                TourniquetMask = LimbMask.None,
                SplintMask = LimbMask.None,
                OpenFractureMask = LimbMask.None,
                HandTendonSeveredLeft = false,
                HandTendonSeveredRight = false,
                SpinalLevel = SpinalInjuryLevel.None,
                Shock = ShockStage.None
            };
        }
    }

    public struct PhysiologyOutput
    {
        public ShockStage Shock;
        public float AimTremorDeg;
        public float MoveSpeedScale;
        public float VisionTunnel01;
        public bool IsUnconscious;
        public bool IsFatal;
        public bool LegsParalyzed;
        public bool ArmsParalyzed;
        public bool MustDropWeapon;
    }

    /// <summary>
    /// Pure deterministic human trauma physiology engine (ATLS hemorrhagic shock, pneumothorax/SpO2,
    /// spinal cord injury tiers, tendon grip loss, and realistic field medicine).
    /// </summary>
    public static class DeepPhysiologyModel
    {
        private static float SanitizeNonNeg(float v) =>
            (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) ? 0f : v;

        public static bool IsLimbRegion(AnatomicalRegion region)
        {
            return region == AnatomicalRegion.Thigh
                || region == AnatomicalRegion.Shin
                || region == AnatomicalRegion.Foot
                || region == AnatomicalRegion.UpperArm
                || region == AnatomicalRegion.Forearm
                || region == AnatomicalRegion.Hand;
        }

        public static LimbMask MapLimbMask(AnatomicalRegion region, bool isRightSide)
        {
            switch (region)
            {
                case AnatomicalRegion.UpperArm:
                case AnatomicalRegion.Forearm:
                case AnatomicalRegion.Hand:
                    return isRightSide ? LimbMask.RightArm : LimbMask.LeftArm;
                case AnatomicalRegion.Thigh:
                case AnatomicalRegion.Shin:
                case AnatomicalRegion.Foot:
                    return isRightSide ? LimbMask.RightLeg : LimbMask.LeftLeg;
                default:
                    return LimbMask.None;
            }
        }

        /// <summary>
        /// Inflicts anatomical organ/vessel/bone/nerve trauma into the clinical physiology state.
        /// </summary>
        public static void RegisterTrauma(
            ref HemodynamicsState s,
            AnatomicalRegion region,
            bool isRightSide,
            float bleedMlPerSec,
            bool hitLung,
            bool openFracture,
            bool severedHandTendon,
            SpinalInjuryLevel spinalHit,
            float painSpike)
        {
            bleedMlPerSec = SanitizeNonNeg(bleedMlPerSec);
            painSpike = SanitizeNonNeg(painSpike);
            s.LimbBleedMlPerSec = SanitizeNonNeg(s.LimbBleedMlPerSec);
            s.TorsoBleedMlPerSec = SanitizeNonNeg(s.TorsoBleedMlPerSec);
            s.PneumothoraxSeverity01 = SanitizeNonNeg(s.PneumothoraxSeverity01);
            s.PainLevel01 = SanitizeNonNeg(s.PainLevel01);

            if (IsLimbRegion(region))
            {
                s.LimbBleedMlPerSec = Math.Min(120f, s.LimbBleedMlPerSec + bleedMlPerSec);
                if (openFracture)
                {
                    s.OpenFractureMask |= MapLimbMask(region, isRightSide);
                }
            }
            else
            {
                s.TorsoBleedMlPerSec = Math.Min(150f, s.TorsoBleedMlPerSec + bleedMlPerSec);
            }

            if (hitLung)
            {
                s.PneumothoraxSeverity01 = Math.Min(1f, s.PneumothoraxSeverity01 + 0.58f);
                s.ChestSealApplied = false;
            }

            if (severedHandTendon)
            {
                if (isRightSide) s.HandTendonSeveredRight = true;
                else s.HandTendonSeveredLeft = true;
            }

            if (spinalHit > s.SpinalLevel)
            {
                s.SpinalLevel = spinalHit;
            }

            s.PainLevel01 = Math.Min(1f, s.PainLevel01 + painSpike);
        }

        /// <summary>
        /// Applies a realistic field trauma intervention; returns false if anatomically invalid
        /// (e.g., applying a limb tourniquet to the head, neck, chest, or pelvis).
        /// </summary>
        public static bool ApplyFieldTreatment(
            ref HemodynamicsState s,
            FieldTreatmentKind kind,
            AnatomicalRegion region,
            bool isRightSide = true)
        {
            s.LimbBleedMlPerSec = SanitizeNonNeg(s.LimbBleedMlPerSec);
            s.TorsoBleedMlPerSec = SanitizeNonNeg(s.TorsoBleedMlPerSec);
            s.PneumothoraxSeverity01 = SanitizeNonNeg(s.PneumothoraxSeverity01);
            s.PainLevel01 = SanitizeNonNeg(s.PainLevel01);
            s.AnalgesicRemainingSec = SanitizeNonNeg(s.AnalgesicRemainingSec);
            s.InfusionRemainingSec = SanitizeNonNeg(s.InfusionRemainingSec);

            switch (kind)
            {
                case FieldTreatmentKind.Tourniquet:
                    if (!IsLimbRegion(region)) return false;
                    s.TourniquetMask |= MapLimbMask(region, isRightSide);
                    s.LimbBleedMlPerSec *= 0.04f; // >95% arterial arrest on limbs
                    if (s.LimbBleedMlPerSec < 0.25f) s.LimbBleedMlPerSec = 0f;
                    return true;

                case FieldTreatmentKind.HemostaticPacking:
                    s.HemostaticPacked = true;
                    s.TorsoBleedMlPerSec *= 0.25f; // Deep junctional/cavity packing slows bleeding by 75%
                    if (s.TorsoBleedMlPerSec < 0.35f) s.TorsoBleedMlPerSec = 0f;
                    return true;

                case FieldTreatmentKind.ChestSeal:
                    if (s.PneumothoraxSeverity01 <= 0.01f && s.ChestSealApplied) return false;
                    s.ChestSealApplied = true;
                    s.PneumothoraxSeverity01 *= 0.20f;
                    return true;

                case FieldTreatmentKind.Splint:
                    if (!IsLimbRegion(region)) return false;
                    s.SplintMask |= MapLimbMask(region, isRightSide);
                    s.PainLevel01 = Math.Max(0f, s.PainLevel01 - 0.22f);
                    return true;

                case FieldTreatmentKind.Analgesic:
                    s.AnalgesicRemainingSec = Math.Max(s.AnalgesicRemainingSec, 90f);
                    s.PainLevel01 *= 0.28f;
                    return true;

                case FieldTreatmentKind.SalineInfusion:
                    s.InfusionRemainingSec = Math.Max(s.InfusionRemainingSec, 35f);
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Advances clinical hemodynamics, oxygenation, shock stage, and combat capability by `dt` seconds.
        /// </summary>
        public static PhysiologyOutput Step(ref HemodynamicsState s, float dt, bool isExerting = false)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f) dt = 0f;
            if (dt > 1.0f) dt = 1.0f;
            if (float.IsNaN(s.LimbBleedMlPerSec) || float.IsInfinity(s.LimbBleedMlPerSec) || s.LimbBleedMlPerSec < 0f) s.LimbBleedMlPerSec = 0f;
            if (float.IsNaN(s.TorsoBleedMlPerSec) || float.IsInfinity(s.TorsoBleedMlPerSec) || s.TorsoBleedMlPerSec < 0f) s.TorsoBleedMlPerSec = 0f;
            if (float.IsNaN(s.SpO2Percent) || float.IsInfinity(s.SpO2Percent)) s.SpO2Percent = 99f;
            if (float.IsNaN(s.SystolicBp) || float.IsInfinity(s.SystolicBp)) s.SystolicBp = 120f;
            if (float.IsNaN(s.DiastolicBp) || float.IsInfinity(s.DiastolicBp)) s.DiastolicBp = 80f;
            if (float.IsNaN(s.HeartRateBpm) || float.IsInfinity(s.HeartRateBpm)) s.HeartRateBpm = 72f;
            if (float.IsNaN(s.PainLevel01) || float.IsInfinity(s.PainLevel01)) s.PainLevel01 = 0f;
            else s.PainLevel01 = SimMath.Clamp01(s.PainLevel01);
            if (float.IsNaN(s.Consciousness01) || float.IsInfinity(s.Consciousness01)) s.Consciousness01 = 1f;
            else s.Consciousness01 = SimMath.Clamp01(s.Consciousness01);
            if (float.IsNaN(s.PneumothoraxSeverity01) || float.IsInfinity(s.PneumothoraxSeverity01)) s.PneumothoraxSeverity01 = 0f;
            else s.PneumothoraxSeverity01 = SimMath.Clamp01(s.PneumothoraxSeverity01);
            if (float.IsNaN(s.AnalgesicRemainingSec) || float.IsInfinity(s.AnalgesicRemainingSec) || s.AnalgesicRemainingSec < 0f) s.AnalgesicRemainingSec = 0f;
            if (float.IsNaN(s.InfusionRemainingSec) || float.IsInfinity(s.InfusionRemainingSec) || s.InfusionRemainingSec < 0f) s.InfusionRemainingSec = 0f;

            if (float.IsNaN(s.BloodVolumeMl) || float.IsInfinity(s.BloodVolumeMl) || (s.BloodVolumeMl <= 0f && s.SystolicBp <= 0f))
            {
                s = HemodynamicsState.CreateHealthy();
            }

            // 1. Effective bleeding rate (exertion raises blood pressure & accelerates bleeding)
            float pressureFactor = SimMath.Clamp(s.SystolicBp / 120f, 0.30f, 1.15f);
            float exertMult = isExerting ? 1.18f : 1.0f;
            float totalBleed = (s.LimbBleedMlPerSec + s.TorsoBleedMlPerSec) * pressureFactor * exertMult;
            s.BloodVolumeMl = SimMath.Clamp(s.BloodVolumeMl - totalBleed * dt, 0f, HemodynamicsState.NormalBloodMl);

            // 2. IV Saline/Plasma infusion restores circulating volume smoothly
            if (s.InfusionRemainingSec > 0f)
            {
                float infuseDt = Math.Min(dt, s.InfusionRemainingSec);
                s.InfusionRemainingSec -= infuseDt;
                s.BloodVolumeMl = SimMath.Clamp(s.BloodVolumeMl + 28f * infuseDt, 0f, HemodynamicsState.NormalBloodMl);
            }

            // 3. Natural minor clotting if bleeding is very slow
            if (s.LimbBleedMlPerSec > 0f && s.LimbBleedMlPerSec < 2.2f)
                s.LimbBleedMlPerSec = Math.Max(0f, s.LimbBleedMlPerSec - 0.12f * dt);

            // 4. Pain decay & analgesic suppression
            if (s.AnalgesicRemainingSec > 0f)
            {
                s.AnalgesicRemainingSec = Math.Max(0f, s.AnalgesicRemainingSec - dt);
                s.PainLevel01 = Math.Max(0f, s.PainLevel01 - 0.08f * dt);
            }
            else
            {
                s.PainLevel01 = Math.Max(0f, s.PainLevel01 - 0.015f * dt);
            }

            // 5. Blood loss fraction & ATLS Shock Stage
            float lossFrac = SimMath.Clamp(1f - (s.BloodVolumeMl / HemodynamicsState.NormalBloodMl), 0f, 1f);
            if (lossFrac < 0.05f) s.Shock = ShockStage.None;
            else if (lossFrac < 0.15f) s.Shock = ShockStage.Stage1_Compensated;
            else if (lossFrac < 0.30f) s.Shock = ShockStage.Stage2_Decompensated;
            else if (lossFrac < 0.40f) s.Shock = ShockStage.Stage3_Critical;
            else s.Shock = ShockStage.Stage4_Terminal;

            // 6. Respiration / Pneumothorax / High Cervical Arrest -> SpO2
            if (s.SpinalLevel == SpinalInjuryLevel.CervicalHigh_C1_C4)
            {
                s.SpO2Percent = SimMath.Clamp(s.SpO2Percent - 18f * dt, 0f, 100f);
            }
            else if (s.PneumothoraxSeverity01 > 0.05f && !s.ChestSealApplied)
            {
                // Tension pneumothorax worsens over time unless vented with a Chest Seal
                s.PneumothoraxSeverity01 = Math.Min(1f, s.PneumothoraxSeverity01 + 0.018f * dt);
                float o2Drop = (1.6f + 4.8f * s.PneumothoraxSeverity01) * (isExerting ? 1.35f : 1.0f);
                s.SpO2Percent = SimMath.Clamp(s.SpO2Percent - o2Drop * dt, 35f, 99f);
            }
            else
            {
                float targetO2 = (s.ChestSealApplied && s.PneumothoraxSeverity01 <= 0.25f) ? 96.5f : (s.ChestSealApplied ? 95f : 99f);
                float recRate = s.ChestSealApplied ? (isExerting ? 3.6f : 5.2f) : 4.5f;
                s.SpO2Percent = SimMath.MoveTowards(s.SpO2Percent, targetO2, recRate * dt);
            }

            // 7. Blood Pressure (Systolic / Diastolic) & Heart Rate (compensatory tachycardia -> terminal bradycardia)
            float targetSys = 120f;
            float targetHr = 72f + s.PainLevel01 * 28f;
            if (lossFrac <= 0.15f)
            {
                targetSys = 120f - (lossFrac / 0.15f) * 8f;
                targetHr += (lossFrac / 0.15f) * 28f;
            }
            else if (lossFrac <= 0.30f)
            {
                float t = (lossFrac - 0.15f) / 0.15f;
                targetSys = 112f - t * 28f;
                targetHr += 28f + t * 38f;
            }
            else if (lossFrac <= 0.42f)
            {
                float t = (lossFrac - 0.30f) / 0.12f;
                targetSys = 84f - t * 34f;
                targetHr += 66f + t * 18f;
            }
            else
            {
                float t = SimMath.Clamp((lossFrac - 0.42f) / 0.20f, 0f, 1f);
                targetSys = 50f * (1f - t);
                targetHr = 154f * (1f - t * 0.78f); // Terminal bradycardia before arrest
            }

            float o2Penalty = SimMath.Clamp((92f - s.SpO2Percent) / 45f, 0f, 1f);
            targetSys = Math.Max(0f, targetSys - o2Penalty * 25f);

            float bpBoost = (s.InfusionRemainingSec > 0f && totalBleed < 3.0f) ? 1.25f : 1.0f;
            float lerpRate = SimMath.Clamp(dt * 2.5f * bpBoost, 0f, 1f);
            s.SystolicBp += (targetSys - s.SystolicBp) * lerpRate;
            s.DiastolicBp = SimMath.Clamp(s.SystolicBp * 0.65f, 0f, 100f);
            s.HeartRateBpm = SimMath.Clamp(s.HeartRateBpm + (targetHr - s.HeartRateBpm) * lerpRate, 0f, 185f);

            // 8. Consciousness & Fatal determination
            float targetConsc = 1f;
            if (s.SpinalLevel == SpinalInjuryLevel.CervicalHigh_C1_C4) targetConsc = 0f;
            else
            {
                if (s.SystolicBp < 78f) targetConsc -= SimMath.Clamp((78f - s.SystolicBp) / 42f, 0f, 1f);
                if (s.SpO2Percent < 82f) targetConsc -= SimMath.Clamp((82f - s.SpO2Percent) / 30f, 0f, 1f);
                targetConsc = SimMath.Clamp(targetConsc, 0f, 1f);
            }
            s.Consciousness01 = SimMath.MoveTowards(s.Consciousness01, targetConsc, 0.38f * dt);

            bool fatal = s.BloodVolumeMl <= 2200f
                || s.SpO2Percent <= 42f
                || s.SpinalLevel == SpinalInjuryLevel.CervicalHigh_C1_C4;
            bool unconscious = fatal || s.Consciousness01 < 0.25f;

            // 9. Derived combat performance modifiers
            float effectivePain = s.AnalgesicRemainingSec > 0f ? s.PainLevel01 * 0.30f : s.PainLevel01;
            float tremorDeg = effectivePain * 2.4f + ((int)s.Shock) * 0.85f + o2Penalty * 1.6f;
            float speedScale = 1f - ((int)s.Shock) * 0.14f - o2Penalty * 0.35f - effectivePain * 0.15f;
            if ((s.OpenFractureMask & (LimbMask.LeftLeg | LimbMask.RightLeg)) != 0)
            {
                bool splinted = ((s.OpenFractureMask & s.SplintMask) & (LimbMask.LeftLeg | LimbMask.RightLeg)) != 0;
                speedScale *= splinted ? 0.58f : 0.22f;
            }
            speedScale = SimMath.Clamp(speedScale, 0.12f, 1f);

            float tunnel = SimMath.Clamp(lossFrac * 1.45f + o2Penalty * 0.75f + (1f - s.Consciousness01) * 0.65f, 0f, 1f);

            return new PhysiologyOutput
            {
                Shock = s.Shock,
                AimTremorDeg = tremorDeg,
                MoveSpeedScale = speedScale,
                VisionTunnel01 = tunnel,
                IsUnconscious = unconscious,
                IsFatal = fatal,
                LegsParalyzed = s.SpinalLevel != SpinalInjuryLevel.None,
                ArmsParalyzed = s.SpinalLevel >= SpinalInjuryLevel.CervicalLow_C5_C7,
                MustDropWeapon = s.HandTendonSeveredRight || s.SpinalLevel >= SpinalInjuryLevel.CervicalLow_C5_C7 || unconscious
            };
        }

        public static bool IsHemodynamicallyStable(in HemodynamicsState s)
        {
            if (float.IsNaN(s.BloodVolumeMl) || float.IsInfinity(s.BloodVolumeMl)
                || float.IsNaN(s.SystolicBp) || float.IsInfinity(s.SystolicBp)
                || float.IsNaN(s.SpO2Percent) || float.IsInfinity(s.SpO2Percent)
                || float.IsNaN(s.LimbBleedMlPerSec) || float.IsInfinity(s.LimbBleedMlPerSec)
                || float.IsNaN(s.TorsoBleedMlPerSec) || float.IsInfinity(s.TorsoBleedMlPerSec))
                return false;
            return s.BloodVolumeMl >= 3800f
                && s.SystolicBp >= 95f
                && s.SpO2Percent >= 90f
                && s.LimbBleedMlPerSec < 2.0f
                && s.TorsoBleedMlPerSec < 2.0f;
        }
    }
}
