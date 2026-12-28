using System;

namespace DummyWarMod.Simulation
{
    public enum ArsenalModCategory
    {
        All = 0,
        Optic = 1,
        Muzzle = 2,
        Barrel = 3,
        Stock = 4,
        Handguard = 5,
        Grip = 6,
        Tactical = 7,
        MagAmmo = 8,
        Accessory = 9
    }

    public enum ArsenalWeaponFilter
    {
        All = 0,
        Assault = 1,
        Smg = 2,
        Marksman = 3,
        MachineGun = 4,
        Shotgun = 5,
        Pistol = 6,
        Launcher = 7
    }

    public struct StatDeltaResult
    {
        public string Text;
        public int Sentiment; // +1 = better, -1 = worse, 0 = neutral
    }

    /// <summary>
    /// Pure deterministic model for Field Arsenal [O], Mod Menu [P], and Gunsmith scroll persistence,
    /// weapon/attachment filtering, active-slot badges, and stat deltas. Zero UnityEngine dependencies.
    /// </summary>
    public static class ArsenalUiModel
    {
        // Matches Unity WeaponClass enum ints from Assembly-CSharp (Rifle=0, Marksman=1, MachineGun=2, Shotgun=3, Pistol=4, Launcher=5)
        public static bool IsSmgWeaponId(string weaponId)
        {
            if (string.IsNullOrEmpty(weaponId)) return false;
            switch (weaponId.Trim().ToLowerInvariant())
            {
                case "mp5sd":
                case "vityaz":
                case "vector":
                case "mp7":
                case "p90":
                case "ump45":
                case "pp19":
                case "bizon":
                case "sr2":
                case "kedr":
                    return true;
                default:
                    return false;
            }
        }

        public static float ClampScrollOffsetY(float savedY, float contentHeight, float viewportHeight)
        {
            float y = SimMath.Sanitize(savedY, 0f);
            float ch = SimMath.Sanitize(contentHeight, 0f);
            float vh = SimMath.Sanitize(viewportHeight, 0f);
            if (ch <= 0f || vh <= 0f) return 0f;
            float maxScroll = Math.Max(0f, ch - vh);
            return SimMath.Clamp(y, 0f, maxScroll);
        }

        public static StatDeltaResult FormatStatDelta(float current, float stock, bool lowerIsBetter, bool asPercent, string suffix = "")
        {
            float cur = SimMath.Sanitize(current, 0f);
            float stk = SimMath.Sanitize(stock, 0f);
            float diff = cur - stk;
            if (Math.Abs(diff) < 0.005f)
            {
                return new StatDeltaResult { Text = "", Sentiment = 0 };
            }

            bool improved = lowerIsBetter ? diff < 0f : diff > 0f;
            int sentiment = improved ? 1 : -1;
            string sign = diff > 0f ? "+" : "";

            string text;
            if (asPercent && Math.Abs(stk) > 0.0001f)
            {
                int pct = (int)Math.Round(diff / stk * 100f);
                if (pct == 0) return new StatDeltaResult { Text = "", Sentiment = 0 };
                text = pct > 0 ? $"+{pct}%" : $"{pct}%";
            }
            else if (Math.Abs(diff - (float)Math.Round(diff)) < 0.05f)
            {
                int r = (int)Math.Round(diff);
                if (r == 0) return new StatDeltaResult { Text = "", Sentiment = 0 };
                text = $"{sign}{r}{suffix}";
            }
            else
            {
                text = $"{sign}{diff:0.0}{suffix}";
            }

            return new StatDeltaResult { Text = text, Sentiment = sentiment };
        }

        public static int CountInstalledMods(
            int optic,
            int muzzle,
            int barrel,
            int stock,
            int handguard,
            int grip,
            int laser,
            int flashlight,
            int magAmmo,
            int accessory)
        {
            int c = 0;
            if (optic != 0) c++;
            if (muzzle != 0) c++;
            if (barrel != 0) c++;
            if (stock != 0) c++;
            if (handguard != 0) c++;
            if (grip != 0) c++;
            if (laser != 0) c++;
            if (flashlight != 0) c++;
            if (magAmmo != 0) c++;
            if (accessory != 0) c++;
            return c;
        }

        public static bool IsCategoryModded(
            ArsenalModCategory category,
            int optic,
            int muzzle,
            int barrel,
            int stock,
            int handguard,
            int grip,
            int laser,
            int flashlight,
            int magAmmo,
            int accessory)
        {
            switch (category)
            {
                case ArsenalModCategory.All:
                    return CountInstalledMods(optic, muzzle, barrel, stock, handguard, grip, laser, flashlight, magAmmo, accessory) > 0;
                case ArsenalModCategory.Optic: return optic != 0;
                case ArsenalModCategory.Muzzle: return muzzle != 0;
                case ArsenalModCategory.Barrel: return barrel != 0;
                case ArsenalModCategory.Stock: return stock != 0;
                case ArsenalModCategory.Handguard: return handguard != 0;
                case ArsenalModCategory.Grip: return grip != 0;
                case ArsenalModCategory.Tactical: return laser != 0 || flashlight != 0;
                case ArsenalModCategory.MagAmmo: return magAmmo != 0;
                case ArsenalModCategory.Accessory: return accessory != 0;
                default: return false;
            }
        }

        /// <summary>
        /// Filters weapons cleanly across All / Assault / SMG / Marksman / MachineGun / Shotgun / Pistol / Launcher.
        /// Passes explicit boolean flags from WeaponDef so this stays 100% decoupled from Unity/Assembly-CSharp enums.
        /// </summary>
        public static bool MatchesWeaponFilter(
            ArsenalWeaponFilter filter,
            string weaponId,
            bool isLauncher,
            bool isMachineGun,
            bool isMarksman,
            bool isShotgun,
            bool isPistol)
        {
            if (filter == ArsenalWeaponFilter.All) return true;
            bool isSmg = !isLauncher && !isMachineGun && !isMarksman && !isShotgun && !isPistol && IsSmgWeaponId(weaponId);
            switch (filter)
            {
                case ArsenalWeaponFilter.Launcher: return isLauncher;
                case ArsenalWeaponFilter.MachineGun: return isMachineGun;
                case ArsenalWeaponFilter.Marksman: return isMarksman;
                case ArsenalWeaponFilter.Shotgun: return isShotgun;
                case ArsenalWeaponFilter.Pistol: return isPistol;
                case ArsenalWeaponFilter.Smg: return isSmg;
                case ArsenalWeaponFilter.Assault:
                    return !isLauncher && !isMachineGun && !isMarksman && !isShotgun && !isPistol && !isSmg;
                default:
                    return true;
            }
        }
    }
}
