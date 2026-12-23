namespace DummyWarMod.Simulation
{
    public enum AcousticEnvironment
    {
        Outdoor = 0,
        SemiEnclosed = 1,
        IndoorCQB = 2,
        Corridor = 3,
        Forest = 4,
        Trench = 5
    }

    public enum WeatherMode
    {
        Clear = 0,
        Overcast = 1,
        Rain = 2,
        HeavyFog = 3
    }

    public struct AcousticProfile
    {
        public AcousticEnvironment Environment;
        public float ResonanceGain;
        public float LowPassCutoffHz;
        public float DistanceRolloffScale;
        public float EstimatedRoomRadiusM; // Estimated enclosure half-width from probe rays (2..45m)
        public float TailDecaySec;         // Environmental reverb/tail decay length (0.45..2.6s)
        public float EarlyReflectionMs;    // First wall reflection slapback delay (12..110ms)
        public float BaseWetMix01;         // Close-range tail/reflection mix (0.16..0.52)
        public float FarWetMix01;          // Distant tail/reflection mix (0.48..0.88)
        public float Absorption01;         // High-frequency surface absorption (forest/trench > concrete)
    }

    public struct WeatherProfile
    {
        public WeatherMode Mode;
        public float BloodWashRateMultiplier;
        public float AiVisibilityMultiplier;
        public float RainIntensity01;
        public bool EnableFog;
    }

    public struct SensorVisibilityResult
    {
        public float VisualRangeM;
        public float ThermalRangeM;
        public float VisualMultiplier;
        public float ThermalMultiplier;
    }

    /// <summary>
    /// Pure simulation model for 6-environment tactical acoustics (Outdoor/OpenField, Urban/SemiEnclosed,
    /// IndoorCQB/Room, Corridor, Forest, Trench) and Dynamic Weather (Clear/Overcast/Rain/Fog).
    /// </summary>
    public static class AtmosphereWeatherModel
    {
        /// <summary>
        /// Backwards-compatible 2-arg acoustic evaluator (keeps existing unit tests intact).
        /// </summary>
        public static AcousticProfile EvaluateAcoustics(bool roofAbove, int nearbyWallHits)
        {
            if (roofAbove && nearbyWallHits >= 2)
            {
                return BuildProfile(AcousticEnvironment.IndoorCQB, 4.8f);
            }
            if (roofAbove || nearbyWallHits >= 2)
            {
                return BuildProfile(AcousticEnvironment.SemiEnclosed, 11.0f);
            }
            return BuildProfile(AcousticEnvironment.Outdoor, 32.0f);
        }

        /// <summary>
        /// Detailed 6-environment acoustic classifier driven by multi-ray probe distances and surface types:
        /// - Corridor: roof + narrow axis (<= 4.5m) with long orthogonal axis (>= 2.1x wider)
        /// - IndoorCQB (Room): roof + >= 2 walls
        /// - Trench: open sky + >= 2 very close earth/sandbag/wall hits (<= 3.8m)
        /// - Forest: open sky + >= 2 soft foliage/wood hits without hard concrete enclosure
        /// - SemiEnclosed (Urban): open sky + >= 2 hard walls within 24m (or overhanging roof)
        /// - Outdoor (OpenField): open sky, open terrain
        /// </summary>
        public static AcousticProfile EvaluateDetailedAcoustics(
            bool roofAbove,
            float ceilingDistM,
            float frontDistM,
            float backDistM,
            float leftDistM,
            float rightDistM,
            int hardWallHitsWithin24M,
            int closeWallsWithin4M,
            int softFoliageHits)
        {
            float f = ClampProbeDist(frontDistM, 36f);
            float b = ClampProbeDist(backDistM, 36f);
            float l = ClampProbeDist(leftDistM, 36f);
            float r = ClampProbeDist(rightDistM, 36f);
            float spanZ = f + b;
            float spanX = l + r;
            float avgRadius = (f + b + l + r) * 0.25f;

            if (roofAbove)
            {
                float narrow = spanX < spanZ ? spanX : spanZ;
                float wide = spanX > spanZ ? spanX : spanZ;
                if (narrow <= 6.2f && wide >= narrow * 2.05f && closeWallsWithin4M >= 2)
                {
                    return BuildProfile(AcousticEnvironment.Corridor, SimMath.Clamp(narrow * 0.5f, 1.5f, 4.5f));
                }
                if (hardWallHitsWithin24M >= 2 || closeWallsWithin4M >= 1)
                {
                    float roomR = SimMath.Clamp(avgRadius, 2.2f, 14.0f);
                    return BuildProfile(AcousticEnvironment.IndoorCQB, roomR);
                }
                return BuildProfile(AcousticEnvironment.SemiEnclosed, SimMath.Clamp(avgRadius, 4.5f, 18.0f));
            }

            // Open sky environments
            if (closeWallsWithin4M >= 2 && (softFoliageHits < 2 || (f <= 3.8f || b <= 3.8f || l <= 3.8f || r <= 3.8f)))
            {
                float trenchR = SimMath.Clamp(SimMath.Min(spanX, spanZ) * 0.5f, 1.2f, 4.2f);
                return BuildProfile(AcousticEnvironment.Trench, trenchR);
            }

            if (softFoliageHits >= 2 && hardWallHitsWithin24M < 2)
            {
                return BuildProfile(AcousticEnvironment.Forest, SimMath.Clamp(avgRadius, 8.0f, 28.0f));
            }

            if (hardWallHitsWithin24M >= 2)
            {
                return BuildProfile(AcousticEnvironment.SemiEnclosed, SimMath.Clamp(avgRadius, 6.0f, 24.0f));
            }

            return BuildProfile(AcousticEnvironment.Outdoor, SimMath.Clamp(avgRadius, 18.0f, 45.0f));
        }

        private static float ClampProbeDist(float d, float maxM)
        {
            if (float.IsNaN(d) || float.IsInfinity(d) || d <= 0f) return maxM;
            return SimMath.Clamp(d, 0.5f, maxM);
        }

        private static AcousticProfile BuildProfile(AcousticEnvironment env, float radiusM)
        {
            float r = SimMath.Clamp(SimMath.Sanitize(radiusM), 1.2f, 45f);
            switch (env)
            {
                case AcousticEnvironment.IndoorCQB:
                    return new AcousticProfile
                    {
                        Environment = env,
                        ResonanceGain = 1.18f,
                        LowPassCutoffHz = 16500f,
                        DistanceRolloffScale = 0.85f,
                        EstimatedRoomRadiusM = r,
                        TailDecaySec = SimMath.Clamp(0.45f + r * 0.055f, 0.45f, 1.25f),
                        EarlyReflectionMs = SimMath.Clamp((2f * r / 343f) * 1000f, 12f, 55f),
                        BaseWetMix01 = 0.44f,
                        FarWetMix01 = 0.80f,
                        Absorption01 = 0.28f
                    };

                case AcousticEnvironment.Corridor:
                    return new AcousticProfile
                    {
                        Environment = env,
                        ResonanceGain = 1.24f,
                        LowPassCutoffHz = 15200f,
                        DistanceRolloffScale = 0.80f,
                        EstimatedRoomRadiusM = r,
                        TailDecaySec = SimMath.Clamp(0.70f + r * 0.08f, 0.70f, 1.35f),
                        EarlyReflectionMs = SimMath.Clamp((2f * r / 343f) * 1000f, 10f, 34f),
                        BaseWetMix01 = 0.52f,
                        FarWetMix01 = 0.88f,
                        Absorption01 = 0.22f
                    };

                case AcousticEnvironment.Trench:
                    return new AcousticProfile
                    {
                        Environment = env,
                        ResonanceGain = 1.12f,
                        LowPassCutoffHz = 14800f,
                        DistanceRolloffScale = 0.90f,
                        EstimatedRoomRadiusM = r,
                        TailDecaySec = 0.85f,
                        EarlyReflectionMs = SimMath.Clamp((2f * r / 343f) * 1000f, 12f, 32f),
                        BaseWetMix01 = 0.36f,
                        FarWetMix01 = 0.68f,
                        Absorption01 = 0.62f
                    };

                case AcousticEnvironment.Forest:
                    return new AcousticProfile
                    {
                        Environment = env,
                        ResonanceGain = 0.98f,
                        LowPassCutoffHz = 17800f,
                        DistanceRolloffScale = 0.96f,
                        EstimatedRoomRadiusM = r,
                        TailDecaySec = 1.45f,
                        EarlyReflectionMs = 46f,
                        BaseWetMix01 = 0.26f,
                        FarWetMix01 = 0.62f,
                        Absorption01 = 0.68f
                    };

                case AcousticEnvironment.SemiEnclosed: // Urban / courtyard / streets with hard building facades
                    return new AcousticProfile
                    {
                        Environment = env,
                        ResonanceGain = 1.08f,
                        LowPassCutoffHz = 19000f,
                        DistanceRolloffScale = 0.94f,
                        EstimatedRoomRadiusM = r,
                        TailDecaySec = SimMath.Clamp(1.15f + r * 0.04f, 1.15f, 2.05f),
                        EarlyReflectionMs = SimMath.Clamp((2f * r / 343f) * 1000f, 30f, 115f),
                        BaseWetMix01 = 0.34f,
                        FarWetMix01 = 0.78f,
                        Absorption01 = 0.32f
                    };

                case AcousticEnvironment.Outdoor:
                default:
                    return new AcousticProfile
                    {
                        Environment = AcousticEnvironment.Outdoor,
                        ResonanceGain = 1.00f,
                        LowPassCutoffHz = 22000f,
                        DistanceRolloffScale = 1.00f,
                        EstimatedRoomRadiusM = r,
                        TailDecaySec = 2.35f,
                        EarlyReflectionMs = 88f,
                        BaseWetMix01 = 0.20f,
                        FarWetMix01 = 0.68f,
                        Absorption01 = 0.45f
                    };
            }
        }

        public static WeatherProfile GetWeatherProfile(WeatherMode mode)
        {
            switch (mode)
            {
                case WeatherMode.Overcast:
                    return new WeatherProfile { Mode = mode, BloodWashRateMultiplier = 1.15f, AiVisibilityMultiplier = 0.92f, RainIntensity01 = 0f, EnableFog = true };
                case WeatherMode.Rain:
                    return new WeatherProfile { Mode = mode, BloodWashRateMultiplier = 2.65f, AiVisibilityMultiplier = 0.78f, RainIntensity01 = 0.85f, EnableFog = true };
                case WeatherMode.HeavyFog:
                    return new WeatherProfile { Mode = mode, BloodWashRateMultiplier = 1.35f, AiVisibilityMultiplier = 0.58f, RainIntensity01 = 0f, EnableFog = true };
                case WeatherMode.Clear:
                default:
                    return new WeatherProfile { Mode = WeatherMode.Clear, BloodWashRateMultiplier = 1.00f, AiVisibilityMultiplier = 1.00f, RainIntensity01 = 0f, EnableFog = false };
            }
        }

        /// <summary>
        /// Evaluates how fog, rain, and darkness affect visual and thermal AI detection ranges.
        /// Darkness strongly cuts visual sight while slightly improving thermal contrast;
        /// heavy fog/rain degrade visual sight heavily and thermal sight moderately.
        /// </summary>
        public static SensorVisibilityResult EvaluateSensorDetectionRange(
            float baseVisualRangeM,
            float baseThermalRangeM,
            WeatherMode weather,
            float darkness01,
            float fogDensity01 = -1f)
        {
            float baseVis = (float.IsNaN(baseVisualRangeM) || float.IsInfinity(baseVisualRangeM) || baseVisualRangeM < 0f)
                ? 0f : baseVisualRangeM;
            float baseTherm = (float.IsNaN(baseThermalRangeM) || float.IsInfinity(baseThermalRangeM) || baseThermalRangeM < 0f)
                ? 0f : baseThermalRangeM;
            float dark = SimMath.Clamp01(SimMath.Sanitize(darkness01));

            WeatherProfile wp = GetWeatherProfile(weather);
            float rain = SimMath.Clamp01(wp.RainIntensity01);
            float fog = (float.IsNaN(fogDensity01) || float.IsInfinity(fogDensity01) || fogDensity01 < 0f)
                ? (weather == WeatherMode.HeavyFog ? 0.85f : (weather == WeatherMode.Rain ? 0.35f : (weather == WeatherMode.Overcast ? 0.15f : 0f)))
                : SimMath.Clamp01(fogDensity01);

            float visMult = wp.AiVisibilityMultiplier * (1f - dark * 0.62f) * (1f - fog * 0.45f);
            visMult = SimMath.Clamp(visMult, 0.12f, 1.05f);

            float thermalContrastBoost = 1f + dark * 0.12f;
            float thermalMult = thermalContrastBoost * (1f - rain * 0.22f) * (1f - fog * 0.28f);
            thermalMult = SimMath.Clamp(thermalMult, 0.35f, 1.15f);

            return new SensorVisibilityResult
            {
                VisualRangeM = baseVis * visMult,
                ThermalRangeM = baseTherm * thermalMult,
                VisualMultiplier = visMult,
                ThermalMultiplier = thermalMult
            };
        }
    }
}
