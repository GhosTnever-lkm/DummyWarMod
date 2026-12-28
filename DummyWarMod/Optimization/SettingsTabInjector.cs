using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DummyWarMod.Optimization
{
    /// <summary>
    /// Injects a native "Optimization+" tab directly inside DummyWar's built-in GameMenu Settings screen
    /// and harmonizes the entire Settings modal + sidebar into the unified TacticalTheme design system.
    /// </summary>
    [HarmonyPatch(typeof(GameMenu), "BuildSettings")]
    public static class SettingsTabInjector
    {
        private static readonly FieldInfo fiPanel = AccessTools.Field(typeof(GameMenu), "settingsPanel");
        private static readonly FieldInfo fiPages = AccessTools.Field(typeof(GameMenu), "settingsPages");
        private static readonly FieldInfo fiTabBtns = AccessTools.Field(typeof(GameMenu), "settingsTabButtons");
        private static readonly MethodInfo miShowTab = AccessTools.Method(typeof(GameMenu), "ShowSettingsTab", new[] { typeof(int), typeof(bool) });
        private static readonly MethodInfo miRebuild = AccessTools.Method(typeof(GameMenu), "RebuildSettings", Type.EmptyTypes);

        private static readonly int[] TargetHeights = { 0, 360, 480, 540, 720, 900 };
        private static readonly string[] TargetHeightLabels = { "По %", "360p (3D)", "480p (3D)", "540p (3D)", "720p (3D)", "900p (3D)" };
        private static readonly int[] ScopeResList = { 256, 384, 512, 768, 1024 };
        private static readonly int[] BloodAtlasList = { 0, 1024, 2048, 4096 };
        private static readonly int[] BloodDivList = { 0, 4, 2, 1 };
        private static readonly int[] PhysicsHzList = { 33, 40, 50 };
        private static readonly int[] MsaaList = { 0, 2, 4 };
        private static readonly int[] CascadeList = { -1, 0, 2, 4 };
        private static float savedOptScrollY;

        private static void Postfix(GameMenu __instance)
        {
            try
            {
                RectTransform panel = fiPanel?.GetValue(__instance) as RectTransform;
                var pages = fiPages?.GetValue(__instance) as List<RectTransform>;
                var tabBtns = fiTabBtns?.GetValue(__instance) as List<UIKit.ButtonParts>;
                if (panel == null || pages == null || tabBtns == null) return;

                Transform tabsBox = panel.Find("Tabs");
                if (tabsBox == null) return;

                // Fullscreen dimmed modal backdrop behind Settings (child of panel so it automatically toggles/destroys with Settings!)
                if (panel.Find("DW_SettingsBackdrop") == null)
                {
                    Image scrim = TacticalTheme.CreatePanel(panel, "DW_SettingsBackdrop", new Color(0.032f, 0.038f, 0.048f, 0.84f), null, raycast: true);
                    RectTransform srt = scrim.rectTransform;
                    srt.anchorMin = new Vector2(0.5f, 0.5f);
                    srt.anchorMax = new Vector2(0.5f, 0.5f);
                    srt.pivot = new Vector2(0.5f, 0.5f);
                    srt.anchoredPosition = Vector2.zero;
                    srt.sizeDelta = new Vector2(4000f, 2400f);
                    scrim.transform.SetAsFirstSibling();
                }

                // Harmonize native Settings shell & sidebar surface into opaque TacticalTheme (zero bleed-through!)
                MainMenuCleanupPatches.RestyleContainerPanel(panel.gameObject);
                Image panelBg = panel.GetComponent<Image>();
                if (panelBg != null) panelBg.color = TacticalTheme.BgPanelOpaque;
                Image tabsBg = tabsBox.GetComponent<Image>();
                if (tabsBg != null)
                {
                    tabsBg.sprite = TacticalTheme.WhiteSprite;
                    tabsBg.color = TacticalTheme.BgDock;
                    if (tabsBox.Find("Border") == null)
                        TacticalTheme.AddBorder(tabsBox, TacticalTheme.BorderHairline);
                }

                // Restyle bottom-right "Готово / Done" CTA into unified burnt-orange dark-ink button (removes legacy green bar!)
                Button[] panelBtns = panel.GetComponentsInChildren<Button>(true);
                for (int bi = 0; bi < panelBtns.Length; bi++)
                {
                    Button b = panelBtns[bi];
                    if (b == null || b.transform.IsChildOf(tabsBox)) continue;
                    Text bt = b.GetComponentInChildren<Text>();
                    string btxt = bt != null ? (bt.text ?? "").Trim() : "";
                    if (btxt.IndexOf("Готово", StringComparison.OrdinalIgnoreCase) >= 0
                        || btxt.IndexOf("Done", StringComparison.OrdinalIgnoreCase) >= 0
                        || btxt.IndexOf("Применить", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        TacticalTheme.RestyleUIKitButton(b, TacticalButtonStyle.PrimaryOrange);
                    }
                }

                if (panel.Find("DW_SettingsTopAccent") == null)
                {
                    Image topAccent = TacticalTheme.CreateHairline(panel, "DW_SettingsTopAccent", TacticalTheme.AccentOrange);
                    topAccent.rectTransform.anchorMin = new Vector2(0f, 1f);
                    topAccent.rectTransform.anchorMax = new Vector2(1f, 1f);
                    topAccent.rectTransform.pivot = new Vector2(0.5f, 1f);
                    topAccent.rectTransform.sizeDelta = new Vector2(0f, 2f);
                }

                int tabIndex = pages.Count;
                bool ru = !Loc.English;

                // Clean up any previous injected tab/page when RebuildSettings runs
                Transform oldPage = panel.Find("Page OptimizationPlus");
                if (oldPage != null) UnityEngine.Object.DestroyImmediate(oldPage.gameObject);
                Transform oldBtn = tabsBox.Find("Button OptimizationPlus");
                if (oldBtn != null) UnityEngine.Object.DestroyImmediate(oldBtn.gameObject);

                RectTransform tabsRt = (RectTransform)tabsBox;
                if (tabsRt.sizeDelta.y < 650f) tabsRt.sizeDelta = new Vector2(tabsRt.sizeDelta.x, 650f);

                UIKit.ButtonParts btn = UIKit.MakeButton(tabsBox, ru ? "Оптимизация+" : "Optimization+", "gear", TacticalTheme.AccentOrange, () =>
                {
                    miShowTab?.Invoke(__instance, new object[] { tabIndex, true });
                }, 17);
                btn.Button.gameObject.name = "Button OptimizationPlus";
                RectTransform btnRt = (RectTransform)btn.Button.transform;
                btnRt.anchorMin = btnRt.anchorMax = btnRt.pivot = new Vector2(0.5f, 1f);
                btnRt.anchoredPosition = new Vector2(0f, -12f - tabIndex * 62f);
                btnRt.sizeDelta = new Vector2(244f, 54f);
                tabBtns.Add(btn);

                // Harmonize all sidebar tab buttons cleanly (preserve vanilla ShowSettingsTab tinting via Border only)
                for (int i = 0; i < tabBtns.Count; i++)
                {
                    Button tb = tabBtns[i].Button;
                    if (tb == null) continue;
                    if (tb.transform.Find("Border") == null)
                        TacticalTheme.AddBorder(tb.transform, TacticalTheme.BorderHairline);
                }

                // Create unified TacticalTheme Optimization+ page
                RectTransform page = UIKit.Node(panel, "Page OptimizationPlus");
                page.anchorMin = page.anchorMax = page.pivot = new Vector2(0f, 1f);
                page.anchoredPosition = new Vector2(316f, -100f);
                page.sizeDelta = new Vector2(1150f, 660f);
                pages.Add(page);

                Text title = TacticalTheme.CreateText(page,
                    ru ? "Производительность" : "Performance",
                    20, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
                PlaceDirect(title.rectTransform, new Vector2(0f, 1f), new Vector2(4f, 0f), new Vector2(960f, 28f));

                Text blurb = TacticalTheme.CreateText(page,
                    ru ? $"Разрешение 3D-сцены не влияет на чёткость интерфейса. Быстрое меню: {ModConfig.MenuKey.Value}"
                       : $"3D render scale does not affect the interface resolution. Quick menu: {ModConfig.MenuKey.Value}",
                    13, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false);
                PlaceDirect(blurb.rectTransform, new Vector2(0f, 1f), new Vector2(4f, -29f), new Vector2(1120f, 20f));

                // 1-Click Preset bar (matte tactical buttons)
                float px = 4f;
                string[] presetNames = ru
                    ? new[] { "Исходный профиль", "Баланс", "Сцена 480p", "Максимум FPS" }
                    : new[] { "Original", "Balanced", "480p scene", "Maximum FPS" };
                for (int p = 0; p < 4; p++)
                {
                    int idx = p;
                    // These buttons apply configurations; none is a live indicator of the current profile.
                    TacticalButtonStyle st = TacticalButtonStyle.Secondary;
                    Button pb = TacticalTheme.CreateButton(page, presetNames[p], st, () =>
                    {
                        savedOptScrollY = TacticalTheme.CaptureScrollY(page, "OptScrollFrame");
                        ModConfig.ApplyPreset(idx);
                        miRebuild?.Invoke(__instance, null);
                    }, 14, bold: false);
                    PlaceDirect((RectTransform)pb.transform, new Vector2(0f, 1f), new Vector2(px, -56f), new Vector2(272f, 36f));
                    px += 284f;
                }

                // Scrollable container
                RectTransform content = TacticalTheme.CreateScrollView(
                    page,
                    "OptScrollFrame",
                    new Vector2(0f, 1f),
                    new Vector2(0f, -102f),
                    new Vector2(1150f, 558f),
                    TacticalTheme.BgPanelOpaque);

                float y = -8f;
                const float rowH = 54f;
                const float rowStep = 58f;

                void AddGroup(string name)
                {
                    y -= 8f;
                    y = TacticalTheme.CreateSectionHeader(content, y, 1106f, name, 16f);
                }

                RectTransform MakeRow(string label, string desc)
                {
                    Image r = TacticalTheme.CreatePanel(content, "Row_" + label, TacticalTheme.BgCard, null, raycast: false);
                    PlaceDirect(r.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(1130f, rowH));
                    PlaceDirect(TacticalTheme.CreateText(r.transform, label, 15, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true).rectTransform, new Vector2(0f, 1f), new Vector2(16f, -5f), new Vector2(680f, 22f));
                    PlaceDirect(TacticalTheme.CreateText(r.transform, desc, 12, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false).rectTransform, new Vector2(0f, 0f), new Vector2(16f, 5f), new Vector2(678f, 18f));
                    y -= rowStep;
                    return r.rectTransform;
                }

                void AddSlider(string label, string desc, float min, float max, float val, Func<float, float> quantize, Func<float, string> fmt, Action<float> setter)
                {
                    float lastApplied = quantize != null ? quantize(val) : val;
                    RectTransform row = MakeRow(label, desc);
                    Text vt = TacticalTheme.CreateText(row, fmt(lastApplied), 14, TacticalTheme.AccentOrange, TextAnchor.MiddleRight, true);
                    PlaceDirect(vt.rectTransform, new Vector2(1f, 0.5f), new Vector2(-16f, 0f), new Vector2(116f, 26f));
                    Slider s = UIKit.MakeSlider(row, min, max, val, f =>
                    {
                        float q = quantize != null ? quantize(f) : f;
                        if (Mathf.Approximately(q, lastApplied)) return;
                        lastApplied = q;
                        setter(q);
                        vt.text = fmt(q);
                        ModConfig.NotifyOptimizationChanged();
                    }, TacticalTheme.AccentOrange);
                    PlaceDirect((RectTransform)s.transform, new Vector2(1f, 0.5f), new Vector2(-138f, 0f), new Vector2(276f, 26f));
                }

                void AddSwitch(string label, string desc, bool val, Action<bool> setter)
                {
                    RectTransform row = MakeRow(label, desc);
                    var sw = UIKit.MakeSwitch(row, val, b =>
                    {
                        setter(b);
                        ModConfig.NotifyOptimizationChanged();
                    }, TacticalTheme.AccentPositive);
                    PlaceDirect((RectTransform)sw.transform, new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(54f, 26f));
                }

                void AddSelect(string label, string desc, string[] opts, int idx, Action<int> setter)
                {
                    RectTransform row = MakeRow(label, desc);
                    var sel = UIKit.MakeSelector(row, opts, Mathf.Clamp(idx, 0, opts.Length - 1), i =>
                    {
                        setter(i);
                        ModConfig.NotifyOptimizationChanged();
                    });
                    PlaceDirect((RectTransform)sel.transform.parent, new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(320f, 34f));
                }

                // === RENDER SCALE (SHARP UI) ===
                AddGroup(ru ? "Разрешение и частота кадров" : "Resolution and frame rate");
                AddSelect(
                    ru ? "Разрешение 3D-сцены" : "3D scene resolution",
                    ru ? "Снижает разрешение ТОЛЬКО 3D-мира (например 480p). Меню, HUD и текст остаются в родном разрешении." : "Scales ONLY 3D rendering (e.g. 480p). All text and UI remain native resolution.",
                    TargetHeightLabels,
                    Mathf.Max(0, Array.IndexOf(TargetHeights, ModConfig.RenderTargetHeight.Value)),
                    i => ModConfig.RenderTargetHeight.Value = TargetHeights[i]);

                AddSlider(
                    ru ? "Масштаб 3D рендера (%)" : "3D Render Scale (%)",
                    ru ? "Работает при выборе 'By % Scale'. Снижает нагрузку на видеокарту без мыльного текста." : "Active when preset is 'By % Scale'. Boosts GPU FPS with razor-sharp UI.",
                    0.25f, 1.0f, ModConfig.RenderScale.Value,
                    f => Mathf.Round(f * 20f) / 20f,
                    f => $"{Mathf.RoundToInt(f * 100f)}% ({Mathf.RoundToInt(Screen.height * f)}p)",
                    f => { ModConfig.RenderTargetHeight.Value = 0; ModConfig.RenderScale.Value = f; });

                AddSelect(
                    ru ? "Фильтрация апскейла 3D" : "3D Upscale Filter",
                    ru ? "Bilinear — сглаженный, Point — чёткие пиксели без мыла." : "Bilinear = smooth, Point = crisp retro pixels.",
                    new[] { "Bilinear", "Point (Sharp)" },
                    ModConfig.UpscaleFilter.Value,
                    i => ModConfig.UpscaleFilter.Value = i);

                // === SCOPES & POST ===
                AddGroup(ru ? "Оптика и обработка изображения" : "Optics and image processing");
                AddSelect(
                    ru ? "Разрешение оптики (PiP прицелы)" : "PiP Scope Resolution",
                    ru ? "Оптические прицелы рендерят сцену второй раз. 384-512px даёт большой прирост FPS в прицеле." : "Scopes render a 2nd camera. 384-512px gives huge FPS boost when scoped.",
                    Array.ConvertAll(ScopeResList, x => x + "×" + x),
                    Mathf.Max(0, Array.IndexOf(ScopeResList, ModConfig.ScopeResolution.Value)),
                    i => ModConfig.ScopeResolution.Value = ScopeResList[i]);

                AddSwitch(
                    ru ? "Сглаживание MSAA в оптике" : "Scope Camera MSAA",
                    ru ? "Отключение ускоряет прицеливание через оптику." : "Disable for faster PiP scope rendering.",
                    ModConfig.ScopeMsaa.Value,
                    b => ModConfig.ScopeMsaa.Value = b);

                AddSelect(
                    ru ? "Постобработка UltraLook (SSAO + Bloom)" : "UltraLook Post-Processing",
                    ru ? "SSAO Lite: четверть разрешения + Micro-Bloom; автоматически снимает Depth-проход при перегрузке. Smart — без SSAO." : "SSAO Lite: quarter-resolution AO + Micro-Bloom; removes depth prepass under load. Smart has no SSAO.",
                    ru ? new[] { "Ваниль (SSAO+Bloom)", "Fast (Только цвет)", "Выкл", "Smart (Micro-Bloom + Резкость)", "SSAO Lite + Micro-Bloom" }
                       : new[] { "Vanilla (SSAO+Bloom)", "Fast (Color Only)", "Off", "Smart (Micro-Bloom + Crisp)", "SSAO Lite + Micro-Bloom" },
                    Mathf.Clamp(ModConfig.UltraLookMode.Value, 0, 4),
                    i => ModConfig.UltraLookMode.Value = i);

                AddSwitch(ru ? "One-Shot отражения неба" : "One-Shot Sky Reflections",
                    ru ? "Один захват 128px на карту/погоду/время; отключает периодические пробы ванили." : "One 128px capture per map/weather/time change; suppresses periodic vanilla probes.",
                    ModConfig.EnableOneShotSkyReflections.Value, b => ModConfig.EnableOneShotSkyReflections.Value = b);
                AddSwitch(ru ? "Объёмные фонари, пыль и ореол" : "Atmospheric Volumetrics",
                    ru ? "12-гранные конусы, до 56 пылинок и редкие угольки вблизи камеры." : "12-sided cones, up to 56 dust motes and bounded nearby embers.",
                    ModConfig.EnableAtmosphericVolumetrics.Value, b => ModConfig.EnableAtmosphericVolumetrics.Value = b);
                AddSwitch(ru ? "Полировка оружия, визора и ПНВ" : "First-Person Polish",
                    ru ? "Микронормаль и накал оружия игрока, периферийные капли, маска Gen-3." : "Player-only weapon finish/heat, peripheral visor droplets, Gen-3 mask.",
                    ModConfig.EnableFirstPersonPolish.Value, b => ModConfig.EnableFirstPersonPolish.Value = b);

                AddSelect(
                    ru ? "Цветовой профиль картинки" : "Color Grading Profile",
                    ru ? "Характер цветокоррекции для режимов Smart/Fast: натуральный реализм, кино или холодный Bodycam." : "Color palette for Smart/Fast post-processing.",
                    ru ? new[] { "Тактический реализм", "Кинематографичный", "Холодный Bodycam", "Ваниль" }
                       : new[] { "Tactical Realism", "Cinematic Contrast", "Cold Bodycam", "Vanilla" },
                    ModConfig.ColorGradingProfile != null ? Mathf.Clamp(ModConfig.ColorGradingProfile.Value, 0, 3) : 0,
                    i => { if (ModConfig.ColorGradingProfile != null) ModConfig.ColorGradingProfile.Value = i; });

                AddSelect(
                    ru ? "Качество боевых VFX (Zero-Loss)" : "Combat VFX Quality (Zero-Loss)",
                    ru ? "Авто держит 100% красоты вблизи игрока и умно сжимает дальний overdraw в 50v50/100v100." : "Auto keeps 100% fidelity near player and scales distant overdraw in big battles.",
                    ru ? new[] { "Авто (Без потери FPS)", "Ультра Реализм", "Лёгкий", "Ваниль (Выкл)" }
                       : new[] { "Auto (Zero FPS Loss)", "Ultra Realism", "Light Fast", "Vanilla Off" },
                    ModConfig.VfxQualityMode != null ? Mathf.Clamp(ModConfig.VfxQualityMode.Value, 0, 3) : 0,
                    i => { if (ModConfig.VfxQualityMode != null) ModConfig.VfxQualityMode.Value = i; });

                AddSwitch(
                    ru ? "PBR-рельеф, намокание и Contact AO карт" : "PBR Relief, Rain Wetness & Contact AO",
                    ru ? "128×128 карты нормалей, блеск в дождь и контактные тени стыков стен на аренах мода." : "128x128 normal maps, rain wetness and GPU-instanced wall contact shadows on custom arenas.",
                    ModConfig.EnablePbrArenaMaterials == null || ModConfig.EnablePbrArenaMaterials.Value,
                    b => { if (ModConfig.EnablePbrArenaMaterials != null) ModConfig.EnablePbrArenaMaterials.Value = b; });

                AddSwitch(
                    ru ? "Долговечные следы боя (GPU Instancing)" : "Persistent Battle Scars (GPU Instanced)",
                    ru ? "Воронки копоти от взрывов, пепел и до 1024 пулевых пробоин за 1–2 draw call." : "GPU-instanced blast craters, ash beds and up to 1024 bullet holes in 1-2 draw calls.",
                    ModConfig.EnablePersistentBattleScars == null || ModConfig.EnablePersistentBattleScars.Value,
                    b => { if (ModConfig.EnablePersistentBattleScars != null) ModConfig.EnablePersistentBattleScars.Value = b; });

                // === SHADOWS & LIGHTING ===
                AddGroup(ru ? "Освещение и тени" : "Lighting and shadows");
                AddSelect(
                    ru ? "Режим теней" : "Shadow Mode",
                    ru ? "Hard тени почти вдвое быстрее Soft и выглядят чётко; Off даёт максимум FPS." : "Hard shadows are much faster than Soft; Off gives maximum GPU FPS.",
                    new[] { "Off", "Hard Only", "Soft", "Vanilla" },
                    ModConfig.ShadowMode.Value,
                    i => ModConfig.ShadowMode.Value = i);

                AddSlider(
                    ru ? "Дальность теней" : "Shadow Distance",
                    ru ? "0 = без теней, 40-70м — оптимум по красоте и FPS." : "0 = off, 40-70m is the sweet spot.",
                    0f, 180f, ModConfig.ShadowDistance.Value < 0f ? 90f : ModConfig.ShadowDistance.Value,
                    f => Mathf.Round(f / 5f) * 5f,
                    f => Mathf.RoundToInt(f) + " m",
                    f => ModConfig.ShadowDistance.Value = f);

                AddSelect(
                    ru ? "Каскады теней" : "Shadow Cascades",
                    ru ? "0 или 2 каскада существенно снижают нагрузку на CPU и GPU." : "0 or 2 cascades reduce shadow pass overhead.",
                    new[] { "Vanilla", "0 (Fastest)", "2", "4" },
                    Mathf.Max(0, Array.IndexOf(CascadeList, ModConfig.ShadowCascades.Value)),
                    i => ModConfig.ShadowCascades.Value = CascadeList[i]);

                AddSwitch(
                    ru ? "Откл. динамический свет (вспышки/лампы)" : "Disable Dynamic Point Lights",
                    ru ? "Убирает лишние проходы освещения от вспышек выстрелов и костров." : "Removes per-shot flash lights and flickering fire point lights.",
                    ModConfig.DisableDynamicLights.Value,
                    b => ModConfig.DisableDynamicLights.Value = b);

                AddSwitch(
                    ru ? "Откл. реалтайм Reflection Probe" : "Disable Realtime Reflection Probe",
                    ru ? "Убирает фризы от периодического пересчёта 6-гранной карты отражений неба." : "Eliminates skybox cubemap re-render spikes.",
                    ModConfig.DisableReflectionProbe.Value,
                    b => ModConfig.DisableReflectionProbe.Value = b);

                AddSelect(
                    ru ? "Оптимизация карт (дальний дым и декор)" : "Map Optimization (Distant Smoke & Decor)",
                    ru ? "Убирает далёкие столбы дыма, пепел, птиц, пыль, тени мелочи и лишний дальний декор без ущерба геймплею." : "Removes distant smoke columns, ash, birds, dust, tiny shadows, and distant clutter cleanly.",
                    ru ? new[] { "Выкл (Ваниль)", "Баланс (Без дыма/птиц)", "Макс FPS (Без декора)" }
                       : new[] { "Off (Vanilla)", "Balanced (No Smoke/Birds)", "Max FPS (No Clutter)" },
                    ModConfig.MapOptimizationLevel.Value,
                    i => ModConfig.MapOptimizationLevel.Value = i);

                AddSelect(
                    ru ? "Время суток / Освещение карты" : "Battlefield Lighting (Day / Dusk / Night)",
                    ru ? "Сумерки и Ночь затемняют небо и свет под ПНВ 1ПН93, тепловизор FLIR, ИК-лазер и тактические фонари." : "Dusk and Night darken sky & ambient lighting for NVG, FLIR thermal, IR laser & flashlights.",
                    ru ? new[] { "День (Ваниль)", "Сумерки", "Ночь" }
                       : new[] { "Day (Vanilla)", "Dusk / Twilight", "Night" },
                    ModConfig.LightingMode != null ? ModConfig.LightingMode.Value : 0,
                    i => { if (ModConfig.LightingMode != null) ModConfig.LightingMode.Value = i; });

                // === RENDERING & GEOMETRY ===
                AddGroup(ru ? "Детализация сцены" : "Scene detail");
                AddSelect(
                    ru ? "Сглаживание камеры (MSAA)" : "Camera MSAA",
                    ru ? "Off рекомендуется для максимального FPS." : "Off is recommended for best FPS.",
                    new[] { "Off", "2x", "4x" },
                    Mathf.Max(0, Array.IndexOf(MsaaList, ModConfig.MsaaLevel.Value)),
                    i => ModConfig.MsaaLevel.Value = MsaaList[i]);

                AddSlider(
                    ru ? "Смещение LOD моделей (LOD Bias)" : "Mesh LOD Bias",
                    ru ? "Меньше значение — раньше упрощаются дальние 3D-модели." : "Lower values switch distant meshes to lighter LOD sooner.",
                    0.35f, 1.5f, ModConfig.LodBias.Value,
                    f => Mathf.Round(f * 20f) / 20f,
                    f => f.ToString("0.00") + "×",
                    f => ModConfig.LodBias.Value = f);

                AddSlider(
                    ru ? "Дальность прорисовки (Far Clip)" : "Camera Far Clip Plane",
                    ru ? "Ограничивает отрисовку далёкого фона (влево = Авто/Ваниль)." : "Limits distant draw calls (left = Auto/Vanilla).",
                    100f, 1500f, ModConfig.FarClipPlane.Value < 150f ? 100f : ModConfig.FarClipPlane.Value,
                    f => f < 150f ? 0f : Mathf.Round(f / 25f) * 25f,
                    f => f < 150f ? (ru ? "Авто/Ваниль" : "Auto/Vanilla") : (Mathf.RoundToInt(f) + " m"),
                    f => ModConfig.FarClipPlane.Value = f);

                AddSlider(
                    ru ? "Дальность мелких деталей (LOD)" : "Micro-Detail Distance Scale",
                    ru ? "Масштабирует дистанцию прорисовки лиц, глаз, ремней и мелких деталей бойцов." : "Scales face/eyes/kit/effect culling distances.",
                    0.25f, 1.25f, ModConfig.DetailDistanceScale.Value,
                    f => Mathf.Round(f * 20f) / 20f,
                    f => Mathf.RoundToInt(f * 100f) + "%",
                    f => ModConfig.DetailDistanceScale.Value = f);

                AddSwitch(
                    ru ? "Скрыть мелкую траву и сорняки" : "Hide Small Grass & Weeds",
                    ru ? "Убирает сотни мелких объектов травы с земли (хороший буст FPS)." : "Hides decorative grass and weed meshes.",
                    ModConfig.HideGrassAndWeeds.Value,
                    b => ModConfig.HideGrassAndWeeds.Value = b);

                // === CPU: RAGDOLLS, PHYSICS & AI ===
                AddGroup(ru ? "Физика и симуляция" : "Physics and simulation");
                AddSelect(
                    ru ? "Оптимизация физики рэгдоллов (CPU!)" : "Dynamic Ragdoll Physics Solver (CPU!)",
                    ru ? "В оригинале у всех 48 итераций! Динамически снижает итерации у дальних/мёртвых бойцов." : "Vanilla runs 48 iterations on every limb! Dynamically scales solver by distance.",
                    new[] { "Vanilla (48->8)", "Balanced (24->5)", "Performance (16->4)", "Ultra FPS (12->4)" },
                    ModConfig.RagdollSolverPreset.Value,
                    i => ModConfig.RagdollSolverPreset.Value = i);

                AddSelect(
                    ru ? "Оптимизация дальнего ИИ (CPU)" : "Distant AI Think Throttle (CPU)",
                    ru ? "Снижает частоту тиков ИИ у далёких ботов (>65м), не трогая ближний бой." : "Throttles AI ticks for far-away soldiers without affecting nearby combat.",
                    new[] { "Vanilla", "Balanced (>65m)", "Aggressive (>42m)" },
                    ModConfig.DistantAiThrottle.Value,
                    i => ModConfig.DistantAiThrottle.Value = i);

                AddSelect(
                    ru ? "Частота физики (Hz)" : "Physics Tick Rate (Hz)",
                    ru ? "50 Hz — стандарт. 40 или 33 Hz ощутимо разгружают слабый процессор." : "50 Hz = vanilla. 40/33 Hz saves CPU on large battles.",
                    Array.ConvertAll(PhysicsHzList, x => x + " Hz"),
                    Mathf.Max(0, Array.IndexOf(PhysicsHzList, ModConfig.PhysicsTickHz.Value)),
                    i => ModConfig.PhysicsTickHz.Value = PhysicsHzList[i]);

                AddSwitch(
                    ru ? "Быстрая заморозка трупов" : "Fast Corpse Freeze & Cleanup",
                    ru ? "Быстрее переводит тела в статику, освобождая PhysX." : "Freezes and converts dead ragdolls to static faster.",
                    ModConfig.FastCorpseCleanup.Value,
                    b => ModConfig.FastCorpseCleanup.Value = b);

                AddSlider(
                    ru ? "Неосязаемость трупов через" : "Corpse Intangible After",
                    ru ? "Сколько секунд умерший остаётся осязаемым перед отключением коллизий (по умолчанию 60 с)." : "Seconds dead bodies stay solid before colliders disable (default 60s).",
                    10f, 300f, Mathf.Clamp(ModConfig.CorpseTangibleDurationSec.Value, 10f, 300f),
                    f => Mathf.Round(f / 10f) * 10f,
                    f => Mathf.RoundToInt(f) + (ru ? " с" : " s"),
                    f => ModConfig.CorpseTangibleDurationSec.Value = f);

                // === BLOOD & VFX ===
                AddGroup(ru ? "Эффекты" : "Effects");
                AddSelect(
                    ru ? "Атлас луж крови (VRAM, след. карта)" : "Blood Field GPU Atlas (Next Map)",
                    ru ? "Оригинал выделяет 4096×4096 (128 МБ RGBA16F). 1024-2048 экономит GPU." : "Vanilla allocates 4096x4096 RGBA16F. 1024-2048 saves massive VRAM/GPU.",
                    new[] { "Off", "1024×1024", "2048×2048", "4096×4096 (Vanilla)" },
                    Mathf.Max(0, Array.IndexOf(BloodAtlasList, ModConfig.BloodFieldAtlas.Value)),
                    i => ModConfig.BloodFieldAtlas.Value = BloodAtlasList[i]);

                AddSelect(
                    ru ? "Частота GPU-симуляции растекания крови" : "Blood Fluid Sim Rate",
                    ru ? "Реже обновляет шейдер растекания луж крови." : "Throttles GPU blood spread shader passes.",
                    new[] { "Off", "Quarter (1/4)", "Half (1/2)", "Full (Vanilla)" },
                    Mathf.Max(0, Array.IndexOf(BloodDivList, ModConfig.BloodSimDivisor.Value)),
                    i => ModConfig.BloodSimDivisor.Value = BloodDivList[i]);

                AddSlider(
                    ru ? "Капли и брызги крови" : "Blood Droplet Density",
                    ru ? "Снижает число физических капель крови." : "Scales physical blood droplet emission.",
                    0f, 1f, ModConfig.BloodDropletScale.Value,
                    f => Mathf.Round(f * 20f) / 20f,
                    f => Mathf.RoundToInt(f * 100f) + "%",
                    f => ModConfig.BloodDropletScale.Value = f);

                AddSelect(
                    ru ? "Деформация плоти (FleshDamage)" : "Flesh Damage Simulation",
                    ru ? "Throttled снижает нагрузку на перестроение мешей ран." : "Throttles flesh mesh & rivulet updates.",
                    new[] { "Off", "Throttled", "Full" },
                    ModConfig.FleshDamageMode.Value,
                    i => ModConfig.FleshDamageMode.Value = i);

                AddSlider(
                    ru ? "Гильзы (CasingSystem)" : "Shell Casing Rate",
                    ru ? "Количество физических вылетающих гильз." : "Percentage of ejected physical casings.",
                    0f, 1f, ModConfig.ShellCasingRate.Value,
                    f => Mathf.Round(f * 20f) / 20f,
                    f => Mathf.RoundToInt(f * 100f) + "%",
                    f => ModConfig.ShellCasingRate.Value = f);

                AddSwitch(
                    ru ? "Откл. декор (птицы, пыль, далёкий дым)" : "Disable Ambient Decor VFX",
                    ru ? "Отключает птиц, комнатную пыль, дым на горизонте и фоновую войну." : "Disables birds, room dust, distant smoke columns & war VFX.",
                    ModConfig.DisableDecorVfx.Value,
                    b => ModConfig.DisableDecorVfx.Value = b);

                AddSwitch(
                    ru ? "Монитор FPS и разрешения (HUD)" : "Compact FPS & Resolution HUD",
                    ru ? "Показывает FPS, мс кадра и текущее 3D / UI разрешение в углу экрана." : "Shows live FPS, ms, and 3D vs native UI resolution.",
                    ModConfig.ShowPerfHud.Value,
                    b => ModConfig.ShowPerfHud.Value = b);

                AddGroup(ru ? "Управление" : "Controls");
                KeyCode[] pickKeyOpts = { KeyCode.T, KeyCode.F, KeyCode.G, KeyCode.None };
                int curPickIdx = Math.Max(0, Array.IndexOf(pickKeyOpts, ModConfig.PickupWeaponKey.Value));
                AddSelect(
                    ru ? "Клавиша подбора оружия (без конфликта с E/Q)" : "Weapon Pickup Key (Lean-safe)",
                    ru ? "Наклон влево/вправо (Q/E) никогда не подбирает оружие с пола." : "Lean keys (Q/E) never trigger weapon or crate pickup.",
                    ru ? new[] { "T (Рекомендуется)", "F", "G", "Авто (Use, кроме Q/E)" }
                       : new[] { "T (Recommended)", "F", "G", "Auto (Use, excl. Q/E)" },
                    curPickIdx,
                    i => ModConfig.PickupWeaponKey.Value = pickKeyOpts[i]);

                content.sizeDelta = new Vector2(0f, Mathf.Abs(y) + 16f);
                if (savedOptScrollY > 0.5f)
                {
                    TacticalTheme.RestoreScrollY(content, savedOptScrollY);
                }
                TacticalTheme.ApplyTypography(page);
                page.gameObject.SetActive(false);
                int selectedTab = pages.FindIndex(p => p != null && p.gameObject.activeSelf);
                ApplySidebarPalette(tabBtns, selectedTab);
                TacticalTheme.ApplyTypography(panel);
                Plugin.Log?.LogInfo($"[SettingsTab] Injected unified TacticalTheme Optimization+ tab (#{tabIndex + 1}) into GameMenu");
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("SettingsTabInjector.BuildSettings", ex);
            }
        }

        private static void ApplySidebarPalette(List<UIKit.ButtonParts> tabs, int selected)
        {
            if (tabs == null) return;
            for (int i = 0; i < tabs.Count; i++)
            {
                Button b = tabs[i].Button;
                if (b == null) continue;
                TacticalTheme.RestyleUIKitButton(b, i == selected ? TacticalButtonStyle.TabActive : TacticalButtonStyle.Secondary);
            }
        }

        // The vanilla tab switch recolors its buttons; reapply only the presentation after it has switched pages.
        [HarmonyPatch(typeof(GameMenu), "ShowSettingsTab", new[] { typeof(int), typeof(bool) })]
        private static class Patch_FieldOpsSettingsTab
        {
            private static void Postfix(GameMenu __instance, int __0)
            {
                try
                {
                    var tabs = fiTabBtns?.GetValue(__instance) as List<UIKit.ButtonParts>;
                    ApplySidebarPalette(tabs, __0);
                }
                catch (Exception ex) { ModDiagnostics.LogCaught("SettingsTabInjector.FieldOpsTab", ex); }
            }
        }

        private static void PlaceDirect(RectTransform r, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            r.anchorMin = anchor;
            r.anchorMax = anchor;
            r.pivot = anchor;
            r.anchoredPosition = pos;
            r.sizeDelta = size;
        }
    }
}
