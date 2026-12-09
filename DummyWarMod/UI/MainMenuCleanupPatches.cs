using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Missions;
using DummyWarMod.Simulation;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DummyWarMod.UI
{
    /// <summary>
    /// Main menu UX patches:
    /// 1. Removes promotional popups and clutter cards from the main menu:
    ///    - "Support the Project" modal popup (SupportPrompt)
    ///    - "Support the Project" donate banner (DiscordCard.BuildSupport)
    ///    - "Join our Discord" banner (DiscordCard.Build)
    ///    - "Alpha 0.0.5 / Early Access" warning box ("Notice")
    /// 2. Expands the native Main Menu "Миссии" panel with a smooth ScrollRect
    ///    listing both vanilla/custom missions AND all 10 DummyWarMod Tactical Missions.
    /// </summary>
    internal static class MainMenuCleanupPatches
    {
        private static readonly FieldInfo MenuCanvasField = AccessTools.Field(typeof(GameMenu), "menuCanvas");
        private static readonly FieldInfo MissionsPanelField = AccessTools.Field(typeof(GameMenu), "missionsPanel");
        private static readonly FieldInfo SceneFlowMapsField = AccessTools.Field(typeof(SceneFlow), "Maps");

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

        [HarmonyPatch(typeof(GameMenu), "OpenMissions")]
        private static class Patch_GameMenu_OpenMissions
        {
            private static bool Prefix(GameMenu __instance)
            {
                if (__instance == null || MenuCanvasField == null || MissionsPanelField == null)
                    return true;

                try
                {
                    if (LoadingScreen.Busy) return false;

                    RectTransform existing = MissionsPanelField.GetValue(__instance) as RectTransform;
                    if (existing != null)
                    {
                        UnityEngine.Object.Destroy(existing.gameObject);
                        MissionsPanelField.SetValue(__instance, null);
                        return false;
                    }

                    Canvas menuCanvas = MenuCanvasField.GetValue(__instance) as Canvas;
                    if (menuCanvas == null) return true;

                    BuildExpandedMissionsPanel(__instance, menuCanvas);
                    return false;
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("MainMenuCleanup.OpenMissions", ex);
                    return true;
                }
            }
        }

        private static void BuildExpandedMissionsPanel(GameMenu menu, Canvas menuCanvas)
        {
            List<(string Name, string Scene, string Source, string Brief, bool IsCustom)> vanillaMissions = null;
            try { vanillaMissions = SandboxEditor.AllMissions(); }
            catch (Exception ex) { ModDiagnostics.LogCaught("MainMenuCleanup.AllMissions", ex); }

            int vanillaCount = vanillaMissions != null ? vanillaMissions.Count : 0;
            int totalCount = vanillaCount + MissionCatalog.All.Length;

            RectTransform canvasRt = (RectTransform)menuCanvas.transform;
            Image panelImg = UIKit.Box(canvasRt, "Missions", new Color(0.06f, 0.07f, 0.08f, 0.92f));
            UIKit.Glass(panelImg, new Color(0.34f, 0.37f, 0.40f, 1f), true);
            panelImg.raycastTarget = true;

            RectTransform panel = panelImg.rectTransform;
            MissionsPanelField.SetValue(menu, panel);
            panel.anchorMin = new Vector2(0f, 0.5f);
            panel.anchorMax = new Vector2(0f, 0.5f);
            panel.pivot = new Vector2(0f, 0.5f);
            panel.anchoredPosition = new Vector2(520f, 0f);
            panel.sizeDelta = new Vector2(820f, 760f);

            void ClosePanel()
            {
                RectTransform cur = MissionsPanelField.GetValue(menu) as RectTransform;
                if (cur != null)
                {
                    UnityEngine.Object.Destroy(cur.gameObject);
                    MissionsPanelField.SetValue(menu, null);
                }
            }

            UIKit.Place(
                UIKit.Label(panel, $"МИССИИ ({totalCount})  •  КОЛЕСО МЫШИ ДЛЯ ПРОКРУТКИ", 20, UIKit.Text, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(24f, -18f), new Vector2(680f, 34f));

            var closeBtn = UIKit.MakeButton(panel, "", "close", UIKit.Muted, ClosePanel, 16);
            UIKit.Place((RectTransform)closeBtn.Button.transform, new Vector2(1f, 1f), new Vector2(-18f, -16f), new Vector2(40f, 36f));

            // Scrollable viewport inside native Missions panel
            Image frame = UIKit.Box(panel, "MissionsScrollFrame", new Color(0f, 0f, 0f, 0.18f));
            UIKit.Place(frame.rectTransform, new Vector2(0f, 1f), new Vector2(20f, -66f), new Vector2(780f, 674f));
            frame.raycastTarget = true;
            frame.gameObject.AddComponent<RectMask2D>();

            RectTransform content = UIKit.Node(frame.transform, "MissionsScrollContent");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;

            ScrollRect sr = frame.gameObject.AddComponent<ScrollRect>();
            sr.content = content;
            sr.viewport = frame.rectTransform;
            sr.horizontal = false;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 48f;
            sr.inertia = true;

            Image scrollBg = content.gameObject.AddComponent<Image>();
            scrollBg.color = new Color(0f, 0f, 0f, 0f);
            scrollBg.raycastTarget = true;

            float y = -8f;

            // 1. All 10 DummyWarMod Tactical Missions (with real objectives & 6 optimized maps)
            UIKit.Place(
                UIKit.Label(content, "ТАКТИЧЕСКИЕ МИССИИ С ЦЕЛЯМИ (10) — НОВЫЕ ОПТИМИЗИРОВАННЫЕ КАРТЫ", 13, UIKit.Good, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(740f, 24f));
            y -= 30f;

            for (int i = 0; i < MissionCatalog.All.Length; i++)
            {
                MissionDefinition m = MissionCatalog.All[i];
                string missionId = m.Id;
                string lightRu = MissionCatalog.LightingLabelRu(m.RecommendedLighting);
                string forcesRu = m.TotalWaves > 1
                    ? $"{m.AllyCount} союзн. vs {m.EnemyCount} ({m.TotalWaves} волны)"
                    : $"{m.AllyCount} союзн. vs {m.EnemyCount} врагов";

                y = AddMissionCard(
                    content,
                    y,
                    "ModMission_" + i,
                    "star",
                    UIKit.Good,
                    m.TitleRu,
                    $"{m.MapNameRu}   ·   {lightRu}   ·   {forcesRu}",
                    $"{m.ObjectiveShortRu}. {m.BriefRu}",
                    () =>
                    {
                        ClosePanel();
                        MissionDirector.LaunchMission(missionId);
                    });
            }

            // 2. Vanilla & player-saved Sandbox missions (e.g., "Северная линия")
            if (vanillaCount > 0)
            {
                y -= 8f;
                UIKit.Place(
                    UIKit.Label(content, "СТАНДАРТНЫЕ И СОХРАНЁННЫЕ МИССИИ ИГРЫ", 13, UIKit.Accent, TextAnchor.MiddleLeft, true).rectTransform,
                    new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(740f, 24f));
                y -= 30f;

                var sceneMaps = SceneFlowMapsField != null
                    ? SceneFlowMapsField.GetValue(null) as (string Scene, string Name, string Blurb)[]
                    : null;

                for (int i = 0; i < vanillaCount; i++)
                {
                    var vm = vanillaMissions[i];
                    string source = vm.Source;
                    string mapLabel = ResolveMapName(sceneMaps, vm.Scene);
                    string tag = vm.IsCustom ? "своя миссия" : "идёт с игрой";
                    string title = SafeLoc(vm.Name);
                    string brief = SafeLoc(vm.Brief).Replace('\n', ' ').Replace("\r", "");

                    y = AddMissionCard(
                        content,
                        y,
                        "VanillaMission_" + i,
                        vm.IsCustom ? "map" : "star",
                        UIKit.Accent,
                        title,
                        $"{mapLabel}   ·   {tag}",
                        brief,
                        () =>
                        {
                            ClosePanel();
                            MissionDirector.StopActiveMission();
                            SandboxEditor.PlayFromMenu(source);
                        });
                }
            }

            content.sizeDelta = new Vector2(0f, Mathf.Abs(y) + 16f);
            UIKit.ApplyFont(panel);
        }

        private static float AddMissionCard(
            RectTransform parent,
            float y,
            string objName,
            string iconName,
            Color iconColor,
            string title,
            string subtitle,
            string desc,
            Action onPlay)
        {
            Image card = UIKit.Box(parent, objName, new Color(1f, 1f, 1f, 0.055f));
            UIKit.Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(760f, 88f));

            UIKit.Place(
                UIKit.IconImage(card.transform, iconName, iconColor, 20f).rectTransform,
                new Vector2(0f, 1f), new Vector2(14f, -14f), new Vector2(20f, 20f));

            UIKit.Place(
                UIKit.Label(card.transform, title, 16, UIKit.Text, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(44f, -10f), new Vector2(548f, 24f));

            UIKit.Place(
                UIKit.Label(card.transform, subtitle, 12, UIKit.Accent, TextAnchor.MiddleLeft, false).rectTransform,
                new Vector2(0f, 1f), new Vector2(44f, -34f), new Vector2(548f, 18f));

            string trimmedDesc = desc ?? "";
            if (trimmedDesc.Length > 135) trimmedDesc = trimmedDesc.Substring(0, 132) + "...";
            Text descLbl = UIKit.Label(card.transform, trimmedDesc, 12, UIKit.Muted, TextAnchor.UpperLeft, false);
            descLbl.horizontalOverflow = HorizontalWrapMode.Wrap;
            UIKit.Place(descLbl.rectTransform, new Vector2(0f, 1f), new Vector2(44f, -54f), new Vector2(548f, 30f));

            var playBtn = UIKit.MakeButton(card.transform, "Играть", "play", UIKit.Good, onPlay, 16);
            UIKit.Place((RectTransform)playBtn.Button.transform, new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(140f, 46f));

            return y - 96f;
        }

        private static string ResolveMapName((string Scene, string Name, string Blurb)[] maps, string sceneId)
        {
            if (maps != null && !string.IsNullOrEmpty(sceneId))
            {
                for (int i = 0; i < maps.Length; i++)
                {
                    if (string.Equals(maps[i].Scene, sceneId, StringComparison.Ordinal))
                        return SafeLoc(maps[i].Name);
                }
            }
            return SafeLoc(sceneId ?? "");
        }

        private static string SafeLoc(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            try { return Loc.T(raw); }
            catch { return raw; }
        }
    }
}
