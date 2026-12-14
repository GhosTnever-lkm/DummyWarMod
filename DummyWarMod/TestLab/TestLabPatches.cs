using System;
using System.Collections.Generic;
using BepInEx.Logging;
using CombatSandbox.Demo;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.TestLab
{
    /// <summary>
    /// Captures all BepInEx & Unity errors/exceptions for AI_TEST_LAB telemetry
    /// (needed because Application.logMessageReceived is stripped in DummyWar!).
    /// </summary>
    public sealed class TestLabErrorListener : ILogListener
    {
        private static readonly object syncLock = new object();
        public static int ErrorCount;
        public static int ExceptionCount;
        public static readonly List<string> RecentErrors = new List<string>(32);

        public static event Action<string> OnErrorRecorded;

        public static void Reset()
        {
            lock (syncLock)
            {
                ErrorCount = 0;
                ExceptionCount = 0;
                RecentErrors.Clear();
            }
        }

        public static void CopyRecentErrors(List<string> dest)
        {
            if (dest == null) return;
            lock (syncLock)
            {
                for (int i = 0; i < RecentErrors.Count; i++)
                    dest.Add(RecentErrors[i]);
            }
        }

        public static void Record(string msg, bool isException)
        {
            string safeMsg = msg ?? "Unknown error";
            lock (syncLock)
            {
                if (isException) ExceptionCount++;
                ErrorCount++;
                if (RecentErrors.Count < 25)
                {
                    RecentErrors.Add(safeMsg);
                }
            }
            OnErrorRecorded?.Invoke(safeMsg);
        }

        public void LogEvent(object sender, LogEventArgs eventArgs)
        {
            if (eventArgs == null) return;
            if ((eventArgs.Level & (LogLevel.Error | LogLevel.Fatal)) != 0)
            {
                string text = $"[{eventArgs.Source?.SourceName}] {eventArgs.Data}";
                bool isEx = text.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0;
                Record(text, isEx);
            }
        }

        public void Dispose() { }
    }

    /// <summary>
    /// Harmony patches enabling:
    /// 1. Instant BootSequence skip in --test-lab mode
    /// 2. Deterministic seeded RNG (overrides stripped UnityEngine.Random.InitState!)
    /// 3. Direct Unity Debug.LogError / LogException telemetry capture
    /// 4. Safe -nographics / --headless guards
    /// </summary>
    public static class TestLabPatches
    {
        // 1. Skip BootSequence ("РАННИЙ ПРОТОТИП" splash screen) immediately on startup
        [HarmonyPatch(typeof(BootSequence), "Start")]
        private static class Patch_BootSequence_Start
        {
            private static bool Prefix(BootSequence __instance, ref System.Collections.IEnumerator __result)
            {
                if (TestLabConfig.AutoRunEnabled)
                {
                    __result = EmptyRoutine();
                    return false;
                }

                // Normal gameplay: bypass the "Early Prototype / Press any key" screen straight to MainMenu!
                __result = InstantToMainMenu(__instance);
                return false;
            }

            private static System.Collections.IEnumerator EmptyRoutine()
            {
                yield break;
            }

            private static System.Collections.IEnumerator InstantToMainMenu(BootSequence boot)
            {
                if (boot != null)
                {
                    Canvas[] canvases = boot.GetComponentsInChildren<Canvas>(true);
                    for (int i = 0; i < canvases.Length; i++)
                    {
                        if (canvases[i] != null) canvases[i].enabled = false;
                    }
                }
                yield return null;
                try
                {
                    UnityEngine.SceneManagement.SceneManager.LoadSceneAsync("MainMenu");
                }
                catch (Exception ex)
                {
                    DummyWarMod.Diagnostics.ModDiagnostics.LogCaught("BootSequence.InstantToMainMenu", ex);
                }
            }
        }

        // 2. Deterministic UnityEngine.Random overrides when seeded test mode is active
        [HarmonyPatch(typeof(UnityEngine.Random), nameof(UnityEngine.Random.Range), new[] { typeof(float), typeof(float) })]
        private static class Patch_Random_RangeFloat
        {
            private static bool Prefix(float minInclusive, float maxInclusive, ref float __result)
            {
                if (!TestLabConfig.DeterministicSeedActive) return true;
                __result = TestLabConfig.SeededRng.Range(minInclusive, maxInclusive);
                return false;
            }
        }

        [HarmonyPatch(typeof(UnityEngine.Random), nameof(UnityEngine.Random.Range), new[] { typeof(int), typeof(int) })]
        private static class Patch_Random_RangeInt
        {
            private static bool Prefix(int minInclusive, int maxExclusive, ref int __result)
            {
                if (!TestLabConfig.DeterministicSeedActive) return true;
                __result = TestLabConfig.SeededRng.RangeInt(minInclusive, maxExclusive);
                return false;
            }
        }

        [HarmonyPatch(typeof(UnityEngine.Random), "get_value")]
        private static class Patch_Random_Value
        {
            private static bool Prefix(ref float __result)
            {
                if (!TestLabConfig.DeterministicSeedActive) return true;
                __result = TestLabConfig.SeededRng.NextFloat();
                return false;
            }
        }

        [HarmonyPatch(typeof(UnityEngine.Random), "get_insideUnitSphere")]
        private static class Patch_Random_InsideUnitSphere
        {
            private static bool Prefix(ref Vector3 __result)
            {
                if (!TestLabConfig.DeterministicSeedActive) return true;
                var v = TestLabConfig.SeededRng.InsideUnitSphere();
                __result = new Vector3(v.X, v.Y, v.Z);
                return false;
            }
        }

        [HarmonyPatch(typeof(UnityEngine.Random), "get_insideUnitCircle")]
        private static class Patch_Random_InsideUnitCircle
        {
            private static bool Prefix(ref Vector2 __result)
            {
                if (!TestLabConfig.DeterministicSeedActive) return true;
                var rng = TestLabConfig.SeededRng;
                for (int i = 0; i < 12; i++)
                {
                    float x = rng.Range(-1f, 1f);
                    float y = rng.Range(-1f, 1f);
                    if (x * x + y * y <= 1f)
                    {
                        __result = new Vector2(x, y);
                        return false;
                    }
                }
                __result = new Vector2(0.1f, 0.1f);
                return false;
            }
        }

        // 3. Direct Unity Debug error/exception capture
        [HarmonyPatch(typeof(Debug), nameof(Debug.LogError), new[] { typeof(object) })]
        private static class Patch_Debug_LogError
        {
            private static void Prefix(object message)
            {
                TestLabErrorListener.Record($"[UnityError] {message}", false);
            }
        }

        [HarmonyPatch(typeof(Debug), nameof(Debug.LogException), new[] { typeof(Exception) })]
        private static class Patch_Debug_LogException
        {
            private static void Prefix(Exception exception)
            {
                TestLabErrorListener.Record($"[UnityException] {exception?.GetType().Name}: {exception?.Message}", true);
            }
        }

        // 4. Headless / -nographics guards (avoid null shader/audio/GPU-blit spam in -nographics)
        [HarmonyPatch(typeof(Acoustics), "Awake")]
        private static class Patch_Acoustics_Headless
        {
            private static void Postfix()
            {
                if (TestLabConfig.IsHeadless)
                {
                    AudioListener.volume = 0f;
                    AudioListener.pause = true;
                }
            }
        }

        [HarmonyPatch(typeof(BattleUI), "Start")]
        private static class Patch_BattleUI_Headless
        {
            private static bool Prefix()
            {
                // Keep UI cleanly skipped in -nographics headless runs to save CPU & RAM
                return !TestLabConfig.IsHeadless;
            }
        }

        // Prevent Graphics.DrawMeshInstanced exceptions in Unity -batchmode -nographics mode!
        [HarmonyPatch(typeof(ShotEffects), "LateUpdate")]
        private static class Patch_ShotEffects_Headless
        {
            private static bool Prefix() => !TestLabConfig.IsHeadless;
        }

        [HarmonyPatch(typeof(CombatSandbox.BloodTracePool), nameof(CombatSandbox.BloodTracePool.Draw))]
        private static class Patch_BloodTracePool_Draw_Headless
        {
            private static bool Prefix() => !TestLabConfig.IsHeadless;
        }

        [HarmonyPatch(typeof(CombatSandbox.BloodDroplets), nameof(CombatSandbox.BloodDroplets.Draw))]
        private static class Patch_BloodDroplets_Draw_Headless
        {
            private static bool Prefix() => !TestLabConfig.IsHeadless;
        }

        [HarmonyPatch(typeof(CasingSystem), "Update")]
        private static class Patch_CasingSystem_Headless
        {
            private static bool Prefix() => !TestLabConfig.IsHeadless;
        }
    }
}
