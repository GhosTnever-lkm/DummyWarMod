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
        public bool HasLegFracture;
        public bool HasChestTrauma;
        public bool TourniquetApplied;
        public bool Bandaged;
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
        public float ArterialRate { get; private set; }
        public float VenousRate { get; private set; }
        public float MinorRate { get; private set; }
        public float Pain { get; private set; }
        public float Shock { get; private set; }
        public float Concussion { get; private set; }
        public float LegDamage { get; private set; }
        public float ArmDamage { get; private set; }
        public bool HasChestTrauma { get; private set; }
        public bool TourniquetApplied { get; private set; }
        public bool Bandaged { get; private set; }
        public bool Stabilized { get; private set; }
        public bool IsDead { get; private set; }

        public void Reset()
        {
            BloodLostMl = 0f;
            ArterialRate = 0f;
            VenousRate = 0f;
            MinorRate = 0f;
            Pain = 0f;
            Shock = 0f;
            Concussion = 0f;
            LegDamage = 0f;
            ArmDamage = 0f;
            HasChestTrauma = false;
            TourniquetApplied = false;
            Bandaged = false;
            Stabilized = false;
            IsDead = false;
        }

        public WoundType InflictWound(WoundZoneKind zone, float energy, bool arterial, bool venous)
        {
            if (IsDead) return WoundType.None;
            float e = SimMath.Clamp(energy, 0.15f, 3.0f);
            Stabilized = false;
            Bandaged = false;

            WoundType primary = WoundType.MinorSoftTissue;

            if (arterial)
            {
                ArterialRate += 46f * e;
                primary = WoundType.ArterialBleed;
            }
            else if (venous)
            {
                VenousRate += 14f * e;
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
                    HasChestTrauma |= e > 0.55f;
                    Pain = SimMath.Clamp01(Pain + 0.45f * e);
                    Shock = SimMath.Clamp01(Shock + 0.30f * e);
                    if (!arterial && HasChestTrauma) primary = WoundType.ChestTrauma;
                    break;

                case WoundZoneKind.Abdomen:
                    Pain = SimMath.Clamp01(Pain + 0.40f * e);
                    Shock = SimMath.Clamp01(Shock + 0.25f * e);
                    VenousRate += 6f * e;
                    break;

                case WoundZoneKind.Leg:
                    LegDamage = SimMath.Clamp01(LegDamage + 0.48f * e);
                    Pain = SimMath.Clamp01(Pain + 0.38f * e);
                    if (!arterial && LegDamage >= 0.60f) primary = WoundType.LimbFracture;
                    break;

                case WoundZoneKind.Arm:
                    ArmDamage = SimMath.Clamp01(ArmDamage + 0.52f * e);
                    Pain = SimMath.Clamp01(Pain + 0.30f * e);
                    if (!arterial && ArmDamage >= 0.65f) primary = WoundType.LimbFracture;
                    break;
            }

            return primary;
        }

        public void SyncExternalBloodLoss(float externalBloodLostMl, bool dead)
        {
            if (externalBloodLostMl > BloodLostMl) BloodLostMl = externalBloodLostMl;
            if (dead) IsDead = true;
        }

        public void ApplyTourniquet()
        {
            TourniquetApplied = true;
            ArterialRate *= 0.12f;
            VenousRate *= 0.35f;
        }

        public void ApplyBandage()
        {
            Bandaged = true;
            VenousRate *= 0.15f;
            MinorRate = 0f;
            if (TourniquetApplied) ArterialRate = 0f;
            else ArterialRate *= 0.45f;
        }

        public void ApplyMedicTreatment(float fluidRestoreMl = 700f)
        {
            ApplyTourniquet();
            ApplyBandage();
            ArterialRate = 0f;
            VenousRate = 0f;
            MinorRate = 0f;
            HasChestTrauma = false;
            BloodLostMl = Math.Max(0f, BloodLostMl - fluidRestoreMl);
            Pain *= 0.25f;
            Shock *= 0.20f;
            LegDamage *= 0.45f;
            ArmDamage *= 0.45f;
            Stabilized = true;
        }

        public MedicalSnapshot Step(float dt, bool exposedToEnemy, bool inCover)
        {
            float pressure = SimMath.Clamp01(1f - BloodLostMl / 3500f);
            float bleedRate = IsDead ? 0f : (ArterialRate + VenousRate + MinorRate) * Math.Max(0.25f, pressure);

            if (dt > 0f && !IsDead)
            {
                BloodLostMl += bleedRate * dt;
                // Natural clotting slows very minor bleeding over time
                MinorRate = SimMath.MoveTowards(MinorRate, 0f, 0.18f * dt);
                Concussion = SimMath.MoveTowards(Concussion, 0f, 0.05f * dt);

                float bloodShock = SimMath.Clamp01((BloodLostMl - 650f) / 1700f);
                float targetShock = SimMath.Clamp01(bloodShock + (HasChestTrauma ? 0.25f : 0f) + Pain * 0.22f);
                Shock = SimMath.MoveTowards(Shock, targetShock, (targetShock > Shock ? 0.12f : 0.06f) * dt);

                if (Stabilized)
                {
                    Pain = SimMath.MoveTowards(Pain, 0f, 0.04f * dt);
                }

                if (BloodLostMl >= FatalBloodLossMl)
                {
                    IsDead = true;
                }
            }

            float mobility = 1f;
            if (IsDead || Shock > 0.85f) mobility = 0f;
            else
            {
                mobility *= SimMath.Lerp(1f, 0.35f, LegDamage);
                mobility *= SimMath.Lerp(1f, 0.55f, Shock);
                mobility *= SimMath.Lerp(1f, 0.72f, Pain);
            }

            EvacStatus status;
            if (IsDead)
                status = EvacStatus.Deceased;
            else if (Shock >= 0.72f || BloodLostMl >= 1750f)
                status = EvacStatus.CriticalUnconscious;
            else if ((LegDamage >= 0.65f || Shock >= 0.45f || ArterialRate > 8f) && (exposedToEnemy || !inCover))
                status = EvacStatus.NeedsCasevacDrag;
            else if (ArterialRate > 4f || HasChestTrauma || BloodLostMl >= 950f || LegDamage >= 0.65f)
                status = EvacStatus.NeedsMedicInCover;
            else if (bleedRate > 2.5f || Pain > 0.35f)
                status = EvacStatus.SelfAidNeeded;
            else
                status = EvacStatus.Fit;

            // Triage priority (0 = healthy, 100 = urgent salvageable arterial bleed / CASEVAC)
            float triage = 0f;
            if (!IsDead && status != EvacStatus.Fit)
            {
                triage += ArterialRate > 5f ? 45f : 0f;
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
                Shock = Shock,
                Concussion = Concussion,
                LegDamage = LegDamage,
                ArmDamage = ArmDamage,
                HasArterialBleed = ArterialRate > 4f,
                HasLegFracture = LegDamage >= 0.60f,
                HasChestTrauma = HasChestTrauma,
                TourniquetApplied = TourniquetApplied,
                Bandaged = Bandaged,
                Stabilized = Stabilized,
                MobilityMultiplier = mobility,
                AimPenaltyDeg = ArmDamage * 3.5f + Concussion * 4.0f + Pain * 2.2f,
                TriagePriority = triage,
                Status = status
            };
        }
    }
}
