using System;

namespace DummyWarMod.Simulation
{
    public enum VfxQualityPreset
    {
        AutoZeroLoss = 0,
        UltraRealism = 1,
        LightFast = 2,
        VanillaOff = 3
    }

    public enum ColorGradingProfileId
    {
        TacticalRealism = 0,
        CinematicContrast = 1,
        ColdBodycam = 2,
        Vanilla = 3
    }

    public enum MuzzleDeviceClass
    {
        BareOrFlashHider = 0,
        MuzzleBrakeDtk = 1,
        Suppressor = 2
    }

    public enum PbrSurfaceClass
    {
        Concrete = 0,
        Asphalt = 1,
        Brick = 2,
        Wood = 3,
        Metal = 4,
        Earth = 5,
        Plaster = 6,
        Roof = 7,
        Fabric = 8
    }

    public struct VfxFrameBudget
    {
        public float NearFullFidelityRadiusM;
        public float MaxVfxDistanceM;
        public bool AllowQuarterResMicroBloom;
        public float ParticleCountScale01;
        public int MaxImpactsPerSec;
        public int MaxTransientFlashLights;
        public int ShotMarkCapacity;
        public int ScorchDecalCapacity;
        public int RainSplashInstanceCount;
    }

    public struct PostGradeSpec
    {
        public float GradeX_Contrast;
        public float GradeY_Saturation;
        public float GradeZ_GammaLift;
        public float GradeW_Vignette;
        public float WbR;
        public float WbG;
        public float WbB;
        public float BloomThreshold;
        public float BloomSoftKnee;
        public float BloomIntensity;
        public float UpscaleCrispBoost;
    }

    public struct SurfaceWetnessSpec
    {
        public float AlbedoDarkenMult;
        public float WetGlossiness;
        public float RainSplashStrength01;
    }

    public struct MuzzleGasSpec
    {
        public float FlashScale;
        public int SideJetCount;
        public float PortPuffStrength;
        public float GroundDustStrength;
        public float HotBarrelWispRateHz;
        public bool SuppressBrightFlash;
    }

    public struct BlastVisualSpec
    {
        public float ExplosionScale;
        public int DustRingCount;
        public float DustRingSpeedMps;
        public int ClodCount;
        public int SparkCount;
        public float ScorchDiameterM;
        public float SmoulderDurationSec;
        public float FlashIntensity;
        public float FlashRangeM;
    }

    /// <summary>
    /// Pure deterministic model for Zero-Loss Graphics &amp; VFX Overhaul:
    /// governs GPU/CPU VFX budgets, Smart Micro-Bloom &amp; color grading profiles,
    /// upscale sharpness compensation, PBR rain wetness, muzzle gas signatures,
    /// and multi-stage blast visuals. Zero UnityEngine dependencies.
    /// </summary>
    public static class GraphicsVfxModel
    {
        public static VfxFrameBudget EvaluateVfxFrameBudget(
            VfxQualityPreset preset,
            GovernorTier govTier,
            float emaFrameMs,
            int aliveSoldiers,
            float renderScale01)
        {
            float ms = SimMath.Sanitize(emaFrameMs, 16.6f);
            if (ms < 0f) ms = 16.6f;
            int alive = Math.Max(0, aliveSoldiers);
            float rScale = SimMath.Clamp(SimMath.Sanitize(renderScale01, 1f), 0.25f, 1.0f);

            int p = (int)preset;
            if (p < 0 || p > 3) p = 0;
            preset = (VfxQualityPreset)p;

            if (preset == VfxQualityPreset.VanillaOff)
            {
                return new VfxFrameBudget
                {
                    NearFullFidelityRadiusM = 0f,
                    MaxVfxDistanceM = 0f,
                    AllowQuarterResMicroBloom = false,
                    ParticleCountScale01 = 0f,
                    MaxImpactsPerSec = 0,
                    MaxTransientFlashLights = 0,
                    ShotMarkCapacity = 256,
                    ScorchDecalCapacity = 0,
                    RainSplashInstanceCount = 0
                };
            }

            if (preset == VfxQualityPreset.UltraRealism)
            {
                return new VfxFrameBudget
                {
                    NearFullFidelityRadiusM = 30f,
                    MaxVfxDistanceM = 145f,
                    AllowQuarterResMicroBloom = true,
                    ParticleCountScale01 = 1.0f,
                    MaxImpactsPerSec = 44,
                    MaxTransientFlashLights = 2,
                    ShotMarkCapacity = 1024,
                    ScorchDecalCapacity = 256,
                    RainSplashInstanceCount = 96
                };
            }

            if (preset == VfxQualityPreset.LightFast)
            {
                return new VfxFrameBudget
                {
                    NearFullFidelityRadiusM = 22f,
                    MaxVfxDistanceM = 75f,
                    AllowQuarterResMicroBloom = false,
                    ParticleCountScale01 = 0.55f,
                    MaxImpactsPerSec = 18,
                    MaxTransientFlashLights = 0,
                    ShotMarkCapacity = 384,
                    ScorchDecalCapacity = 96,
                    RainSplashInstanceCount = 24
                };
            }

            // AutoZeroLoss: full fidelity near the player, graceful scaling in massive battles / low FPS
            bool emergency = govTier == GovernorTier.EmergencyLow;
            bool perf = govTier == GovernorTier.Performance || ms >= 26f;
            bool massive = alive >= 80;
            bool extremeCrowd = alive >= 100;

            float maxDist = emergency ? 65f : ((perf || massive) ? 85f : 120f);
            bool allowBloom = !emergency && govTier <= GovernorTier.Performance && ms < 29f;
            float partScale = emergency ? 0.38f : (perf ? 0.60f : (massive ? 0.85f : (rScale < 0.65f ? 0.90f : 1.0f)));
            int impacts = emergency ? 12 : (perf ? 20 : (massive ? 26 : 34));
            int flashLights = emergency ? 0 : (perf ? 1 : 2);
            int shotMarks = (extremeCrowd || perf || emergency) ? 512 : 768;
            int scorchCap = emergency ? 96 : (perf ? 128 : 192);
            int rainSplashes = emergency ? 16 : (perf ? 32 : 64);

            return new VfxFrameBudget
            {
                NearFullFidelityRadiusM = 30f,
                MaxVfxDistanceM = maxDist,
                AllowQuarterResMicroBloom = allowBloom,
                ParticleCountScale01 = partScale,
                MaxImpactsPerSec = impacts,
                MaxTransientFlashLights = flashLights,
                ShotMarkCapacity = shotMarks,
                ScorchDecalCapacity = scorchCap,
                RainSplashInstanceCount = rainSplashes
            };
        }

        public static PostGradeSpec EvaluatePostGrade(
            ColorGradingProfileId profile,
            float effectiveRenderScale01,
            int lightingMode,
            WeatherMode weather)
        {
            float rScale = SimMath.Clamp(SimMath.Sanitize(effectiveRenderScale01, 1f), 0.30f, 1.0f);
            float crispBoost = SimMath.Clamp01((0.92f - rScale) / 0.55f) * 0.14f;

            int prof = (int)profile;
            if (prof < 0 || prof > 3) prof = 0;
            profile = (ColorGradingProfileId)prof;

            int lm = SimMath.Clamp(lightingMode, 0, 2);

            PostGradeSpec s;
            switch (profile)
            {
                case ColorGradingProfileId.CinematicContrast:
                    s = new PostGradeSpec
                    {
                        GradeX_Contrast = 1.62f + crispBoost,
                        GradeY_Saturation = 0.96f,
                        GradeZ_GammaLift = 0.92f,
                        GradeW_Vignette = 0.16f,
                        WbR = 1.025f,
                        WbG = 0.995f,
                        WbB = 0.965f,
                        BloomThreshold = 1.06f,
                        BloomSoftKnee = 0.52f,
                        BloomIntensity = 0.072f,
                        UpscaleCrispBoost = crispBoost
                    };
                    break;
                case ColorGradingProfileId.ColdBodycam:
                    s = new PostGradeSpec
                    {
                        GradeX_Contrast = 1.56f + crispBoost,
                        GradeY_Saturation = 0.82f,
                        GradeZ_GammaLift = 0.95f,
                        GradeW_Vignette = 0.18f,
                        WbR = 0.965f,
                        WbG = 1.00f,
                        WbB = 1.035f,
                        BloomThreshold = 1.10f,
                        BloomSoftKnee = 0.48f,
                        BloomIntensity = 0.052f,
                        UpscaleCrispBoost = crispBoost
                    };
                    break;
                case ColorGradingProfileId.Vanilla:
                    s = new PostGradeSpec
                    {
                        GradeX_Contrast = 1.50f,
                        GradeY_Saturation = 0.96f,
                        GradeZ_GammaLift = 0.94f,
                        GradeW_Vignette = 0.12f,
                        WbR = 1.02f,
                        WbG = 1.00f,
                        WbB = 0.965f,
                        BloomThreshold = 1.05f,
                        BloomSoftKnee = 0.55f,
                        BloomIntensity = 0.070f,
                        UpscaleCrispBoost = 0f
                    };
                    return s;
                default: // TacticalRealism
                    s = new PostGradeSpec
                    {
                        GradeX_Contrast = 1.52f + crispBoost,
                        GradeY_Saturation = 0.91f,
                        GradeZ_GammaLift = 0.94f,
                        GradeW_Vignette = 0.13f,
                        WbR = 1.005f,
                        WbG = 1.00f,
                        WbB = 0.985f,
                        BloomThreshold = 1.12f,
                        BloomSoftKnee = 0.50f,
                        BloomIntensity = 0.058f,
                        UpscaleCrispBoost = crispBoost
                    };
                    break;
            }

            // Slight environmental mood adaptation (keep shadows readable in Dusk/Night!)
            if (lm == 2) // Night
            {
                s.GradeZ_GammaLift = SimMath.Clamp(s.GradeZ_GammaLift + 0.035f, 0.85f, 1.10f);
                s.BloomIntensity = SimMath.Clamp(s.BloomIntensity * 1.18f, 0.02f, 0.12f);
            }
            else if (lm == 1) // Dusk
            {
                s.GradeZ_GammaLift = SimMath.Clamp(s.GradeZ_GammaLift + 0.015f, 0.85f, 1.10f);
                s.WbR = SimMath.Clamp(s.WbR + 0.015f, 0.90f, 1.10f);
            }

            if (weather == WeatherMode.Rain)
            {
                s.GradeY_Saturation = SimMath.Clamp(s.GradeY_Saturation * 0.94f, 0.70f, 1.20f);
                s.WbB = SimMath.Clamp(s.WbB + 0.018f, 0.90f, 1.10f);
            }
            else if (weather == WeatherMode.HeavyFog)
            {
                s.GradeY_Saturation = SimMath.Clamp(s.GradeY_Saturation * 0.88f, 0.70f, 1.20f);
            }

            return s;
        }

        public static SurfaceWetnessSpec EvaluateSurfaceWetness(PbrSurfaceClass surface, WeatherMode weather, float baseGloss)
        {
            float bg = SimMath.Clamp01(SimMath.Sanitize(baseGloss, 0.10f));
            int si = (int)surface;
            if (si < 0 || si > 8) surface = PbrSurfaceClass.Concrete;

            if (weather == WeatherMode.Clear)
            {
                return new SurfaceWetnessSpec
                {
                    AlbedoDarkenMult = 1.0f,
                    WetGlossiness = bg,
                    RainSplashStrength01 = 0f
                };
            }

            if (weather == WeatherMode.Overcast || weather == WeatherMode.HeavyFog)
            {
                float damp = weather == WeatherMode.HeavyFog ? 0.95f : 0.98f;
                float glossLift = surface == PbrSurfaceClass.Metal ? 0.06f : (surface == PbrSurfaceClass.Asphalt ? 0.08f : 0.04f);
                return new SurfaceWetnessSpec
                {
                    AlbedoDarkenMult = surface == PbrSurfaceClass.Metal ? 1.0f : damp,
                    WetGlossiness = SimMath.Clamp(bg + glossLift, bg, 0.80f),
                    RainSplashStrength01 = 0f
                };
            }

            // WeatherMode.Rain
            float darken;
            float wetGloss;
            float splash;
            switch (surface)
            {
                case PbrSurfaceClass.Asphalt:
                    darken = 0.76f; wetGloss = SimMath.Max(bg, 0.72f); splash = 1.0f; break;
                case PbrSurfaceClass.Roof:
                    darken = 0.79f; wetGloss = SimMath.Max(bg, 0.64f); splash = 0.90f; break;
                case PbrSurfaceClass.Concrete:
                    darken = 0.80f; wetGloss = SimMath.Max(bg, 0.58f); splash = 0.85f; break;
                case PbrSurfaceClass.Brick:
                    darken = 0.82f; wetGloss = SimMath.Max(bg, 0.42f); splash = 0.25f; break;
                case PbrSurfaceClass.Wood:
                    darken = 0.78f; wetGloss = SimMath.Max(bg, 0.50f); splash = 0.50f; break;
                case PbrSurfaceClass.Plaster:
                    darken = 0.86f; wetGloss = SimMath.Max(bg, 0.36f); splash = 0.15f; break;
                case PbrSurfaceClass.Earth:
                    darken = 0.76f; wetGloss = SimMath.Max(bg, 0.38f); splash = 0.65f; break;
                case PbrSurfaceClass.Metal:
                    darken = 0.96f; wetGloss = SimMath.Max(bg, 0.68f); splash = 0.75f; break;
                default: // Fabric
                    darken = 0.84f; wetGloss = SimMath.Max(bg, 0.18f); splash = 0.10f; break;
            }

            return new SurfaceWetnessSpec
            {
                AlbedoDarkenMult = darken,
                WetGlossiness = SimMath.Clamp01(wetGloss),
                RainSplashStrength01 = splash
            };
        }

        public static MuzzleGasSpec EvaluateMuzzleGas(
            MuzzleDeviceClass device,
            float caliberEnergyJ,
            float barrelHeat01,
            float heightAboveGroundM,
            bool isShotgun)
        {
            float energy = SimMath.Clamp(SimMath.Sanitize(caliberEnergyJ, 1800f), 150f, 18000f);
            float heat = SimMath.Clamp01(SimMath.Sanitize(barrelHeat01, 0f));
            float hGround = SimMath.Clamp(SimMath.Sanitize(heightAboveGroundM, 1.4f), 0f, 10f);
            float energyNorm = SimMath.Clamp(energy / 2200f, 0.45f, 2.2f);

            int dev = (int)device;
            if (dev < 0 || dev > 2) device = MuzzleDeviceClass.BareOrFlashHider;

            float wispHz = heat > 0.35f ? SimMath.Lerp(1.6f, 6.0f, SimMath.Clamp01((heat - 0.35f) / 0.65f)) : 0f;

            if (device == MuzzleDeviceClass.Suppressor)
            {
                float supWisp = heat > 0.25f ? SimMath.Lerp(2.2f, 6.8f, SimMath.Clamp01((heat - 0.25f) / 0.75f)) : 0f;
                return new MuzzleGasSpec
                {
                    FlashScale = 0.22f * (isShotgun ? 1.25f : 1.0f),
                    SideJetCount = 0,
                    PortPuffStrength = SimMath.Clamp(0.85f + 0.15f * heat, 0f, 1.25f),
                    GroundDustStrength = 0f,
                    HotBarrelWispRateHz = supWisp,
                    SuppressBrightFlash = true
                };
            }

            if (device == MuzzleDeviceClass.MuzzleBrakeDtk)
            {
                float dust = hGround < 0.85f
                    ? SimMath.Clamp((1f - hGround / 0.85f) * 1.15f * energyNorm, 0f, 1.8f)
                    : 0f;
                return new MuzzleGasSpec
                {
                    FlashScale = SimMath.Clamp((isShotgun ? 1.38f : 1.18f) * (0.85f + 0.15f * energyNorm), 0.5f, 2.4f),
                    SideJetCount = 2,
                    PortPuffStrength = SimMath.Clamp(0.45f + 0.25f * heat, 0f, 1.0f),
                    GroundDustStrength = dust,
                    HotBarrelWispRateHz = wispHz,
                    SuppressBrightFlash = false
                };
            }

            float bareDust = hGround < 0.55f
                ? SimMath.Clamp((1f - hGround / 0.55f) * 0.70f * energyNorm, 0f, 1.2f)
                : 0f;
            return new MuzzleGasSpec
            {
                FlashScale = SimMath.Clamp((isShotgun ? 1.25f : 0.92f) * (0.85f + 0.15f * energyNorm), 0.4f, 2.2f),
                SideJetCount = 0,
                PortPuffStrength = SimMath.Clamp(0.40f + 0.20f * heat, 0f, 0.95f),
                GroundDustStrength = bareDust,
                HotBarrelWispRateHz = wispHz,
                SuppressBrightFlash = false
            };
        }

        public static BlastVisualSpec EvaluateBlastVisual(float blastPower, float particleScale01)
        {
            float p = SimMath.Clamp(SimMath.Sanitize(blastPower, 4f), 0.5f, 25f);
            float ps = SimMath.Clamp01(SimMath.Sanitize(particleScale01, 1f));
            float norm = SimMath.Clamp(p / 6.0f, 0.45f, 3.0f);

            int ring = ps <= 0.01f ? 0 : Math.Max(4, (int)Math.Round(SimMath.Lerp(8f, 22f, SimMath.Clamp01(norm * 0.45f)) * ps));
            int clods = ps <= 0.01f ? 0 : Math.Max(2, (int)Math.Round(SimMath.Lerp(4f, 12f, SimMath.Clamp01(norm * 0.45f)) * ps));
            int sparks = ps <= 0.01f ? 0 : Math.Max(4, (int)Math.Round(SimMath.Lerp(8f, 24f, SimMath.Clamp01(norm * 0.5f)) * ps));

            return new BlastVisualSpec
            {
                ExplosionScale = SimMath.Clamp(0.75f + norm * 0.55f, 0.55f, 2.65f),
                DustRingCount = ring,
                DustRingSpeedMps = SimMath.Clamp(4.5f + norm * 3.8f, 3.5f, 16f),
                ClodCount = clods,
                SparkCount = sparks,
                ScorchDiameterM = SimMath.Clamp(1.1f + norm * 1.35f, 0.8f, 5.8f),
                SmoulderDurationSec = SimMath.Clamp(3.5f + norm * 3.2f, 2.0f, 14f),
                FlashIntensity = SimMath.Clamp(2.8f + norm * 2.4f, 1.5f, 9.0f),
                FlashRangeM = SimMath.Clamp(9f + norm * 6.5f, 6f, 28f)
            };
        }
    }
}
