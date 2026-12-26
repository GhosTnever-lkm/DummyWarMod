using System;

namespace DummyWarMod.Simulation
{
    public enum MapOptCategory
    {
        KeepTactical = 0,       // Walls, covers, capture points, map borders, vehicles, combat smoke grenades
        CullDistantSmoke = 1,   // Atmosphere smoke columns, DistantWar 1200-particle dust/smoke, Ash
        CullDistantScenery = 2, // Distant city, Panorama town/country, Birds, RoomDust, Sky reflection probe
        CullSmallClutter = 3,   // Grass, weeds, dead leaves, small non-collider decorative trash/clutter
        StripShadowsOnly = 4    // Small/medium props (< 1.8m) whose shadows hurt GPU without gameplay value
    }

    public enum BattlefieldLightingMode
    {
        Day = 0,
        Dusk = 1,
        Night = 2
    }

    public struct LightingProfile
    {
        public BattlefieldLightingMode Mode;
        public float SunIntensityMult;
        public float SunIntensityMin;
        public float SunIntensityMax;
        public float SunR;
        public float SunG;
        public float SunB;
        public float AmbientIntensity;
        public float AmbientR;
        public float AmbientG;
        public float AmbientB;
        public float FogR;
        public float FogG;
        public float FogB;
        public float SkyZenithR;
        public float SkyZenithG;
        public float SkyZenithB;
        public float SkyHorizonR;
        public float SkyHorizonG;
        public float SkyHorizonB;
        public float SkyDustR;
        public float SkyDustG;
        public float SkyDustB;
        public float SkyExposureMult;
        public float CloudCover;
        public int MinPixelLightCount;
        public float AiSightRangeMult;
        public float ShadowStrength;
        public float SunPitchDeg;
        public float ReflectionIntensity;
    }

    /// <summary>
    /// Pure simulation classifier for Map Optimization (removing distant smoke, unneeded decor/clutter,
    /// and stripping shadows from small props while strictly preserving all tactical geometry & map borders)
    /// plus deterministic Day/Dusk/Night lighting profiles (IDEA-002).
    /// </summary>
    public static class MapOptModel
    {
        private static bool ContainsWord(string text, string word)
        {
            int idx = 0;
            int len = text.Length;
            int wlen = word.Length;
            while ((idx = text.IndexOf(word, idx, StringComparison.Ordinal)) >= 0)
            {
                bool leftOk = idx == 0 || !char.IsLetter(text[idx - 1]);
                int end = idx + wlen;
                bool rightOk = end >= len || !char.IsLetter(text[end]);
                if (leftOk && rightOk) return true;
                idx += wlen;
            }
            return false;
        }

        public static MapOptCategory ClassifyParticleSystem(
            string objectName,
            string parentChainNames,
            bool isShotOrRocketEffect,
            bool isTacticalSmokeGrenade)
        {
            if (isShotOrRocketEffect || isTacticalSmokeGrenade)
                return MapOptCategory.KeepTactical;

            string combined = ((objectName ?? "") + " " + (parentChainNames ?? "")).ToLowerInvariant();
            if (combined.Contains("distant") || combined.Contains("smoke column") || ContainsWord(combined, "far")
                || ContainsWord(combined, "ash") || ContainsWord(combined, "ashes")
                || combined.Contains("plume") || combined.Contains("flashes"))
            {
                return MapOptCategory.CullDistantSmoke;
            }

            if (combined.Contains("roomdust") || combined.Contains("room dust") || combined.Contains("specks") || combined.Contains("haze"))
            {
                return MapOptCategory.CullDistantScenery;
            }

            return MapOptCategory.KeepTactical;
        }

        public static MapOptCategory ClassifySceneMesh(
            string objectName,
            string parentName,
            bool hasCollider,
            float boundsExtentMax,
            bool isUnitOrWeaponOrVehicle,
            bool isCustomTestRoom)
        {
            if (float.IsNaN(boundsExtentMax) || float.IsInfinity(boundsExtentMax)) boundsExtentMax = 0f;
            boundsExtentMax = SimMath.Sanitize(boundsExtentMax);
            if (isUnitOrWeaponOrVehicle || isCustomTestRoom)
                return MapOptCategory.KeepTactical;

            string n = (objectName ?? "").ToLowerInvariant();
            string p = (parentName ?? "").ToLowerInvariant();

            // NEVER touch invisible map borders, gameplay zones, or spawn markers
            if (n.Contains("map edge") || n.Contains("capture") || n.Contains("cover")
                || n.Contains("spawn") || n.Contains("navmesh"))
                return MapOptCategory.KeepTactical;

            // Distant horizon scenery (keeps Panorama land floor so horizon doesn't look void, removes dense city/town/country boxes!)
            if (n.Contains("distant city") || n.Contains("panorama town") || n.Contains("panorama country")
                || n.Contains("bird") || p.Contains("birds"))
            {
                return MapOptCategory.CullDistantScenery;
            }

            // Grass, weeds, dead leaves, small non-collider litter
            if (n.StartsWith("dry grass") || n.StartsWith("dry weeds") || n.StartsWith("dead leaves")
                || n.StartsWith("grass") || n.StartsWith("weeds") || n.StartsWith("reeds")
                || n.StartsWith("bush") || n.StartsWith("twig") || n.StartsWith("paper")
                || n.StartsWith("trash") || n.StartsWith("litter") || n.StartsWith("bottle") || n.StartsWith("can "))
            {
                return MapOptCategory.CullSmallClutter;
            }

            if (!hasCollider && boundsExtentMax > 0f && boundsExtentMax <= 0.55f)
            {
                return MapOptCategory.CullSmallClutter;
            }

            if (boundsExtentMax > 0f && boundsExtentMax <= 1.75f)
            {
                return MapOptCategory.StripShadowsOnly;
            }

            return MapOptCategory.KeepTactical;
        }

        public static bool ShouldDisableCategory(MapOptCategory cat, int mapOptLevel, bool hideGrass)
        {
            if (mapOptLevel <= 0)
            {
                return cat == MapOptCategory.CullSmallClutter && hideGrass;
            }

            if (cat == MapOptCategory.CullDistantSmoke)
                return true; // Level 1 (Balanced) & Level 2 (Max FPS) BOTH eliminate distant smoke & ash!

            if (cat == MapOptCategory.CullDistantScenery)
                return mapOptLevel >= 2;

            if (cat == MapOptCategory.CullSmallClutter)
                return mapOptLevel >= 2 || hideGrass;

            return false;
        }

        public static bool ShouldStripShadows(MapOptCategory cat, int mapOptLevel)
        {
            return mapOptLevel >= 1 && (cat == MapOptCategory.StripShadowsOnly || cat == MapOptCategory.CullSmallClutter);
        }

        public static float RecommendedFarClip(int mapOptLevel, float userFarClip)
        {
            if (float.IsNaN(userFarClip) || float.IsInfinity(userFarClip)) userFarClip = 0f;
            userFarClip = SimMath.Sanitize(userFarClip);
            if (userFarClip >= 150f) return userFarClip;
            if (mapOptLevel >= 2) return 380f;
            if (mapOptLevel == 1) return 650f;
            return 0f; // Vanilla
        }

        public static LightingProfile GetLightingProfile(int lightingMode)
        {
            int m = SimMath.Clamp(lightingMode, 0, 2);
            if (m == 1) // Dusk / Twilight
            {
                return new LightingProfile
                {
                    Mode = BattlefieldLightingMode.Dusk,
                    ShadowStrength = 0.86f,
                    SunPitchDeg = 15.5f,
                    ReflectionIntensity = 0.70f,
                    SunIntensityMult = 0.42f,
                    SunIntensityMin = 0.34f,
                    SunIntensityMax = 0.65f,
                    SunR = 1.00f,
                    SunG = 0.56f,
                    SunB = 0.34f,
                    AmbientIntensity = 0.45f,
                    AmbientR = 0.22f,
                    AmbientG = 0.19f,
                    AmbientB = 0.28f,
                    FogR = 0.32f,
                    FogG = 0.24f,
                    FogB = 0.30f,
                    SkyZenithR = 0.10f,
                    SkyZenithG = 0.12f,
                    SkyZenithB = 0.26f,
                    SkyHorizonR = 0.72f,
                    SkyHorizonG = 0.34f,
                    SkyHorizonB = 0.22f,
                    SkyDustR = 0.36f,
                    SkyDustG = 0.24f,
                    SkyDustB = 0.28f,
                    SkyExposureMult = 0.58f,
                    CloudCover = 0.38f,
                    MinPixelLightCount = 2,
                    AiSightRangeMult = 0.68f
                };
            }
            if (m == 2) // Moonlit Night
            {
                return new LightingProfile
                {
                    Mode = BattlefieldLightingMode.Night,
                    ShadowStrength = 0.58f,
                    SunPitchDeg = 34f,
                    ReflectionIntensity = 0.34f,
                    SunIntensityMult = 0.14f,
                    SunIntensityMin = 0.10f,
                    SunIntensityMax = 0.22f,
                    SunR = 0.42f,
                    SunG = 0.54f,
                    SunB = 0.78f,
                    AmbientIntensity = 0.18f,
                    AmbientR = 0.055f,
                    AmbientG = 0.070f,
                    AmbientB = 0.115f,
                    FogR = 0.035f,
                    FogG = 0.045f,
                    FogB = 0.075f,
                    SkyZenithR = 0.015f,
                    SkyZenithG = 0.022f,
                    SkyZenithB = 0.055f,
                    SkyHorizonR = 0.055f,
                    SkyHorizonG = 0.075f,
                    SkyHorizonB = 0.135f,
                    SkyDustR = 0.035f,
                    SkyDustG = 0.045f,
                    SkyDustB = 0.080f,
                    SkyExposureMult = 0.22f,
                    CloudCover = 0.28f,
                    MinPixelLightCount = 2,
                    AiSightRangeMult = 0.36f
                };
            }

            return new LightingProfile
            {
                Mode = BattlefieldLightingMode.Day,
                ShadowStrength = 0.86f,
                SunPitchDeg = -1f,
                ReflectionIntensity = 1f,
                SunIntensityMult = 1.0f,
                SunIntensityMin = 0.0f,
                SunIntensityMax = 10.0f,
                SunR = 1.0f,
                SunG = 1.0f,
                SunB = 1.0f,
                AmbientIntensity = 1.0f,
                AmbientR = 1.0f,
                AmbientG = 1.0f,
                AmbientB = 1.0f,
                FogR = 1.0f,
                FogG = 1.0f,
                FogB = 1.0f,
                SkyZenithR = 1.0f,
                SkyZenithG = 1.0f,
                SkyZenithB = 1.0f,
                SkyHorizonR = 1.0f,
                SkyHorizonG = 1.0f,
                SkyHorizonB = 1.0f,
                SkyDustR = 1.0f,
                SkyDustG = 1.0f,
                SkyDustB = 1.0f,
                SkyExposureMult = 1.0f,
                CloudCover = 0.18f,
                MinPixelLightCount = 0,
                AiSightRangeMult = 1.0f
            };
        }

        /// <summary>
        /// Harmonizes Day/Dusk/Night skylight parameters with active weather for AmbientMode.Skybox SH shading.
        /// </summary>
        public static LightingProfile CombineLightingWithWeather(LightingProfile baseProfile, WeatherMode weather)
        {
            LightingProfile p = baseProfile;
            p.ShadowStrength = p.Mode == BattlefieldLightingMode.Night ? 0.58f
                : weather == WeatherMode.HeavyFog ? 0.25f : weather == WeatherMode.Rain ? 0.36f
                : weather == WeatherMode.Overcast ? 0.46f : 0.86f;
            p.ReflectionIntensity = GetLightingProfile((int)p.Mode).ReflectionIntensity
                * (weather == WeatherMode.HeavyFog ? 0.65f : weather == WeatherMode.Rain ? 0.78f : 1f);
            if (p.Mode == BattlefieldLightingMode.Day)
            {
                // Ensure Day sky RGB multipliers stay valid if fed directly into weather tinting
                p.SkyZenithR = SimMath.Sanitize(p.SkyZenithR, 1f);
                p.SkyZenithG = SimMath.Sanitize(p.SkyZenithG, 1f);
                p.SkyZenithB = SimMath.Sanitize(p.SkyZenithB, 1f);
                p.SkyHorizonR = SimMath.Sanitize(p.SkyHorizonR, 1f);
                p.SkyHorizonG = SimMath.Sanitize(p.SkyHorizonG, 1f);
                p.SkyHorizonB = SimMath.Sanitize(p.SkyHorizonB, 1f);
                p.SkyDustR = SimMath.Sanitize(p.SkyDustR, 1f);
                p.SkyDustG = SimMath.Sanitize(p.SkyDustG, 1f);
                p.SkyDustB = SimMath.Sanitize(p.SkyDustB, 1f);
            }

            switch (weather)
            {
                case WeatherMode.Overcast:
                    p.CloudCover = SimMath.Max(p.CloudCover, 0.68f);
                    p.SunIntensityMult *= 0.72f;
                    p.SunIntensityMax = SimMath.Max(p.SunIntensityMin, p.SunIntensityMax * 0.78f);
                    p.AmbientIntensity *= 0.92f;
                    p.SkyExposureMult *= 0.88f;
                    p.SkyZenithR = SimMath.Lerp(p.SkyZenithR, 0.42f, 0.35f);
                    p.SkyZenithG = SimMath.Lerp(p.SkyZenithG, 0.45f, 0.35f);
                    p.SkyZenithB = SimMath.Lerp(p.SkyZenithB, 0.49f, 0.35f);
                    break;
                case WeatherMode.Rain:
                    p.CloudCover = SimMath.Max(p.CloudCover, 0.88f);
                    p.SunIntensityMult *= 0.52f;
                    p.SunIntensityMax = SimMath.Max(p.SunIntensityMin, p.SunIntensityMax * 0.60f);
                    p.AmbientIntensity *= 0.78f;
                    p.SkyExposureMult *= 0.72f;
                    p.SkyZenithR = SimMath.Lerp(p.SkyZenithR, 0.24f, 0.48f);
                    p.SkyZenithG = SimMath.Lerp(p.SkyZenithG, 0.28f, 0.48f);
                    p.SkyZenithB = SimMath.Lerp(p.SkyZenithB, 0.34f, 0.48f);
                    p.SkyHorizonR = SimMath.Lerp(p.SkyHorizonR, 0.34f, 0.40f);
                    p.SkyHorizonG = SimMath.Lerp(p.SkyHorizonG, 0.38f, 0.40f);
                    p.SkyHorizonB = SimMath.Lerp(p.SkyHorizonB, 0.44f, 0.40f);
                    break;
                case WeatherMode.HeavyFog:
                    p.CloudCover = SimMath.Max(p.CloudCover, 0.95f);
                    p.SunIntensityMult *= 0.45f;
                    p.SunIntensityMax = SimMath.Max(p.SunIntensityMin, p.SunIntensityMax * 0.55f);
                    p.AmbientIntensity *= 0.88f;
                    p.SkyExposureMult *= 0.82f;
                    p.SkyHorizonR = SimMath.Lerp(p.SkyHorizonR, 0.60f, 0.50f);
                    p.SkyHorizonG = SimMath.Lerp(p.SkyHorizonG, 0.63f, 0.50f);
                    p.SkyHorizonB = SimMath.Lerp(p.SkyHorizonB, 0.66f, 0.50f);
                    break;
                default:
                    p.CloudCover = SimMath.Clamp01(SimMath.Sanitize(p.CloudCover, 0.18f));
                    break;
            }
            p.CloudCover = SimMath.Clamp01(p.CloudCover);
            p.SunIntensityMult = SimMath.Clamp(SimMath.Sanitize(p.SunIntensityMult, 1f), 0.05f, 2f);
            p.AmbientIntensity = SimMath.Clamp(SimMath.Sanitize(p.AmbientIntensity, 1f), 0.10f, 2f);
            p.SkyExposureMult = SimMath.Clamp(SimMath.Sanitize(p.SkyExposureMult, 1f), 0.08f, 2f);
            return p;
        }

        /// <summary>
        /// Computes effective visual detection range multiplier for Dusk/Night taking into account
        /// target flashlight / muzzle flash unmasking and viewer NVG/Thermal optics.
        /// </summary>
        public static float EvaluateLightingVisibilityMultiplier(
            int lightingMode,
            bool targetHasFlashlight,
            bool targetMuzzleFlash,
            bool viewerHasNvgOrThermal)
        {
            LightingProfile p = GetLightingProfile(lightingMode);
            if (p.Mode == BattlefieldLightingMode.Day)
                return 1.0f;

            float mult = p.AiSightRangeMult;
            if (viewerHasNvgOrThermal)
                mult = SimMath.Max(mult, p.Mode == BattlefieldLightingMode.Night ? 0.90f : 0.96f);
            if (targetHasFlashlight)
                mult = SimMath.Max(mult, 1.0f);
            if (targetMuzzleFlash)
                mult = SimMath.Max(mult, p.Mode == BattlefieldLightingMode.Night ? 0.85f : 0.95f);

            return SimMath.Clamp(mult, 0.25f, 1.0f);
        }
    }
}
