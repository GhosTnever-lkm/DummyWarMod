using System;

namespace DummyWarMod.Simulation
{
    public enum VehicleTypeId : byte
    {
        Tank_T72B3 = 0,
        APC_BTR82A = 1,
        IFV_BMP2M = 2,
        ArmoredCar_TigrM = 3,
        Guntruck_UralZU23 = 4
    }

    public enum ArmorFace : byte
    {
        Front = 0,
        Side = 1,
        Rear = 2,
        Roof = 3
    }

    public struct VehicleSpec
    {
        public VehicleTypeId TypeId;
        public string DisplayNameRu;
        public string ModelKey;          // Matches Models/<ModelKey>.obj (falls back to detailed procedural hull if missing)
        public float MaxHp;
        public float MassTons;
        public float MaxSpeedMps;
        public float TurnRateDegPerSec;
        public float FrontArmorMm;
        public float SideArmorMm;
        public float RearArmorMm;
        public float RoofArmorMm;
        public float CannonCaliberMm;
        public float CannonFireIntervalSec;
        public float CannonSplashRadius;
        public float CannonBlastPower;
        public float CannonMuzzleSpeed;
        public float RamDestructionPower;
        public float TurretPivotY;
        public float BarrelLength;
        public bool HasTurret;
    }

    public struct VehicleDamageResult
    {
        public float MobilityLoss;
        public bool Penetrated;
        public float DamageApplied;
        public float NewHp;
        public bool EngineFireActive;
        public bool AmmoCookOffNow;
    }

    /// <summary>
    /// Pure deterministic catalog &amp; directional armor/damage model for military ground vehicles
    /// (T-72B3 MBT, BTR-82A APC, BMP-2M IFV, Tigr-M/HMMWV HMG, Ural-4320 ZU-23-2 Guntruck).
    /// </summary>
    public static class VehicleModel
    {
        public static readonly VehicleTypeId[] AllTypes =
        {
            VehicleTypeId.Tank_T72B3,
            VehicleTypeId.APC_BTR82A,
            VehicleTypeId.IFV_BMP2M,
            VehicleTypeId.ArmoredCar_TigrM,
            VehicleTypeId.Guntruck_UralZU23
        };

        public static VehicleSpec GetSpec(VehicleTypeId id)
        {
            switch (id)
            {
                case VehicleTypeId.Tank_T72B3:
                    return new VehicleSpec
                    {
                        TypeId = id, DisplayNameRu = "Т-72Б3 (ОБТ Танк 125мм)", ModelKey = "vehicle_tank",
                        MaxHp = 1800f, MassTons = 46f, MaxSpeedMps = 14.5f, TurnRateDegPerSec = 42f,
                        FrontArmorMm = 450f, SideArmorMm = 140f, RearArmorMm = 65f, RoofArmorMm = 50f,
                        CannonCaliberMm = 125f, CannonFireIntervalSec = 3.2f, CannonSplashRadius = 7.5f,
                        CannonBlastPower = 4.2f, CannonMuzzleSpeed = 125f, RamDestructionPower = 480f,
                        TurretPivotY = 2.05f, BarrelLength = 4.6f, HasTurret = true
                    };
                case VehicleTypeId.APC_BTR82A:
                    return new VehicleSpec
                    {
                        TypeId = id, DisplayNameRu = "БТР-82А (30мм автопушка)", ModelKey = "vehicle_humvee",
                        MaxHp = 950f, MassTons = 16f, MaxSpeedMps = 20.0f, TurnRateDegPerSec = 58f,
                        FrontArmorMm = 35f, SideArmorMm = 18f, RearArmorMm = 12f, RoofArmorMm = 10f,
                        CannonCaliberMm = 30f, CannonFireIntervalSec = 0.22f, CannonSplashRadius = 3.0f,
                        CannonBlastPower = 1.65f, CannonMuzzleSpeed = 145f, RamDestructionPower = 260f,
                        TurretPivotY = 2.25f, BarrelLength = 2.4f, HasTurret = true
                    };
                case VehicleTypeId.IFV_BMP2M:
                    return new VehicleSpec
                    {
                        TypeId = id, DisplayNameRu = "БМП-2М (30мм + ПТУР)", ModelKey = "vehicle_tank",
                        MaxHp = 1150f, MassTons = 18f, MaxSpeedMps = 17.5f, TurnRateDegPerSec = 52f,
                        FrontArmorMm = 55f, SideArmorMm = 26f, RearArmorMm = 16f, RoofArmorMm = 14f,
                        CannonCaliberMm = 30f, CannonFireIntervalSec = 0.20f, CannonSplashRadius = 3.2f,
                        CannonBlastPower = 1.80f, CannonMuzzleSpeed = 150f, RamDestructionPower = 310f,
                        TurretPivotY = 1.95f, BarrelLength = 2.6f, HasTurret = true
                    };
                case VehicleTypeId.ArmoredCar_TigrM:
                    return new VehicleSpec
                    {
                        TypeId = id, DisplayNameRu = "Тигр-М / HMMWV (12.7мм Корд)", ModelKey = "vehicle_humvee",
                        MaxHp = 620f, MassTons = 7.8f, MaxSpeedMps = 24.5f, TurnRateDegPerSec = 70f,
                        FrontArmorMm = 18f, SideArmorMm = 12f, RearArmorMm = 10f, RoofArmorMm = 8f,
                        CannonCaliberMm = 12.7f, CannonFireIntervalSec = 0.11f, CannonSplashRadius = 1.1f,
                        CannonBlastPower = 0.65f, CannonMuzzleSpeed = 175f, RamDestructionPower = 175f,
                        TurretPivotY = 2.55f, BarrelLength = 1.45f, HasTurret = true
                    };
                case VehicleTypeId.Guntruck_UralZU23:
                default:
                    return new VehicleSpec
                    {
                        TypeId = VehicleTypeId.Guntruck_UralZU23, DisplayNameRu = "Урал-4320 ЗУ-23-2 (23мм спарка)", ModelKey = "vehicle_truck",
                        MaxHp = 520f, MassTons = 11.5f, MaxSpeedMps = 19.0f, TurnRateDegPerSec = 54f,
                        FrontArmorMm = 12f, SideArmorMm = 6f, RearArmorMm = 5f, RoofArmorMm = 4f,
                        CannonCaliberMm = 23f, CannonFireIntervalSec = 0.12f, CannonSplashRadius = 2.4f,
                        CannonBlastPower = 1.35f, CannonMuzzleSpeed = 165f, RamDestructionPower = 220f,
                        TurretPivotY = 2.45f, BarrelLength = 2.0f, HasTurret = true
                    };
            }
        }

        public static ArmorFace ClassifyHitFace(float dotForward, float hitNormalY)
        {
            if (float.IsNaN(dotForward) || float.IsInfinity(dotForward)) dotForward = 0f;
            if (float.IsNaN(hitNormalY) || float.IsInfinity(hitNormalY)) hitNormalY = 0f;
            dotForward = SimMath.Sanitize(dotForward); hitNormalY = SimMath.Sanitize(hitNormalY);
            if (hitNormalY > 0.65f) return ArmorFace.Roof;
            if (dotForward > 0.55f) return ArmorFace.Front;
            if (dotForward < -0.55f) return ArmorFace.Rear;
            return ArmorFace.Side;
        }

        public static float GetArmorMm(VehicleSpec spec, ArmorFace face)
        {
            switch (face)
            {
                case ArmorFace.Front: return spec.FrontArmorMm;
                case ArmorFace.Side: return spec.SideArmorMm;
                case ArmorFace.Rear: return spec.RearArmorMm;
                case ArmorFace.Roof: return spec.RoofArmorMm;
                default: return spec.SideArmorMm;
            }
        }

        public static bool FrontEngine(VehicleTypeId id) => id != VehicleTypeId.Tank_T72B3 && id != VehicleTypeId.APC_BTR82A;

        public static float DriveScale(float mobilityLoss) => mobilityLoss >= 1f ? 0f : 1f - 0.7f * SimMath.Clamp(mobilityLoss, 0f, 1f);

        public static VehicleDamageResult EvaluateHit(
            VehicleSpec spec,
            ArmorFace face,
            float penetrationMm,
            float rawDamage,
            float currentHp,
            float heightFraction = 0.5f,
            float incidence = 1f)
        {
            if (float.IsNaN(penetrationMm) || float.IsInfinity(penetrationMm)) penetrationMm = 0f;
            if (float.IsNaN(rawDamage) || float.IsInfinity(rawDamage)) rawDamage = 0f;
            if (float.IsNaN(currentHp) || float.IsInfinity(currentHp)) currentHp = 0f;
            penetrationMm = SimMath.Sanitize(penetrationMm); rawDamage = SimMath.Sanitize(rawDamage); currentHp = SimMath.Sanitize(currentHp);
            if (currentHp <= 0f)
            {
                return new VehicleDamageResult { NewHp = 0f, EngineFireActive = true };
            }

            rawDamage = Math.Max(0f, rawDamage);
            bool runningGear = face == ArmorFace.Side && heightFraction < 0.38f;
            bool engine = face == (FrontEngine(spec.TypeId) ? ArmorFace.Front : ArmorFace.Rear)
                && heightFraction >= 0.22f && heightFraction <= 0.68f;
            float armor = GetArmorMm(spec, face) / SimMath.Clamp(Math.Abs(incidence), 0.48f, 1f);
            bool penetrated = penetrationMm >= armor * 0.85f;
            float applied;
            if (penetrated)
            {
                float overmatch = SimMath.Clamp(penetrationMm / Math.Max(1f, armor), 1.0f, 2.2f);
                applied = rawDamage * overmatch;
            }
            else
            {
                // Non-penetrating hit: tiny external spall/optics damage only if high-energy blast
                applied = penetrationMm >= armor * 0.45f ? rawDamage * 0.12f : 0f;
            }

            // Tracks and tires can break without breaching the crew compartment.
            float mobilityLoss = 0f;
            if (runningGear && penetrationMm >= Math.Min(armor, 16f))
            {
                mobilityLoss = rawDamage / (65f + spec.MassTons * 4f);
                applied *= 0.32f;
            }
            else if (engine && penetrated)
            {
                mobilityLoss = rawDamage / (spec.MaxHp * 0.26f);
                applied *= 0.82f;
            }
            float newHp = Math.Max(0f, currentHp - applied);
            bool fire = newHp > 0f && (newHp / spec.MaxHp) <= 0.35f;
            bool cookOff = newHp <= 0.01f && currentHp > 0.01f;

            return new VehicleDamageResult
            {
                Penetrated = penetrated,
                MobilityLoss = SimMath.Clamp(mobilityLoss, 0f, 1f),
                DamageApplied = applied,
                NewHp = newHp,
                EngineFireActive = fire || cookOff,
                AmmoCookOffNow = cookOff
            };
        }

        public static float ComputeRamPower(VehicleSpec spec, float speedMps)
        {
            speedMps = SimMath.Sanitize(speedMps);
            if (speedMps < 2.2f) return 0f;
            float speedFactor = SimMath.Clamp(speedMps / Math.Max(1f, spec.MaxSpeedMps), 0.25f, 1.35f);
            return spec.RamDestructionPower * speedFactor;
        }
    }
}
