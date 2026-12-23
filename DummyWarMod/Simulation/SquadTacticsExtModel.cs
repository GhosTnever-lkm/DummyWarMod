using System;

namespace DummyWarMod.Simulation
{
    public enum SquadFormationKind
    {
        Wedge = 0,
        Line = 1,
        Column = 2,
        Perimeter360 = 3
    }

    public enum VeterancyRank
    {
        Recruit = 0,
        Experienced = 1,
        Veteran = 2,
        Elite = 3
    }

    public struct VeterancyBonuses
    {
        public VeterancyRank Rank;
        public float AccuracyMult;
        public float ReloadSpeedMult;
        public float MoraleResistMult;
        public float MineSpotRange;
    }

    public struct WeaponRangeDoctrine
    {
        public float MinPreferredDist;
        public float MaxPreferredDist;
    }

    /// <summary>
    /// Pure-logic model for Pillar C (#21-#30):
    /// Compass Azimuth, Squad Formations, Sector Suppressing Fire, AI Mine Awareness,
    /// AI Smoke-Assisted CASEVAC, AI Weapon Range Doctrine, Counter-Battery Scatter, Veterancy, CQB Bias.
    /// </summary>
    public static class SquadTacticsExtModel
    {
        public static string FormatCompassHeading(float yawDeg)
        {
            if (float.IsNaN(yawDeg) || float.IsInfinity(yawDeg)) yawDeg = 0f;
            yawDeg = SimMath.Sanitize(yawDeg);
            float az = ((yawDeg % 360f) + 360f) % 360f;
            string[] dirs = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            int idx = (int)Math.Floor((az + 22.5f) / 45f) % 8;
            return $"{dirs[idx]} {(int)Math.Round(az):000}°";
        }

        public static void ComputeFormationOffset(
            SquadFormationKind formation, int slotIndex, float spacing, out float rightOffset, out float forwardOffset)
        {
            spacing = SimMath.Sanitize(spacing);
            float s = SimMath.Clamp(spacing, 1.5f, 8f);
            int k = Math.Min(1000, Math.Max(0, slotIndex));
            int side = (k % 2 == 0) ? 1 : -1;
            int pair = (k / 2) + 1;

            switch (formation)
            {
                case SquadFormationKind.Column:
                    rightOffset = side * 0.7f;
                    forwardOffset = -(k + 1) * s;
                    break;
                case SquadFormationKind.Line:
                    rightOffset = side * pair * s;
                    forwardOffset = 0f;
                    break;
                case SquadFormationKind.Perimeter360:
                    double angle = (k * (360.0 / 8.0)) * (Math.PI / 180.0);
                    rightOffset = (float)Math.Sin(angle) * (s * 1.45f);
                    forwardOffset = (float)Math.Cos(angle) * (s * 1.45f);
                    break;
                default: // Wedge
                    rightOffset = side * pair * s;
                    forwardOffset = -pair * (s * 0.85f);
                    break;
            }
        }

        public static VeterancyBonuses GetVeterancyBonuses(int confirmedKills)
        {
            if (confirmedKills >= 6)
                return new VeterancyBonuses { Rank = VeterancyRank.Elite, AccuracyMult = 1.24f, ReloadSpeedMult = 1.22f, MoraleResistMult = 1.35f, MineSpotRange = 5.5f };
            if (confirmedKills >= 3)
                return new VeterancyBonuses { Rank = VeterancyRank.Veteran, AccuracyMult = 1.15f, ReloadSpeedMult = 1.14f, MoraleResistMult = 1.22f, MineSpotRange = 4.5f };
            if (confirmedKills >= 1)
                return new VeterancyBonuses { Rank = VeterancyRank.Experienced, AccuracyMult = 1.07f, ReloadSpeedMult = 1.06f, MoraleResistMult = 1.10f, MineSpotRange = 2.8f };

            return new VeterancyBonuses { Rank = VeterancyRank.Recruit, AccuracyMult = 1.00f, ReloadSpeedMult = 1.00f, MoraleResistMult = 1.00f, MineSpotRange = 1.5f };
        }

        public static bool CanBotSpotMine(int confirmedKills, float distToMineMeters, bool isNightWithoutNvg)
        {
            if (float.IsNaN(distToMineMeters) || float.IsInfinity(distToMineMeters)) distToMineMeters = 0f;
            distToMineMeters = SimMath.Sanitize(distToMineMeters);
            var vet = GetVeterancyBonuses(confirmedKills);
            float effectiveRange = isNightWithoutNvg ? vet.MineSpotRange * 0.45f : vet.MineSpotRange;
            return distToMineMeters <= effectiveRange;
        }

        public static WeaponRangeDoctrine GetWeaponRangeDoctrine(string weaponName)
        {
            string n = (weaponName ?? string.Empty).ToLowerInvariant();
            if (n.Contains("svd") || n.Contains("sv-98") || n.Contains("dvl") || n.Contains("awm") || n.Contains("barrett") || n.Contains("m107") || n.Contains("vss") || n.Contains("sniper"))
                return new WeaponRangeDoctrine { MinPreferredDist = 55f, MaxPreferredDist = 95f };
            if (n.Contains("shotgun") || n.Contains("saiga") || n.Contains("mp7") || n.Contains("p90") || n.Contains("mp5") || n.Contains("glock") || n.Contains("pistol") || n.Contains("smg"))
                return new WeaponRangeDoctrine { MinPreferredDist = 8f, MaxPreferredDist = 22f };
            return new WeaponRangeDoctrine { MinPreferredDist = 22f, MaxPreferredDist = 50f };
        }

        public static bool ShouldDropProneForCounterBattery(float distToArtilleryImpactMeters)
        {
            if (float.IsNaN(distToArtilleryImpactMeters) || float.IsInfinity(distToArtilleryImpactMeters)) distToArtilleryImpactMeters = 0f;
            distToArtilleryImpactMeters = SimMath.Sanitize(distToArtilleryImpactMeters);
            return distToArtilleryImpactMeters >= 0f && distToArtilleryImpactMeters <= 25f;
        }

        public static bool ShouldMedicDeployCasevacSmoke(float woundedDistToEnemy, bool alreadyInSmoke, float smokeCooldownSec)
        {
            if (float.IsNaN(woundedDistToEnemy) || float.IsInfinity(woundedDistToEnemy)) woundedDistToEnemy = 0f;
            if (float.IsNaN(smokeCooldownSec) || float.IsInfinity(smokeCooldownSec)) smokeCooldownSec = 0f;
            woundedDistToEnemy = SimMath.Sanitize(woundedDistToEnemy); smokeCooldownSec = SimMath.Sanitize(smokeCooldownSec);
            return !alreadyInSmoke && smokeCooldownSec <= 0f && woundedDistToEnemy <= 55f;
        }

        public static float ComputeCqbSpeedMultiplier(bool isIndoorCqb)
        {
            return isIndoorCqb ? 0.72f : 1.0f;
        }

        public static float ComputeCqbReactionMultiplier(bool isIndoorCqb)
        {
            return isIndoorCqb ? 0.65f : 1.0f;
        }

        public static float ComputeOrderSwitchCooldownSec(bool isIndoorCqb, bool isInTrenchOrCover, float unitSuppression01)
        {
            float sup = (float.IsNaN(unitSuppression01) || float.IsInfinity(unitSuppression01)) ? 0f : SimMath.Clamp01(unitSuppression01);
            float baseCd = 2.0f + (isIndoorCqb ? 1.0f : 0f) + (isInTrenchOrCover ? 0.6f : 0f) + sup * 0.9f;
            return SimMath.Clamp(baseCd, 2.0f, 4.5f);
        }

        public static bool CanAcceptTacticalOrderChange(
            float elapsedSinceLastOrderSec, float currentScore, float candidateScore,
            bool isIndoorCqb, bool isInTrenchOrCover, float unitSuppression01, bool isEmergency)
        {
            if (isEmergency) return true;
            float elapsed = (float.IsNaN(elapsedSinceLastOrderSec) || float.IsInfinity(elapsedSinceLastOrderSec)) ? 0f : Math.Max(0f, elapsedSinceLastOrderSec);
            float cur = (float.IsNaN(currentScore) || float.IsInfinity(currentScore)) ? 0f : currentScore;
            float cand = (float.IsNaN(candidateScore) || float.IsInfinity(candidateScore)) ? 0f : candidateScore;
            float cd = ComputeOrderSwitchCooldownSec(isIndoorCqb, isInTrenchOrCover, unitSuppression01);
            if (elapsed < cd) return (double)cand >= (double)cur + 0.45;
            return (double)cand >= (double)cur + ((isIndoorCqb || isInTrenchOrCover) ? 0.14 : 0.10);
        }

        public static float EvaluateBoundingCoverReadiness01(
            float overwatchSuppressionOnEnemy01, int aliveOverwatchAllies, bool hasSmokeScreen, float moverSuppression01)
        {
            float eSup = (float.IsNaN(overwatchSuppressionOnEnemy01) || float.IsInfinity(overwatchSuppressionOnEnemy01)) ? 0f : SimMath.Clamp01(overwatchSuppressionOnEnemy01);
            float mSup = (float.IsNaN(moverSuppression01) || float.IsInfinity(moverSuppression01)) ? 0f : SimMath.Clamp01(moverSuppression01);
            float allyBonus = Math.Min(0.30f, Math.Max(0, aliveOverwatchAllies) * 0.12f);
            float smokeBonus = hasSmokeScreen ? 0.35f : 0f;
            return SimMath.Clamp01(eSup * 0.55f + allyBonus + smokeBonus - mSup * 0.45f);
        }

        public static bool ShouldStartBoundingDash(
            float overwatchSuppressionOnEnemy01, int aliveOverwatchAllies, bool hasSmokeScreen, float moverSuppression01, bool isIndoorCqb)
        {
            float mSup = (float.IsNaN(moverSuppression01) || float.IsInfinity(moverSuppression01)) ? 0f : SimMath.Clamp01(moverSuppression01);
            if (mSup >= 0.82f && !hasSmokeScreen) return false;
            return EvaluateBoundingCoverReadiness01(overwatchSuppressionOnEnemy01, aliveOverwatchAllies, hasSmokeScreen, mSup) >= (isIndoorCqb ? 0.42f : 0.50f);
        }
    }
}
