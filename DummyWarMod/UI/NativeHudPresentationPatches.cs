using System;
using System.Reflection;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Tactics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DummyWarMod.UI
{
    /// <summary>Presentation-only bridge to the existing native HUD. It never changes input or game state.</summary>
    internal static class NativeHudPresentationPatches
    {
        private const string StaminaRowName = "DW_FieldOpsStaminaRow";
        private const float ExtraHeight = 48f;
        private static readonly FieldInfo PromptField = AccessTools.Field(typeof(BattleUI), "prompt");
        private static readonly FieldInfo HudField = AccessTools.Field(typeof(BattleUI), "hud");
        private static readonly FieldInfo ConditionsField = AccessTools.Field(typeof(BattleUI), "conditions");
        private static StaminaView bound;
        private static bool loggedPromptFailure, loggedBuildFailure, loggedRefreshFailure;

        private sealed class StaminaView
        {
            internal BattleUI Owner;
            internal RectTransform Panel, Root, Conditions;
            internal Vector2 OriginalPanelSize, OriginalConditionsPosition;
            internal Text Label, SecondaryLabel;
            internal Image Fill, SecondaryFill;
            internal int LastPercent = -1;
            internal bool LastEnglish, LastExhausted;
        }

        // The native keycap is presentation markup, not an input binding. Match this one exact
        // label (including the localized equivalent) and nothing else.
        internal static bool IsOrdersLegend(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            string s = value.Trim();
            return string.Equals(s, "<color=#f2b340>Q</color>  <color=#9aa0a2>orders</color>", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "<color=#f2b340>Q</color>  <color=#9aa0a2>приказы</color>", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "Q  orders", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "Q orders", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "Q  приказы", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "Q приказы", StringComparison.OrdinalIgnoreCase);
        }

        [HarmonyPatch(typeof(BattleUI), "BuildHud")]
        private static class Patch_BuildHud
        {
            private static void Postfix(BattleUI __instance)
            {
                try { BindStaminaView(__instance); }
                catch (Exception ex)
                {
                    if (!loggedBuildFailure)
                    {
                        loggedBuildFailure = true;
                        ModDiagnostics.LogCaught("NativeHudPresentation.BuildHud", ex);
                    }
                }
            }
        }

        [HarmonyPatch(typeof(BattleUI), "UpdateHud")]
        private static class Patch_UpdateHud
        {
            private static void Postfix(BattleUI __instance)
            {
                try
                {
                    Text prompt = PromptField?.GetValue(__instance) as Text;
                    if (prompt != null && IsOrdersLegend(prompt.text)) prompt.text = "";
                }
                catch (Exception ex)
                {
                    if (!loggedPromptFailure)
                    {
                        loggedPromptFailure = true;
                        ModDiagnostics.LogCaught("NativeHudPresentation.OrdersLegend", ex);
                    }
                }

                if (bound != null && bound.Owner == __instance)
                    RefreshStaminaDisplay(CombatStaminaSystem.Instance);
            }
        }

        // Suppress only the redundant display callback, and only while the same replacement
        // panel is live. If the native layout differs, let the existing visual callback run.
        [HarmonyPatch(typeof(CombatStaminaSystem), "OnGUI")]
        private static class Patch_LegacyStaminaDisplay
        {
            private static bool Prefix(CombatStaminaSystem __instance)
            {
                if (Event.current == null || Event.current.type != EventType.Repaint) return true;
                return !RefreshStaminaDisplay(__instance);
            }
        }

        private static void BindStaminaView(BattleUI owner)
        {
            if (owner == null) return;
            RectTransform hud = HudField?.GetValue(owner) as RectTransform;
            RectTransform conditions = ConditionsField?.GetValue(owner) as RectTransform;
            RectTransform panel = hud != null ? hud.Find("Vitals monitor") as RectTransform : null;
            if (panel == null || panel.GetComponent<Image>() == null || panel.Find("Monitor") == null
                || conditions == null || conditions.parent != hud) return;

            if (bound != null && bound.Owner == owner && bound.Panel == panel && bound.Root != null) return;
            if (panel.Find(StaminaRowName) != null) return; // unknown ownership: never duplicate/replace it
            Vector2 panelSize = panel.sizeDelta;
            Vector2 conditionPosition = conditions.anchoredPosition;
            // Known native 430 x 200 card, with the neighboring visual row above it.
            // Do not guess at arbitrary layouts or resize unrelated UI.
            if (Mathf.Abs(panelSize.x - 430f) > 1f || Mathf.Abs(panelSize.y - 200f) > 1f
                || Mathf.Abs(conditionPosition.y - 266f) > 1f
                || panel.anchorMin != Vector2.zero || panel.anchorMax != Vector2.zero
                || panel.pivot != Vector2.zero) return;

            Image row = null;
            bool resized = false;
            try
            {
                row = TacticalTheme.CreatePanel(panel, StaminaRowName, TacticalTheme.BgInput, null, raycast: false);
                row.gameObject.SetActive(false);
                TacticalTheme.Place(row.rectTransform, Vector2.zero, new Vector2(16f, 37f),
                    new Vector2(panelSize.x - 32f, 43f));
                Text label = TacticalTheme.CreateText(row.transform, "", 12, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
                TacticalTheme.Place(label.rectTransform, new Vector2(0f, 1f), new Vector2(6f, -3f), new Vector2(190f, 17f));
                Image fill = CreateDisplayBar(row.transform, "StaminaBar", new Vector2(196f, -8f), new Vector2(196f, 7f),
                    TacticalTheme.AccentPositive);
                Text secondaryLabel = TacticalTheme.CreateText(row.transform, "", 11, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft);
                TacticalTheme.Place(secondaryLabel.rectTransform, new Vector2(0f, 1f), new Vector2(6f, -22f), new Vector2(190f, 17f));
                Image secondaryFill = CreateDisplayBar(row.transform, "SecondaryBar", new Vector2(196f, -28f),
                    new Vector2(196f, 5f), TacticalTheme.AccentSteel);
                secondaryLabel.gameObject.SetActive(false);
                secondaryFill.transform.parent.gameObject.SetActive(false);
                panel.sizeDelta = new Vector2(panelSize.x, panelSize.y + ExtraHeight);
                resized = true;
                conditions.anchoredPosition = conditionPosition + new Vector2(0f, ExtraHeight);
                bound = new StaminaView
                {
                    Owner = owner, Panel = panel, Root = row.rectTransform, Conditions = conditions,
                    OriginalPanelSize = panelSize, OriginalConditionsPosition = conditionPosition,
                    Label = label, Fill = fill, SecondaryLabel = secondaryLabel, SecondaryFill = secondaryFill
                };
                RefreshStaminaDisplay(CombatStaminaSystem.Instance);
            }
            catch
            {
                if (resized)
                {
                    panel.sizeDelta = panelSize;
                    conditions.anchoredPosition = conditionPosition;
                }
                if (row != null)
                {
                    row.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(row.gameObject);
                }
                throw;
            }
        }

        private static Image CreateDisplayBar(Transform parent, string name, Vector2 pos, Vector2 size, Color color)
        {
            Image track = TacticalTheme.CreateHairline(parent, name, TacticalTheme.BorderSubtle);
            TacticalTheme.Place(track.rectTransform, new Vector2(0f, 1f), pos, size);
            Image value = TacticalTheme.CreateHairline(track.transform, "Value", color);
            TacticalTheme.Fill(value.rectTransform);
            value.type = Image.Type.Filled;
            value.fillMethod = Image.FillMethod.Horizontal;
            value.fillOrigin = 0;
            value.fillAmount = 0f;
            return value;
        }

        private static bool RefreshStaminaDisplay(CombatStaminaSystem source)
        {
            StaminaView v = bound;
            if (v == null || v.Owner == null || v.Panel == null || v.Root == null || v.Label == null
                || v.Fill == null || v.SecondaryLabel == null || v.SecondaryFill == null) return false;
            try
            {
                bool show = source != null && source == CombatStaminaSystem.Instance
                    && !DummyWarMod.TestLab.TestLabConfig.IsHeadless && !GameMenu.Blocking
                    && !ModUI.IsAnyWindowOpen && !OperatorLoadoutUI.IsOpen && v.Panel.gameObject.activeInHierarchy;
                if (!show)
                {
                    if (v.Root.gameObject.activeSelf) v.Root.gameObject.SetActive(false);
                    return false;
                }

                var state = source.State; // existing display values, never written
                float value = state.Stamina01;
                float secondary = state.BreathHold01;
                if (float.IsNaN(value) || float.IsInfinity(value)
                    || float.IsNaN(secondary) || float.IsInfinity(secondary))
                {
                    v.Root.gameObject.SetActive(false);
                    return false;
                }
                value = Mathf.Clamp01(value);
                secondary = Mathf.Clamp01(secondary);
                int pct = Mathf.RoundToInt(value * 100f);
                bool en = Loc.English;
                if (v.LastPercent != pct || v.LastEnglish != en || v.LastExhausted != state.IsExhausted)
                {
                    v.Label.text = (en ? "STAMINA  " : "ВЫНОСЛИВОСТЬ  ") + pct + "%";
                    v.Label.color = state.IsExhausted ? TacticalTheme.AccentNegative : TacticalTheme.TextPrimary;
                    v.LastPercent = pct;
                    v.LastEnglish = en;
                    v.LastExhausted = state.IsExhausted;
                }
                v.Fill.fillAmount = value;
                v.Fill.color = state.IsExhausted ? TacticalTheme.AccentNegative : TacticalTheme.AccentPositive;
                // Preserve the existing supplemental display without a second floating box or a size change.
                bool showSecondary = state.IsHoldingBreath || secondary < .98f;
                if (v.SecondaryLabel.gameObject.activeSelf != showSecondary)
                    v.SecondaryLabel.gameObject.SetActive(showSecondary);
                if (v.SecondaryFill.transform.parent.gameObject.activeSelf != showSecondary)
                    v.SecondaryFill.transform.parent.gameObject.SetActive(showSecondary);
                if (showSecondary)
                {
                    v.SecondaryLabel.text = en ? "BREATH" : "ДЫХАНИЕ";
                    v.SecondaryFill.fillAmount = secondary;
                }
                if (!v.Root.gameObject.activeSelf) v.Root.gameObject.SetActive(true);
                return v.Root.gameObject.activeInHierarchy;
            }
            catch (Exception ex)
            {
                if (v.Root != null)
                {
                    v.Root.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(v.Root.gameObject);
                }
                if (v.Panel != null && v.Panel.sizeDelta == v.OriginalPanelSize + new Vector2(0f, ExtraHeight))
                    v.Panel.sizeDelta = v.OriginalPanelSize;
                if (v.Conditions != null && v.Conditions.anchoredPosition == v.OriginalConditionsPosition + new Vector2(0f, ExtraHeight))
                    v.Conditions.anchoredPosition = v.OriginalConditionsPosition;
                if (bound == v) bound = null;
                if (!loggedRefreshFailure)
                {
                    loggedRefreshFailure = true;
                    ModDiagnostics.LogCaught("NativeHudPresentation.StaminaDisplay", ex);
                }
                return false;
            }
        }
    }
}
