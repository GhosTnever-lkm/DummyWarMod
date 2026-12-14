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
        private static readonly FieldInfo PauseCanvasField = AccessTools.Field(typeof(GameMenu), "pauseCanvas");
        private static readonly FieldInfo MissionsPanelField = AccessTools.Field(typeof(GameMenu), "missionsPanel");
        private static readonly FieldInfo SceneFlowMapsField = AccessTools.Field(typeof(SceneFlow), "Maps");
        private static readonly MethodInfo GameMenuLeaveMethod = AccessTools.Method(typeof(GameMenu), "Leave");

        internal static string LastVanillaMissionSource;
        internal static string LastActiveModMissionId;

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

        [HarmonyPatch(typeof(GameMenu), "Restart")]
        private static class Patch_GameMenu_Restart
        {
            private static bool Prefix(GameMenu __instance)
            {
                if (__instance == null || LoadingScreen.Busy) return true;
                try
                {
                    // 1. If a DummyWarMod tactical mission is active (or was just played), restart THAT exact mission instead of dumping to empty city sandbox!
                    MissionDirector md = MissionDirector.Instance;
                    if (md != null && md.ActiveDef != null)
                    {
                        string activeId = md.ActiveDef.Id;
                        LastActiveModMissionId = activeId;
                        GameMenuLeaveMethod?.Invoke(__instance, null);
                        md.ResetCurrentMissionToSetup();
                        Plugin.Log?.LogInfo($"[Restart] Restarted active tactical mission '{activeId}' cleanly.");
                        return false;
                    }

                    // 2. If a vanilla/custom Sandbox mission was launched from the menu, reload THAT mission cleanly!
                    if (!string.IsNullOrEmpty(LastVanillaMissionSource))
                    {
                        string src = LastVanillaMissionSource;
                        GameMenuLeaveMethod?.Invoke(__instance, null);
                        SandboxEditor.PlayFromMenu(src);
                        Plugin.Log?.LogInfo($"[Restart] Restarted vanilla/custom mission '{src}' cleanly.");
                        return false;
                    }

                    // 3. If a mod mission was last launched on this map, relaunch it!
                    if (!string.IsNullOrEmpty(LastActiveModMissionId))
                    {
                        string id = LastActiveModMissionId;
                        GameMenuLeaveMethod?.Invoke(__instance, null);
                        MissionDirector.LaunchMission(id);
                        Plugin.Log?.LogInfo($"[Restart] Relaunched last tactical mission '{id}'.");
                        return false;
                    }

                    // 4. Otherwise in free sandbox, if SandboxEditor has a snapshot/current battle, reload current scene
                    //    (and ensure MissionDirector doesn't leave stale state)
                    return true;
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("MainMenuCleanup.Restart", ex);
                    return true;
                }
            }
        }

        [HarmonyPatch(typeof(SandboxEditor), nameof(SandboxEditor.PlayFromMenu))]
        private static class Patch_SandboxEditor_PlayFromMenu
        {
            private static void Prefix(string source)
            {
                if (!string.IsNullOrEmpty(source))
                {
                    LastVanillaMissionSource = source;
                    LastActiveModMissionId = null;
                }
            }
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
                    }
                    else
                    {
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

                    // Add sleek native "МОЙ БОЕЦ" button right below Quit in Main Menu
                    RectTransform rootRt = root as RectTransform;
                    if (rootRt != null && root.Find("DW_OperatorBtn") == null)
                    {
                        var opBtn = UIKit.MakeButton(rootRt, "Мой боец", "team", UIKit.Good, () =>
                        {
                            OperatorLoadoutUI.Open();
                        }, 26, big: true);
                        opBtn.Button.gameObject.name = "DW_OperatorBtn";
                        UIKit.Place((RectTransform)opBtn.Button.transform, new Vector2(0f, 0.5f), new Vector2(120f, -290f), new Vector2(380f, 66f));
                        Image bg = opBtn.Button.GetComponent<Image>();
                        if (bg != null) bg.color = new Color(0.14f, 0.46f, 0.28f, 0.40f);
                        UIKit.ApplyFont(rootRt);
                    }
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("MainMenuCleanup.HideNotice", ex);
                }
            }
        }

        [HarmonyPatch(typeof(GameMenu), "BuildPause")]
        private static class Patch_GameMenu_BuildPause
        {
            private static void Postfix(GameMenu __instance)
            {
                if (__instance == null) return;
                try
                {
                    Canvas canvas = PauseCanvasField != null ? PauseCanvasField.GetValue(__instance) as Canvas : null;
                    Transform root = canvas != null ? canvas.transform : null;
                    if (root == null) return;

                    Transform actions = root.Find("Actions");
                    RectTransform actionsRt = actions as RectTransform;
                    if (actionsRt != null && actionsRt.Find("DW_PauseOperatorBtn") == null)
                    {
                        var opBtn = UIKit.MakeButton(actionsRt, "Мой боец / Арсенал [F10]", "team", UIKit.Good, () =>
                        {
                            OperatorLoadoutUI.Open();
                        }, 16);
                        opBtn.Button.gameObject.name = "DW_PauseOperatorBtn";
                        UIKit.Place((RectTransform)opBtn.Button.transform, new Vector2(0.5f, 0f), new Vector2(0f, -54f), new Vector2(390f, 44f));
                        Image bg = opBtn.Button.GetComponent<Image>();
                        if (bg != null) bg.color = new Color(0.14f, 0.46f, 0.28f, 0.52f);
                        UIKit.ApplyFont(actionsRt);
                    }
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("MainMenuCleanup.BuildPause", ex);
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
                        LastVanillaMissionSource = null;
                        LastActiveModMissionId = missionId;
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
