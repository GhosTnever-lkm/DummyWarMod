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
                        LastActiveModMissionId = md.ActiveDef.IsCampaign ? null : activeId;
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
                    float highestY = -9999f;
                    var columnButtons = new List<Transform>(6);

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
                            highestY = Mathf.Max(highestY, bottomEdge + brt.sizeDelta.y);
                            columnButtons.Add(brt);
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
                        if (foundColumn)
                        {
                            Image columnBg = TacticalTheme.CreatePanel(rootRt, "DW_MenuColumn", TacticalTheme.BgPanelSoft, TacticalTheme.BorderHairline, raycast: false);
                            columnBg.rectTransform.anchorMin = new Vector2(0f, 0.5f);
                            columnBg.rectTransform.anchorMax = new Vector2(0f, 0.5f);
                            columnBg.rectTransform.pivot = new Vector2(0f, 1f);
                            columnBg.rectTransform.anchoredPosition = new Vector2(colX - 20f, highestY + 20f);
                            columnBg.rectTransform.sizeDelta = new Vector2(colW + 40f, highestY - (sepY - 154f) + 40f);
                            for (int i = 0; i < columnButtons.Count; i++) columnButtons[i].SetAsLastSibling();
                        }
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
                        brassBar.rectTransform.sizeDelta = new Vector2(3f, -16f);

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
                            customTextColor: TacticalTheme.AccentGold,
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
            Image scrimImg = TacticalTheme.CreatePanel(canvasRt, "Missions", new Color(0.038f, 0.047f, 0.055f, 0.82f), null, raycast: true);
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
            topAccent.rectTransform.sizeDelta = new Vector2(-28f, 2f);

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
                new Color(0.047f, 0.057f, 0.067f, 0.72f));

            float y = -10f;

            // 0. Campaign
            y = AddMissionCard(
                content,
                y,
                "ModCampaign",
                TacticalTheme.AccentPositive,
                "Кампания «Рубеж»",
                $"Этапов: {CampaignModel.Stages.Length}   ·   свой отряд из {CampaignModel.SquadSize} бойцов",
                "Связанные бои: бойцы набирают опыт, раненые лечатся, погибшие не возвращаются.",
                isPrimary: true,
                () =>
                {
                    ClosePanel();
                    ModUI.Instance?.OpenCampaign();
                });
            y -= 8f;

            // 1. All 10 DummyWarMod Tactical Missions
            y = TacticalTheme.CreateSectionHeader(content, y, 772f, $"ТАКТИЧЕСКИЕ МИССИИ С ЦЕЛЯМИ ({MissionCatalog.All.Length})", 12f);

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
                    isPrimary: false,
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
            leftStripe.rectTransform.sizeDelta = new Vector2(3f, -16f);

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
                            img.color = new Color(0.132f, 0.159f, 0.188f, 0.96f);
                            if (img.transform.Find("Border") == null)
                                TacticalTheme.AddBorder(img.transform, TacticalTheme.BorderFocus);
                            innerTxt.color = TacticalTheme.TextPrimary;
                        }
                    }
                }
            }

            // Keep Pause Controls legend consistent with DummyWarMod's separated Pickup Weapon key (default T, never Lean E)
            Text[] texts = root.GetComponentsInChildren<Text>(true);
            string pickupKey = Weapons.WeaponDropPickupSystem.GetEffectivePickupKeyLabel();
            for (int i = 0; i < texts.Length; i++)
            {
                Text tx = texts[i];
                if (tx == null || string.IsNullOrEmpty(tx.text)) continue;
                string val = tx.text;
                if (val.IndexOf("подобрать оружие", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (val.IndexOf("[E]", StringComparison.OrdinalIgnoreCase) >= 0)
                        tx.text = val.Replace("[E]", $"[{pickupKey}]").Replace("[e]", $"[{pickupKey}]");
                    else if (tx.transform.parent != null)
                    {
                        Text[] siblings = tx.transform.parent.GetComponentsInChildren<Text>(true);
                        for (int si = 0; si < siblings.Length; si++)
                        {
                            if (siblings[si] != tx && string.Equals((siblings[si].text ?? "").Trim(), "E", StringComparison.OrdinalIgnoreCase))
                                siblings[si].text = pickupKey;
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
                    if (n == "Missions" || n.StartsWith("DW_", StringComparison.Ordinal) || n == "Notice"
                        || n == "Shade" || n == "Bottom"
                        || n.IndexOf("Scrim", StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("Grad", StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("Shade", StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("Backdrop", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;

                    // Only touch true modal dialogs (>= 320x240 with interactive buttons) so menu scrims/title/soldier backdrop stay intact
                    RectTransform rt = child as RectTransform;
                    Image bg = child.GetComponent<Image>();
                    if (rt == null || bg == null) continue;
                    if (rt.rect.width < 320f && rt.sizeDelta.x < 320f) continue;
                    if (rt.rect.height < 240f && rt.sizeDelta.y < 240f) continue;

                    // Preserve full-screen and full-height edge scrims (e.g. vanilla GameMenu left-half Shade gradient)
                    if (rt.anchorMin.y <= 0.01f && rt.anchorMax.y >= 0.99f) continue;

                    Button[] btns = child.GetComponentsInChildren<Button>(true);
                    if (btns == null || btns.Length == 0) continue;

                    bg.sprite = TacticalTheme.WhiteSprite;
                    bg.color = TacticalTheme.BgPanel;
                    if (child.Find("Border") == null)
                        TacticalTheme.AddBorder(child, TacticalTheme.BorderSubtle);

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

    /// <summary>
    /// Injects procedural tactical satellite/blueprint map preview textures into TeamMenus ("НОВЫЙ БОЙ")
    /// whenever a custom or vanilla map does not ship a Resources texture under CombatSandbox/UI/Maps/.
    /// </summary>
    [HarmonyPatch(typeof(TeamMenus), "RefreshSetup")]
    internal static class TeamMenusMapPreviewPatch
    {
        private static readonly FieldInfo fiMap = AccessTools.Field(typeof(TeamMenus), "map");
        private static readonly FieldInfo fiMapPreview = AccessTools.Field(typeof(TeamMenus), "mapPreview");
        private static readonly FieldInfo fiMapMissing = AccessTools.Field(typeof(TeamMenus), "mapMissing");
        private static readonly Dictionary<string, Texture2D> previewCache = new Dictionary<string, Texture2D>(StringComparer.Ordinal);

        private static void Postfix(TeamMenus __instance)
        {
            if (__instance == null) return;
            try
            {
                RawImage preview = fiMapPreview?.GetValue(__instance) as RawImage;
                if (preview == null || preview.texture != null) return;

                int idx = fiMap != null ? (int)fiMap.GetValue(__instance) : 0;
                var maps = SceneFlow.Maps;
                if (maps == null || maps.Length == 0) return;
                idx = Mathf.Clamp(idx, 0, maps.Length - 1);
                string sceneId = maps[idx].Scene ?? ("map_" + idx);

                Texture2D tex = GetOrBuildPreview(sceneId);
                if (tex != null)
                {
                    preview.texture = tex;
                    preview.color = Color.white;
                    preview.enabled = true;
                    if (!preview.gameObject.activeSelf) preview.gameObject.SetActive(true);

                    Text missing = fiMapMissing?.GetValue(__instance) as Text;
                    if (missing != null)
                    {
                        missing.text = "";
                        missing.enabled = false;
                    }
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("TeamMenusMapPreviewPatch.Postfix", ex);
            }
        }

        private static Texture2D GetOrBuildPreview(string sceneId)
        {
            if (previewCache.TryGetValue(sceneId, out Texture2D cached) && cached != null)
                return cached;

            const int W = 320;
            const int H = 180;
            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            Color[] px = new Color[W * H];

            string low = (sceneId ?? "").ToLowerInvariant();
            if (low.Contains("mirage"))
                DrawMiragePreview(px, W, H);
            else if (low.Contains("trench"))
                DrawTrenchPreview(px, W, H);
            else if (low.Contains("house") || low.Contains("mansion") || low.Contains("assault"))
                DrawMansionPreview(px, W, H);
            else if (low.Contains("highway") || low.Contains("checkpoint"))
                DrawHighwayPreview(px, W, H);
            else if (low.Contains("crossroads") || low.Contains("urban"))
                DrawUrbanPreview(px, W, H);
            else if (low.Contains("warehouse") || low.Contains("depot"))
                DrawWarehousePreview(px, W, H);
            else if (low.Contains("warface") || low.Contains("neon"))
                DrawNeonPreview(px, W, H);
            else if (low.Contains("battlefield") || low.Contains("voxel"))
                DrawVoxelPreview(px, W, H);
            else
                DrawCqbPreview(px, W, H);

            // Subtle tactical radar grid + vignette frame
            DrawGridAndFrame(px, W, H);

            tex.SetPixels(px);
            tex.Apply(false, false);
            previewCache[sceneId] = tex;
            return tex;
        }

        private static void Fill(Color[] px, int w, int h, Color c)
        {
            for (int i = 0; i < px.Length; i++) px[i] = c;
        }

        private static void FillRect(Color[] px, int w, int h, int x0, int y0, int rw, int rh, Color c)
        {
            int x1 = Mathf.Clamp(x0 + rw, 0, w);
            int y1 = Mathf.Clamp(y0 + rh, 0, h);
            x0 = Mathf.Clamp(x0, 0, w);
            y0 = Mathf.Clamp(y0, 0, h);
            for (int y = y0; y < y1; y++)
            {
                int row = y * w;
                for (int x = x0; x < x1; x++) px[row + x] = c;
            }
        }

        private static void DrawOutline(Color[] px, int w, int h, int x0, int y0, int rw, int rh, int t, Color c)
        {
            FillRect(px, w, h, x0, y0, rw, t, c);
            FillRect(px, w, h, x0, y0 + rh - t, rw, t, c);
            FillRect(px, w, h, x0, y0, t, rh, c);
            FillRect(px, w, h, x0 + rw - t, y0, t, rh, c);
        }

        private static void DrawCircle(Color[] px, int w, int h, int cx, int cy, int r, Color c)
        {
            int r2 = r * r;
            int y0 = Mathf.Max(0, cy - r), y1 = Mathf.Min(h - 1, cy + r);
            int x0 = Mathf.Max(0, cx - r), x1 = Mathf.Min(w - 1, cx + r);
            for (int y = y0; y <= y1; y++)
            {
                int dy = y - cy;
                int row = y * w;
                for (int x = x0; x <= x1; x++)
                {
                    int dx = x - cx;
                    if (dx * dx + dy * dy <= r2) px[row + x] = c;
                }
            }
        }

        private static void DrawSpawns(Color[] px, int w, int h, int bx, int by, int rx, int ry)
        {
            DrawCircle(px, w, h, bx, by, 7, new Color(0.20f, 0.65f, 1f, 1f));
            DrawCircle(px, w, h, bx, by, 4, new Color(0.85f, 0.96f, 1f, 1f));
            DrawCircle(px, w, h, rx, ry, 7, new Color(1f, 0.34f, 0.22f, 1f));
            DrawCircle(px, w, h, rx, ry, 4, new Color(1f, 0.88f, 0.82f, 1f));
        }

        private static void DrawGridAndFrame(Color[] px, int w, int h)
        {
            for (int y = 0; y < h; y++)
            {
                bool gy = (y % 24) == 0;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (gy || (x % 24) == 0)
                    {
                        Color c = px[row + x];
                        px[row + x] = new Color(c.r + 0.035f, c.g + 0.045f, c.b + 0.055f, 1f);
                    }
                    float dx = (x / (float)w) - 0.5f;
                    float dy = (y / (float)h) - 0.5f;
                    float vig = Mathf.Clamp01(1f - (dx * dx + dy * dy) * 0.65f);
                    Color cur = px[row + x];
                    px[row + x] = new Color(cur.r * vig, cur.g * vig, cur.b * vig, 1f);
                }
            }
            DrawOutline(px, w, h, 0, 0, w, h, 2, new Color(0.160f, 0.738f, 0.920f, 1f));
        }

        private static void DrawCqbPreview(Color[] px, int w, int h)
        {
            Fill(px, w, h, new Color(0.126f, 0.152f, 0.180f, 1f));
            Color floor = new Color(0.196f, 0.237f, 0.280f, 1f);
            Color wall = new Color(0.68f, 0.74f, 0.80f, 1f);
            Color cover = new Color(0.42f, 0.48f, 0.54f, 1f);
            FillRect(px, w, h, 28, 20, 264, 140, floor);
            DrawOutline(px, w, h, 28, 20, 264, 140, 4, wall);
            // 13 interconnected CQB rooms
            FillRect(px, w, h, 108, 20, 4, 54, wall);
            FillRect(px, w, h, 108, 92, 4, 68, wall);
            FillRect(px, w, h, 208, 20, 4, 62, wall);
            FillRect(px, w, h, 208, 100, 4, 60, wall);
            FillRect(px, w, h, 28, 86, 62, 4, wall);
            FillRect(px, w, h, 128, 86, 64, 4, wall);
            FillRect(px, w, h, 224, 86, 68, 4, wall);
            FillRect(px, w, h, 146, 46, 26, 20, cover);
            FillRect(px, w, h, 146, 114, 26, 20, cover);
            DrawSpawns(px, w, h, 52, 52, 268, 128);
        }

        private static void DrawTrenchPreview(Color[] px, int w, int h)
        {
            Fill(px, w, h, new Color(0.189f, 0.229f, 0.270f, 1f));
            // Central hill contour
            DrawCircle(px, w, h, 160, 90, 46, new Color(0.231f, 0.280f, 0.330f, 1f));
            DrawCircle(px, w, h, 160, 90, 28, new Color(0.36f, 0.38f, 0.25f, 1f));
            // Deep zig-zag trenches
            Color trench = new Color(0.098f, 0.119f, 0.140f, 1f);
            Color duckboard = new Color(0.175f, 0.392f, 0.460f, 1f);
            for (int seg = 0; seg < 4; seg++)
            {
                int y = 26 + seg * 34;
                FillRect(px, w, h, 38 + (seg % 2) * 14, y, 22, 30, trench);
                FillRect(px, w, h, 256 - (seg % 2) * 14, y, 22, 30, trench);
            }
            FillRect(px, w, h, 56, 84, 208, 12, trench);
            FillRect(px, w, h, 154, 24, 12, 132, trench);
            FillRect(px, w, h, 146, 78, 28, 24, duckboard);
            DrawSpawns(px, w, h, 48, 90, 272, 90);
        }

        private static void DrawMansionPreview(Color[] px, int w, int h)
        {
            Fill(px, w, h, new Color(0.189f, 0.229f, 0.270f, 1f));
            // Stone courtyard + 2-story mansion footprint
            FillRect(px, w, h, 36, 22, 248, 136, new Color(0.210f, 0.254f, 0.300f, 1f));
            FillRect(px, w, h, 86, 36, 148, 108, new Color(0.190f, 0.426f, 0.500f, 1f));
            DrawOutline(px, w, h, 86, 36, 148, 108, 5, new Color(0.76f, 0.72f, 0.65f, 1f));
            // Interior rooms + staircases
            FillRect(px, w, h, 158, 36, 4, 42, new Color(0.76f, 0.72f, 0.65f, 1f));
            FillRect(px, w, h, 158, 98, 4, 46, new Color(0.76f, 0.72f, 0.65f, 1f));
            FillRect(px, w, h, 86, 88, 52, 4, new Color(0.76f, 0.72f, 0.65f, 1f));
            FillRect(px, w, h, 100, 48, 18, 28, new Color(0.240f, 0.726f, 0.880f, 1f));
            FillRect(px, w, h, 202, 104, 18, 28, new Color(0.240f, 0.726f, 0.880f, 1f));
            DrawSpawns(px, w, h, 54, 90, 266, 90);
        }

        private static void DrawHighwayPreview(Color[] px, int w, int h)
        {
            Fill(px, w, h, new Color(0.175f, 0.212f, 0.250f, 1f));
            // Asphalt highway
            FillRect(px, w, h, 0, 56, w, 68, new Color(0.147f, 0.178f, 0.210f, 1f));
            for (int x = 10; x < w; x += 28)
                FillRect(px, w, h, x, 88, 14, 3, new Color(0.300f, 0.726f, 0.860f, 1f));
            // Concrete chicane blocks + trucks + guardhouse
            FillRect(px, w, h, 118, 60, 12, 34, new Color(0.68f, 0.70f, 0.72f, 1f));
            FillRect(px, w, h, 190, 86, 12, 34, new Color(0.68f, 0.70f, 0.72f, 1f));
            FillRect(px, w, h, 138, 68, 38, 18, new Color(0.32f, 0.44f, 0.28f, 1f));
            FillRect(px, w, h, 144, 18, 36, 26, new Color(0.45f, 0.46f, 0.48f, 1f));
            // Southern container yard
            FillRect(px, w, h, 86, 136, 44, 18, new Color(0.68f, 0.26f, 0.20f, 1f));
            FillRect(px, w, h, 184, 136, 44, 18, new Color(0.22f, 0.42f, 0.64f, 1f));
            DrawSpawns(px, w, h, 36, 90, 284, 90);
        }

        private static void DrawUrbanPreview(Color[] px, int w, int h)
        {
            Fill(px, w, h, new Color(0.175f, 0.212f, 0.250f, 1f));
            // Two intersecting avenues
            FillRect(px, w, h, 0, 68, w, 44, new Color(0.133f, 0.161f, 0.190f, 1f));
            FillRect(px, w, h, 134, 0, 52, h, new Color(0.133f, 0.161f, 0.190f, 1f));
            // 4 corner city blocks
            Color bldg = new Color(0.46f, 0.48f, 0.52f, 1f);
            Color roof = new Color(0.34f, 0.36f, 0.40f, 1f);
            FillRect(px, w, h, 18, 12, 98, 46, bldg);
            FillRect(px, w, h, 26, 20, 82, 30, roof);
            FillRect(px, w, h, 204, 12, 98, 46, bldg);
            FillRect(px, w, h, 212, 20, 82, 30, roof);
            FillRect(px, w, h, 18, 122, 98, 46, bldg);
            FillRect(px, w, h, 26, 130, 82, 30, roof);
            FillRect(px, w, h, 204, 122, 98, 46, bldg);
            FillRect(px, w, h, 212, 130, 82, 30, roof);
            // Central intersection barricades
            FillRect(px, w, h, 148, 82, 24, 16, new Color(0.220f, 0.691f, 0.840f, 1f));
            DrawSpawns(px, w, h, 36, 90, 284, 90);
        }

        private static void DrawWarehousePreview(Color[] px, int w, int h)
        {
            Fill(px, w, h, new Color(0.140f, 0.169f, 0.200f, 1f));
            // Big industrial hangar
            FillRect(px, w, h, 42, 26, 236, 128, new Color(0.210f, 0.254f, 0.300f, 1f));
            DrawOutline(px, w, h, 42, 26, 236, 128, 4, new Color(0.68f, 0.72f, 0.76f, 1f));
            // Shipping container rows
            FillRect(px, w, h, 82, 46, 52, 20, new Color(0.72f, 0.28f, 0.20f, 1f));
            FillRect(px, w, h, 184, 46, 52, 20, new Color(0.22f, 0.46f, 0.68f, 1f));
            FillRect(px, w, h, 82, 114, 52, 20, new Color(0.24f, 0.52f, 0.34f, 1f));
            FillRect(px, w, h, 184, 114, 52, 20, new Color(0.200f, 0.641f, 0.780f, 1f));
            FillRect(px, w, h, 146, 78, 28, 24, new Color(0.48f, 0.52f, 0.56f, 1f));
            DrawSpawns(px, w, h, 56, 90, 264, 90);
        }

        private static void DrawNeonPreview(Color[] px, int w, int h)
        {
            Fill(px, w, h, new Color(0.098f, 0.119f, 0.140f, 1f));
            Color cyan = new Color(0.12f, 0.82f, 0.98f, 1f);
            Color amber = new Color(0.140f, 0.778f, 0.980f, 1f);
            FillRect(px, w, h, 34, 22, 252, 136, new Color(0.154f, 0.186f, 0.220f, 1f));
            DrawOutline(px, w, h, 34, 22, 252, 136, 3, cyan);
            // Symmetrical glowing cover blocks
            FillRect(px, w, h, 96, 42, 34, 28, new Color(0.238f, 0.288f, 0.340f, 1f));
            DrawOutline(px, w, h, 96, 42, 34, 28, 2, cyan);
            FillRect(px, w, h, 190, 42, 34, 28, new Color(0.238f, 0.288f, 0.340f, 1f));
            DrawOutline(px, w, h, 190, 42, 34, 28, 2, amber);
            FillRect(px, w, h, 96, 110, 34, 28, new Color(0.238f, 0.288f, 0.340f, 1f));
            DrawOutline(px, w, h, 96, 110, 34, 28, 2, cyan);
            FillRect(px, w, h, 190, 110, 34, 28, new Color(0.238f, 0.288f, 0.340f, 1f));
            DrawOutline(px, w, h, 190, 110, 34, 28, 2, amber);
            FillRect(px, w, h, 144, 74, 32, 32, new Color(0.20f, 0.26f, 0.38f, 1f));
            DrawOutline(px, w, h, 144, 74, 32, 32, 2, Color.white);
            DrawSpawns(px, w, h, 56, 90, 264, 90);
        }

        private static void DrawVoxelPreview(Color[] px, int w, int h)
        {
            Fill(px, w, h, new Color(0.210f, 0.254f, 0.300f, 1f));
            // Voxel terraced ridges + watchtowers
            FillRect(px, w, h, 40, 24, 240, 132, new Color(0.28f, 0.36f, 0.24f, 1f));
            FillRect(px, w, h, 92, 46, 136, 88, new Color(0.36f, 0.42f, 0.28f, 1f));
            FillRect(px, w, h, 128, 66, 64, 48, new Color(0.46f, 0.46f, 0.36f, 1f));
            FillRect(px, w, h, 72, 36, 22, 22, new Color(0.58f, 0.56f, 0.52f, 1f));
            FillRect(px, w, h, 226, 122, 22, 22, new Color(0.58f, 0.56f, 0.52f, 1f));
            DrawSpawns(px, w, h, 52, 136, 268, 44);
        }

        private static void DrawMiragePreview(Color[] px, int w, int h)
        {
            // Sandstone desert palette: A-site, Mid, B-site, Palace, Connector
            Fill(px, w, h, new Color(0.213f, 0.477f, 0.560f, 1f));
            Color wall = new Color(0.296f, 0.664f, 0.780f, 1f);
            Color lane = new Color(0.160f, 0.358f, 0.420f, 1f);
            Color site = new Color(0.86f, 0.42f, 0.18f, 1f);
            // Mid lane
            FillRect(px, w, h, 132, 18, 56, 144, lane);
            // A-site (bottom-left) & B-site (top-left)
            FillRect(px, w, h, 38, 102, 74, 58, lane);
            DrawOutline(px, w, h, 48, 112, 36, 36, 3, site);
            FillRect(px, w, h, 38, 20, 74, 58, lane);
            DrawOutline(px, w, h, 48, 30, 36, 36, 3, site);
            // Connector & Palace blocks
            FillRect(px, w, h, 114, 72, 18, 36, wall);
            FillRect(px, w, h, 198, 28, 84, 44, wall);
            FillRect(px, w, h, 198, 108, 84, 44, wall);
            DrawSpawns(px, w, h, 64, 90, 264, 90);
        }
    }
}
