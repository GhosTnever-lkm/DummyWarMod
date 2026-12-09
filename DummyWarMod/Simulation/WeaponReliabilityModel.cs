using System;

namespace DummyWarMod.Simulation
{
    public enum WeaponJamMode
    {
        Off = 0,
        Rare = 1,
        Realism = 2
    }

    /// <summary>
    /// Compact per-weapon value state for lazy heat tracking, dirtiness (ground drops), and jam clearance.
    /// Zero per-frame update required: cooling & AI auto-clear are evaluated lazily on shot/query!
    /// </summary>
    public struct WeaponReliabilityState
    {
        public float SimHeat01;
        public float Dirtiness01;
        public float LastShotSec;
        public bool IsJammed;
        public float JammedAtSec;
        public float AiAutoClearAtSec;
        public int ConsecutiveShots;
    }

    public struct WeaponShotReliabilityInput
    {
        public WeaponJamMode Mode;
        /// <summary>
        /// Native CarriedRifle.Heat in [0..1], or negative (&lt; 0) to compute heat lazily from WeaponReliabilityState.
        /// </summary>
        public float ExternalHeat01;
        public float NowSec;
        public float Rpm;
        public bool IsSuppressed;
        public bool IsMachineGun;
        public bool IsBoltOrShotgun;
        public bool IsPlayerControlled;
        public bool InfiniteAmmo;
        public float Rng01;
        public float AiClearRng01;
    }

    public struct WeaponShotReliabilityResult
    {
        public bool ShotBlockedByJam;
        public bool NewlyJammed;
        public bool AutoCleared;
        public float EffectiveHeat01;
        public float DispersionMultiplier;
        public float JamChance;
    }

    /// <summary>
    /// Pure simulation model for barrel overheating dispersion bloom and rare/realistic weapon jams (IDEA-006).
    /// - Supports native CarriedRifle.Heat directly (zero duplicate cooling loop) as well as lazy pure-sim cooling.
    /// - Strictly 0% jam probability on a clean cool weapon (heat &lt;= 0.75 &amp;&amp; dirt &lt;= 0.05) or when Mode==Off / InfiniteAmmo.
    /// - Guaranteed bounded AI auto-clear window (1.4..2.2s) so AI bots never stall permanently.
    /// </summary>
    public static class WeaponReliabilityModel
    {
        public const float OverheatJamThreshold = 0.75f;
        public const float CleanDirtThreshold = 0.05f;
        public const float DefaultCoolRatePerSec = 0.085f;
        public const float MinAiClearSec = 1.4f;
        public const float MaxAiClearSec = 2.2f;

        /// <summary>
        /// Lazily cools simulated barrel heat using elapsed seconds since the previous shot.
        /// </summary>
        public static float ComputeCooledHeat(float prevHeat01, float elapsedSec, float coolRatePerSec = DefaultCoolRatePerSec)
        {
            if (!(prevHeat01 > 0f) || float.IsInfinity(prevHeat01)) return 0f;
            float clamped = SimMath.Clamp01(prevHeat01);
            if (!(elapsedSec > 0f) || float.IsInfinity(elapsedSec)) return clamped;
            float rate = (coolRatePerSec > 0f && !float.IsInfinity(coolRatePerSec)) ? coolRatePerSec : DefaultCoolRatePerSec;
            return SimMath.Clamp01(clamped - elapsedSec * rate);
        }

        /// <summary>
        /// Computes barrel heat dispersion multiplier: 1.0x while cool (&lt;0.45), smooth thermal bloom above 0.45.
        /// </summary>
        public static float ComputeHeatDispersionMultiplier(float heat01, WeaponJamMode mode, bool isMachineGun)
        {
            if (mode == WeaponJamMode.Off) return 1f;
            if (!(heat01 > 0.45f) || float.IsInfinity(heat01)) return 1f;
            float h = SimMath.Clamp01(heat01);
            float t = (h - 0.45f) / 0.55f;
            float maxExtra = mode == WeaponJamMode.Realism ? 0.65f : 0.40f;
            if (isMachineGun) maxExtra *= 0.75f; // Heavy MG barrels resist thermal POI shift longer
            return 1f + t * t * maxExtra;
        }

        /// <summary>
        /// Computes per-shot jam probability. Guaranteed 0.0 when cold &amp; clean, Mode==Off, or InfiniteAmmo.
        /// </summary>
        public static float ComputeJamChance(
            float heat01,
            float dirtiness01,
            WeaponJamMode mode,
            bool isSuppressed,
            bool isMachineGun,
            bool isBoltOrShotgun,
            bool infiniteAmmo)
        {
            if (mode == WeaponJamMode.Off || infiniteAmmo) return 0f;

            float heat = (heat01 > 0f && !float.IsInfinity(heat01)) ? SimMath.Clamp01(heat01) : 0f;
            float dirt = (dirtiness01 > 0f && !float.IsInfinity(dirtiness01)) ? SimMath.Clamp01(dirtiness01) : 0f;

            bool overheated = heat > OverheatJamThreshold;
            bool dirty = dirt > CleanDirtThreshold;
            if (!overheated && !dirty) return 0f;

            float modeMult = mode == WeaponJamMode.Realism ? 1.95f : 1.0f;

            float heatTerm = 0f;
            if (overheated)
            {
                float overT = (heat - OverheatJamThreshold) / (1f - OverheatJamThreshold);
                // Smooth quadratic ramp: Rare max ~2.2% at heat=1.0, Realism max ~4.3%
                heatTerm = 0.022f * overT * overT;
            }

            float dirtTerm = 0f;
            if (dirty)
            {
                float dirtT = (dirt - CleanDirtThreshold) / (1f - CleanDirtThreshold);
                // Ground-dropped gun: ~0.4% per shot at dirt=0.35 in Rare, rising when hot
                float hotSynergy = 1f + heat * 1.15f;
                dirtTerm = 0.011f * dirtT * hotSynergy;
            }

            float chance = (heatTerm + dirtTerm) * modeMult;
            if (isSuppressed) chance *= 1.18f;      // Suppressed gas backpressure fouls slightly faster
            if (isMachineGun) chance *= 0.65f;      // Open-bolt MGs are built for sustained fire
            if (isBoltOrShotgun) chance *= 0.55f;   // Manual-action / pump guns jam far less often

            return SimMath.Clamp(chance, 0f, mode == WeaponJamMode.Realism ? 0.14f : 0.07f);
        }

        /// <summary>
        /// Marks a weapon as fouled/dirty when dropped onto the ground.
        /// </summary>
        public static void OnDroppedToGround(ref WeaponReliabilityState state, float dirtAdded = 0.35f)
        {
            float add = (dirtAdded > 0f && !float.IsInfinity(dirtAdded)) ? dirtAdded : 0f;
            float cur = (state.Dirtiness01 > 0f && !float.IsInfinity(state.Dirtiness01)) ? state.Dirtiness01 : 0f;
            state.Dirtiness01 = SimMath.Clamp01(cur + add);
        }

        /// <summary>
        /// Clears an active jam (player pressing R or AI finishing clearance) and shakes loose part of the grit.
        /// </summary>
        public static bool ClearJam(ref WeaponReliabilityState state, bool reduceDirt = true)
        {
            bool wasJammed = state.IsJammed;
            state.IsJammed = false;
            state.JammedAtSec = 0f;
            state.AiAutoClearAtSec = 0f;
            state.ConsecutiveShots = 0;
            if (wasJammed && reduceDirt && state.Dirtiness01 > 0f && !float.IsInfinity(state.Dirtiness01))
            {
                state.Dirtiness01 = SimMath.Clamp01(state.Dirtiness01 * 0.62f);
            }
            return wasJammed;
        }

        /// <summary>
        /// Evaluates reliability for an attempted shot, updating lazy heat, checking existing jam / AI auto-clear,
        /// computing thermal dispersion bloom, and rolling for a new jam if overheated or dirty.
        /// </summary>
        public static WeaponShotReliabilityResult EvaluateShot(ref WeaponReliabilityState state, in WeaponShotReliabilityInput input)
        {
            if (input.Mode == WeaponJamMode.Off || input.InfiniteAmmo)
            {
                if (state.IsJammed) ClearJam(ref state, reduceDirt: false);
                return new WeaponShotReliabilityResult
                {
                    ShotBlockedByJam = false,
                    NewlyJammed = false,
                    AutoCleared = false,
                    EffectiveHeat01 = (input.ExternalHeat01 >= 0f && !float.IsInfinity(input.ExternalHeat01))
                        ? SimMath.Clamp01(input.ExternalHeat01)
                        : 0f,
                    DispersionMultiplier = 1f,
                    JamChance = 0f
                };
            }

            float now = (!float.IsNaN(input.NowSec) && !float.IsInfinity(input.NowSec)) ? input.NowSec : 0f;
            float dt = (state.LastShotSec > 0f && now >= state.LastShotSec) ? (now - state.LastShotSec) : 0f;

            // Resolve effective heat (prefer native CarriedRifle.Heat when supplied >= 0)
            float effHeat;
            if (input.ExternalHeat01 >= 0f && !float.IsNaN(input.ExternalHeat01) && !float.IsInfinity(input.ExternalHeat01))
            {
                effHeat = SimMath.Clamp01(input.ExternalHeat01);
                state.SimHeat01 = effHeat;
            }
            else
            {
                effHeat = ComputeCooledHeat(state.SimHeat01, dt);
                state.SimHeat01 = effHeat;
            }

            bool autoCleared = false;
            if (state.IsJammed)
            {
                if (!input.IsPlayerControlled && state.AiAutoClearAtSec > 0f && now >= state.AiAutoClearAtSec)
                {
                    ClearJam(ref state, reduceDirt: true);
                    autoCleared = true;
                }
                else
                {
                    return new WeaponShotReliabilityResult
                    {
                        ShotBlockedByJam = true,
                        NewlyJammed = false,
                        AutoCleared = false,
                        EffectiveHeat01 = effHeat,
                        DispersionMultiplier = ComputeHeatDispersionMultiplier(effHeat, input.Mode, input.IsMachineGun),
                        JamChance = 0f
                    };
                }
            }

            // Advance lazy heat if external heat is not driving it
            if (input.ExternalHeat01 < 0f || float.IsNaN(input.ExternalHeat01))
            {
                float heatPerShot = input.IsMachineGun ? 0.011f : (input.IsBoltOrShotgun ? 0.016f : 0.022f);
                if (input.Rpm > 750f && !float.IsInfinity(input.Rpm)) heatPerShot *= 1.12f;
                effHeat = SimMath.Clamp01(effHeat + heatPerShot);
                state.SimHeat01 = effHeat;
            }

            state.LastShotSec = now;
            state.ConsecutiveShots = (dt <= 0.6f) ? (state.ConsecutiveShots + 1) : 1;

            float dispMult = ComputeHeatDispersionMultiplier(effHeat, input.Mode, input.IsMachineGun);
            float chance = ComputeJamChance(
                effHeat,
                state.Dirtiness01,
                input.Mode,
                input.IsSuppressed,
                input.IsMachineGun,
                input.IsBoltOrShotgun,
                input.InfiniteAmmo);

            // Prevent immediate double-jam on the very first round after clearing a jam
            if (autoCleared) chance = 0f;

            float rng = (float.IsNaN(input.Rng01) || float.IsInfinity(input.Rng01)) ? 1f : SimMath.Clamp01(input.Rng01);
            if (chance > 0f && rng < chance)
            {
                state.IsJammed = true;
                state.JammedAtSec = now;
                float clearU = (float.IsNaN(input.AiClearRng01) || float.IsInfinity(input.AiClearRng01))
                    ? 0.5f
                    : SimMath.Clamp01(input.AiClearRng01);
                state.AiAutoClearAtSec = now + SimMath.Lerp(MinAiClearSec, MaxAiClearSec, clearU);

                return new WeaponShotReliabilityResult
                {
                    ShotBlockedByJam = true,
                    NewlyJammed = true,
                    AutoCleared = false,
                    EffectiveHeat01 = effHeat,
                    DispersionMultiplier = dispMult,
                    JamChance = chance
                };
            }

            // Firing a clean shot slowly shakes off tiny amounts of dust
            if (state.Dirtiness01 > 0f && !float.IsInfinity(state.Dirtiness01))
            {
                state.Dirtiness01 = Math.Max(0f, state.Dirtiness01 - 0.008f);
            }

            return new WeaponShotReliabilityResult
            {
                ShotBlockedByJam = false,
                NewlyJammed = false,
                AutoCleared = autoCleared,
                EffectiveHeat01 = effHeat,
                DispersionMultiplier = dispMult,
                JamChance = chance
            };
        }
    }
}
