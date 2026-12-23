using System;

namespace DummyWarMod.Simulation
{
    public enum WeaponMountKind
    {
        None = 0,
        LedgeSupport = 1,
        BipodSupport = 2
    }

    public struct WeaponMountResult
    {
        public WeaponMountKind Kind;
        public float RecoilMultiplier;
        public float SwayMultiplier;
    }

    public struct DoorBreachResult
    {
        public bool ShouldBreach;
        public bool ShouldShatter;
        public float ImpulseNewtons;
    }

    /// <summary>
    /// Pure simulation model for weapon mounting/bipods, tactical vs emergency reload,
    /// tactile mag-check descriptions, door breaching, and weight-scaled weapon sway.
    /// </summary>
    public static class TacticalWeaponFeelModel
    {
        public const float DoubleTapReloadWindowSec = 0.38f;
        public const float EmergencyReloadSpeedMult = 1.32f;

        public static WeaponMountResult EvaluateWeaponMount(
            bool hasCoverLedgeInRange,
            float ledgeDistanceM,
            bool hasBipodOrHeavyClass,
            float playerMoveSpeedMps)
        {
            if (float.IsNaN(ledgeDistanceM) || float.IsInfinity(ledgeDistanceM)) ledgeDistanceM = 0f;
            if (float.IsNaN(playerMoveSpeedMps) || float.IsInfinity(playerMoveSpeedMps)) playerMoveSpeedMps = 0f;
            ledgeDistanceM = SimMath.Sanitize(ledgeDistanceM); playerMoveSpeedMps = SimMath.Sanitize(playerMoveSpeedMps);
            if (!hasCoverLedgeInRange || ledgeDistanceM < 0.25f || ledgeDistanceM > 1.15f || playerMoveSpeedMps > 1.35f)
            {
                return new WeaponMountResult
                {
                    Kind = WeaponMountKind.None,
                    RecoilMultiplier = 1f,
                    SwayMultiplier = 1f
                };
            }

            if (hasBipodOrHeavyClass)
            {
                return new WeaponMountResult
                {
                    Kind = WeaponMountKind.BipodSupport,
                    RecoilMultiplier = 0.28f,
                    SwayMultiplier = 0.18f
                };
            }

            return new WeaponMountResult
            {
                Kind = WeaponMountKind.LedgeSupport,
                RecoilMultiplier = 0.42f,
                SwayMultiplier = 0.28f
            };
        }

        public static bool IsEmergencyDoubleTapReload(float secondsSinceLastRPress)
        {
            if (float.IsNaN(secondsSinceLastRPress) || float.IsInfinity(secondsSinceLastRPress)) secondsSinceLastRPress = 0f;
            secondsSinceLastRPress = SimMath.Sanitize(secondsSinceLastRPress);
            return secondsSinceLastRPress > 0.03f && secondsSinceLastRPress <= DoubleTapReloadWindowSec;
        }

        public static string DescribeMagFullnessRu(int currentRounds, int magCapacity)
        {
            if (currentRounds <= 0) return "Магазин пуст";
            int cap = Math.Max(1, magCapacity);
            float ratio = SimMath.Clamp((float)currentRounds / cap, 0f, 1f);
            if (ratio >= 0.95f) return "Магазин полон";
            if (ratio >= 0.72f) return "Почти полон (~3/4)";
            if (ratio >= 0.42f) return "Около половины (~1/2)";
            if (ratio >= 0.18f) return "Меньше трети (~1/4)";
            return "Почти пуст (последние патроны)";
        }

        public static DoorBreachResult EvaluateDoorBreach(float impactEnergyJ, bool isShotgunClose, bool isKick)
        {
            if (float.IsNaN(impactEnergyJ) || float.IsInfinity(impactEnergyJ)) impactEnergyJ = 0f;
            impactEnergyJ = SimMath.Sanitize(impactEnergyJ);
            if (isShotgunClose || impactEnergyJ >= 2400f)
            {
                return new DoorBreachResult
                {
                    ShouldBreach = true,
                    ShouldShatter = true,
                    ImpulseNewtons = 950f
                };
            }
            if (isKick || impactEnergyJ >= 900f)
            {
                return new DoorBreachResult
                {
                    ShouldBreach = true,
                    ShouldShatter = false,
                    ImpulseNewtons = 540f
                };
            }
            return default;
        }

        public static void EvaluateWeaponSway(
            float weaponMassKg,
            float mouseDx,
            float mouseDy,
            bool mounted,
            bool aiming,
            out float swayPitchDeg,
            out float swayYawDeg)
        {
            weaponMassKg = SimMath.Sanitize(weaponMassKg); mouseDx = SimMath.Sanitize(mouseDx); mouseDy = SimMath.Sanitize(mouseDy);
            float massFactor = SimMath.Clamp(weaponMassKg / 3.8f, 0.55f, 2.2f);
            float mult = (aiming ? 0.42f : 1.0f) * (mounted ? 0.25f : 1.0f) * massFactor;
            swayYawDeg = SimMath.Clamp(-mouseDx * 0.85f * mult, -4.5f, 4.5f);
            swayPitchDeg = SimMath.Clamp(mouseDy * 0.75f * mult, -3.5f, 3.5f);
        }

        /// <summary>
        /// Evaluates progressive sustained-burst recoil multiplier based on consecutive shots,
        /// weapon mounting, posture (crouch/prone), and soldier stamina [0..1].
        /// </summary>
        public static float EvaluateSustainedBurstRecoilMultiplier(
            int consecutiveShots,
            bool mounted,
            bool crouchingOrProne,
            float stamina01)
        {
            float safeStamina = (float.IsNaN(stamina01) || float.IsInfinity(stamina01))
                ? 1f
                : SimMath.Clamp01(stamina01);
            int shots = consecutiveShots > 0 ? (consecutiveShots > 12 ? 12 : consecutiveShots) : 0;
            // First 2 shots stay crisp; shots 3..12 build controllable climb
            float burstClimb = shots <= 2 ? 0f : SimMath.Clamp((shots - 2) * 0.055f, 0f, 0.55f);
            float fatiguePenalty = (1f - safeStamina) * 0.32f;
            float postureMult = crouchingOrProne ? 0.78f : 1.0f;
            float mountMult = mounted ? 0.45f : 1.0f;
            return SimMath.Clamp((1f + burstClimb + fatiguePenalty) * postureMult * mountMult, 0.25f, 1.85f);
        }
    }
}
