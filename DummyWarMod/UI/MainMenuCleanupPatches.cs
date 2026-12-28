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
                        // Three rows, a single visual hierarchy, and no duplicate labels/badges.
                        // Keep the injected group's footprint inside the original column.
                        bool en = Loc.English;
                        Vector2 left = new Vector2(0f, 0.5f);
                        Text group = TacticalTheme.CreateText(rootRt, en ? "OPERATIONS" : "ОПЕРАЦИИ", 11,
                            TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, true);
                        TacticalTheme.Place(group.rectTransform, left, new Vector2(colX, sepY), new Vector2(106f, 16f));
                        Image sep = TacticalTheme.CreateHairline(rootRt, "DW_MenuSep", TacticalTheme.BorderSubtle);
                        TacticalTheme.Place(sep.rectTransform, left, new Vector2(colX + 110f, sepY), new Vector2(Mathf.Max(0f, colW - 110f), 1f));

                        Button campaign = TacticalTheme.CreateButton(rootRt, en ? "Rubezh campaign" : "Кампания «Рубеж»",
                            TacticalButtonStyle.PrimaryOrange, () => ModUI.Instance?.OpenCampaign(), 20,
                            bold: true, align: TextAnchor.MiddleLeft, objName: "DW_CampaignBtn");
                        TacticalTheme.Place((RectTransform)campaign.transform, left, new Vector2(colX, sepY - 32f), new Vector2(colW, 40f));
                        Button quick = TacticalTheme.CreateButton(rootRt, en ? "Quick battle" : "Быстрый бой",
                            TacticalButtonStyle.Secondary, QuickBattleConstructorUI.Open, 15,
                            align: TextAnchor.MiddleLeft, objName: "DW_QuickBattleBtn");
                        TacticalTheme.Place((RectTransform)quick.transform, left, new Vector2(colX, sepY - 80f), new Vector2(colW, 40f));

                        float half = (colW - 8f) * 0.5f;
                        Button locker = TacticalTheme.CreateButton(rootRt, en ? "My loadout" : "Мой боец",
                            TacticalButtonStyle.Secondary, () => OperatorLoadoutUI.Open(0), 14,
                            align: TextAnchor.MiddleLeft, objName: "DW_OperatorBtn");
                        TacticalTheme.Place((RectTransform)locker.transform, left, new Vector2(colX, sepY - 128f), new Vector2(half, 40f));
                        Button workshop = TacticalTheme.CreateButton(rootRt, en ? "Workshop" : "Оружейная",
                            TacticalButtonStyle.Secondary, () => OperatorLoadoutUI.Open(2), 14,
                            align: TextAnchor.MiddleLeft, objName: "DW_GunsmithBtn");
                        TacticalTheme.Place((RectTransform)workshop.transform, left, new Vector2(colX + half + 8f, sepY - 128f), new Vector2(half, 40f));

                        // Full-size campaign entry in the original five-action main menu. Keep the fallback
                        // layout above intact when a different vanilla menu structure is encountered.
                        if (foundColumn && columnButtons.Count == 5)
                        {
                            columnButtons.Sort((a, b) => ((RectTransform)b).anchoredPosition.y.CompareTo(((RectTransform)a).anchoredPosition.y));
                            const float gap = 7f;
                            float rowH = Mathf.Clamp((highestY - (sepY - 154f) - 7f * gap) / 8f, 44f, 62f);
                            float top = highestY - rowH * 0.5f;
                            void Row(Transform tr, int row, float x, float w)
                                => TacticalTheme.Place((RectTransform)tr, left, new Vector2(x, top - row * (rowH + gap)), new Vector2(w, rowH));
                            group.gameObject.SetActive(false);
                            sep.gameObject.SetActive(false);
                            Button play = columnButtons[0].GetComponent<Button>();
                            if (play != null) TacticalTheme.RestyleUIKitButton(play, TacticalButtonStyle.Secondary);
                            Row(campaign.transform, 0, colX, colW);
                            Row(columnButtons[0], 1, colX, colW);
                            Row(columnButtons[1], 2, colX, colW);
                            Row(quick.transform, 3, colX, colW);
                            Row(columnButtons[2], 4, colX, colW);
                            Row(locker.transform, 5, colX, half);
                            Row(workshop.transform, 5, colX + half + 8f, half);
                            Row(columnButtons[3], 6, colX, colW);
                            Row(columnButtons[4], 7, colX, colW);
                        }
                        TacticalTheme.ApplyTypography(rootRt);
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
                        TacticalTheme.ApplyTypography(hostRt);
                    }
                    TryBuildNeutralPauseHelp(root, side);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("MainMenuCleanup.BuildPause", ex);
                }
            }
        }

        // A purely informational replacement for the native pause Controls card.
        // Build the new card before hiding the old labels; no native buttons or bindings are touched.
        private sealed class NeutralHelpArticle
        {
            internal readonly string RuTitle, EnTitle, RuBody, EnBody;
            internal NeutralHelpArticle(string ruTitle, string enTitle, string ruBody, string enBody)
            {
                RuTitle = ruTitle; EnTitle = enTitle; RuBody = ruBody; EnBody = enBody;
            }

            internal bool Matches(string q) =>
                RuTitle.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                EnTitle.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                RuBody.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                EnBody.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private sealed class NeutralHelpSection
        {
            internal RectTransform Root;
            internal Text Header, Body;
            internal NeutralHelpArticle Article;
            internal bool Expanded;
            internal bool SearchCollapsed;
        }

        private static readonly NeutralHelpArticle[] NeutralHelpArticles =
        {
            new NeutralHelpArticle("Начало и интерфейс", "Getting started & interface",
                "Разделы меню открывают отдельные окна. На паузе справа остаются штатные действия. Справочник только объясняет интерфейс: он не запускает и не меняет игровой режим. Для закрытия паузы используйте привычную кнопку выхода.",
                "Menu sections open their own windows. The existing pause actions remain on the right. This reference only explains the interface; it does not start or change a game mode. Use the usual pause close action to return."),
            new NeutralHelpArticle("Камера и навигация", "Camera & navigation",
                "В окнах просмотра и меню используйте существующие средства навигации, вкладки и прокрутку. Параметры отображения и чувствительности находятся в настройках. Справочник не меняет назначенные клавиши.",
                "Use the existing navigation, tabs and scrolling in menus and preview windows. Display and sensitivity preferences live in Settings. The reference does not change assigned keys."),
            new NeutralHelpArticle("Кампания и сохранения", "Campaign & saves",
                "Кампания показывает текущий этап, состояние прохождения и журнал. Проверяйте вкладки и подтверждения самого меню. Перед началом новой кампании изучите сообщение о последствиях; сохранения и их статус остаются под управлением штатного интерфейса.",
                "Campaign displays current progress, status and the log. Check the menu's own tabs and confirmation messages. Read the consequences before starting a new campaign; saves and status remain under the original interface."),
            new NeutralHelpArticle("Графика, звук и HUD", "Graphics, audio & HUD",
                "В настройках графики можно разделить разрешение интерфейса и 3D-сцены. Общие параметры звука и видимость подсказок находятся в соответствующих разделах. Значения в HUD отражают текущее состояние; оформление не меняет эти данные.",
                "Graphics settings separate interface and scene resolution. Audio preferences and hint visibility are in their corresponding sections. HUD values show the current state; presentation does not change them."),
            new NeutralHelpArticle("Настройки и доступность", "Settings & accessibility",
                "Ищите нужную настройку по разделам. В этой справке можно выбрать тему, свернуть или раскрыть карточку, прокрутить текст и очистить поиск. Цветовые акценты дополнены подписями, а клавиши остаются назначенными в штатных настройках.",
                "Find preferences by section. In this reference you can select a topic, collapse or expand a card, scroll the text and clear search. Color accents are accompanied by labels; key assignments remain in the original settings."),
            new NeutralHelpArticle("Песочница и TestLab", "Sandbox & TestLab",
                "Песочница и TestLab имеют отдельные интерфейсы. Визуальный отчёт TestLab содержит статус проверки, список созданных снимков и указанные ограничения. Наличие снимка само по себе не означает завершённую проверку; этот справочник не запускает тесты.",
                "Sandbox and TestLab have separate interfaces. A TestLab visual report contains a result, generated captures and stated limitations. A captured file alone does not establish completed review; this reference does not run tests."),
            new NeutralHelpArticle("Частые вопросы", "FAQ",
                "Где искать нужную панель? Начните с меню паузы и настроек. Почему нет результата поиска? Уберите часть запроса или выберите «Все темы». Если текст не помещается, прокрутите правую область. Справочник не меняет сохранения или настройки.",
                "Where is a panel? Start with pause and Settings. No search results? Shorten the query or choose All topics. If text does not fit, scroll the right column. The reference does not change saves or preferences.")
        };

        private static void NeutralHelpKeyboardFocus(Button b)
        {
            // Leave a visible focus tint even when navigation is by keyboard rather than pointer.
            if (b == null) return;
            b.targetGraphic = b.GetComponent<Image>();
            b.transition = Selectable.Transition.ColorTint;
            ColorBlock colors = b.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = Color.white;
            colors.selectedColor = new Color(.68f, .86f, .96f, 1f);
            colors.pressedColor = new Color(.82f, .82f, .82f, 1f);
            b.colors = colors;
        }

        private static void TryBuildNeutralPauseHelp(Transform root, RectTransform actions)
        {
            RectTransform guide = root != null ? root.Find("Controls") as RectTransform : null;
            RectTransform canvas = root as RectTransform;
            if (guide == null || canvas == null || actions == null || actions.parent != root
                || guide.Find("DW_NeutralPauseHelp") != null || guide.GetComponent<Image>() == null)
                return;
            // A Controls card is informational. Never hide a mod-added interactive control.
            if (guide.GetComponentsInChildren<Button>(true).Length != 0
                || guide.GetComponentsInChildren<InputField>(true).Length != 0
                || actions.anchorMin.x < .99f || actions.anchorMax.x < .99f || actions.pivot.x < .99f)
                return;

            float actionWidth = actions.rect.width > 1f ? actions.rect.width : actions.sizeDelta.x;
            float rightReserve = actionWidth + Mathf.Abs(actions.anchoredPosition.x) + 28f;
            if (canvas.rect.width > 1f && canvas.rect.width - rightReserve - 36f < 740f) return;

            Vector2 oldAnchorMin = guide.anchorMin, oldAnchorMax = guide.anchorMax, oldPivot = guide.pivot;
            Vector2 oldOffsetMin = guide.offsetMin, oldOffsetMax = guide.offsetMax;
            var originalChildren = new List<GameObject>(guide.childCount);
            var originalVisible = new List<bool>(guide.childCount);
            for (int i = 0; i < guide.childCount; i++)
            {
                GameObject child = guide.GetChild(i).gameObject;
                originalChildren.Add(child);
                originalVisible.Add(child.activeSelf);
            }

            Image view = null;
            bool replaced = false;
            try
            {
                bool en = Loc.English;
                view = TacticalTheme.CreatePanel(guide, "DW_NeutralPauseHelp", TacticalTheme.BgPanelOpaque,
                    TacticalTheme.BorderSubtle, raycast: true);
                TacticalTheme.Fill(view.rectTransform);
                view.gameObject.SetActive(false);
                RectTransform viewRt = view.rectTransform;
                TacticalTheme.Place(TacticalTheme.CreateText(viewRt, "FIELD OPS   /   " + (en ? "REFERENCE" : "СПРАВОЧНИК"),
                    13, TacticalTheme.AccentGold, TextAnchor.MiddleLeft, true).rectTransform,
                    new Vector2(0f, 1f), new Vector2(20f, -10f), new Vector2(400f, 22f));
                TacticalTheme.Place(TacticalTheme.CreateText(viewRt, en ? "Player reference" : "Справочник игрока",
                    25, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true).rectTransform,
                    new Vector2(0f, 1f), new Vector2(20f, -34f), new Vector2(420f, 32f));

                InputField search = TacticalTheme.CreateInputField(viewRt, "", en ? "Search all topics…" : "Поиск по всем темам…", 400f, 36f, 15);
                RectTransform inputRt = (RectTransform)search.transform;
                inputRt.anchorMin = new Vector2(0f, 1f); inputRt.anchorMax = new Vector2(1f, 1f);
                inputRt.pivot = new Vector2(0f, 1f);
                inputRt.offsetMin = new Vector2(20f, -110f); inputRt.offsetMax = new Vector2(-120f, -74f);
                search.characterLimit = 100;
                Button clear = TacticalTheme.CreateButton(viewRt, en ? "Clear" : "Очистить", TacticalButtonStyle.Secondary, () => search.text = "", 14);
                NeutralHelpKeyboardFocus(clear);
                TacticalTheme.Place((RectTransform)clear.transform, new Vector2(1f, 1f), new Vector2(-20f, -74f), new Vector2(90f, 36f));

                RectTransform rail = UIKit.Node(viewRt, "DW_HelpTopics");
                rail.anchorMin = Vector2.zero; rail.anchorMax = new Vector2(0f, 1f); rail.pivot = new Vector2(0f, 1f);
                rail.offsetMin = new Vector2(18f, 18f); rail.offsetMax = new Vector2(234f, -124f);
                RectTransform reading = UIKit.Node(viewRt, "DW_HelpReading");
                TacticalTheme.Fill(reading, 250f, 18f, 18f, 124f);

                RectTransform viewport = UIKit.Node(reading, "DW_HelpViewport");
                TacticalTheme.Fill(viewport, 0f, 0f, 10f, 0f);
                viewport.gameObject.AddComponent<RectMask2D>();
                Image inputSurface = viewport.gameObject.AddComponent<Image>();
                inputSurface.color = Color.clear;
                inputSurface.raycastTarget = true;

                RectTransform content = UIKit.Node(viewport, "DW_HelpContent");
                content.anchorMin = new Vector2(0f, 1f); content.anchorMax = new Vector2(1f, 1f);
                content.pivot = new Vector2(.5f, 1f); content.anchoredPosition = Vector2.zero; content.sizeDelta = Vector2.zero;
                VerticalLayoutGroup layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
                layout.spacing = 8f; layout.childControlWidth = true; layout.childControlHeight = true;
                layout.childForceExpandWidth = true; layout.childForceExpandHeight = false;
                ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
                fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                ScrollRect scroll = reading.gameObject.AddComponent<ScrollRect>();
                scroll.content = content; scroll.viewport = viewport; scroll.horizontal = false;
                scroll.vertical = true; scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 44f;
                TacticalTheme.AttachVerticalScrollbar(scroll, reading);

                var sections = new NeutralHelpSection[NeutralHelpArticles.Length];
                var markers = new Image[sections.Length + 1];
                int selected = -1;
                bool searchActive = false;
                Action refresh = null;
                for (int i = 0; i < sections.Length; i++)
                {
                    NeutralHelpArticle article = NeutralHelpArticles[i];
                    Image section = TacticalTheme.CreatePanel(content, "DW_HelpSection_" + i, TacticalTheme.BgCard, null, raycast: false);
                    VerticalLayoutGroup sectionLayout = section.gameObject.AddComponent<VerticalLayoutGroup>();
                    // Keep default padding: stripped Unity RectOffset has no writable offsets.
                    sectionLayout.spacing = 5f;
                    sectionLayout.childControlWidth = true; sectionLayout.childControlHeight = true;
                    sectionLayout.childForceExpandWidth = true; sectionLayout.childForceExpandHeight = false;
                    var item = new NeutralHelpSection { Root = section.rectTransform, Article = article, Expanded = i == 0 };
                    Button header = TacticalTheme.CreateButton(section.transform, "", TacticalButtonStyle.Secondary, () =>
                    {
                        if (string.IsNullOrWhiteSpace(search.text))
                            item.Expanded = !item.Expanded;
                        else
                            item.SearchCollapsed = !item.SearchCollapsed;
                        refresh?.Invoke();
                    });
                    NeutralHelpKeyboardFocus(header);
                    header.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;
                    item.Header = TacticalTheme.CreateText(header.transform, "", 16, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true, wrap: true);
                    TacticalTheme.Fill(item.Header.rectTransform, 10f, 3f, 8f, 3f);
                    item.Body = TacticalTheme.CreateText(section.transform, en ? article.EnBody : article.RuBody,
                        16, TacticalTheme.TextSecondary, TextAnchor.UpperLeft, wrap: true);
                    item.Body.verticalOverflow = VerticalWrapMode.Overflow;
                    item.Body.supportRichText = false;
                    item.Body.lineSpacing = 1.12f;
                    sections[i] = item;
                }

                Text empty = TacticalTheme.CreateText(content, en ? "No matching topics. Change or clear the search." :
                    "Темы не найдены. Измените запрос или очистите поиск.", 16, TacticalTheme.TextSecondary, TextAnchor.UpperLeft, wrap: true);
                empty.verticalOverflow = VerticalWrapMode.Overflow;
                empty.gameObject.SetActive(false);
                for (int i = 0; i < markers.Length; i++)
                {
                    int category = i - 1;
                    string title = category < 0 ? (en ? "All topics" : "Все темы") :
                        (en ? sections[category].Article.EnTitle : sections[category].Article.RuTitle);
                    Button tab = TacticalTheme.CreateButton(rail, title, TacticalButtonStyle.Secondary, () =>
                    {
                        selected = category;
                        if (category >= 0) sections[category].Expanded = true;
                        if (!string.IsNullOrEmpty(search.text)) search.text = "";
                        refresh?.Invoke();
                        scroll.verticalNormalizedPosition = 1f;
                    }, 14, bold: true, align: TextAnchor.MiddleLeft);
                    NeutralHelpKeyboardFocus(tab);
                    TacticalTheme.Place((RectTransform)tab.transform, new Vector2(0f, 1f),
                        new Vector2(0f, -i * 52f), new Vector2(216f, 46f));
                    Image marker = TacticalTheme.CreateHairline(tab.transform, "ActiveTopic", TacticalTheme.AccentGold);
                    marker.rectTransform.anchorMin = Vector2.zero;
                    marker.rectTransform.anchorMax = new Vector2(0f, 1f);
                    marker.rectTransform.offsetMin = new Vector2(0f, 3f);
                    marker.rectTransform.offsetMax = new Vector2(4f, -3f);
                    markers[i] = marker;
                }

                refresh = () =>
                {
                    string q = (search.text ?? "").Trim();
                    int shown = 0;
                    for (int i = 0; i < sections.Length; i++)
                    {
                        NeutralHelpSection item = sections[i];
                        bool visible = q.Length > 0 ? item.Article.Matches(q) : selected < 0 || selected == i;
                        if (item.Root.gameObject.activeSelf != visible) item.Root.gameObject.SetActive(visible);
                        if (!visible) continue;
                        shown++;
                        string title = en ? item.Article.EnTitle : item.Article.RuTitle;
                        bool expanded = q.Length > 0 ? !item.SearchCollapsed : item.Expanded;
                        item.Header.text = (expanded ? "▾  " : "▸  ") + title;
                        if (item.Body.gameObject.activeSelf != expanded)
                            item.Body.gameObject.SetActive(expanded);
                    }
                    for (int i = 0; i < markers.Length; i++)
                        markers[i].gameObject.SetActive(q.Length == 0 && i - 1 == selected);
                    empty.gameObject.SetActive(shown == 0);
                };
                search.onValueChanged.AddListener(q =>
                {
                    bool active = !string.IsNullOrWhiteSpace(q);
                    if (active != searchActive)
                    {
                        for (int i = 0; i < sections.Length; i++)
                            sections[i].SearchCollapsed = false;
                        searchActive = active;
                    }
                    refresh();
                    scroll.velocity = Vector2.zero;
                    scroll.verticalNormalizedPosition = 1f;
                });
                refresh();
                TacticalTheme.ApplyTypography(viewRt);

                // Commit the presentation only after the replacement is complete and use
                // anchors to keep clear of the pause action column on resize.
                replaced = true;
                guide.anchorMin = Vector2.zero; guide.anchorMax = Vector2.one;
                guide.pivot = new Vector2(.5f, .5f);
                guide.offsetMin = new Vector2(36f, 64f);
                guide.offsetMax = new Vector2(-rightReserve, -64f);
                for (int i = 0; i < originalChildren.Count; i++)
                    if (originalChildren[i] != null) originalChildren[i].SetActive(false);
                view.gameObject.SetActive(true);
            }
            catch (Exception ex)
            {
                if (view != null)
                {
                    view.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(view.gameObject);
                }
                if (replaced)
                {
                    guide.anchorMin = oldAnchorMin; guide.anchorMax = oldAnchorMax; guide.pivot = oldPivot;
                    guide.offsetMin = oldOffsetMin; guide.offsetMax = oldOffsetMax;
                    for (int i = 0; i < originalChildren.Count; i++)
                        if (originalChildren[i] != null) originalChildren[i].SetActive(originalVisible[i]);
                }
                ModDiagnostics.LogCaught("MainMenuCleanup.NeutralPauseHelp", ex);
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
            Image scrimImg = TacticalTheme.CreatePanel(canvasRt, "Missions", new Color(0.038f, 0.047f, 0.055f, 1f), null, raycast: true);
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

            Text hdr = TacticalTheme.CreateText(panel, "Выбор операции", 22, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
            TacticalTheme.Place(hdr.rectTransform, new Vector2(0f, 1f), new Vector2(22f, -14f), new Vector2(460f, 28f));

            Text subHdr = TacticalTheme.CreateText(panel, $"Кампания «Рубеж»    /    Отдельные миссии: {totalCount}", 13, TacticalTheme.TextMuted, TextAnchor.MiddleLeft, false);
            TacticalTheme.Place(subHdr.rectTransform, new Vector2(0f, 1f), new Vector2(22f, -40f), new Vector2(520f, 18f));

            Button closeBtn = TacticalTheme.CreateButton(panel, "Закрыть", TacticalButtonStyle.Secondary, ClosePanel, 15, bold: true);
            TacticalTheme.Place((RectTransform)closeBtn.transform, new Vector2(1f, 1f), new Vector2(-16f, -14f), new Vector2(88f, 34f));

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
                TacticalTheme.AccentBrass,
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
            TacticalTheme.ApplyTypography(panel);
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
                isPrimary ? "К кампании" : "Начать",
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
                            img.color = TacticalTheme.BgCard;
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
