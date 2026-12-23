namespace DummyWarMod.Simulation
{
    public readonly struct PickupKeyResolution
    {
        public readonly int EffectiveKey;
        public readonly bool ConflictWithLeanResolved;
        public readonly bool UsesDedicatedKey;

        public PickupKeyResolution(int effectiveKey, bool conflictWithLeanResolved, bool usesDedicatedKey)
        {
            EffectiveKey = effectiveKey;
            ConflictWithLeanResolved = conflictWithLeanResolved;
            UsesDedicatedKey = usesDedicatedKey;
        }
    }

    /// <summary>
    /// Pure keybind conflict resolver separating Lean Left / Lean Right (e.g. Q / E)
    /// from ground weapon pickup and supply crate interaction (default T / configurable).
    /// Zero Unity dependencies for unit testing.
    /// </summary>
    public static class PickupKeybindModel
    {
        // Integer values match UnityEngine.KeyCode exactly.
        public const int KeyNone = 0;
        public const int KeyE = 101;
        public const int KeyF = 102;
        public const int KeyG = 103;
        public const int KeyQ = 113;
        public const int KeyT = 116;

        public static bool IsLeanKey(int keyCode, int leanLeftKey, int leanRightKey)
        {
            return keyCode != KeyNone && (keyCode == leanLeftKey || keyCode == leanRightKey);
        }

        public static PickupKeyResolution ResolvePickupKey(
            int configuredPickupKey,
            int gameUseKey,
            int leanLeftKey,
            int leanRightKey,
            int defaultFallbackKey = KeyT,
            int secondaryFallbackKey = KeyF)
        {
            if (configuredPickupKey != KeyNone)
            {
                if (!IsLeanKey(configuredPickupKey, leanLeftKey, leanRightKey))
                {
                    return new PickupKeyResolution(configuredPickupKey, conflictWithLeanResolved: false, usesDedicatedKey: true);
                }
                int safe = PickSafeFallback(leanLeftKey, leanRightKey, defaultFallbackKey, secondaryFallbackKey);
                return new PickupKeyResolution(safe, conflictWithLeanResolved: true, usesDedicatedKey: false);
            }

            if (gameUseKey != KeyNone && !IsLeanKey(gameUseKey, leanLeftKey, leanRightKey))
            {
                return new PickupKeyResolution(gameUseKey, conflictWithLeanResolved: false, usesDedicatedKey: false);
            }

            int fallback = PickSafeFallback(leanLeftKey, leanRightKey, defaultFallbackKey, secondaryFallbackKey);
            return new PickupKeyResolution(fallback, conflictWithLeanResolved: gameUseKey != KeyNone, usesDedicatedKey: false);
        }

        private static int PickSafeFallback(int leanLeftKey, int leanRightKey, int primaryFallback, int secondaryFallback)
        {
            if (primaryFallback != KeyNone && !IsLeanKey(primaryFallback, leanLeftKey, leanRightKey))
                return primaryFallback;
            if (secondaryFallback != KeyNone && !IsLeanKey(secondaryFallback, leanLeftKey, leanRightKey))
                return secondaryFallback;
            if (!IsLeanKey(KeyG, leanLeftKey, leanRightKey))
                return KeyG;
            return KeyNone;
        }

        public static bool ShouldTriggerPickup(int pressedKey, int leanLeftKey, int leanRightKey, int effectivePickupKey)
        {
            if (pressedKey == KeyNone || effectivePickupKey == KeyNone) return false;
            if (IsLeanKey(pressedKey, leanLeftKey, leanRightKey)) return false;
            return pressedKey == effectivePickupKey;
        }
    }
}
