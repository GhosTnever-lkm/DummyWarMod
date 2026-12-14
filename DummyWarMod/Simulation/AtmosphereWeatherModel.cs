namespace DummyWarMod.Simulation
{
    public enum AcousticEnvironment
    {
        Outdoor = 0,
        SemiEnclosed = 1,
        IndoorCQB = 2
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
    }

    public struct WeatherProfile
    {
        public WeatherMode Mode;
        public float BloodWashRateMultiplier;
        public float AiVisibilityMultiplier;
        public float RainIntensity01;
        public bool EnableFog;
    }

    /// <summary>
    /// Pure simulation model for Indoor vs Outdoor acoustics and Dynamic Weather (Clear/Overcast/Rain/Fog).
    /// </summary>
    public static class AtmosphereWeatherModel
    {
        public static AcousticProfile EvaluateAcoustics(bool roofAbove, int nearbyWallHits)
        {
            if (roofAbove && nearbyWallHits >= 2)
            {
                return new AcousticProfile
                {
                    Environment = AcousticEnvironment.IndoorCQB,
                    ResonanceGain = 1.18f,
                    LowPassCutoffHz = 16500f,
                    DistanceRolloffScale = 0.85f
                };
            }
            if (roofAbove || nearbyWallHits >= 2)
            {
                return new AcousticProfile
                {
                    Environment = AcousticEnvironment.SemiEnclosed,
                    ResonanceGain = 1.08f,
                    LowPassCutoffHz = 19000f,
                    DistanceRolloffScale = 0.94f
                };
            }
            return new AcousticProfile
            {
                Environment = AcousticEnvironment.Outdoor,
                ResonanceGain = 1.00f,
                LowPassCutoffHz = 22000f,
                DistanceRolloffScale = 1.00f
            };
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
    }
}
