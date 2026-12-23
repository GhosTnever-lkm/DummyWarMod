using System;

namespace DummyWarMod.Simulation
{
    public enum NvgTubeMode
    {
        Off = 0,
        GreenP43 = 1,
        WhitePhosphor = 2
    }

    public struct NvgRuntimeState
    {
        public NvgTubeMode Mode;
        public float Battery01;
        public float AutoGateBloom01;
        public float EffectiveGain;
        public bool PowerDepleted;

        public static NvgRuntimeState CreateFresh()
        {
            return new NvgRuntimeState
            {
                Mode = NvgTubeMode.Off,
                Battery01 = 1f,
                AutoGateBloom01 = 0f,
                EffectiveGain = 0f,
                PowerDepleted = false
            };
        }
    }

    /// <summary>
    /// Pure simulation model for Helmet-Mounted Night Vision Goggles (Gen-3 P43 Green / White Phosphor):
    /// - Battery drain (~360s continuous runtime) with clean cutoff
    /// - Auto-gating bloom protection against bright explosions/flares/flashbangs with 1.4s recovery
    /// </summary>
    public static class NightVisionModel
    {
        public const float FullBatteryRuntimeSec = 360f;
        public const float BloomDecayPerSec = 0.72f;
        public const float FireBloomCap01 = 0.55f;
        public const float MuzzleFlashWeight = 0.68f;
        public const float MinGatedGainScale = 0.25f;

        public static NvgTubeMode CycleMode(NvgTubeMode current)
        {
            if (current == NvgTubeMode.Off) return NvgTubeMode.GreenP43;
            if (current == NvgTubeMode.GreenP43) return NvgTubeMode.WhitePhosphor;
            return NvgTubeMode.Off;
        }

        public static NvgRuntimeState Step(NvgRuntimeState state, float externalFlashIntensity01, float dt)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f) dt = 0f;
            if (dt > 0.1f) dt = 0.1f;

            float bat = Clamp01(state.Battery01);
            float bloom = Clamp01(state.AutoGateBloom01);
            float flash = Clamp01(externalFlashIntensity01);

            if (state.Mode == NvgTubeMode.Off)
            {
                bloom = Clamp01(bloom - BloomDecayPerSec * 2f * dt);
                return new NvgRuntimeState
                {
                    Mode = NvgTubeMode.Off,
                    Battery01 = bat,
                    AutoGateBloom01 = bloom,
                    EffectiveGain = 0f,
                    PowerDepleted = bat <= 0.001f
                };
            }

            bat = Clamp01(bat - dt / FullBatteryRuntimeSec);
            if (bat <= 0.001f)
            {
                return new NvgRuntimeState
                {
                    Mode = NvgTubeMode.Off,
                    Battery01 = 0f,
                    AutoGateBloom01 = 0f,
                    EffectiveGain = 0f,
                    PowerDepleted = true
                };
            }

            if (flash > bloom) bloom = flash;
            else bloom = Clamp01(bloom - BloomDecayPerSec * dt);

            float baseGain = state.Mode == NvgTubeMode.WhitePhosphor ? 1.12f : 1.0f;
            float gatedGain = baseGain * (1f - bloom * 0.65f);

            return new NvgRuntimeState
            {
                Mode = state.Mode,
                Battery01 = bat,
                AutoGateBloom01 = bloom,
                EffectiveGain = gatedGain,
                PowerDepleted = false
            };
        }

        /// <summary>
        /// Computes distance-attenuated auto-gate bloom contribution from a bright flash, gunshot, or fire.
        /// </summary>
        public static float ComputeFlashSourceIntensity01(
            float rawBrightness01,
            float distanceM,
            float falloffRangeM,
            bool isContinuousFire = false)
        {
            float raw = Clamp01(rawBrightness01);
            if (raw <= 0f) return 0f;
            if (float.IsNaN(distanceM) || float.IsInfinity(distanceM) || distanceM < 0f) distanceM = 0f;
            if (float.IsNaN(falloffRangeM) || float.IsInfinity(falloffRangeM) || falloffRangeM <= 0.1f) falloffRangeM = 12f;

            float norm = distanceM / falloffRangeM;
            float atten = 1f / (1f + norm * norm);
            float scaled = raw * atten;
            if (isContinuousFire && scaled > FireBloomCap01) scaled = FireBloomCap01;
            return Clamp01(scaled);
        }

        /// <summary>
        /// Steps NVG state with separate flashbang/explosion, muzzle-flash, and continuous fire glare sources.
        /// Temporarily dims tube gain (auto-gating) and smoothly recovers without NaN/Inf artifacts.
        /// </summary>
        public static NvgRuntimeState StepWithSources(
            NvgRuntimeState state,
            float flashbangIntensity01,
            float muzzleFlashIntensity01,
            float fireAmbientIntensity01,
            float dt)
        {
            float fb = Clamp01(flashbangIntensity01);
            float muzzle = Clamp01(muzzleFlashIntensity01) * MuzzleFlashWeight;
            float fire = Clamp01(fireAmbientIntensity01);
            if (fire > FireBloomCap01) fire = FireBloomCap01;

            float combined = fb;
            if (muzzle > combined) combined = muzzle;
            if (fire > combined) combined = fire;

            NvgRuntimeState next = Step(state, combined, dt);
            if (next.Mode != NvgTubeMode.Off && !next.PowerDepleted)
            {
                float baseGain = next.Mode == NvgTubeMode.WhitePhosphor ? 1.12f : 1.0f;
                float minGain = baseGain * MinGatedGainScale;
                if (float.IsNaN(next.EffectiveGain) || float.IsInfinity(next.EffectiveGain) || next.EffectiveGain < minGain)
                {
                    next.EffectiveGain = minGain;
                }
            }
            return next;
        }

        private static float Clamp01(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) return 0f;
            return v > 1f ? 1f : v;
        }
    }
}
