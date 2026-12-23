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
        public float JamGraceUntilSec;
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
    /// - Calibrated to native CarriedRifle.Heat (+0.028/shot rifle, ~0.012..0.03/s cooling -> 1 mag ~0.84 Heat).
    /// - Strictly 0% jam probability on a clean weapon during normal 1-mag fire (heat &lt;= 0.90 &amp;&amp; dirt &lt;= 0.15),
    ///   during post-clear grace period (20s Rare / 10s Realism), or when Mode==Off / InfiniteAmmo.
    /// - Guaranteed bounded AI auto-clear window (1.4..2.2s) so AI bots never stall permanently.
    /// </summary>
    public static class WeaponReliabilityModel
    {
        public const float OverheatJamThreshold = 0.90f;
        public const float CleanDirtThreshold = 0.15f;
        public const float DefaultCoolRatePerSec = 0.085f;
        public const float MinAiClearSec = 1.4f;
        public const float MaxAiClearSec = 2.2f;
        public const float PostClearGraceRareSec = 22.0f;
        public const float PostClearGraceRealismSec = 11.0f;

        /// <summary>
        /// Lazily cools simulated barrel heat using elapsed seconds since the previous shot.
        /// </summary>
        public static float ComputeCooledHeat(float prevHeat01, float elapsedSec, float coolRatePerSec = DefaultCoolRatePerSec)
        {
            prevHeat01 = SimMath.Sanitize(prevHeat01); elapsedSec = SimMath.Sanitize(elapsedSec); coolRatePerSec = SimMath.Sanitize(coolRatePerSec);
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
            heat01 = SimMath.Sanitize(heat01);
            if (mode == WeaponJamMode.Off) return 1f;
            if (!(heat01 > 0.45f) || float.IsInfinity(heat01)) return 1f;
            float h = SimMath.Clamp01(heat01);
            float t = (h - 0.45f) / 0.55f;
            float maxExtra = mode == WeaponJamMode.Realism ? 0.65f : 0.40f;
            if (isMachineGun) maxExtra *= 0.75f; // Heavy MG barrels resist thermal POI shift longer
            return 1f + t * t * maxExtra;
        }

        /// <summary>
        /// Computes barrel thermal mirage / heat-haze intensity in [0..1] (0 below 0.55 heat).
        /// </summary>
        public static float ComputeThermalMirage01(float heat01)
        {
            heat01 = SimMath.Sanitize(heat01);
            if (!(heat01 > 0.55f) || float.IsInfinity(heat01)) return 0f;
            float t = SimMath.Clamp01((SimMath.Clamp01(heat01) - 0.55f) / 0.45f);
            return t * t;
        }

        /// <summary>
        /// Evaluates sustained-fire thermal stress [0..1] so AI gunners pace bursts before red-hot cook-off/jams.
        /// </summary>
        public static float ComputeBurstThermalStress01(float heat01, int consecutiveShots, bool isMachineGun)
        {
            heat01 = SimMath.Sanitize(heat01);
            float h = (heat01 > 0f && !float.IsInfinity(heat01)) ? SimMath.Clamp01(heat01) : 0f;
            int shots = consecutiveShots > 0 ? (consecutiveShots > 10000 ? 10000 : consecutiveShots) : 0;
            float burstThreshold = isMachineGun ? 18f : 8f;
            float burstTerm = SimMath.Clamp01((shots - burstThreshold * 0.5f) / burstThreshold);
            float heatTerm = h > 0.65f ? SimMath.Clamp01((h - 0.65f) / 0.35f) : 0f;
            return SimMath.Clamp01(heatTerm * 0.72f + burstTerm * 0.28f);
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
            heat01 = SimMath.Sanitize(heat01); dirtiness01 = SimMath.Sanitize(dirtiness01);
            if (mode == WeaponJamMode.Off || infiniteAmmo) return 0f;

            float heat = (heat01 > 0f && !float.IsInfinity(heat01)) ? SimMath.Clamp01(heat01) : 0f;
            float dirt = (dirtiness01 > 0f && !float.IsInfinity(dirtiness01)) ? SimMath.Clamp01(dirtiness01) : 0f;

            bool overheated = heat > OverheatJamThreshold;
            bool dirty = dirt > CleanDirtThreshold;
            if (!overheated && !dirty) return 0f;

            float modeMult = mode == WeaponJamMode.Realism ? 2.10f : 1.0f;

            float heatTerm = 0f;
            if (overheated)
            {
                float overT = (heat - OverheatJamThreshold) / (1f - OverheatJamThreshold);
                // Smooth quadratic ramp above red-hot 0.90: Rare max ~0.45%/shot at heat=1.0, Realism max ~0.95%/shot
                heatTerm = 0.0045f * overT * overT;
            }

            float dirtTerm = 0f;
            if (dirty)
            {
                float dirtT = (dirt - CleanDirtThreshold) / (1f - CleanDirtThreshold);
                // Ground-dropped gun (~0.25 dirt): ~0.12%/shot cold in Rare, rising gently when hot
                float hotSynergy = 1f + heat * 0.85f;
                dirtTerm = 0.0030f * dirtT * hotSynergy;
            }

            float chance = (heatTerm + dirtTerm) * modeMult;
            if (isSuppressed) chance *= 1.15f;      // Suppressed gas backpressure fouls slightly faster
            if (isMachineGun) chance *= 0.60f;      // Open-bolt MGs are built for sustained fire
            if (isBoltOrShotgun) chance *= 0.45f;   // Manual-action / pump guns jam far less often

            return SimMath.Clamp(chance, 0f, mode == WeaponJamMode.Realism ? 0.035f : 0.015f);
        }

        /// <summary>
        /// Marks a weapon as fouled/dirty when dropped onto the ground (capped at 0.65 so looted guns remain usable).
        /// </summary>
        public static void OnDroppedToGround(ref WeaponReliabilityState state, float dirtAdded = 0.25f)
        {
            dirtAdded = SimMath.Sanitize(dirtAdded);
            float add = (dirtAdded > 0f && !float.IsInfinity(dirtAdded)) ? dirtAdded : 0f;
            float cur = (state.Dirtiness01 > 0f && !float.IsInfinity(state.Dirtiness01)) ? state.Dirtiness01 : 0f;
            state.Dirtiness01 = SimMath.Clamp(cur + add, 0f, 0.65f);
        }

        /// <summary>
        /// Called when a soldier picks up a dropped weapon: clears any leftover dead-owner jam
        /// and grants a short grace window so picked-up weapons never jam immediately on pickup.
        /// </summary>
        public static void OnPickedUp(ref WeaponReliabilityState state, float nowSec, float graceSec = 8.0f)
        {
            nowSec = SimMath.Sanitize(nowSec); graceSec = SimMath.Sanitize(graceSec);
            state.IsJammed = false;
            state.JammedAtSec = 0f;
            state.AiAutoClearAtSec = 0f;
            state.ConsecutiveShots = 0;
            float now = (!float.IsNaN(nowSec) && !float.IsInfinity(nowSec)) ? nowSec : 0f;
            float g = (graceSec > 0f && !float.IsInfinity(graceSec)) ? graceSec : 8.0f;
            float graceUntil = now + g;
            if (!float.IsNaN(graceUntil) && !float.IsInfinity(graceUntil) && graceUntil > state.JamGraceUntilSec) state.JamGraceUntilSec = graceUntil;
        }

        /// <summary>
        /// Clears an active jam (player pressing R, reload cycling, or AI finishing clearance),
        /// shakes off most grit so single-drop guns become clean, and starts a jam-free grace window.
        /// </summary>
        public static bool ClearJam(ref WeaponReliabilityState state, bool reduceDirt = true, float nowSec = 0f, float graceSec = PostClearGraceRareSec)
        {
            if (float.IsNaN(nowSec) || float.IsInfinity(nowSec)) nowSec = 0f;
            if (float.IsNaN(graceSec) || float.IsInfinity(graceSec)) graceSec = 0f;
            nowSec = SimMath.Sanitize(nowSec); graceSec = SimMath.Sanitize(graceSec);
            bool wasJammed = state.IsJammed;
            state.IsJammed = false;
            state.JammedAtSec = 0f;
            state.AiAutoClearAtSec = 0f;
            state.ConsecutiveShots = 0;
            if (wasJammed && reduceDirt && state.Dirtiness01 > 0f && !float.IsInfinity(state.Dirtiness01))
            {
                // Wipe 75% of grit so a single-drop gun (0.25 -> 0.0625 < 0.15) stops re-jamming!
                state.Dirtiness01 = SimMath.Clamp01(state.Dirtiness01 * 0.25f);
            }
            if (wasJammed && !float.IsNaN(nowSec) && !float.IsInfinity(nowSec) && graceSec > 0f && !float.IsInfinity(graceSec))
            {
                float graceUntil = nowSec + graceSec;
                if (!float.IsNaN(graceUntil) && !float.IsInfinity(graceUntil)) state.JamGraceUntilSec = graceUntil;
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
            float dt = (state.LastShotSec > 0f && !float.IsInfinity(state.LastShotSec) && !float.IsNaN(state.LastShotSec) && now >= state.LastShotSec) ? (now - state.LastShotSec) : 0f;
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f) dt = 0f;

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
            float graceDuration = input.Mode == WeaponJamMode.Realism ? PostClearGraceRealismSec : PostClearGraceRareSec;
            if (state.IsJammed)
            {
                if (!input.IsPlayerControlled && state.AiAutoClearAtSec > 0f && now >= state.AiAutoClearAtSec)
                {
                    ClearJam(ref state, reduceDirt: true, nowSec: now, graceSec: graceDuration);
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
            if (dt <= 0.6f)
            {
                int prevShots = state.ConsecutiveShots > 0 ? state.ConsecutiveShots : 0;
                state.ConsecutiveShots = prevShots < int.MaxValue ? prevShots + 1 : int.MaxValue;
            }
            else
            {
                state.ConsecutiveShots = 1;
            }

            float dispMult = ComputeHeatDispersionMultiplier(effHeat, input.Mode, input.IsMachineGun);
            float chance = ComputeJamChance(
                effHeat,
                state.Dirtiness01,
                input.Mode,
                input.IsSuppressed,
                input.IsMachineGun,
                input.IsBoltOrShotgun,
                input.InfiniteAmmo);

            // Prevent immediate / rapid repeat jams after clearing, reloading, or picking up a weapon
            if (autoCleared || (state.JamGraceUntilSec > 0f && now < state.JamGraceUntilSec))
            {
                chance = 0f;
            }

            float rng = (float.IsNaN(input.Rng01) || float.IsInfinity(input.Rng01)) ? 1f : SimMath.Clamp01(input.Rng01);
            if (chance > 0f && rng < chance)
            {
                state.IsJammed = true;
                state.JammedAtSec = now;
                float clearU = (float.IsNaN(input.AiClearRng01) || float.IsInfinity(input.AiClearRng01))
                    ? 0.5f
                    : SimMath.Clamp01(input.AiClearRng01);
                float clearAt = now + SimMath.Lerp(MinAiClearSec, MaxAiClearSec, clearU);
                state.AiAutoClearAtSec = (!float.IsNaN(clearAt) && !float.IsInfinity(clearAt)) ? clearAt : now;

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
            if (float.IsNaN(state.Dirtiness01) || float.IsInfinity(state.Dirtiness01))
            {
                state.Dirtiness01 = 0f;
            }
            else if (state.Dirtiness01 > 0f)
            {
                state.Dirtiness01 = Math.Max(0f, state.Dirtiness01 - 0.012f);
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
