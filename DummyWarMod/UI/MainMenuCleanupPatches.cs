using System;
using System.Reflection;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.UI
{
    /// <summary>
    /// Removes promotional popups and clutter cards from the main menu:
    /// - "Support the Project" modal popup (SupportPrompt)
    /// - "Support the Project" donate banner (DiscordCard.BuildSupport)
    /// - "Join our Discord" banner (DiscordCard.Build)
    /// - "Alpha 0.0.5 / Early Access" warning box ("Notice")
    /// </summary>
    internal static class MainMenuCleanupPatches
    {
        private static readonly FieldInfo MenuCanvasField = AccessTools.Field(typeof(GameMenu), "menuCanvas");

        [HarmonyPatch(typeof(SupportPrompt), nameof(SupportPrompt.OnMenu))]
        private static class Patch_SupportPrompt_OnMenu
        {
            private static bool Prefix() => false;
        }

        [HarmonyPatch(typeof(SupportPrompt), nameof(SupportPrompt.Show))]
        private static class Patch_SupportPrompt_Show
        {
            private static bool Prefix() => false;
        }

        [HarmonyPatch(typeof(DiscordCard), nameof(DiscordCard.Build))]
        private static class Patch_DiscordCard_Build
        {
            private static bool Prefix() => false;
        }

        [HarmonyPatch(typeof(DiscordCard), nameof(DiscordCard.BuildSupport))]
        private static class Patch_DiscordCard_BuildSupport
        {
            private static bool Prefix() => false;
        }

        [HarmonyPatch(typeof(GameMenu), "BuildMenu")]
        private static class Patch_GameMenu_BuildMenu
        {
            private static void Postfix(GameMenu __instance)
            {
                if (__instance == null) return;
                try
                {
                    Canvas canvas = MenuCanvasField != null ? MenuCanvasField.GetValue(__instance) as Canvas : null;
                    Transform root = canvas != null ? canvas.transform : __instance.transform;
                    if (root == null) return;

                    Transform notice = root.Find("Notice");
                    if (notice != null)
                    {
                        notice.gameObject.SetActive(false);
                        return;
                    }

                    // Fallback in case Notice is nested under a child container
                    Transform[] all = root.GetComponentsInChildren<Transform>(true);
                    for (int i = 0; i < all.Length; i++)
                    {
                        Transform t = all[i];
                        if (t != null && string.Equals(t.name, "Notice", StringComparison.Ordinal))
                        {
                            t.gameObject.SetActive(false);
                        }
                    }
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("MainMenuCleanup.HideNotice", ex);
                }
            }
        }
    }
}
