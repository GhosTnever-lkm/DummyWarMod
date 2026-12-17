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
    /// Main menu &amp; native shell UX patches (Unified TacticalTheme):
    /// 1. Removes promotional popups and clutter cards from the main menu.
    /// 2. Harmonizes native Main Menu, Pause Menu, Missions Modal, and dynamic Play/Teams panels
    ///    into the unified Escape from Tarkov / Arena Breakout matte graphite design system.
    /// 3. Adds sleek native "Оружейная (3D)" and "Мой боец / Склад" entries into Main Menu &amp; Pause Menu.
    /// 4. Expands the native "Миссии" panel with all 10 DummyWarMod Tactical Missions + vanilla/custom missions.
    /// </summary>
    internal static class MainMenuCleanupPatches
    {
        private static readonly FieldInfo MenuCanvasField = AccessTools.Field(typeof(GameMenu), "menuCanvas");
        private static readonly FieldInfo PauseCanvasField = AccessTools.Field(typeof(GameMenu), "pauseCanvas");
        private static readonly FieldInfo PauseStatsField = AccessTools.Field(typeof(GameMenu), "pauseStats");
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

                    if (!string.IsNullOrEmpty(LastVanillaMissionSource))
                    {
                        string src = LastVanillaMissionSource;
                        GameMenuLeaveMethod?.Invoke(__instance, null);
                        SandboxEditor.PlayFromMenu(src);
                        Plugin.Log?.LogInfo($"[Restart] Restarted vanilla/custom mission '{src}' cleanly.");
                        return false;
                    }

                    if (!string.IsNullOrEmpty(LastActiveModMissionId))
                    {
                        string id = LastActiveModMissionId;
                        GameMenuLeaveMethod?.Invoke(__instance, null);
                        MissionDirector.LaunchMission(id);
                        Plugin.Log?.LogInfo($"[Restart] Relaunched last tactical mission '{id}'.");
                        return false;
                    }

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

                    // 1. Hide Early Access / Alpha notice box
                    Transform notice = root.Find("Notice");
                    if (notice != null)
                    {
                        notice.gameObject.SetActive(false);
                    }
                    else
                    {
                        Transform[] all = root.GetComponentsInChildren<Transform>(true);
                        for (int i = 0; i < all.Length; i++)
                        {
                            Transform t = all[i];
                            if (t != null && string.Equals(t.name, "Notice", StringComparison.Ordinal))
                                t.gameObject.SetActive(false);
                        }
                    }

                    // 2. Harmonize native Main Menu buttons into TacticalTheme & measure column geometry
                    RectTransform rootRt = root as RectTransform;
                    float colX = 120f;
                    float colW = 380f;
                    float lowestY = -206f;
                    bool foundColumn = false;

                    Button[] nativeBtns = root.GetComponentsInChildren<Button>(true);
                    for (int i = 0; i < nativeBtns.Length; i++)
                    {
                        Button b = nativeBtns[i];
                        if (b == null) continue;
                        string n = b.gameObject.name ?? "";
                        if (n.StartsWith("DW_", StringComparison.Ordinal)) continue;

                        Text lbl = b.GetComponentInChildren<Text>();
                        string txt = lbl != null ? (lbl.text ?? "").Trim() : "";

                        bool isPlay = txt.IndexOf("Играть", StringComparison.OrdinalIgnoreCase) >= 0
                            || txt.Equals("Play", StringComparison.OrdinalIgnoreCase);
                        bool isQuit = txt.IndexOf("Выход", StringComparison.OrdinalIgnoreCase) >= 0
                            || txt.Equals("Quit", StringComparison.OrdinalIgnoreCase)
                            || txt.Equals("Exit", StringComparison.OrdinalIgnoreCase);

                        if (isPlay)
                        {
                            TacticalTheme.RestyleUIKitButton(b, TacticalButtonStyle.PrimaryOrange);
                        }
                        else if (isQuit)
                        {
                            TacticalTheme.RestyleUIKitButton(b, TacticalButtonStyle.Danger);
                        }
                        else
                        {
                            TacticalTheme.RestyleUIKitButton(b, TacticalButtonStyle.Secondary);
                        }

                        RectTransform brt = b.transform as RectTransform;
                        if (brt != null && brt.parent == root && brt.sizeDelta.x >= 220f && brt.sizeDelta.y >= 44f)
                        {
                            colX = brt.anchoredPosition.x;
                            colW = brt.sizeDelta.x;
                            float bottomEdge = brt.anchoredPosition.y - brt.sizeDelta.y * 0.5f;
                            if (!foundColumn || bottomEdge < lowestY)
                            {
                                lowestY = bottomEdge;
                                foundColumn = true;
                            }
                        }
                    }

                    // 3. Inject unified "Быстрый бой", "Оружейная (3D)" & "Мой боец / Склад" cleanly below the main column
                    if (rootRt != null && root.Find("DW_GunsmithBtn") == null)
                    {
                        float sepY = Mathf.Max(lowestY - 10f, -260f);
                        Image sep = TacticalTheme.CreateHairline(rootRt, "DW_MenuSep", TacticalTheme.BorderSubtle);
                        sep.rectTransform.anchorMin = new Vector2(0f, 0.5f);
                        sep.rectTransform.anchorMax = new Vector2(0f, 0.5f);
                        sep.rectTransform.pivot = new Vector2(0f, 0.5f);
                        sep.rectTransform.anchoredPosition = new Vector2(colX, sepY);
                        sep.rectTransform.sizeDelta = new Vector2(colW, 1f);

                        Button qbBtn = TacticalTheme.CreateButton(
                            rootRt,
                            "   ▶  БЫСТРЫЙ БОЙ  ·  КОНСТРУКТОР",
                            TacticalButtonStyle.PrimaryOrange,
                            () => QuickBattleConstructorUI.Open(),
                            16,
                            bold: true,
                            align: TextAnchor.MiddleLeft,
                            objName: "DW_QuickBattleBtn");
                        RectTransform qbRt = (RectTransform)qbBtn.transform;
                        qbRt.anchorMin = new Vector2(0f, 0.5f);
                        qbRt.anchorMax = new Vector2(0f, 0.5f);
                        qbRt.pivot = new Vector2(0f, 0.5f);
                        qbRt.anchoredPosition = new Vector2(colX, sepY - 30f);
                        qbRt.sizeDelta = new Vector2(colW, 46f);

                        Button gunBtn = TacticalTheme.CreateButton(
                            rootRt,
                            "   ОРУЖЕЙНАЯ  ·  3D СБОРКА",
                            TacticalButtonStyle.Selected,
                            () => OperatorLoadoutUI.Open(2),
                            16,
                            bold: true,
                            align: TextAnchor.MiddleLeft,
                            objName: "DW_GunsmithBtn");
                        RectTransform gRt = (RectTransform)gunBtn.transform;
                        gRt.anchorMin = new Vector2(0f, 0.5f);
                        gRt.anchorMax = new Vector2(0f, 0.5f);
                        gRt.pivot = new Vector2(0f, 0.5f);
                        gRt.anchoredPosition = new Vector2(colX, sepY - 82f);
                        gRt.sizeDelta = new Vector2(colW, 46f);

                        Text gunBadge = TacticalTheme.CreateText(gunBtn.transform, "GUNSMITH", 11, TacticalTheme.AccentOrange, TextAnchor.MiddleRight, true);
                        TacticalTheme.Place(gunBadge.rectTransform, new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(102f, 22f));

                        Button opBtn = TacticalTheme.CreateButton(
                            rootRt,
                            "   МОЙ БОЕЦ  ·  СКЛАД И СНАРЯЖЕНИЕ",
                            TacticalButtonStyle.Secondary,
                            () => OperatorLoadoutUI.Open(0),
                            14,
                            bold: true,
                            align: TextAnchor.MiddleLeft,
                            objName: "DW_OperatorBtn");
                        RectTransform oRt = (RectTransform)opBtn.transform;
                        oRt.anchorMin = new Vector2(0f, 0.5f);
                        oRt.anchorMax = new Vector2(0f, 0.5f);
                        oRt.pivot = new Vector2(0f, 0.5f);
                        oRt.anchoredPosition = new Vector2(colX, sepY - 132f);
                        oRt.sizeDelta = new Vector2(colW, 44f);

                        Image brassBar = TacticalTheme.CreateHairline(opBtn.transform, "BrassBar", TacticalTheme.AccentBrass);
                        brassBar.rectTransform.anchorMin = new Vector2(0f, 0f);
                        brassBar.rectTransform.anchorMax = new Vector2(0f, 1f);
                        brassBar.rectTransform.pivot = new Vector2(0f, 0.5f);
                        brassBar.rectTransform.anchoredPosition = Vector2.zero;
                        brassBar.rectTransform.sizeDelta = new Vector2(2.5f, 0f);

                        UIKit.ApplyFont(rootRt);
                    }

                    // 4. Attach lightweight watcher to restyle dynamic vanilla modals (Play/Maps, Teams, etc.)
                    if (root.GetComponent<NativeMenuPanelHarmonizer>() == null)
                    {
                        root.gameObject.AddComponent<NativeMenuPanelHarmonizer>();
                    }
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("MainMenuCleanup.BuildMenu", ex);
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

                    // 1. Harmonize pause side container surface & native buttons
                    RectTransform side = null;
                    if (PauseStatsField != null)
                    {
                        Text stats = PauseStatsField.GetValue(__instance) as Text;
                        if (stats != null)
                        {
                            stats.color = TacticalTheme.TextSecondary;
                            side = stats.transform.parent as RectTransform;
                        }
                    }

                    if (side != null)
                    {
                        RestyleContainerPanel(side.gameObject);
                        if (side.sizeDelta.y < 856f)
                            side.sizeDelta = new Vector2(side.sizeDelta.x, 856f);
                    }

                    Button[] pauseBtns = root.GetComponentsInChildren<Button>(true);
                    for (int i = 0; i < pauseBtns.Length; i++)
                    {
                        Button b = pauseBtns[i];
                        if (b == null) continue;
                        string n = b.gameObject.name ?? "";
                        if (n.StartsWith("DW_", StringComparison.Ordinal) || n == "ModCleanBattlefieldBtn") continue;

                        Text lbl = b.GetComponentInChildren<Text>();
                        string txt = lbl != null ? (lbl.text ?? "").Trim() : "";

                        bool isResume = txt.IndexOf("Продолж", StringComparison.OrdinalIgnoreCase) >= 0
                            || txt.IndexOf("Resume", StringComparison.OrdinalIgnoreCase) >= 0;
                        bool isQuitGame = txt.IndexOf("Выйти", StringComparison.OrdinalIgnoreCase) >= 0
                            || txt.IndexOf("Выход", StringComparison.OrdinalIgnoreCase) >= 0
                            || txt.IndexOf("Quit", StringComparison.OrdinalIgnoreCase) >= 0
                            || txt.IndexOf("Exit", StringComparison.OrdinalIgnoreCase) >= 0;

                        if (isResume)
                            TacticalTheme.RestyleUIKitButton(b, TacticalButtonStyle.PrimaryOrange);
                        else if (isQuitGame)
                            TacticalTheme.RestyleUIKitButton(b, TacticalButtonStyle.Danger);
                        else
                            TacticalTheme.RestyleUIKitButton(b, TacticalButtonStyle.Secondary);
                    }

                    // Restyle glaring pure-white keycap badges on Pause controls panel into matte charcoal keycaps
                    RestyleKeycapBadges(root);

                    // 2. Place unified "Оружейная / Боец" & "Конструктор быстрого боя" cleanly above Cleanup button
                    Transform targetHost = side != null ? (Transform)side : root.Find("Actions");
                    RectTransform hostRt = targetHost as RectTransform;
                    if (hostRt != null && hostRt.Find("DW_PauseOperatorBtn") == null)
                    {
                        Button guideBtn = TacticalTheme.CreateButton(
                            hostRt,
                            "?  Памятка: Колесо [Y] и Тактика",
                            TacticalButtonStyle.Secondary,
                            () => TacticalFieldGuideUI.OpenGuide(),
                            13,
                            bold: true,
                            customTextColor: TacticalTheme.AccentSteel,
                            objName: "DW_PauseFieldGuideBtn");
                        if (side != null)
                            TacticalTheme.Place((RectTransform)guideBtn.transform, new Vector2(0.5f, 0f), new Vector2(0f, 170f), new Vector2(390f, 38f));
                        else
                            TacticalTheme.Place((RectTransform)guideBtn.transform, new Vector2(0.5f, 0f), new Vector2(0f, -146f), new Vector2(390f, 38f));

                        Button qbPauseBtn = TacticalTheme.CreateButton(
                            hostRt,
                            "▶  Быстрый бой · Конструктор",
                            TacticalButtonStyle.Secondary,
                            () => QuickBattleConstructorUI.Open(),
                            14,
                            bold: true,
                            objName: "DW_PauseQuickBattleBtn");
                        if (side != null)
                            TacticalTheme.Place((RectTransform)qbPauseBtn.transform, new Vector2(0.5f, 0f), new Vector2(0f, 124f), new Vector2(390f, 40f));
                        else
                            TacticalTheme.Place((RectTransform)qbPauseBtn.transform, new Vector2(0.5f, 0f), new Vector2(0f, -102f), new Vector2(390f, 40f));

                        Button opBtn = TacticalTheme.CreateButton(
                            hostRt,
                            "Оружейная / Боец  [Shift+F10]",
                            TacticalButtonStyle.Selected,
                            () => OperatorLoadoutUI.Open(2),
                            15,
                            bold: true,
                            objName: "DW_PauseOperatorBtn");
                        if (side != null)
                            TacticalTheme.Place((RectTransform)opBtn.transform, new Vector2(0.5f, 0f), new Vector2(0f, 76f), new Vector2(390f, 44f));
                        else
                            TacticalTheme.Place((RectTransform)opBtn.transform, new Vector2(0.5f, 0f), new Vector2(0f, -54f), new Vector2(390f, 44f));
                        UIKit.ApplyFont(hostRt);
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

            // Full-screen dimmed modal backdrop so Missions modal centers cleanly without slicing the logo or 3D soldier
            Image scrimImg = TacticalTheme.CreatePanel(canvasRt, "Missions", new Color(0.035f, 0.042f, 0.055f, 0.82f), null, raycast: true);
            TacticalTheme.Fill(scrimImg.rectTransform);
            scrimImg.gameObject.AddComponent<TacticalCanvasFade>();
            MissionsPanelField.SetValue(menu, scrimImg.rectTransform);

            void ClosePanel()
            {
                RectTransform cur = MissionsPanelField.GetValue(menu) as RectTransform;
                if (cur != null)
                {
                    UnityEngine.Object.Destroy(cur.gameObject);
                    MissionsPanelField.SetValue(menu, null);
                }
            }

            Button scrimClose = scrimImg.gameObject.AddComponent<Button>();
            scrimClose.transition = Selectable.Transition.None;
            scrimClose.onClick.AddListener(ClosePanel);

            Image panelImg = TacticalTheme.CreatePanel(scrimImg.transform, "MissionsModal", TacticalTheme.BgPanelOpaque, TacticalTheme.BorderFocus, raycast: true);
            RectTransform panel = panelImg.rectTransform;
            panel.anchorMin = new Vector2(0.5f, 0.5f);
            panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.pivot = new Vector2(0.5f, 0.5f);
            panel.anchoredPosition = Vector2.zero;
            panel.sizeDelta = new Vector2(852f, 760f);

            // Top signature burnt-orange hairline accent
            Image topAccent = TacticalTheme.CreateHairline(panel, "TopAccent", TacticalTheme.AccentOrange);
            topAccent.rectTransform.anchorMin = new Vector2(0f, 1f);
            topAccent.rectTransform.anchorMax = new Vector2(1f, 1f);
            topAccent.rectTransform.pivot = new Vector2(0.5f, 1f);
            topAccent.rectTransform.sizeDelta = new Vector2(0f, 2f);

            Text hdr = TacticalTheme.CreateText(panel, $"ОПЕРАЦИИ И МИССИИ ({totalCount})", 18, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
            TacticalTheme.Place(hdr.rectTransform, new Vector2(0f, 1f), new Vector2(22f, -14f), new Vector2(460f, 28f));

            Text subHdr = TacticalTheme.CreateText(panel, "КОЛЕСО МЫШИ ИЛИ ПОЛОСА СПРАВА ДЛЯ ПРОКРУТКИ", 12, TacticalTheme.TextMuted, TextAnchor.MiddleLeft, false);
            TacticalTheme.Place(subHdr.rectTransform, new Vector2(0f, 1f), new Vector2(22f, -40f), new Vector2(520f, 18f));

            Button closeBtn = TacticalTheme.CreateButton(panel, "✕", TacticalButtonStyle.Ghost, ClosePanel, 15, bold: true);
            TacticalTheme.Place((RectTransform)closeBtn.transform, new Vector2(1f, 1f), new Vector2(-16f, -14f), new Vector2(36f, 34f));

            Image hdrSep = TacticalTheme.CreateHairline(panel, "HdrSep", TacticalTheme.BorderHairline);
            TacticalTheme.Place(hdrSep.rectTransform, new Vector2(0f, 1f), new Vector2(18f, -64f), new Vector2(816f, 1f));

            RectTransform content = TacticalTheme.CreateScrollView(
                panel,
                "MissionsScrollFrame",
                new Vector2(0f, 1f),
                new Vector2(18f, -74f),
                new Vector2(816f, 668f),
                new Color(0.047f, 0.055f, 0.067f, 0.72f));

            float y = -10f;

            // 1. All 10 DummyWarMod Tactical Missions
            y = TacticalTheme.CreateSectionHeader(content, y, 772f, "ТАКТИЧЕСКИЕ МИССИИ С ЦЕЛЯМИ (10)  ·  ОПТИМИЗИРОВАННЫЕ КАРТЫ", 12f);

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
                    TacticalTheme.AccentOrange,
                    m.TitleRu,
                    $"{m.MapNameRu}   ·   {lightRu}   ·   {forcesRu}",
                    $"{m.ObjectiveShortRu}. {m.BriefRu}",
                    isPrimary: i == 0,
                    () =>
                    {
                        ClosePanel();
                        LastVanillaMissionSource = null;
                        LastActiveModMissionId = missionId;
                        MissionDirector.LaunchMission(missionId);
                    });
            }

            // 2. Vanilla & player-saved Sandbox missions
            if (vanillaCount > 0)
            {
                y -= 8f;
                y = TacticalTheme.CreateSectionHeader(content, y, 772f, "СТАНДАРТНЫЕ И СОХРАНЁННЫЕ МИССИИ ИГРЫ", 12f);

                var sceneMaps = SceneFlowMapsField != null
                    ? SceneFlowMapsField.GetValue(null) as (string Scene, string Name, string Blurb)[]
                    : null;

                for (int i = 0; i < vanillaCount; i++)
                {
                    var vm = vanillaMissions[i];
                    string source = vm.Source;
                    string mapLabel = ResolveMapName(sceneMaps, vm.Scene);
                    string tag = vm.IsCustom ? "своя миссия" : "базовая";
                    string title = SafeLoc(vm.Name);
                    string brief = SafeLoc(vm.Brief).Replace('\n', ' ').Replace("\r", "");

                    y = AddMissionCard(
                        content,
                        y,
                        "VanillaMission_" + i,
                        TacticalTheme.AccentBrass,
                        title,
                        $"{mapLabel}   ·   {tag}",
                        brief,
                        isPrimary: false,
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
            Color accentColor,
            string title,
            string subtitle,
            string desc,
            bool isPrimary,
            Action onPlay)
        {
            Image card = TacticalTheme.CreatePanel(parent, objName, TacticalTheme.BgCard, TacticalTheme.BorderHairline, raycast: false);
            TacticalTheme.Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(776f, 88f));

            Image leftStripe = TacticalTheme.CreateHairline(card.transform, "Stripe", accentColor);
            leftStripe.rectTransform.anchorMin = new Vector2(0f, 0f);
            leftStripe.rectTransform.anchorMax = new Vector2(0f, 1f);
            leftStripe.rectTransform.pivot = new Vector2(0f, 0.5f);
            leftStripe.rectTransform.anchoredPosition = Vector2.zero;
            leftStripe.rectTransform.sizeDelta = new Vector2(2.5f, 0f);

            Text titleLbl = TacticalTheme.CreateText(card.transform, title, 15, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
            TacticalTheme.Place(titleLbl.rectTransform, new Vector2(0f, 1f), new Vector2(18f, -9f), new Vector2(586f, 22f));

            Text subLbl = TacticalTheme.CreateText(card.transform, subtitle, 12, accentColor, TextAnchor.MiddleLeft, false);
            TacticalTheme.Place(subLbl.rectTransform, new Vector2(0f, 1f), new Vector2(18f, -32f), new Vector2(586f, 18f));

            string trimmedDesc = desc ?? "";
            if (trimmedDesc.Length > 108) trimmedDesc = trimmedDesc.Substring(0, 105).TrimEnd() + "…";
            Text descLbl = TacticalTheme.CreateText(card.transform, trimmedDesc, 12, TacticalTheme.TextSecondary, TextAnchor.UpperLeft, false, wrap: true);
            TacticalTheme.Place(descLbl.rectTransform, new Vector2(0f, 1f), new Vector2(18f, -52f), new Vector2(586f, 32f));

            Button playBtn = TacticalTheme.CreateButton(
                card.transform,
                "ИГРАТЬ",
                isPrimary ? TacticalButtonStyle.PrimaryOrange : TacticalButtonStyle.Secondary,
                onPlay,
                14,
                bold: true);
            TacticalTheme.Place((RectTransform)playBtn.transform, new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(138f, 42f));

            return y - 96f;
        }

        internal static void RestyleKeycapBadges(Transform root)
        {
            if (root == null) return;
            Image[] imgs = root.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < imgs.Length; i++)
            {
                Image img = imgs[i];
                if (img == null || img.GetComponent<Button>() != null || img.GetComponentInParent<Button>() != null) continue;
                Color c = img.color;
                // Vanilla keycap pills are bright off-white boxes with short dark key labels inside (W/A/S/D, F1, Shift, etc.)
                if (c.r > 0.78f && c.g > 0.78f && c.b > 0.78f && c.a > 0.75f)
                {
                    RectTransform rt = img.rectTransform;
                    if (rt != null && rt.sizeDelta.x >= 18f && rt.sizeDelta.x <= 140f && rt.sizeDelta.y >= 16f && rt.sizeDelta.y <= 40f)
                    {
                        Text innerTxt = img.GetComponentInChildren<Text>();
                        if (innerTxt != null && !string.IsNullOrWhiteSpace(innerTxt.text))
                        {
                            img.sprite = TacticalTheme.WhiteSprite;
                            img.color = new Color(0.135f, 0.155f, 0.188f, 0.96f);
                            if (img.transform.Find("Border") == null)
                                TacticalTheme.AddBorder(img.transform, TacticalTheme.BorderFocus);
                            innerTxt.color = TacticalTheme.TextPrimary;
                        }
                    }
                }
            }
        }

        internal static void RestyleContainerPanel(GameObject panelGo)
        {
            if (panelGo == null) return;
            Image bg = panelGo.GetComponent<Image>();
            if (bg != null)
            {
                bg.sprite = TacticalTheme.WhiteSprite;
                bg.color = TacticalTheme.BgPanel;
            }
            if (panelGo.transform.Find("Border") == null)
            {
                TacticalTheme.AddBorder(panelGo.transform, TacticalTheme.BorderSubtle);
            }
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

        /// <summary>
        /// Harmonizes dynamically spawned native GameMenu modals (Play/Maps, Teams, etc.) on menuCanvas
        /// with zero per-frame allocation (triggers only when direct child count changes).
        /// </summary>
        private sealed class NativeMenuPanelHarmonizer : MonoBehaviour
        {
            private int lastChildCount = -1;
            private readonly HashSet<int> styledIds = new HashSet<int>();

            private void LateUpdate()
            {
                int cc = transform.childCount;
                if (cc == lastChildCount) return;
                lastChildCount = cc;

                for (int i = 0; i < cc; i++)
                {
                    Transform child = transform.GetChild(i);
                    if (child == null) continue;
                    int id = child.gameObject.GetInstanceID();
                    if (!styledIds.Add(id)) continue;

                    string n = child.name ?? "";
                    if (n == "Missions" || n.StartsWith("DW_", StringComparison.Ordinal) || n == "Notice")
                        continue;

                    // Only touch modal-sized panels (>= 320px wide and >= 240px tall) so title logos/buttons stay intact
                    RectTransform rt = child as RectTransform;
                    Image bg = child.GetComponent<Image>();
                    if (rt == null || bg == null) continue;
                    if (rt.rect.width < 320f && rt.sizeDelta.x < 320f) continue;
                    if (rt.rect.height < 240f && rt.sizeDelta.y < 240f) continue;

                    // Preserve full-screen dimming backdrops (alpha < 0.72 covering screen)
                    if (rt.anchorMin == Vector2.zero && rt.anchorMax == Vector2.one) continue;

                    bg.sprite = TacticalTheme.WhiteSprite;
                    bg.color = TacticalTheme.BgPanel;
                    if (child.Find("Border") == null)
                        TacticalTheme.AddBorder(child, TacticalTheme.BorderSubtle);

                    Button[] btns = child.GetComponentsInChildren<Button>(true);
                    for (int b = 0; b < btns.Length; b++)
                    {
                        Button btn = btns[b];
                        if (btn == null || btn.GetComponent<TacticalHoverFX>() != null) continue;
                        if (btn.GetComponentInParent<Slider>() != null) continue;
                        RectTransform brt = btn.transform as RectTransform;
                        if (brt == null || brt.sizeDelta.x < 60f || brt.sizeDelta.y < 26f) continue;

                        Text t = btn.GetComponentInChildren<Text>();
                        string txt = t != null ? (t.text ?? "") : "";
                        bool isLaunch = txt.IndexOf("Играть", StringComparison.OrdinalIgnoreCase) >= 0
                            || txt.IndexOf("Начать", StringComparison.OrdinalIgnoreCase) >= 0
                            || txt.IndexOf("Запуск", StringComparison.OrdinalIgnoreCase) >= 0
                            || txt.Equals("Play", StringComparison.OrdinalIgnoreCase)
                            || txt.Equals("Start", StringComparison.OrdinalIgnoreCase);

                        TacticalTheme.RestyleUIKitButton(
                            btn,
                            isLaunch ? TacticalButtonStyle.PrimaryOrange : TacticalButtonStyle.Secondary);
                    }
                }
            }
        }
    }
}
