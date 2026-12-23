using System;

namespace DummyWarMod.Simulation
{
    public enum WoundZoneKind
    {
        Head = 0,
        Chest = 1,
        Abdomen = 2,
        Arm = 3,
        Leg = 4
    }

    public enum WoundType
    {
        None = 0,
        MinorSoftTissue = 1,
        VenousBleed = 2,
        ArterialBleed = 3,
        LimbFracture = 4,
        ChestTrauma = 5,
        Concussion = 6
    }

    public enum FieldTriageAction
    {
        None = 0,
        Analgesic = 1,
        Splint = 2,
        ChestSealOrDecompress = 3,
        TourniquetOrPacking = 4
    }

    public enum EvacStatus
    {
        Fit = 0,
        SelfAidNeeded = 1,
        NeedsMedicInCover = 2,
        NeedsCasevacDrag = 3,
        CriticalUnconscious = 4,
        Deceased = 5
    }

    public struct MedicalSnapshot
    {
        public float BloodLostMl;
        public float BleedRateMlPerSec;
        public float Pain;                 // 0..1
        public float Shock;                // 0..1
        public float Concussion;           // 0..1
        public float LegDamage;            // 0..1 (causes limping / inability to sprint)
        public float ArmDamage;            // 0..1 (causes aim tremor)
        public bool HasArterialBleed;
        public bool HasUncontrolledArterialBleed;
        public bool HasLegFracture;
        public bool HasChestTrauma;
        public bool HasTensionPneumothorax;
        public bool TourniquetApplied;
        public bool Bandaged;
        public bool ChestSealApplied;
        public bool SplintApplied;
        public float Analgesia;            // 0..1 active analgesic effect
        public float EffectivePain;        // 0..1 felt pain after analgesia
        public bool Stabilized;
        public bool NeedsCasevacDrag;      // True if exposed casualty cannot self-evac (includes exposed CriticalUnconscious)
        public float EstimatedSecondsToDeath; // Finite upper-bounded estimate (9999f when not actively bleeding)
        public float MobilityMultiplier;   // 0..1
        public float AimPenaltyDeg;
        public float TriagePriority;       // 0..100, higher = more urgent for medic/CASEVAC
        public EvacStatus Status;
    }

    public struct CasevacEvalInput
    {
        public MedicalSnapshot CasualtyMedical;
        public bool VanillaNeedsRescue;
        public bool CasualtyInCover;
        public bool CasualtyIsCaptive;
        public bool CasualtyAlreadyDragged;
        public float DistanceM;
        public float BaseRescueRadiusM;
        public bool RescuerIsMedic;
        public float RescuerSuppression;
        public float RescuerSeverity;
    }

    /// <summary>
    /// Pure simulation model for differentiated battlefield injuries, progressive bleeding,
    /// limb fractures, shock, triage priority, and CASEVAC evacuation decisions.
    /// Complements DummyWar's Physiology & WoundBleeding with tactical medical behavior.
    /// </summary>
    public sealed class MedicalModel
    {
        public const float TotalBloodMl = 5000f;
        public const float FatalBloodLossMl = 2700f;
        public const float LegFractureThreshold = 0.60f;
        public const float ArmFractureThreshold = 0.65f;

        public float BloodLostMl { get; private set; }
        public float ExtremityArterialRate { get; private set; }
        public float TorsoArterialRate { get; private set; }
        public float ArterialRate => ExtremityArterialRate + TorsoArterialRate;
        public float ExtremityVenousRate { get; private set; }
        public float TorsoVenousRate { get; private set; }
        public float VenousRate => ExtremityVenousRate + TorsoVenousRate;
        public float MinorRate { get; private set; }
        public float Pain { get; private set; }
        public float Shock { get; private set; }
        public float Concussion { get; private set; }
        public float LegDamage { get; private set; }
        public float ArmDamage { get; private set; }
        public bool HasChestTrauma { get; private set; }
        public bool HasTensionPneumothorax { get; private set; }
        public float ChestTraumaSeverity { get; private set; }
        public bool TourniquetApplied { get; private set; }
        public bool Bandaged { get; private set; }
        public bool ChestSealApplied { get; private set; }
        public bool SplintApplied { get; private set; }
        public float Analgesia { get; private set; }
        public bool Stabilized { get; private set; }
        public bool IsDead { get; private set; }

        public bool HasUncontrolledArterialBleed =>
            !IsDead && (TorsoArterialRate > 4f || (ExtremityArterialRate > 4f && !TourniquetApplied));

        private static float SanitizePositive(float v) =>
            (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) ? 0f : v;

        private static float SanitizeUnit(float v, float fallback) =>
            (float.IsNaN(v) || float.IsInfinity(v)) ? fallback : SimMath.Clamp01(v);

        private static float SanitizeEnergy(float energy) =>
            (float.IsNaN(energy) || float.IsInfinity(energy)) ? 0.5f : SimMath.Clamp(energy, 0.15f, 3.0f);

        public void Reset()
        {
            BloodLostMl = 0f;
            ExtremityArterialRate = 0f;
            TorsoArterialRate = 0f;
            ExtremityVenousRate = 0f;
            TorsoVenousRate = 0f;
            MinorRate = 0f;
            Pain = 0f;
            Shock = 0f;
            Concussion = 0f;
            LegDamage = 0f;
            ArmDamage = 0f;
            HasChestTrauma = false;
            HasTensionPneumothorax = false;
            ChestTraumaSeverity = 0f;
            TourniquetApplied = false;
            Bandaged = false;
            ChestSealApplied = false;
            SplintApplied = false;
            Analgesia = 0f;
            Stabilized = false;
            IsDead = false;
        }

        public WoundType InflictWound(WoundZoneKind zone, float energy, bool arterial, bool venous)
        {
            energy = SimMath.Sanitize(energy);
            if (IsDead) return WoundType.None;
            float e = SanitizeEnergy(energy);
            Stabilized = false;
            Bandaged = false;

            bool isExtremity = zone == WoundZoneKind.Leg || zone == WoundZoneKind.Arm;
            WoundType primary = WoundType.MinorSoftTissue;

            if (arterial)
            {
                if (isExtremity)
                {
                    ExtremityArterialRate += 46f * e;
                    // A new extremity arterial bleed is NOT covered by a previously applied tourniquet
                    TourniquetApplied = false;
                }
                else
                {
                    TorsoArterialRate += 46f * e;
                }
                primary = WoundType.ArterialBleed;
            }
            else if (venous)
            {
                if (isExtremity)
                    ExtremityVenousRate += 14f * e;
                else
                    TorsoVenousRate += 14f * e;
                primary = WoundType.VenousBleed;
            }
            else
            {
                MinorRate += 4.5f * e;
            }

            switch (zone)
            {
                case WoundZoneKind.Head:
                    Concussion = SimMath.Clamp01(Concussion + 0.55f * e);
                    Pain = SimMath.Clamp01(Pain + 0.35f * e);
                    if (e > 1.35f) IsDead = true;
                    else if (!arterial) primary = WoundType.Concussion;
                    break;

                case WoundZoneKind.Chest:
                    if (e > 0.55f)
                    {
                        HasChestTrauma = true;
                        ChestSealApplied = false;
                        ChestTraumaSeverity = SimMath.Clamp01(SimMath.Max(ChestTraumaSeverity, 0.50f) + 0.15f * e);
                    }
                    Pain = SimMath.Clamp01(Pain + 0.45f * e);
                    Shock = SimMath.Clamp01(Shock + 0.30f * e);
                    if (!arterial && HasChestTrauma) primary = WoundType.ChestTrauma;
                    break;

                case WoundZoneKind.Abdomen:
                    Pain = SimMath.Clamp01(Pain + 0.40f * e);
                    Shock = SimMath.Clamp01(Shock + 0.25f * e);
                    TorsoVenousRate += 6f * e;
                    break;

                case WoundZoneKind.Leg:
                    LegDamage = SimMath.Clamp01(LegDamage + 0.48f * e);
                    Pain = SimMath.Clamp01(Pain + 0.38f * e);
                    if (LegDamage >= LegFractureThreshold)
                    {
                        SplintApplied = false;
                        if (!arterial) primary = WoundType.LimbFracture;
                    }
                    break;

                case WoundZoneKind.Arm:
                    ArmDamage = SimMath.Clamp01(ArmDamage + 0.52f * e);
                    Pain = SimMath.Clamp01(Pain + 0.30f * e);
                    if (ArmDamage >= ArmFractureThreshold)
                    {
                        SplintApplied = false;
                        if (!arterial) primary = WoundType.LimbFracture;
                    }
                    break;
            }

            return primary;
        }

        public void SyncExternalBloodLoss(float externalBloodLostMl, bool dead)
        {
            externalBloodLostMl = SimMath.Sanitize(externalBloodLostMl);
            float safeExt = SanitizePositive(externalBloodLostMl);
            if (safeExt > BloodLostMl) BloodLostMl = SimMath.Min(TotalBloodMl, safeExt);
            if (dead || BloodLostMl >= FatalBloodLossMl) IsDead = true;
        }

        private void TryAutoStabilize()
        {
            if (IsDead) return;
            if (ArterialRate <= 2.0f && VenousRate <= 2.5f && !HasChestTrauma && !HasTensionPneumothorax
                && BloodLostMl < 1400f && Shock < 0.55f)
            {
                Stabilized = true;
            }
        }

        public void ApplyTourniquet()
        {
            if (IsDead) return;
            // Tourniquets physically occlude extremity (arm/leg) hemorrhage only, not chest/abdomen/head arteries
            bool hasExtremityInjury = ExtremityArterialRate > 0f || ExtremityVenousRate > 0f || LegDamage > 0f || ArmDamage > 0f;
            if (!hasExtremityInjury && TorsoArterialRate > 0f)
                return;

            TourniquetApplied = true;
            if (ExtremityArterialRate > 0f)
            {
                // Commutative with ApplyBandage(): tourniquet + bandage achieves full limb arterial hemostasis
                ExtremityArterialRate = Bandaged ? 0f : SimMath.Min(ExtremityArterialRate * 0.04f, 1.8f);
            }
            ExtremityVenousRate *= 0.25f;
            TryAutoStabilize();
        }

        public void ApplyBandage()
        {
            if (IsDead) return;
            Bandaged = true;
            MinorRate = 0f;
            ExtremityVenousRate *= 0.15f;
            TorsoVenousRate *= 0.20f;

            if (TourniquetApplied)
                ExtremityArterialRate = 0f;
            else
                ExtremityArterialRate *= 0.45f;

            // Hemostatic gauze packing slows non-extremity arterial bleed (cannot be tourniqueted)
            TorsoArterialRate = TorsoArterialRate <= 2.0f ? 0f : TorsoArterialRate * 0.40f;
            TryAutoStabilize();
        }

        /// <summary>
        /// Vented occlusive chest seal for open sucking chest wounds (MedSeal).
        /// Stops open pneumothorax progression; already-developed tension pneumothorax still requires needle decompression.
        /// </summary>
        public void ApplyChestSeal()
        {
            if (IsDead) return;
            ChestSealApplied = true;
            MinorRate = 0f;
            TorsoVenousRate *= 0.45f;
            Pain *= 0.80f;

            if (!HasTensionPneumothorax)
            {
                HasChestTrauma = false;
                ChestTraumaSeverity = 0f;
            }
            else
            {
                ChestTraumaSeverity = SimMath.Min(ChestTraumaSeverity, 0.70f);
            }
            TryAutoStabilize();
        }

        /// <summary>
        /// Thoracic needle decompression for tension pneumothorax (MedNeedle).
        /// Relieves intrathoracic pressure and shock without transfusing fluid or treating limb wounds.
        /// </summary>
        public void ApplyNeedleDecompression()
        {
            if (IsDead) return;
            HasTensionPneumothorax = false;
            HasChestTrauma = false;
            ChestTraumaSeverity = 0f;
            Shock *= 0.60f;
            Pain *= 0.78f;
            TryAutoStabilize();
        }

        /// <summary>
        /// Immobilizes fractured leg/arm with a field splint (MedSplint).
        /// Clears acute fracture crisis while preserving realistic post-splint limp/imprecision.
        /// </summary>
        public void ApplySplint()
        {
            if (IsDead) return;
            SplintApplied = true;
            if (LegDamage > 0f)
                LegDamage = SimMath.Min(LegDamage * 0.55f, 0.48f);
            if (ArmDamage > 0f)
                ArmDamage = SimMath.Min(ArmDamage * 0.55f, 0.45f);
            Pain *= 0.72f;
            TryAutoStabilize();
        }

        /// <summary>
        /// Administers battlefield analgesic/morphine auto-injector (MedInject / self-aid injector).
        /// Reduces felt pain, aim tremor, and pain-driven shock without stopping bleeding or healing fractures.
        /// </summary>
        public void ApplyAnalgesic(float potency = 0.70f)
        {
            potency = SimMath.Sanitize(potency);
            if (IsDead) return;
            float p = SanitizeUnit(potency, 0.70f);
            Analgesia = SimMath.Max(Analgesia, p);
            Pain *= (1f - 0.55f * p);
        }

        /// <summary>
        /// Restores intravascular blood/fluid volume (MedTransfusion) without magically sealing chest wounds or splinting limbs.
        /// </summary>
        public void ApplyFluidResuscitation(float volumeMl = 750f)
        {
            volumeMl = SimMath.Sanitize(volumeMl);
            if (IsDead) return;
            float restore = SanitizePositive(volumeMl);
            BloodLostMl = SimMath.Max(0f, BloodLostMl - restore);
            Shock *= HasUncontrolledArterialBleed ? 0.75f : 0.45f;
            TryAutoStabilize();
        }

        /// <summary>
        /// Registers blunt helmet-deflection or blast-overpressure concussion into the medical model.
        /// </summary>
        public void ApplyConcussion(float intensity01)
        {
            intensity01 = SimMath.Sanitize(intensity01);
            if (IsDead) return;
            float amt = SanitizeUnit(intensity01, 0f);
            if (amt <= 0f) return;
            Concussion = SimMath.Clamp01(Concussion + amt * 0.75f);
            Pain = SimMath.Clamp01(Pain + amt * 0.18f);
        }

        public void ApplyMedicTreatment(float fluidRestoreMl = 700f)
        {
            fluidRestoreMl = SimMath.Sanitize(fluidRestoreMl);
            if (IsDead) return;
            float restore = SanitizePositive(fluidRestoreMl);
            ApplyTourniquet();
            ApplyBandage();
            ExtremityArterialRate = 0f;
            TorsoArterialRate = 0f;
            ExtremityVenousRate = 0f;
            TorsoVenousRate = 0f;
            MinorRate = 0f;
            HasChestTrauma = false;
            HasTensionPneumothorax = false;
            ChestTraumaSeverity = 0f;
            ChestSealApplied = true;
            SplintApplied = true;
            BloodLostMl = SimMath.Max(0f, BloodLostMl - restore);
            Pain *= 0.25f;
            Shock *= 0.20f;
            LegDamage *= 0.45f;
            ArmDamage *= 0.45f;
            Stabilized = true;
        }

        public MedicalSnapshot Step(float dt, bool exposedToEnemy, bool inCover)
        {
            dt = SimMath.SafeDt(dt);
            float safeDt = SanitizePositive(dt);
            BloodLostMl = SimMath.Clamp(SimMath.Sanitize(BloodLostMl, 0f), 0f, TotalBloodMl);
            ExtremityArterialRate = SanitizePositive(ExtremityArterialRate);
            TorsoArterialRate = SanitizePositive(TorsoArterialRate);
            ExtremityVenousRate = SanitizePositive(ExtremityVenousRate);
            TorsoVenousRate = SanitizePositive(TorsoVenousRate);
            MinorRate = SanitizePositive(MinorRate);
            Pain = SimMath.Clamp01(SimMath.Sanitize(Pain, 0f));
            Shock = SimMath.Clamp01(SimMath.Sanitize(Shock, 0f));
            Concussion = SimMath.Clamp01(SimMath.Sanitize(Concussion, 0f));
            LegDamage = SimMath.Clamp01(SimMath.Sanitize(LegDamage, 0f));
            ArmDamage = SimMath.Clamp01(SimMath.Sanitize(ArmDamage, 0f));
            ChestTraumaSeverity = SimMath.Clamp01(SimMath.Sanitize(ChestTraumaSeverity, 0f));
            Analgesia = SimMath.Clamp01(SimMath.Sanitize(Analgesia, 0f));
            float pressure = SimMath.Clamp01(1f - BloodLostMl / 3500f);
            float arterialTotal = ArterialRate;
            float venousTotal = VenousRate;
            float bleedRate = IsDead ? 0f : (arterialTotal + venousTotal + MinorRate) * SimMath.Max(0.25f, pressure);

            if (safeDt > 0f && !IsDead)
            {
                BloodLostMl = SimMath.Min(TotalBloodMl, BloodLostMl + bleedRate * safeDt);
                // Natural clotting slows very minor bleeding over time
                MinorRate = SimMath.MoveTowards(MinorRate, 0f, 0.18f * safeDt);
                // Residual low-flow venous ooze under a bandage and tourniquet ooze clot gradually
                if (Bandaged)
                {
                    if (ExtremityVenousRate > 0f && ExtremityVenousRate <= 4.0f)
                        ExtremityVenousRate = SimMath.MoveTowards(ExtremityVenousRate, 0f, 0.12f * safeDt);
                    if (TorsoVenousRate > 0f && TorsoVenousRate <= 4.0f)
                        TorsoVenousRate = SimMath.MoveTowards(TorsoVenousRate, 0f, 0.10f * safeDt);
                }
                if (TourniquetApplied && ExtremityArterialRate > 0f && ExtremityArterialRate <= 2.0f)
                {
                    ExtremityArterialRate = SimMath.MoveTowards(ExtremityArterialRate, 0f, 0.06f * safeDt);
                }

                // Unsealed open chest trauma progressively builds intrathoracic pressure toward tension pneumothorax
                if (HasChestTrauma && !ChestSealApplied)
                {
                    ChestTraumaSeverity = SimMath.MoveTowards(ChestTraumaSeverity, 1.0f, 0.006f * safeDt);
                    if (ChestTraumaSeverity >= 0.85f)
                        HasTensionPneumothorax = true;
                }

                Concussion = SimMath.MoveTowards(Concussion, 0f, 0.05f * safeDt);
                Analgesia = SimMath.MoveTowards(Analgesia, 0f, 0.005f * safeDt);

                arterialTotal = ArterialRate;
                float feltPainStep = Pain * (1f - 0.50f * Analgesia);
                float bloodShock = SimMath.Clamp01((BloodLostMl - 650f) / 1700f);
                float chestShock = HasTensionPneumothorax
                    ? 0.36f
                    : (HasChestTrauma ? 0.25f : 0f);
                float acuteArterialShock = (HasUncontrolledArterialBleed && arterialTotal > 25f) ? 0.08f : 0f;
                float targetShock = SimMath.Clamp01(bloodShock + chestShock + acuteArterialShock + feltPainStep * 0.22f);
                Shock = SimMath.MoveTowards(Shock, targetShock, (targetShock > Shock ? 0.12f : 0.06f) * safeDt);

                if (Stabilized)
                {
                    Pain = SimMath.MoveTowards(Pain, 0f, 0.04f * safeDt);
                }
                else if (bleedRate < 0.5f && !HasChestTrauma && LegDamage < LegFractureThreshold && ArmDamage < ArmFractureThreshold)
                {
                    // Controlled minor wounds gradually subside instead of trapping soldiers in SelfAidNeeded forever
                    float painFloor = SimMath.Max(TourniquetApplied ? 0.16f : 0f, SimMath.Max(LegDamage, ArmDamage) * 0.20f);
                    if (Pain > painFloor)
                        Pain = SimMath.MoveTowards(Pain, painFloor, 0.012f * safeDt);
                }

                if (BloodLostMl >= FatalBloodLossMl)
                {
                    IsDead = true;
                }
            }

            arterialTotal = ArterialRate;
            venousTotal = VenousRate;
            if (IsDead)
            {
                bleedRate = 0f;
            }
            else
            {
                pressure = SimMath.Clamp01(1f - BloodLostMl / 3500f);
                bleedRate = (arterialTotal + venousTotal + MinorRate) * SimMath.Max(0.25f, pressure);
            }

            float effectivePain = Pain * (1f - 0.50f * Analgesia);
            bool hasLegFracture = LegDamage >= LegFractureThreshold;
            bool exposedOrOpen = exposedToEnemy || !inCover;

            EvacStatus status;
            if (IsDead)
                status = EvacStatus.Deceased;
            else if (Shock >= 0.72f || BloodLostMl >= 1750f)
                status = EvacStatus.CriticalUnconscious;
            else if ((hasLegFracture || Shock >= 0.45f || arterialTotal > 8f || HasChestTrauma || (!Stabilized && BloodLostMl >= 1100f)) && exposedOrOpen)
                status = EvacStatus.NeedsCasevacDrag;
            else if (arterialTotal > 4f || HasChestTrauma || (!Stabilized && BloodLostMl >= 950f) || (Stabilized && BloodLostMl >= 1350f) || hasLegFracture || venousTotal >= 10f)
                status = EvacStatus.NeedsMedicInCover;
            else if (bleedRate > 2.5f || effectivePain > 0.35f)
                status = EvacStatus.SelfAidNeeded;
            else
                status = EvacStatus.Fit;

            bool needsCasevacDrag = !IsDead
                && (status == EvacStatus.NeedsCasevacDrag
                    || (status == EvacStatus.CriticalUnconscious && exposedOrOpen));

            float mobility = 1f;
            if (IsDead || status == EvacStatus.CriticalUnconscious || Shock > 0.85f)
            {
                mobility = 0f;
            }
            else
            {
                mobility *= SimMath.Lerp(1f, 0.35f, LegDamage);
                mobility *= SimMath.Lerp(1f, 0.55f, Shock);
                mobility *= SimMath.Lerp(1f, 0.72f, effectivePain);
            }

            // Triage priority (0 = healthy/dead, 100 = urgent salvageable arterial bleed / exposed critical CASEVAC)
            float triage = 0f;
            if (!IsDead && status != EvacStatus.Fit)
            {
                if (arterialTotal > 4f)
                    triage += HasUncontrolledArterialBleed ? 48f : 32f;
                if (venousTotal > 3f)
                    triage += SimMath.Clamp(venousTotal * 1.1f, 0f, 24f);
                if (HasTensionPneumothorax)
                    triage += 34f;
                else if (HasChestTrauma)
                    triage += 24f;

                bool stableLowBleed = Stabilized && bleedRate < 0.5f;
                triage += SimMath.Clamp01(BloodLostMl / 2000f) * (stableLowBleed ? 10f : 26f);
                triage += hasLegFracture ? 16f : 0f;
                triage += needsCasevacDrag ? 18f : 0f;
                triage += status == EvacStatus.CriticalUnconscious ? 16f : 0f;

                if (status == EvacStatus.SelfAidNeeded && triage < 6f)
                    triage = 6f;

                if (stableLowBleed && !HasChestTrauma && !HasTensionPneumothorax && !hasLegFracture && !needsCasevacDrag)
                    triage = SimMath.Min(triage, 18f);

                triage = SimMath.Clamp(triage, 0f, 100f);
            }

            float estTimeToDeath = IsDead
                ? 0f
                : (bleedRate > 0.05f
                    ? SimMath.Clamp((FatalBloodLossMl - BloodLostMl) / bleedRate, 0f, 9999f)
                    : 9999f);

            return new MedicalSnapshot
            {
                BloodLostMl = BloodLostMl,
                BleedRateMlPerSec = bleedRate,
                Pain = Pain,
                EffectivePain = effectivePain,
                Shock = Shock,
                Concussion = Concussion,
                LegDamage = LegDamage,
                ArmDamage = ArmDamage,
                HasArterialBleed = arterialTotal > 4f,
                HasUncontrolledArterialBleed = HasUncontrolledArterialBleed,
                HasLegFracture = hasLegFracture,
                HasChestTrauma = HasChestTrauma,
                HasTensionPneumothorax = HasTensionPneumothorax,
                TourniquetApplied = TourniquetApplied,
                Bandaged = Bandaged,
                ChestSealApplied = ChestSealApplied,
                SplintApplied = SplintApplied,
                Analgesia = Analgesia,
                Stabilized = Stabilized,
                NeedsCasevacDrag = needsCasevacDrag,
                EstimatedSecondsToDeath = estTimeToDeath,
                MobilityMultiplier = mobility,
                AimPenaltyDeg = ArmDamage * 3.5f + Concussion * 4.0f + effectivePain * 2.2f + Shock * 1.8f,
                TriagePriority = triage,
                Status = status
            };
        }

        /// <summary>
        /// Pure-simulation CASEVAC rescue candidate scorer for Patch_CombatBrain_FindCasualty.
        /// Returns 0 if the candidate should not be dragged; otherwise returns a positive priority score.
        /// Accounts for exposed CriticalUnconscious casualties, medic vs rifleman range/suppression tolerance,
        /// and avoids dropping valid urgent rescues beyond 18m.
        /// </summary>
        public static float EvaluateCasevacScore(in CasevacEvalInput inp)
        {
            if (inp.CasualtyMedical.Status == EvacStatus.Deceased
                || inp.CasualtyInCover
                || inp.CasualtyIsCaptive
                || inp.CasualtyAlreadyDragged)
            {
                return 0f;
            }

            if (!inp.VanillaNeedsRescue && !inp.CasualtyMedical.NeedsCasevacDrag)
                return 0f;

            float dist = SanitizePositive(inp.DistanceM);
            float baseRad = SanitizePositive(inp.BaseRescueRadiusM);
            float supp = SanitizeUnit(inp.RescuerSuppression, 0f);
            float sev = SanitizeUnit(inp.RescuerSeverity, 0f);

            if (sev > (inp.RescuerIsMedic ? 0.42f : 0.35f))
                return 0f;

            float triage = SanitizePositive(inp.CasualtyMedical.TriagePriority);
            float maxSupp = (inp.RescuerIsMedic ? 0.78f : 0.68f) + (triage >= 75f ? 0.08f : 0f);
            if (supp > maxSupp)
                return 0f;

            float maxRadius = inp.RescuerIsMedic ? SimMath.Max(baseRad, 38f) : SimMath.Max(baseRad, 30f);
            if (dist > maxRadius)
                return 0f;

            float effectiveTriage = SimMath.Max(32f, triage);
            float roleBonus = inp.RescuerIsMedic ? 12f : 0f;
            float unconsciousBonus = inp.CasualtyMedical.Status == EvacStatus.CriticalUnconscious ? 8f : 0f;
            float distPenalty = dist * (inp.RescuerIsMedic ? 0.65f : 0.85f);
            float suppPenalty = supp * 14f;

            float score = effectiveTriage + roleBonus + unconsciousBonus - distPenalty - suppPenalty;
            return score > 0f ? score : 0f;
        }

        /// <summary>
        /// Strict clinical priority for field triage:
        /// arterial bleed > tension pneumothorax/chest trauma > fracture > analgesia.
        /// </summary>
        public static FieldTriageAction GetNextTriageAction(in MedicalSnapshot snap)
        {
            if (snap.Status == EvacStatus.Deceased) return FieldTriageAction.None;
            if (snap.HasUncontrolledArterialBleed) return FieldTriageAction.TourniquetOrPacking;
            if (snap.HasTensionPneumothorax || (snap.HasChestTrauma && !snap.ChestSealApplied))
                return FieldTriageAction.ChestSealOrDecompress;
            if (snap.HasLegFracture && !snap.SplintApplied) return FieldTriageAction.Splint;
            float effPain = SanitizeUnit(snap.EffectivePain, 0f);
            float analg = SanitizeUnit(snap.Analgesia, 0f);
            if (effPain > 0.35f && analg < 0.25f) return FieldTriageAction.Analgesic;
            return FieldTriageAction.None;
        }

        /// <summary>
        /// Checks whether an applied tourniquet/bandage/chest seal remains mechanically stable during CASEVAC drag.
        /// </summary>
        public static bool IsTreatmentStableDuringCasevac(in MedicalSnapshot snap, float dragSpeedMs, float dragRoughness01)
        {
            if (snap.Status == EvacStatus.Deceased) return true;
            if (snap.HasUncontrolledArterialBleed) return false;
            if (snap.HasTensionPneumothorax && !snap.ChestSealApplied) return false;

            float speed = SanitizePositive(dragSpeedMs);
            float rough = SanitizeUnit(dragRoughness01, 0f);
            float stress = speed * 0.28f + rough * 0.55f;

            if (snap.TourniquetApplied && snap.Bandaged) return stress <= 1.15f;
            if (snap.Bandaged || snap.TourniquetApplied) return stress <= 0.85f;
            if (snap.ChestSealApplied) return stress <= 1.05f;
            return stress <= 0.70f;
        }

        /// <summary>
        /// Ordered triage urgency score reflecting:
        /// arterial bleed > tension pneumothorax > fracture > analgesia.
        /// </summary>
        public static float ComputeTriageUrgencyScore(in MedicalSnapshot snap)
        {
            if (snap.Status == EvacStatus.Deceased || snap.Status == EvacStatus.Fit) return 0f;
            switch (GetNextTriageAction(in snap))
            {
                case FieldTriageAction.TourniquetOrPacking:
                    return 95f + SimMath.Clamp(SanitizePositive(snap.BleedRateMlPerSec) * 0.1f, 0f, 5f);
                case FieldTriageAction.ChestSealOrDecompress:
                    return snap.HasTensionPneumothorax ? 86f : 78f;
                case FieldTriageAction.Splint:
                    return 52f + SimMath.Clamp(SanitizeUnit(snap.LegDamage, 0f) * 10f, 0f, 10f);
                case FieldTriageAction.Analgesic:
                    return 24f + SimMath.Clamp(SanitizeUnit(snap.EffectivePain, 0f) * 16f, 0f, 16f);
                default:
                    return SimMath.Clamp(SanitizePositive(snap.TriagePriority), 0f, 20f);
            }
        }
    }
}
