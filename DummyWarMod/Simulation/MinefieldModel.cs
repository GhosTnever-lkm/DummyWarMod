using System;

namespace DummyWarMod.Simulation
{
    public enum MineKind : byte
    {
        PMN2_AntiPersonnel = 0,
        MON50_Directional = 1,
        TM62M_AntiTank = 2
    }

    public struct MineSpec
    {
        public MineKind Kind;
        public string DisplayNameRu;
        public float ArmDelaySec;
        public float TriggerRadiusM;
        public float BlastRadiusM;
        public float BlastPower;
        public float ArmorPenetrationMm;
        public float VehicleDamage;
        public bool TriggersOnInfantry;
        public bool TriggersOnVehicle;
        public bool IsDirectionalCone;
        public float ConeHalfAngleDeg;
        public float ConeRangeM;
    }

    public struct MineTriggerResult
    {
        public bool Detonated;
        public float BlastRadiusM;
        public float BlastPower;
        public float ArmorPenetrationMm;
        public float VehicleDamage;
    }

    /// <summary>
    /// Pure tactical engineering minefield model:
    /// - PMN-2: compact anti-personnel pressure mine (triggers on infantry within 0.95 m)
    /// - MON-50: directional fragmentation mine with tripwire/sensor (60 deg forward cone up to 15 m)
    /// - TM-62M: heavy anti-tank mine (ignores infantry weight completely; triggers only on vehicles within 2.4 m!)
    /// </summary>
    public static class MinefieldModel
    {
        public static MineSpec GetSpec(MineKind kind)
        {
            switch (kind)
            {
                case MineKind.PMN2_AntiPersonnel:
                    return new MineSpec
                    {
                        Kind = kind,
                        DisplayNameRu = "ПМН-2 (противопехотная)",
                        ArmDelaySec = 1.8f,
                        TriggerRadiusM = 0.95f,
                        BlastRadiusM = 3.8f,
                        BlastPower = 1.65f,
                        ArmorPenetrationMm = 18f,
                        VehicleDamage = 45f,
                        TriggersOnInfantry = true,
                        TriggersOnVehicle = true,
                        IsDirectionalCone = false
                    };
                case MineKind.MON50_Directional:
                    return new MineSpec
                    {
                        Kind = kind,
                        DisplayNameRu = "МОН-50 (направленная + растяжка)",
                        ArmDelaySec = 2.0f,
                        TriggerRadiusM = 4.5f,
                        BlastRadiusM = 6.2f,
                        BlastPower = 2.35f,
                        ArmorPenetrationMm = 28f,
                        VehicleDamage = 85f,
                        TriggersOnInfantry = true,
                        TriggersOnVehicle = true,
                        IsDirectionalCone = true,
                        ConeHalfAngleDeg = 32f,
                        ConeRangeM = 15.0f
                    };
                case MineKind.TM62M_AntiTank:
                    return new MineSpec
                    {
                        Kind = kind,
                        DisplayNameRu = "ТМ-62М (противотанковая)",
                        ArmDelaySec = 2.2f,
                        TriggerRadiusM = 2.45f,
                        BlastRadiusM = 7.5f,
                        BlastPower = 3.6f,
                        ArmorPenetrationMm = 420f,
                        VehicleDamage = 920f,
                        TriggersOnInfantry = false, // Real AT mines require >150 kg pressure — infantry walk right over safely!
                        TriggersOnVehicle = true,
                        IsDirectionalCone = false
                    };
                default:
                    return GetSpec(MineKind.PMN2_AntiPersonnel);
            }
        }

        public static MineTriggerResult EvaluateTrigger(
            MineSpec spec,
            float elapsedSincePlantedSec,
            SimVec3 minePos,
            SimVec3 mineForward,
            SimVec3 entityPos,
            bool isVehicle,
            bool isHostileOrNeutral)
        {
            if (float.IsNaN(elapsedSincePlantedSec) || float.IsInfinity(elapsedSincePlantedSec)) elapsedSincePlantedSec = 0f;
            elapsedSincePlantedSec = SimMath.Sanitize(elapsedSincePlantedSec);
            var none = new MineTriggerResult { Detonated = false };
            if (float.IsNaN(spec.ArmDelaySec) || float.IsInfinity(spec.ArmDelaySec) || float.IsNaN(spec.TriggerRadiusM) || float.IsInfinity(spec.TriggerRadiusM) || elapsedSincePlantedSec < spec.ArmDelaySec) return none;
            if (!isHostileOrNeutral) return none;
            if (isVehicle && !spec.TriggersOnVehicle) return none;
            if (!isVehicle && !spec.TriggersOnInfantry) return none;

            SimVec3 delta = entityPos - minePos;
            // Ignore targets far above/below (different building floors)
            if (float.IsNaN(delta.Y) || float.IsInfinity(delta.Y) || Math.Abs(delta.Y) > 2.2f) return none;

            float horizDist = (float)Math.Sqrt(delta.X * delta.X + delta.Z * delta.Z);
            if (float.IsNaN(horizDist) || float.IsInfinity(horizDist)) return none;
            if (spec.IsDirectionalCone)
            {
                if (horizDist > spec.TriggerRadiusM || horizDist < 0.05f) return none;
                float fLen = (float)Math.Sqrt(mineForward.X * mineForward.X + mineForward.Z * mineForward.Z);
                if (float.IsNaN(fLen) || float.IsInfinity(fLen) || fLen < 1e-4f || float.IsNaN(spec.ConeHalfAngleDeg) || float.IsInfinity(spec.ConeHalfAngleDeg)) return none;
                float denom = horizDist * fLen;
                if (float.IsNaN(denom) || float.IsInfinity(denom) || denom < 1e-4f) return none;
                float dot = (delta.X * mineForward.X + delta.Z * mineForward.Z) / denom;
                float cosHalf = (float)Math.Cos(spec.ConeHalfAngleDeg * Math.PI / 180.0);
                if (float.IsNaN(dot) || float.IsInfinity(dot) || dot < cosHalf) return none;
            }
            else
            {
                if (horizDist > spec.TriggerRadiusM) return none;
            }

            return new MineTriggerResult
            {
                Detonated = true,
                BlastRadiusM = spec.BlastRadiusM,
                BlastPower = spec.BlastPower,
                ArmorPenetrationMm = spec.ArmorPenetrationMm,
                VehicleDamage = spec.VehicleDamage
            };
        }

        public static bool IsPointInsideDirectionalCone(
            SimVec3 minePos,
            SimVec3 mineForward,
            SimVec3 targetPos,
            float maxRangeM,
            float halfAngleDeg)
        {
            if (float.IsNaN(maxRangeM) || float.IsInfinity(maxRangeM)) maxRangeM = 0f;
            if (float.IsNaN(halfAngleDeg) || float.IsInfinity(halfAngleDeg)) halfAngleDeg = 0f;
            maxRangeM = SimMath.Sanitize(maxRangeM); halfAngleDeg = SimMath.Sanitize(halfAngleDeg);
            SimVec3 delta = targetPos - minePos;
            float dist = delta.Magnitude;
            if (float.IsNaN(dist) || float.IsInfinity(dist) || dist < 0.05f || dist > maxRangeM) return false;
            float fLen = mineForward.Magnitude;
            if (float.IsNaN(fLen) || float.IsInfinity(fLen) || fLen < 1e-4f) return false;
            float denom = dist * fLen;
            if (float.IsNaN(denom) || float.IsInfinity(denom) || denom < 1e-4f) return false;
            float dot = SimVec3.Dot(delta, mineForward) / denom;
            float cosHalf = (float)Math.Cos(halfAngleDeg * Math.PI / 180.0);
            return !float.IsNaN(dot) && !float.IsInfinity(dot) && dot >= cosHalf;
        }

        public static float ComputeMineDetectionChance01(
            MineKind kind, float distanceM, bool isSapper, bool isMovingSlowly, float visibility01)
        {
            float d = (float.IsNaN(distanceM) || float.IsInfinity(distanceM)) ? 999f : Math.Max(0f, distanceM);
            float vis = (float.IsNaN(visibility01) || float.IsInfinity(visibility01)) ? 0.5f : SimMath.Clamp01(visibility01);
            float maxRange = (isSapper ? 9.5f : 4.2f) * (0.45f + 0.55f * vis);
            if (isMovingSlowly) maxRange *= 1.25f;
            if (d >= maxRange) return 0f;

            float prox = SimMath.Clamp01(1f - d / Math.Max(0.1f, maxRange));
            float baseSpot = kind == MineKind.MON50_Directional ? 0.90f : (kind == MineKind.TM62M_AntiTank ? 0.72f : 0.52f);
            float roleMult = isSapper ? 1.35f : 0.85f;
            return SimMath.Clamp01(prox * baseSpot * roleMult * (0.5f + 0.5f * vis));
        }

        public static bool ShouldTriggerForCivilian(MineSpec spec, float civilianSpeedMs, float elapsedSincePlantedSec)
        {
            float spd = (float.IsNaN(civilianSpeedMs) || float.IsInfinity(civilianSpeedMs)) ? 0f : Math.Max(0f, civilianSpeedMs);
            float elapsed = (float.IsNaN(elapsedSincePlantedSec) || float.IsInfinity(elapsedSincePlantedSec)) ? 0f : Math.Max(0f, elapsedSincePlantedSec);
            if (float.IsNaN(spec.ArmDelaySec) || float.IsInfinity(spec.ArmDelaySec) || elapsed < spec.ArmDelaySec || !spec.TriggersOnInfantry) return false;
            // Slow cautious civilians notice and avoid low-pressure mines/tripwires
            if (spd < 1.35f) return false;
            return true;
        }
    }
}
