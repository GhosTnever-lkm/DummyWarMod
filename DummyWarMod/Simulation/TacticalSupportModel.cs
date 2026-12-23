using System;

namespace DummyWarMod.Simulation
{
    public enum RadioSupportKind
    {
        SmokeBarrage = 0,
        MortarStrike = 1,
        IlluminationFlare = 2,
        ReconScan = 3
    }

    public struct RadioSupportSpec
    {
        public float CooldownSec;
        public float DelaySec;
        public int SalvoCount;
        public float DispersionMeters;
        public float BlastRadiusMeters;
    }

    public struct SupportDangerCloseResult
    {
        public bool IsDangerClose;
        public bool ShouldAbortStrike;
        public float SafeRadiusMeters;
        public float NearestFriendlyDistM;
        public float MarginMeters;
    }

    /// <summary>
    /// Pure simulation model for player Radio Support (Smoke, Mortar, Night Flare, Recon)
    /// and AI tactical smoke decisions during CASEVAC / open crossings.
    /// </summary>
    public static class TacticalSupportModel
    {
        public static RadioSupportSpec GetSpec(RadioSupportKind kind)
        {
            switch (kind)
            {
                case RadioSupportKind.SmokeBarrage:
                    return new RadioSupportSpec { CooldownSec = 28f, DelaySec = 2.6f, SalvoCount = 2, DispersionMeters = 4.5f, BlastRadiusMeters = 8.5f };
                case RadioSupportKind.MortarStrike:
                    return new RadioSupportSpec { CooldownSec = 45f, DelaySec = 4.2f, SalvoCount = 4, DispersionMeters = 7.5f, BlastRadiusMeters = 6.2f };
                case RadioSupportKind.IlluminationFlare:
                    return new RadioSupportSpec { CooldownSec = 22f, DelaySec = 1.4f, SalvoCount = 1, DispersionMeters = 2.0f, BlastRadiusMeters = 42f };
                case RadioSupportKind.ReconScan:
                default:
                    return new RadioSupportSpec { CooldownSec = 20f, DelaySec = 1.0f, SalvoCount = 1, DispersionMeters = 0f, BlastRadiusMeters = 35f };
            }
        }

        public static bool ShouldAiPopTacticalSmoke(
            bool carryingOrTreatingWounded,
            bool crossingOpenUnderFire,
            float suppression01,
            float teamSmokeCooldownRemaining)
        {
            if (float.IsNaN(suppression01) || float.IsInfinity(suppression01)) suppression01 = 0f;
            if (float.IsNaN(teamSmokeCooldownRemaining) || float.IsInfinity(teamSmokeCooldownRemaining)) teamSmokeCooldownRemaining = 0f;
            suppression01 = SimMath.Sanitize(suppression01); teamSmokeCooldownRemaining = SimMath.Sanitize(teamSmokeCooldownRemaining);
            if (teamSmokeCooldownRemaining > 0f) return false;
            if (carryingOrTreatingWounded && suppression01 >= 0.35f) return true;
            if (crossingOpenUnderFire && suppression01 >= 0.58f) return true;
            return false;
        }

        public static void ComputeSalvoOffset(int index, int seed, float dispersionMeters, out float dx, out float dz)
        {
            if (float.IsNaN(dispersionMeters) || float.IsInfinity(dispersionMeters)) dispersionMeters = 0f;
            dispersionMeters = SimMath.Sanitize(dispersionMeters);
            uint h1 = (uint)((index + 1) * 73856093 ^ seed * 19349663);
            uint h2 = (uint)((index + 1) * 83492791 ^ seed * 297121507);
            float angle = ((h1 & 1023) / 1023f) * (float)(Math.PI * 2.0);
            float radius = (float)Math.Sqrt((h2 & 1023) / 1023f) * Math.Max(0f, dispersionMeters);
            dx = (float)Math.Cos(angle) * radius;
            dz = (float)Math.Sin(angle) * radius;
        }

        public static float ComputeSafeRadius(RadioSupportKind kind)
        {
            if (kind != RadioSupportKind.MortarStrike) return 0f;
            RadioSupportSpec spec = GetSpec(kind);
            return spec.DispersionMeters + spec.BlastRadiusMeters * 1.45f + 4.0f;
        }

        public static SupportDangerCloseResult EvaluateSupportDangerClose(RadioSupportKind kind, float nearestFriendlyDistM, bool allowDangerCloseOverride = false)
        {
            float safeR = ComputeSafeRadius(kind);
            if (safeR <= 0f) return new SupportDangerCloseResult { IsDangerClose = false, ShouldAbortStrike = false, SafeRadiusMeters = 0f, NearestFriendlyDistM = SimMath.Max(0f, SimMath.Sanitize(nearestFriendlyDistM)), MarginMeters = 999f };
            if (float.IsNaN(nearestFriendlyDistM) || float.IsInfinity(nearestFriendlyDistM) || nearestFriendlyDistM < 0f)
                return new SupportDangerCloseResult { IsDangerClose = true, ShouldAbortStrike = true, SafeRadiusMeters = safeR, NearestFriendlyDistM = 0f, MarginMeters = -safeR };
            float margin = nearestFriendlyDistM - safeR;
            bool danger = nearestFriendlyDistM < safeR;
            bool abort = nearestFriendlyDistM < safeR * 0.65f && !allowDangerCloseOverride;
            return new SupportDangerCloseResult { IsDangerClose = danger, ShouldAbortStrike = abort, SafeRadiusMeters = safeR, NearestFriendlyDistM = nearestFriendlyDistM, MarginMeters = margin };
        }

        public static bool IsSalvoClearOfFriendly(RadioSupportKind kind, int seed, float targetX, float targetZ, float friendlyX, float friendlyZ, float extraMarginMeters = 0f)
        {
            if (kind != RadioSupportKind.MortarStrike) return true;
            targetX = SimMath.Sanitize(targetX); targetZ = SimMath.Sanitize(targetZ); friendlyX = SimMath.Sanitize(friendlyX); friendlyZ = SimMath.Sanitize(friendlyZ);
            float extra = (float.IsNaN(extraMarginMeters) || float.IsInfinity(extraMarginMeters) || extraMarginMeters < 0f) ? 0f : extraMarginMeters;
            RadioSupportSpec spec = GetSpec(kind);
            float minSafe = spec.BlastRadiusMeters * 1.35f + extra;
            for (int i = 0; i < spec.SalvoCount; i++)
            {
                ComputeSalvoOffset(i, seed, spec.DispersionMeters, out float dx, out float dz);
                float fx = (targetX + dx) - friendlyX; float fz = (targetZ + dz) - friendlyZ;
                if (fx * fx + fz * fz < minSafe * minSafe) return false;
            }
            return true;
        }
    }
}
