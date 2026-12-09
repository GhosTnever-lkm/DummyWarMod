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
        public float MobilityMultiplier;   // 0..1
        public float AimPenaltyDeg;
        public float TriagePriority;       // Higher = more urgent for medic/CASEVAC
        public EvacStatus Status;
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
                    if (LegDamage >= 0.60f)
                    {
                        SplintApplied = false;
                        if (!arterial) primary = WoundType.LimbFracture;
                    }
                    break;

                case WoundZoneKind.Arm:
                    ArmDamage = SimMath.Clamp01(ArmDamage + 0.52f * e);
                    Pain = SimMath.Clamp01(Pain + 0.30f * e);
                    if (ArmDamage >= 0.65f)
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
            if (IsDead) return;
            float amt = SanitizeUnit(intensity01, 0f);
            if (amt <= 0f) return;
            Concussion = SimMath.Clamp01(Concussion + amt * 0.75f);
            Pain = SimMath.Clamp01(Pain + amt * 0.18f);
        }

        public void ApplyMedicTreatment(float fluidRestoreMl = 700f)
        {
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
            float safeDt = SanitizePositive(dt);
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
                else if (bleedRate < 0.5f && !HasChestTrauma && LegDamage < 0.60f && ArmDamage < 0.65f)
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
            if (IsDead)
            {
                bleedRate = 0f;
            }
            else
            {
                pressure = SimMath.Clamp01(1f - BloodLostMl / 3500f);
                bleedRate = (arterialTotal + VenousRate + MinorRate) * SimMath.Max(0.25f, pressure);
            }

            float effectivePain = Pain * (1f - 0.50f * Analgesia);

            float mobility = 1f;
            if (IsDead || Shock > 0.85f) mobility = 0f;
            else
            {
                mobility *= SimMath.Lerp(1f, 0.35f, LegDamage);
                mobility *= SimMath.Lerp(1f, 0.55f, Shock);
                mobility *= SimMath.Lerp(1f, 0.72f, effectivePain);
            }

            EvacStatus status;
            if (IsDead)
                status = EvacStatus.Deceased;
            else if (Shock >= 0.72f || BloodLostMl >= 1750f)
                status = EvacStatus.CriticalUnconscious;
            else if ((LegDamage >= 0.65f || Shock >= 0.45f || arterialTotal > 8f) && (exposedToEnemy || !inCover))
                status = EvacStatus.NeedsCasevacDrag;
            else if (arterialTotal > 4f || HasChestTrauma || BloodLostMl >= 950f || LegDamage >= 0.65f)
                status = EvacStatus.NeedsMedicInCover;
            else if (bleedRate > 2.5f || effectivePain > 0.35f)
                status = EvacStatus.SelfAidNeeded;
            else
                status = EvacStatus.Fit;

            // Triage priority (0 = healthy, 100 = urgent salvageable arterial bleed / CASEVAC)
            float triage = 0f;
            if (!IsDead && status != EvacStatus.Fit)
            {
                triage += arterialTotal > 5f ? 45f : 0f;
                triage += HasChestTrauma ? 25f : 0f;
                triage += SimMath.Clamp01(BloodLostMl / 2000f) * 30f;
                triage += status == EvacStatus.NeedsCasevacDrag ? 22f : 0f;
                triage += status == EvacStatus.CriticalUnconscious ? 18f : 0f;
            }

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
                HasLegFracture = LegDamage >= 0.60f,
                HasChestTrauma = HasChestTrauma,
                HasTensionPneumothorax = HasTensionPneumothorax,
                TourniquetApplied = TourniquetApplied,
                Bandaged = Bandaged,
                ChestSealApplied = ChestSealApplied,
                SplintApplied = SplintApplied,
                Analgesia = Analgesia,
                Stabilized = Stabilized,
                MobilityMultiplier = mobility,
                AimPenaltyDeg = ArmDamage * 3.5f + Concussion * 4.0f + effectivePain * 2.2f + Shock * 1.8f,
                TriagePriority = triage,
                Status = status
            };
        }
    }
}
