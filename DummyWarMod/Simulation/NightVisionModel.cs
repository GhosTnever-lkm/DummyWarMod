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

        public static NvgTubeMode CycleMode(NvgTubeMode current)
        {
            if (current == NvgTubeMode.Off) return NvgTubeMode.GreenP43;
            if (current == NvgTubeMode.GreenP43) return NvgTubeMode.WhitePhosphor;
            return NvgTubeMode.Off;
        }

        public static NvgRuntimeState Step(NvgRuntimeState state, float externalFlashIntensity01, float dt)
        {
            if (float.IsNaN(dt) || dt < 0f) dt = 0f;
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

        private static float Clamp01(float v)
        {
            if (float.IsNaN(v) || v < 0f) return 0f;
            return v > 1f ? 1f : v;
        }
    }
}
