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
        public float GradeX_Exposure;   // DXBC cb0[5].x: exposure multiplier before ACES/filmic
        public float GradeY_Contrast;   // DXBC cb0[5].y: contrast around 0.45 pivot; >= 1.042 avoids lifting pure black!
        public float GradeZ_Saturation; // DXBC cb0[5].z: saturation lerp against luma
        public float GradeW_Vignette;   // DXBC cb0[5].w: vignette strength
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
    public struct QuarterResSsaoState
    {
        public bool Active;
        public float OverloadSec;
        public float HeadroomSec;
    }

    public struct AtmosphericVisualSpec
    {
        public float ConeDensity;
        public float LaserHdrMultiplier;
        public int DustCount;
        public float DustAlpha;
        public float HaloAlpha;
        public float HaloSizeDeg;
    }

    public struct WeaponHeatGlowSpec
    {
        public float Intensity;
        public float R, G, B;
    }

    public struct WeaponThermalState
    {
        public float BarrelTemp01;
        public float SuppressorTemp01;
    }

    public struct VisorDropletSpec
    {
        public float Wetness;
        public float SpawnRateHz;
        public float DryRateHz;
        public float ClearCenterFraction;
        public bool Visible;
    }

    public struct CaliberVaporTrailSpec
    {
        public bool Enabled;
        public float LifetimeSec;
        public float WidthM;
        public int MaxPerSecond;
    }

    public struct ShadowOffLightingScale
    {
        public float SunIntensityScale;
        public float AmbientIntensityScale;
        public float ReflectionIntensityScale;
    }

    public static class GraphicsVfxModel
    {
        // Exact DXBC Pass 5 zero-black-lift threshold: saturate((t * 0.97 - 0.432) * _Grade.y + 0.45)
        // Solving for t = 0 => _Grade.y >= 0.45 / 0.432 = 1.0416667 keeps pure black at 0.0 (no milky grey haze).
        public const float ZeroBlackLiftContrast = 1.042f;

        // Compensates for unoccluded direct sun + ambient + sky reflection when shadows are disabled,
        // without double-darkening trenches once Pass 5 exposure/contrast are calibrated.
        public static ShadowOffLightingScale EvaluateShadowOffLightingScale(bool shadowsDisabled)
        {
            if (!shadowsDisabled)
            {
                return new ShadowOffLightingScale
                {
                    SunIntensityScale = 1.0f,
                    AmbientIntensityScale = 1.0f,
                    ReflectionIntensityScale = 1.0f
                };
            }
            return new ShadowOffLightingScale
            {
                SunIntensityScale = 0.92f,
                AmbientIntensityScale = 0.86f,
                ReflectionIntensityScale = 0.72f
            };
        }
        // UHD live profiles: geometry depth costs ~7 FPS at 20 alive, but stays within budget at 14.
        public const int SsaoDisableAlive = 18;
        public const int SsaoReturnBelowAlive = 16;
        public static float EvaluateConeViewFade(float axisAlignment)
        {
            float t = SimMath.Clamp((Math.Abs(SimMath.Sanitize(axisAlignment)) - 0.65f) / 0.33f, 0f, 1f);
            return 1f - t * t;
        }
        public static float GetSsaoRefreshIntervalSec(bool cameraMoving) => cameraMoving ? 0.05f : 0.10f;
        public static bool ShouldRefreshSsao(bool active, bool historyValid, float nowSec, float nextRefreshSec)
        {
            if (!active) return false;
            return !historyValid || SimMath.Sanitize(nowSec) >= SimMath.Sanitize(nextRefreshSec);
        }
        // Stateless transition: caller owns the clock, making hysteresis deterministic in tests.
        public static QuarterResSsaoState EvaluateQuarterResSsaoState(
            QuarterResSsaoState previous, GovernorTier tier, float emaFrameMs, int alive, float deltaSec)
        {
            float dt = SimMath.Clamp(SimMath.Sanitize(deltaSec), 0f, 1f);
            float ms = SimMath.Clamp(SimMath.Sanitize(emaFrameMs, 30f), 0f, 1000f);
            previous.OverloadSec = SimMath.Clamp(SimMath.Sanitize(previous.OverloadSec), 0f, 0.75f);
            previous.HeadroomSec = SimMath.Clamp(SimMath.Sanitize(previous.HeadroomSec), 0f, 3f);
            if (tier == GovernorTier.EmergencyLow)
                return new QuarterResSsaoState();
            if (previous.Active)
            {
                previous.HeadroomSec = 0f;
                previous.OverloadSec = ms >= 28.5f || alive >= SsaoDisableAlive ? previous.OverloadSec + dt : 0f;
                if (previous.OverloadSec >= 0.75f) return new QuarterResSsaoState();
            }
            else
            {
                previous.OverloadSec = 0f;
                previous.HeadroomSec = ms <= 22.5f && alive < SsaoReturnBelowAlive ? previous.HeadroomSec + dt : 0f;
                if (previous.HeadroomSec >= 3f)
                    return new QuarterResSsaoState { Active = true };
            }
            return previous;
        }

        public static AtmosphericVisualSpec EvaluateAtmosphericVisuals(int lightingMode, WeatherMode weather,
            bool indoors, bool inSmoke, bool enabled = true)
        {
            if (!enabled) return new AtmosphericVisualSpec { LaserHdrMultiplier = 1f };
            bool dark = lightingMode == 2 || weather == WeatherMode.Rain || weather == WeatherMode.HeavyFog;
            bool dust = indoors || lightingMode == 1;
            return new AtmosphericVisualSpec
            {
                ConeDensity = inSmoke ? 0.72f : dark ? 0.48f : dust ? 0.26f : 0.06f,
                LaserHdrMultiplier = inSmoke ? 2.6f : dark ? 1.8f : lightingMode == 1 ? 1.35f : 1f,
                DustCount = dust ? 56 : 0,
                DustAlpha = indoors ? 0.055f : 0.035f,
                HaloAlpha = weather == WeatherMode.Clear && !indoors ? (lightingMode == 2 ? 0.09f : 0.16f) : 0.025f,
                HaloSizeDeg = lightingMode == 2 ? 9f : 13f
            };
        }

        /// <summary>
        /// Steps independent barrel and suppressor thermal accumulators with realistic heat capacity
        /// and Newtonian cooling:
        /// - 30 rifle rounds (1 mag, ~3s): suppressor ~0.24 (0 glow), barrel ~0.15 (0 glow).
        /// - 60 consecutive rifle rounds (~6.5s): suppressor ~0.44 (subtle dark cherry), barrel ~0.28 (0 glow).
        /// - 115 consecutive rounds (~12s): barrel ~0.50 (subtle dark cherry), suppressor ~0.72 (warm cherry).
        /// </summary>
        public static void StepWeaponThermal(
            ref WeaponThermalState state,
            int shotsFiredDelta,
            MuzzleDeviceClass device,
            bool isPistol,
            bool isMachineGun,
            float deltaSec)
        {
            float barrel = SimMath.Clamp01(SimMath.Sanitize(state.BarrelTemp01));
            float supp = SimMath.Clamp01(SimMath.Sanitize(state.SuppressorTemp01));
            float dt = SimMath.Clamp(SimMath.Sanitize(deltaSec), 0f, 1f);
            int shots = shotsFiredDelta > 0 ? Math.Min(shotsFiredDelta, 60) : 0;

            if (shots > 0)
            {
                float barrelGain = isPistol ? 0.0025f : (isMachineGun ? 0.0044f : 0.0052f);
                barrel = SimMath.Clamp01(barrel + barrelGain * shots);
                if (device == MuzzleDeviceClass.Suppressor)
                {
                    float suppGain = isPistol ? 0.0045f : (isMachineGun ? 0.0065f : 0.0085f);
                    supp = SimMath.Clamp01(supp + suppGain * shots);
                }
            }

            if (dt > 0f)
            {
                barrel = SimMath.Clamp01(barrel - (0.008f + 0.018f * barrel) * dt);
                supp = SimMath.Clamp01(supp - (0.011f + 0.022f * supp) * dt);
            }

            state.BarrelTemp01 = barrel;
            state.SuppressorTemp01 = supp;
        }

        public static WeaponHeatGlowSpec EvaluateWeaponHeatGlow(MuzzleDeviceClass device, float heat01)
        {
            float heat = SimMath.Clamp01(SimMath.Sanitize(heat01));
            float threshold = device == MuzzleDeviceClass.Suppressor ? 0.42f : 0.48f;
            if (heat <= threshold) return new WeaponHeatGlowSpec();
            float t = SimMath.Clamp01((heat - threshold) / (1f - threshold));
            float peak = device == MuzzleDeviceClass.Suppressor ? 1.55f : 1.35f;
            return new WeaponHeatGlowSpec
            {
                Intensity = t * t * peak,
                R = 1f,
                G = SimMath.Lerp(0.018f, 0.24f, t),
                B = SimMath.Lerp(0.004f, 0.018f, t)
            };
        }

        public static VisorDropletSpec EvaluateVisorDroplets(float wetness, bool raining, bool underRoof,
            float explosionSplash01, bool scopeSight, float deltaSec)
        {
            float dt = SimMath.Clamp(SimMath.Sanitize(deltaSec), 0f, 1f);
            float dryRate = underRoof ? 0.12f : 0.045f;
            bool wet = raining && !underRoof;
            float w = SimMath.Clamp01(SimMath.Sanitize(wetness) + (wet ? 0.22f : -dryRate) * dt
                + SimMath.Clamp01(SimMath.Sanitize(explosionSplash01)) * 0.65f);
            return new VisorDropletSpec { Wetness = w, SpawnRateHz = wet ? 3.2f : 0f,
                DryRateHz = dryRate, ClearCenterFraction = 0.36f, Visible = !scopeSight && w > 0.001f };
        }

        public static CaliberVaporTrailSpec EvaluateCaliberVaporTrail(float massGrams, float speedMps)
        {
            bool enabled = SimMath.Sanitize(massGrams) >= 8.5f && SimMath.Sanitize(speedMps) >= 720f;
            return new CaliberVaporTrailSpec { Enabled = enabled, LifetimeSec = enabled ? 0.085f : 0f,
                WidthM = enabled ? 0.024f : 0f, MaxPerSecond = enabled ? 6 : 0 };
        }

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
            WeatherMode weather,
            bool shadowsDisabled = false)
        {
            float rScale = SimMath.Clamp(SimMath.Sanitize(effectiveRenderScale01, 1f), 0.30f, 1.0f);
            float crispBoost = SimMath.Clamp01((0.92f - rScale) / 0.55f) * 0.14f;
            float crispContrast = crispBoost * 0.08f;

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
                        GradeX_Exposure = 1.20f,
                        GradeY_Contrast = 1.052f + crispContrast,
                        GradeZ_Saturation = 1.04f,
                        GradeW_Vignette = 0.14f,
                        WbR = 1.02f,
                        WbG = 0.995f,
                        WbB = 0.97f,
                        BloomThreshold = 1.32f,
                        BloomSoftKnee = 0.30f,
                        BloomIntensity = 0.052f,
                        UpscaleCrispBoost = crispBoost
                    };
                    break;
                case ColorGradingProfileId.ColdBodycam:
                    s = new PostGradeSpec
                    {
                        GradeX_Exposure = 1.12f,
                        GradeY_Contrast = 1.046f + crispContrast,
                        GradeZ_Saturation = 0.84f,
                        GradeW_Vignette = 0.15f,
                        WbR = 0.965f,
                        WbG = 1.00f,
                        WbB = 1.035f,
                        BloomThreshold = 1.36f,
                        BloomSoftKnee = 0.26f,
                        BloomIntensity = 0.038f,
                        UpscaleCrispBoost = crispBoost
                    };
                    break;
                case ColorGradingProfileId.Vanilla:
                    s = new PostGradeSpec
                    {
                        GradeX_Exposure = 1.50f,
                        GradeY_Contrast = 0.96f,
                        GradeZ_Saturation = 0.94f,
                        GradeW_Vignette = 0.12f,
                        WbR = 1.02f,
                        WbG = 1.00f,
                        WbB = 0.965f,
                        BloomThreshold = 1.05f,
                        BloomSoftKnee = 0.55f,
                        BloomIntensity = 0.070f,
                        UpscaleCrispBoost = 0f
                    };
                    if (!shadowsDisabled) return s;
                    s.GradeX_Exposure = SimMath.Clamp(s.GradeX_Exposure * 0.94f, 0.70f, 1.50f);
                    s.GradeY_Contrast = SimMath.Clamp(SimMath.Max(s.GradeY_Contrast, ZeroBlackLiftContrast) + 0.004f, ZeroBlackLiftContrast, 1.064f);
                    s.BloomThreshold += 0.22f;
                    s.BloomSoftKnee = SimMath.Min(s.BloomSoftKnee, 0.20f);
                    s.BloomIntensity *= 0.55f;
                    return s;
                default: // TacticalRealism
                    s = new PostGradeSpec
                    {
                        GradeX_Exposure = 1.16f,
                        GradeY_Contrast = 1.042f + crispContrast,
                        GradeZ_Saturation = 0.98f,
                        GradeW_Vignette = 0.11f,
                        WbR = 1.005f,
                        WbG = 1.00f,
                        WbB = 0.985f,
                        BloomThreshold = 1.38f,
                        BloomSoftKnee = 0.28f,
                        BloomIntensity = 0.042f,
                        UpscaleCrispBoost = crispBoost
                    };
                    break;
            }

            if (shadowsDisabled)
            {
                s.GradeX_Exposure = SimMath.Clamp(s.GradeX_Exposure * 0.95f, 0.70f, 1.50f);
                s.GradeY_Contrast = SimMath.Clamp(SimMath.Max(s.GradeY_Contrast, ZeroBlackLiftContrast) + 0.004f, ZeroBlackLiftContrast, 1.064f);
                s.BloomThreshold += 0.22f;
                s.BloomSoftKnee = SimMath.Min(s.BloomSoftKnee, 0.20f);
                s.BloomIntensity *= 0.55f;
            }

            // Environmental mood adaptation on TRUE DXBC Pass 5 channels (never drop GradeY_Contrast below ZeroBlackLiftContrast!)
            if (lm == 2) // Night
            {
                s.GradeX_Exposure = SimMath.Clamp(s.GradeX_Exposure * 1.06f, 0.70f, 1.30f);
                s.GradeY_Contrast = SimMath.Clamp(s.GradeY_Contrast - 0.004f, ZeroBlackLiftContrast, 1.065f);
                s.BloomIntensity = SimMath.Clamp(s.BloomIntensity * 1.15f, 0.02f, 0.12f);
            }
            else if (lm == 1) // Dusk
            {
                s.GradeX_Exposure = SimMath.Clamp(s.GradeX_Exposure * 1.02f, 0.70f, 1.30f);
                s.WbR = SimMath.Clamp(s.WbR + 0.015f, 0.90f, 1.10f);
            }

            if (weather == WeatherMode.Rain)
            {
                s.GradeZ_Saturation = SimMath.Clamp(s.GradeZ_Saturation * 0.94f, 0.65f, 1.20f);
                s.WbB = SimMath.Clamp(s.WbB + 0.018f, 0.90f, 1.10f);
            }
            else if (weather == WeatherMode.HeavyFog)
            {
                s.GradeZ_Saturation = SimMath.Clamp(s.GradeZ_Saturation * 0.88f, 0.65f, 1.20f);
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

        public static bool IsPolishableWeaponShader(string shaderName)
        {
            if (string.IsNullOrEmpty(shaderName)) return false;
            return shaderName == "Standard"
                || shaderName == "CombatSandbox/Rifle finish"
                || shaderName == "Diffuse";
        }

        public static bool ShouldSkipWeaponPolishRenderer(string rendererName, bool hasScopeSight)
        {
            if (hasScopeSight || string.IsNullOrEmpty(rendererName)) return true;
            if (rendererName.StartsWith("DW_", StringComparison.Ordinal)) return true;
            string low = rendererName.ToLowerInvariant();
            if (low == "optic" || low.StartsWith("(old)", StringComparison.Ordinal)) return true;
            return low.Contains("lens")
                || low.Contains("glass")
                || low.Contains("dot")
                || low.Contains("reticle")
                || low.Contains("chevron")
                || low.Contains("tritium")
                || low.Contains("fiber")
                || low.Contains("led")
                || low.Contains("laser")
                || low.Contains("glow")
                || low.Contains("eyepiece")
                || low.Contains("scope_view");
        }
    }
}
