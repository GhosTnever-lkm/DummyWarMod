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

    /// <summary>
    /// Pure simulation classifier for Map Optimization (removing distant smoke, unneeded decor/clutter,
    /// and stripping shadows from small props while strictly preserving all tactical geometry & map borders).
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
            if (userFarClip >= 150f) return userFarClip;
            if (mapOptLevel >= 2) return 380f;
            if (mapOptLevel == 1) return 650f;
            return 0f; // Vanilla
        }
    }
}
