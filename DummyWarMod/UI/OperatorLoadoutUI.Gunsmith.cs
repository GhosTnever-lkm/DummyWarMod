using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.UI;

namespace DummyWarMod.UI
{
    public sealed partial class OperatorLoadoutUI
    {
        // =========================================================================
        // FULL-SCREEN TARKOV / ARENA BREAKOUT GUNSMITH OVERLAY (TAB 2)
        // =========================================================================
        private void BuildGunsmithOverlay(
            RectTransform parent,
            OperatorProfile p,
            OperatorPresetStoreData store,
            OperatorLoadoutSystem sys,
            WeaponDef wDef,
            bool inBattle)
        {
            // 1. TOP-LEFT HEADER (Exact Reference: "Оружейная ▸ <Weapon>", Build Name, Simple Mode + Studio Tools)
            string wpnName = wDef != null ? wDef.Name : p.PrimaryWeaponId;

            Text crumb = TacticalTheme.CreateText(viewportRt, "Оружейная", 26, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false);
            TacticalTheme.Place(crumb.rectTransform, new Vector2(0f, 1f), new Vector2(36f, -24f), new Vector2(150f, 34f));

            Text arrow = TacticalTheme.CreateText(viewportRt, "▸", 18, TacticalTheme.TextMuted, TextAnchor.MiddleCenter, false);
            TacticalTheme.Place(arrow.rectTransform, new Vector2(0f, 1f), new Vector2(178f, -26f), new Vector2(22f, 30f));

            Text title = TacticalTheme.CreateText(viewportRt, wpnName, 26, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
            TacticalTheme.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(204f, -24f), new Vector2(540f, 34f));

            // Subtitle row: active slot/build name + weapon quick-switch button
            string buildSub = $"☑  {p.PresetName}  ({p.Callsign})";
            Text buildLbl = TacticalTheme.CreateText(viewportRt, buildSub, 14, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false);
            TacticalTheme.Place(buildLbl.rectTransform, new Vector2(0f, 1f), new Vector2(38f, -64f), new Vector2(310f, 22f));

            Button changeWpnBtn = TacticalTheme.CreateButton(viewportRt, "СМЕНИТЬ ОРУЖИЕ ▸", TacticalButtonStyle.Ghost, () =>
            {
                activeTab = 1;
                openPopoverSlot = null;
                showBuildsDropdown = false;
                studio.SetMode(StudioPreviewMode.Weapon, resetCamera: true);
                RebuildContent();
            }, 11);
            TacticalTheme.Place((RectTransform)changeWpnBtn.transform, new Vector2(0f, 1f), new Vector2(354f, -62f), new Vector2(156f, 24f));

            // Row 3: Simple Mode switch (exact reference!) + Exploded View + ADS Preview + Clean Studio / Workshop toggle
            Text simpleLbl = TacticalTheme.CreateText(viewportRt, "Простой режим", 13, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false);
            TacticalTheme.Place(simpleLbl.rectTransform, new Vector2(0f, 1f), new Vector2(38f, -96f), new Vector2(114f, 22f));

            Text onOffLbl = TacticalTheme.CreateText(viewportRt, simpleMode ? "Вкл" : "Все узлы", 12, simpleMode ? TacticalTheme.AccentPositive : TacticalTheme.TextMuted, TextAnchor.MiddleLeft, false);
            TacticalTheme.Place(onOffLbl.rectTransform, new Vector2(0f, 1f), new Vector2(154f, -96f), new Vector2(62f, 22f));

            Button sw = TacticalTheme.CreateCompactSwitch(viewportRt, simpleMode, next =>
            {
                simpleMode = next;
                RebuildContent();
            });
            TacticalTheme.Place((RectTransform)sw.transform, new Vector2(0f, 1f), new Vector2(220f, -97f), new Vector2(44f, 20f));

            // Compact technical studio buttons inline
            Button expBtn = TacticalTheme.CreateButton(
                viewportRt,
                studio.ExplodedView ? "● ВЗРЫВ-СХЕМА" : "ВЗРЫВ-СХЕМА",
                studio.ExplodedView ? TacticalButtonStyle.Selected : TacticalButtonStyle.Ghost,
                () => { studio.SetExplodedView(!studio.ExplodedView); RebuildContent(); },
                11);
            TacticalTheme.Place((RectTransform)expBtn.transform, new Vector2(0f, 1f), new Vector2(282f, -94f), new Vector2(118f, 26f));

            Button adsBtn = TacticalTheme.CreateButton(
                viewportRt,
                studio.AdsPreview ? "● ВИД В ПРИЦЕЛ" : "ВИД В ПРИЦЕЛ",
                studio.AdsPreview ? TacticalButtonStyle.Selected : TacticalButtonStyle.Ghost,
                () => { studio.SetAdsPreview(!studio.AdsPreview); RebuildContent(); },
                11);
            TacticalTheme.Place((RectTransform)adsBtn.transform, new Vector2(0f, 1f), new Vector2(408f, -94f), new Vector2(118f, 26f));

            Button bgBtn = TacticalTheme.CreateButton(
                viewportRt,
                studio.CleanStudioBackdrop ? "ФОН: СТУДИЯ" : "ФОН: МАСТЕРСКАЯ",
                TacticalButtonStyle.Ghost,
                () => { studio.SetCleanStudioBackdrop(!studio.CleanStudioBackdrop); RebuildContent(); },
                11);
            TacticalTheme.Place((RectTransform)bgBtn.transform, new Vector2(0f, 1f), new Vector2(534f, -94f), new Vector2(138f, 26f));

            Button centerBtn = TacticalTheme.CreateButton(
                viewportRt,
                "ЦЕНТР",
                TacticalButtonStyle.Ghost,
                () => { studio.ResetView(); RebuildContent(); },
                11);
            TacticalTheme.Place((RectTransform)centerBtn.transform, new Vector2(0f, 1f), new Vector2(680f, -94f), new Vector2(72f, 26f));

            Button toOpBtn = TacticalTheme.CreateButton(
                viewportRt,
                "← К БОЙЦУ",
                TacticalButtonStyle.Selected,
                () =>
                {
                    activeTab = 0;
                    openPopoverSlot = null;
                    showBuildsDropdown = false;
                    studio.SetHoverAttachmentPreview(GunsmithSlot.None, -1);
                    studio.SetMode(StudioPreviewMode.Operator, resetCamera: true);
                    RebuildContent();
                },
                11, bold: true);
            TacticalTheme.Place((RectTransform)toOpBtn.transform, new Vector2(0f, 1f), new Vector2(760f, -94f), new Vector2(96f, 26f));

            Button photoBenchBtn = TacticalTheme.CreateButton(
                viewportRt,
                "ФОТО [SPACE]",
                TacticalButtonStyle.Ghost,
                () => { hideUiOverlay = true; RebuildContent(); },
                10);
            TacticalTheme.Place((RectTransform)photoBenchBtn.transform, new Vector2(0f, 1f), new Vector2(864f, -94f), new Vector2(104f, 26f));

            // 2. TOP-RIGHT: BUILDS DROPDOWN + SHAREABLE BUILD CODE (Exact Reference Layout!)
            BuildTopRightBuildsCluster(viewportRt, p, store, sys);

            // 3. FLOATING 3D ATTACHMENT CALLOUT TILES & 1PX LEADER LINES (When not in ADS preview)
            if (!studio.AdsPreview)
            {
                BuildGunsmithCalloutNodes(viewportRt, p, wDef);
            }
            else
            {
                Image adsBar = TacticalTheme.CreatePanel(viewportRt, "AdsPreviewBadge", TacticalTheme.BgPanel, TacticalTheme.AccentOrange, raycast: false);
                TacticalTheme.Place(adsBar.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -26f), new Vector2(420f, 34f));
                Text adsTxt = TacticalTheme.CreateText(adsBar.transform, $"ВИД В ПРИЦЕЛ: {AttachmentCatalog.GetOptic((OpticType)p.Optic).NameRu}", 13, TacticalTheme.TextPrimary, TextAnchor.MiddleCenter, true);
                TacticalTheme.Fill(adsTxt.rectTransform);
            }

            // 4. BOTTOM-LEFT: PROFESSIONAL 8-METRIC TELEMETRY & SPEC TABLE (Exact Reference Style!)
            BuildLeftTelemetryPanel(viewportRt, p, wDef);

            // 5. RIGHT-HAND CONTEXTUAL COMPATIBLE PARTS DRAWER (Opens when any attachment node is clicked)
            if (!studio.AdsPreview && openPopoverSlot.HasValue)
            {
                BuildCompatiblePartsDrawer(viewportRt, openPopoverSlot.Value, p, sys, wDef);
            }
            else if (showBuildsDropdown)
            {
                BuildBuildsDropdownPanel(viewportRt, p, store, sys);
            }

            if (!studio.AdsPreview && !openPopoverSlot.HasValue && !showBuildsDropdown) BuildAutoBuildColumn(viewportRt, p, sys, wDef);

            // 6. BOTTOM-RIGHT ACTION CLUSTER (Reference Price + Shooting Range + Reset + Save + Burnt-Orange Complete Assembly!)
            BuildBottomRightActionCluster(viewportRt, p, sys, inBattle);

            // 7. FLOATING HOVER TOOLTIP OVERLAY (hidden until hovering a slot pin)
            BuildHoverTooltipWidget(viewportRt);
        }

        private static readonly System.Random autoBuildRng = new System.Random();

        // One click assembles a compatible gun for a role from the same numbers the bars show.
        private void BuildAutoBuildColumn(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys, WeaponDef wDef)
        {
            if (wDef == null) return;
            Text head = TacticalTheme.CreateText(parent, "АВТОСБОРКА", 11, TacticalTheme.TextMuted, TextAnchor.MiddleLeft, true);
            TacticalTheme.Place(head.rectTransform, new Vector2(0f, 1f), new Vector2(38f, -140f), new Vector2(150f, 18f));
            string[] labels = { "ШТУРМ", "ТОЧНОСТЬ", "ТИШИНА", "ЛЁГКАЯ", "СЛУЧАЙНО" };
            for (int i = 0; i < labels.Length; i++)
            {
                int pick = i;
                Button button = TacticalTheme.CreateButton(parent, labels[i], TacticalButtonStyle.Ghost, () =>
                {
                    Func<int, int> count = s => IsSlotSupportedOnWeapon(wDef, (GunsmithSlot)s) ? GetSlotOptionCount((GunsmithSlot)s) : 1;
                    Func<int, int, bool> fits = (s, o) => IsOptionCompatible(wDef, (GunsmithSlot)s, o);
                    Action<OperatorProfile, int, int> set = (profile, s, o) => SetSlotOptionIndex(profile, (GunsmithSlot)s, o);
                    p.HasUnderbarrelGp25 = false;
                    if (pick < 4) GunsmithAutoBuild.Build(p, (GunsmithGoal)pick, count, fits, set, profile => EvaluateProfileStats(profile, wDef));
                    else GunsmithAutoBuild.Randomize(p, autoBuildRng, count, fits, set);
                    sys.Save();
                    studio.SyncProfile(p, forceRebuild: true);
                    SetToast($"Автосборка «{labels[pick]}» готова");
                    RebuildContent();
                }, 11);
                TacticalTheme.Place((RectTransform)button.transform, new Vector2(0f, 1f), new Vector2(38f, -162f - i * 31f), new Vector2(128f, 26f));
            }
        }

        private void BuildTopRightBuildsCluster(RectTransform parent, OperatorProfile p, OperatorPresetStoreData store, OperatorLoadoutSystem sys)
        {
            const float rightPad = -36f;
            const float blockW = 316f;

            // "Сборки ▾" button
            Button buildsBtn = TacticalTheme.CreateButton(
                parent,
                showBuildsDropdown ? "Сборки  ▴" : $"Сборки ({OperatorLoadoutModel.PresetSlotCount})  ▾",
                showBuildsDropdown ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary,
                () =>
                {
                    showBuildsDropdown = !showBuildsDropdown;
                    if (showBuildsDropdown) openPopoverSlot = null;
                    RebuildContent();
                },
                13,
                bold: true);
            TacticalTheme.Place((RectTransform)buildsBtn.transform, new Vector2(1f, 1f), new Vector2(rightPad, -26f), new Vector2(blockW, 34f));

            // Shareable Build Code bar right underneath (exact reference: input box + compact apply/copy buttons)
            string currentCode = OperatorLoadoutModel.EncodeBuildCode(p);
            buildCodeInput = TacticalTheme.CreateInputField(parent, currentCode, "Введите код сборки...", 202f, 30f, 12);
            TacticalTheme.Place((RectTransform)buildCodeInput.transform, new Vector2(1f, 1f), new Vector2(rightPad - 114f, -66f), new Vector2(202f, 30f));

            Button copyBtn = TacticalTheme.CreateButton(parent, "КОП.", TacticalButtonStyle.Secondary, () =>
            {
                string code = OperatorLoadoutModel.EncodeBuildCode(p);
                GUIUtility.systemCopyBuffer = code;
                if (buildCodeInput != null) buildCodeInput.text = code;
                SetToast($"Код сборки скопирован: {code}");
                RebuildContent();
            }, 11);
            TacticalTheme.Place((RectTransform)copyBtn.transform, new Vector2(1f, 1f), new Vector2(rightPad - 58f, -66f), new Vector2(52f, 30f));

            Button applyCodeBtn = TacticalTheme.CreateButton(parent, "OK", TacticalButtonStyle.Secondary, () =>
            {
                string raw = buildCodeInput != null ? buildCodeInput.text : "";
                if (OperatorLoadoutModel.TryApplyBuildCode(raw, p, id => OperatorLoadoutSystem.FindWeaponDef(id) != null))
                {
                    sys.Save();
                    studio.SyncProfile(p, forceRebuild: true);
                    SetToast($"Сборка применена по коду: {OperatorLoadoutModel.EncodeBuildCode(p)}");
                }
                else
                {
                    SetToast("Неверный формат кода (пример: AK12-311101-0210)");
                }
                RebuildContent();
            }, 11, bold: true);
            TacticalTheme.Place((RectTransform)applyCodeBtn.transform, new Vector2(1f, 1f), new Vector2(rightPad, -66f), new Vector2(52f, 30f));
        }

        private void BuildBuildsDropdownPanel(RectTransform parent, OperatorProfile p, OperatorPresetStoreData store, OperatorLoadoutSystem sys)
        {
            const float w = 316f;
            const float h = 446f;
            Image panel = TacticalTheme.CreatePanel(parent, "BuildsDropdown", TacticalTheme.BgPanel, TacticalTheme.BorderFocus, raycast: true);
            TacticalTheme.Place(panel.rectTransform, new Vector2(1f, 1f), new Vector2(-36f, -104f), new Vector2(w, h));
            panel.gameObject.AddComponent<TacticalCanvasFade>();

            Image topAccent = TacticalTheme.CreateHairline(panel.transform, "TopAccent", TacticalTheme.AccentOrange);
            TacticalTheme.Place(topAccent.rectTransform, new Vector2(0f, 1f), Vector2.zero, new Vector2(w, 2f));

            RectTransform content = TacticalTheme.CreateScrollView(panel.transform, "BuildsList", new Vector2(0f, 1f), new Vector2(8f, -10f), new Vector2(w - 16f, h - 20f), new Color(0f, 0f, 0f, 0f));
            float y = -4f;
            float iw = w - 28f;

            y = TacticalTheme.CreateSectionHeader(content, y, iw, "СОХРАНЁННЫЕ СЛОТЫ ПРОФИЛЯ (5)", 6f);
            for (int s = 0; s < OperatorLoadoutModel.PresetSlotCount; s++)
            {
                int slotIdx = s;
                OperatorProfile sp = store.Slots[s];
                WeaponDef sw = OperatorLoadoutSystem.FindWeaponDef(sp.PrimaryWeaponId);
                bool active = store.ActiveSlot == s;
                string label = $"[{s + 1}] {sp.PresetName}  ·  {(sw != null ? sw.Name : sp.PrimaryWeaponId)}";
                Button sb = TacticalTheme.CreateButton(content, Truncate(label, 34), active ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    sys.SelectSlot(slotIdx);
                    showBuildsDropdown = false;
                    RebuildContent();
                }, 12, bold: active, align: TextAnchor.MiddleLeft);
                TacticalTheme.Place((RectTransform)sb.transform, new Vector2(0f, 1f), new Vector2(6f, y), new Vector2(iw, 34f));
                y -= 39f;
            }

            y -= 8f;
            y = TacticalTheme.CreateSectionHeader(content, y, iw, "ГОТОВЫЕ ТАКТИЧЕСКИЕ ПРЕСЕТЫ", 6f);
            for (int i = 0; i < WeaponLoadoutStore.BuiltInPresets.Length; i++)
            {
                SquadLoadoutPreset pr = WeaponLoadoutStore.BuiltInPresets[i];
                Button pb = TacticalTheme.CreateButton(content, $"{pr.NameRu}  ({pr.WeaponId.ToUpperInvariant()})", TacticalButtonStyle.Ghost, () =>
                {
                    p.PrimaryWeaponId = pr.WeaponId;
                    p.Optic = pr.Config.Optic;
                    p.Muzzle = pr.Config.Muzzle;
                    p.Grip = pr.Config.Grip;
                    p.HasUnderbarrelGp25 = false;
                    p.Laser = pr.Config.Laser;
                    p.Flashlight = pr.Config.Flashlight;
                    p.MagAmmo = pr.Config.MagAmmo;
                    p.Barrel = pr.Config.Barrel;
                    p.Stock = pr.Config.Stock;
                    p.Handguard = pr.Config.Handguard;
                    p.Accessory = pr.Config.Accessory;
                    p.LaserOn = pr.Config.LaserOn;
                    p.FlashlightOn = pr.Config.FlashlightOn;
                    p.Sanitize();
                    sys.Save();
                    studio.SyncProfile(p, forceRebuild: true);
                    showBuildsDropdown = false;
                    SetToast($"Применён тактический пресет «{pr.NameRu}»");
                    RebuildContent();
                }, 12, align: TextAnchor.MiddleLeft);
                TacticalTheme.Place((RectTransform)pb.transform, new Vector2(0f, 1f), new Vector2(6f, y), new Vector2(iw, 32f));
                y -= 37f;
            }

            y -= 8f;
            Button stripAll = TacticalTheme.CreateButton(content, "Снять все обвесы (в сток)", TacticalButtonStyle.Danger, () =>
            {
                StripAllAttachments(p, sys);
                showBuildsDropdown = false;
                RebuildContent();
            }, 12);
            TacticalTheme.Place((RectTransform)stripAll.transform, new Vector2(0f, 1f), new Vector2(6f, y), new Vector2(iw, 34f));
            y -= 42f;

            content.sizeDelta = new Vector2(0f, Mathf.Max(h - 20f, Mathf.Abs(y) + 12f));
        }

        // =========================================================================
        // BOTTOM-LEFT 8-METRIC TELEMETRY PANEL (Exact Reference Structure!)
        // =========================================================================
        private void BuildLeftTelemetryPanel(RectTransform parent, OperatorProfile p, WeaponDef wDef)
        {
            const float panelW = 310f;
            const float leftX = 36f;
            const float botY = 26f;

            GameObject container = new GameObject("LeftTelemetryPanel", typeof(RectTransform));
            container.transform.SetParent(parent, false);
            RectTransform rt = (RectTransform)container.transform;
            TacticalTheme.Place(rt, new Vector2(0f, 0f), new Vector2(leftX, botY), new Vector2(panelW, 470f));

            // In ADS preview, give stats a dark translucent backing so values never lose contrast against bright metallic scope rims.
            if (studio.AdsPreview)
            {
                Image adsStatsBg = TacticalTheme.CreatePanel(rt, "AdsStatsScrim", new Color(0.035f, 0.042f, 0.050f, 0.80f), TacticalTheme.BorderHairline, raycast: false);
                TacticalTheme.Fill(adsStatsBg.rectTransform, -10f, -8f, -10f, -10f);
            }

            hoverHintText = TacticalTheme.CreateText(rt, "ХАРАКТЕРИСТИКИ ОРУЖИЯ", 11, TacticalTheme.TextMuted, TextAnchor.MiddleLeft, true);
            TacticalTheme.Place(hoverHintText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(panelW, 18f));

            Image hLine = TacticalTheme.CreateHairline(rt, "TelemetryTopRule", TacticalTheme.BorderHairline);
            TacticalTheme.Place(hLine.rectTransform, new Vector2(0f, 1f), new Vector2(0f, -20f), new Vector2(panelW, 1f));

            // 8 requested metrics matching reference + user spec!
            (string glyph, string label, float maxVal, string suffix, bool showInt)[] specs =
            {
                ("↕", "Верт. контроль отдачи", 100f, "", true),
                ("↔", "Гориз. контроль отдачи", 100f, "", true),
                ("◈", "Эргономика", 100f, "", true),
                ("⊕", "Точность", 100f, "", true),
                ("⌶", "Устойчивость", 100f, "", true),
                ("◎", "Скорость прицеливания", 100f, "", true),
                ("⌖", "Эффективная дальность", 900f, " м", true),
                ("»", "Скорость пули", 1150f, " м/с", true)
            };

            float y = -28f;
            const float rowStep = 34f;
            const float trackW = 296f;

            for (int i = 0; i < 8; i++)
            {
                Text gTxt = TacticalTheme.CreateText(rt, specs[i].glyph, 12, TacticalTheme.TextMuted, TextAnchor.MiddleCenter, false);
                TacticalTheme.Place(gTxt.rectTransform, new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(18f, 18f));

                Text lbl = TacticalTheme.CreateText(rt, specs[i].label, 12, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false);
                TacticalTheme.Place(lbl.rectTransform, new Vector2(0f, 1f), new Vector2(22f, y), new Vector2(176f, 18f));

                Text deltaTxt = TacticalTheme.CreateText(rt, "", 12, TacticalTheme.AccentPositive, TextAnchor.MiddleRight, false);
                TacticalTheme.Place(deltaTxt.rectTransform, new Vector2(1f, 1f), new Vector2(-72f, y), new Vector2(60f, 18f));

                Text valTxt = TacticalTheme.CreateText(rt, "0", 13, TacticalTheme.TextPrimary, TextAnchor.MiddleRight, false);
                TacticalTheme.Place(valTxt.rectTransform, new Vector2(1f, 1f), new Vector2(-12f, y), new Vector2(62f, 18f));

                // Ultra-clean 3px horizontal track (exact Arena Breakout style!)
                Image track = TacticalTheme.CreatePanel(rt, "Track_" + i, TacticalTheme.BarTrack, null, raycast: false);
                TacticalTheme.Place(track.rectTransform, new Vector2(0f, 1f), new Vector2(2f, y - 21f), new Vector2(trackW, 3f));

                Image fillBase = TacticalTheme.CreatePanel(track.transform, "BaseFill", TacticalTheme.BarFillNeutral, null, raycast: false);
                TacticalTheme.Place(fillBase.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(100f, 3f));

                Image fillDelta = TacticalTheme.CreatePanel(track.transform, "DeltaFill", TacticalTheme.AccentPositive, null, raycast: false);
                TacticalTheme.Place(fillDelta.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(0f, 3f));

                statBars[i] = new GunsmithStatBarWidget
                {
                    FillBase = fillBase,
                    FillDelta = fillDelta,
                    ValueTxt = valTxt,
                    DeltaTxt = deltaTxt,
                    TrackWidth = trackW,
                    MaxValue = specs[i].maxVal,
                    Suffix = specs[i].suffix,
                    ShowInt = specs[i].showInt
                };

                y -= rowStep;
            }

            // Key-value ballistic spec table directly underneath (exact reference layout!)
            y -= 8f;
            Image midRule = TacticalTheme.CreateHairline(rt, "SpecRule", TacticalTheme.BorderHairline);
            TacticalTheme.Place(midRule.rectTransform, new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(panelW, 1f));
            y -= 8f;

            string fireMode = ResolveFireModeRu(wDef);
            string rpmStr = wDef != null ? $"{wDef.Rpm:0} в/м" : "700 в/м";
            string calStr = wDef != null ? wDef.Caliber : "5.45×39";
            int effectiveMag = ComputeEffectiveMagCapacity(wDef, p);
            string stealthStr = currentStats.Stealth >= 75f ? "Высокое (Глуш.)"
                : (currentStats.Stealth >= 45f ? "Среднее" : "Штатное");
            string adsMsStr = $"{currentStats.AdsTimeMs:0} мс";
            string massStr = $"{currentStats.TotalMassKg:0.00} кг";

            (string k, string v)[] kvRows =
            {
                ("Режим огня", fireMode),
                ("Темп стрельбы", rpmStr),
                ("Калибр / Магазин", $"{calStr}  ·  {effectiveMag} патр."),
                ("Время прицеливания", adsMsStr),
                ("Масса сборки", massStr),
                ("Подавление шума", stealthStr)
            };

            for (int i = 0; i < kvRows.Length; i++)
            {
                Text kTxt = TacticalTheme.CreateText(rt, kvRows[i].k, 12, TacticalTheme.TextMuted, TextAnchor.MiddleLeft, false);
                TacticalTheme.Place(kTxt.rectTransform, new Vector2(0f, 1f), new Vector2(2f, y), new Vector2(150f, 20f));

                Text vTxt = TacticalTheme.CreateText(rt, kvRows[i].v, 12, TacticalTheme.TextPrimary, TextAnchor.MiddleRight, false);
                TacticalTheme.Place(vTxt.rectTransform, new Vector2(1f, 1f), new Vector2(-12f, y), new Vector2(154f, 20f));
                y -= 23f;
            }

            RefreshTelemetryDisplay();
        }

        internal void RefreshTelemetryDisplay()
        {
            if (statBars[0] == null) return;

            OperatorStatSummary baseS = hasHoverStats ? currentStats : stockStats;
            OperatorStatSummary dispS = hasHoverStats ? hoverStats : currentStats;

            if (hoverHintText != null)
            {
                hoverHintText.text = hasHoverStats && !string.IsNullOrEmpty(hoverLabel)
                    ? ("ПРЕДПРОСМОТР: " + Truncate(hoverLabel, 26))
                    : "ХАРАКТЕРИСТИКИ (Δ ОТ СТОКА)";
                hoverHintText.color = hasHoverStats ? TacticalTheme.AccentOrange : TacticalTheme.TextMuted;
            }

            float[] curVals =
            {
                dispS.VerticalRecoilControl,
                dispS.HorizontalRecoilControl,
                dispS.Ergonomics,
                dispS.Accuracy,
                dispS.WeaponStability,
                dispS.AdsSpeed,
                dispS.EffectiveRangeM,
                dispS.MuzzleVelocityMs
            };

            float[] refVals =
            {
                baseS.VerticalRecoilControl,
                baseS.HorizontalRecoilControl,
                baseS.Ergonomics,
                baseS.Accuracy,
                baseS.WeaponStability,
                baseS.AdsSpeed,
                baseS.EffectiveRangeM,
                baseS.MuzzleVelocityMs
            };

            for (int i = 0; i < 8; i++)
            {
                GunsmithStatBarWidget w = statBars[i];
                if (w == null || w.FillBase == null || w.ValueTxt == null) continue;

                float v = curVals[i];
                float r = refVals[i];
                float d = v - r;

                float vNorm = Mathf.Clamp01(v / w.MaxValue);
                float rNorm = Mathf.Clamp01(r / w.MaxValue);

                if (d > 0.4f)
                {
                    // Base portion in crisp light steel, positive gain segment in tactical green
                    w.FillBase.rectTransform.sizeDelta = new Vector2(rNorm * w.TrackWidth, 3f);
                    w.FillDelta.color = TacticalTheme.AccentPositive;
                    w.FillDelta.rectTransform.anchoredPosition = new Vector2(rNorm * w.TrackWidth, 0f);
                    w.FillDelta.rectTransform.sizeDelta = new Vector2(Mathf.Max(2f, (vNorm - rNorm) * w.TrackWidth), 3f);
                    w.DeltaTxt.text = $"+{d:0}";
                    w.DeltaTxt.color = TacticalTheme.AccentPositive;
                    w.ValueTxt.color = TacticalTheme.AccentPositive;
                }
                else if (d < -0.4f)
                {
                    // Remaining portion in neutral, lost portion highlighted in crimson
                    w.FillBase.rectTransform.sizeDelta = new Vector2(vNorm * w.TrackWidth, 3f);
                    w.FillDelta.color = TacticalTheme.AccentNegative;
                    w.FillDelta.rectTransform.anchoredPosition = new Vector2(vNorm * w.TrackWidth, 0f);
                    w.FillDelta.rectTransform.sizeDelta = new Vector2(Mathf.Max(2f, (rNorm - vNorm) * w.TrackWidth), 3f);
                    w.DeltaTxt.text = $"{d:0}";
                    w.DeltaTxt.color = TacticalTheme.AccentNegative;
                    w.ValueTxt.color = TacticalTheme.AccentNegative;
                }
                else
                {
                    w.FillBase.rectTransform.sizeDelta = new Vector2(vNorm * w.TrackWidth, 3f);
                    w.FillDelta.rectTransform.sizeDelta = new Vector2(0f, 3f);
                    w.DeltaTxt.text = "";
                    w.ValueTxt.color = TacticalTheme.TextPrimary;
                }

                w.ValueTxt.text = $"{v:0}{w.Suffix}";
            }
        }

        // =========================================================================
        // FLOATING 3D ATTACHMENT CALLOUT PINS & 1PX HAIRLINE LEADERS
        // =========================================================================
        private void BuildGunsmithCalloutNodes(RectTransform parent, OperatorProfile p, WeaponDef wDef)
        {
            GunsmithSlot[] slots = simpleMode
                ? new[]
                {
                    GunsmithSlot.Optic,
                    GunsmithSlot.Muzzle,
                    GunsmithSlot.Barrel,
                    GunsmithSlot.Grip,
                    GunsmithSlot.MagAmmo,
                    GunsmithSlot.Stock
                }
                : new[]
                {
                    GunsmithSlot.Optic,
                    GunsmithSlot.Muzzle,
                    GunsmithSlot.Barrel,
                    GunsmithSlot.Laser,
                    GunsmithSlot.Flashlight,
                    GunsmithSlot.Handguard,
                    GunsmithSlot.Accessory,
                    GunsmithSlot.Grip,
                    GunsmithSlot.MagAmmo,
                    GunsmithSlot.Stock,
                    GunsmithSlot.Finish
                };

            RectTransform linesLayer = UIKit.Node(parent, "CalloutLinesLayer");
            TacticalTheme.Fill(linesLayer);
            RectTransform pillsLayer = UIKit.Node(parent, "CalloutPillsLayer");
            TacticalTheme.Fill(pillsLayer);

            const float tileW = 142f;
            const float tileH = 78f;

            for (int i = 0; i < slots.Length; i++)
            {
                GunsmithSlot slot = slots[i];
                if (!IsSlotSupportedOnWeapon(wDef, slot)) continue;

                int equippedIdx = GetSlotOptionIndex(p, slot);
                bool isEquipped = equippedIdx > 0;
                bool isSel = openPopoverSlot.HasValue && openPopoverSlot.Value == slot;

                Color lineCol = isSel
                    ? new Color(0.365f, 0.818f, 0.961f, 0.94f)
                    : (isEquipped ? new Color(0.333f, 0.745f, 0.875f, 0.50f) : new Color(0.52f, 0.57f, 0.60f, 0.34f));

                // Crisp 1.3px leader line BEHIND tiles
                Image line = TacticalTheme.CreateHairline(linesLayer, "Line_" + slot, lineCol);
                line.rectTransform.anchorMin = line.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                line.rectTransform.pivot = new Vector2(0f, 0.5f);

                // Crisp white 3D anchor dot directly on weapon socket
                Image dot = new GameObject("Dot_" + slot, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                dot.transform.SetParent(linesLayer, false);
                dot.sprite = TacticalTheme.CircleDotSprite;
                dot.color = isSel ? TacticalTheme.AccentOrange : TacticalTheme.TextPrimary;
                dot.raycastTarget = false;
                dot.rectTransform.anchorMin = dot.rectTransform.anchorMax = dot.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                dot.rectTransform.sizeDelta = new Vector2(isSel ? 9f : 7f, isSel ? 9f : 7f);

                // Compact Arena Breakout / Tarkov dark-translucent attachment tile with REAL 3D thumbnail!
                GameObject tileGo = new GameObject("CalloutTile_" + slot, typeof(RectTransform), typeof(Image), typeof(Button));
                tileGo.transform.SetParent(pillsLayer, false);
                RectTransform tileRt = (RectTransform)tileGo.transform;
                tileRt.anchorMin = tileRt.anchorMax = tileRt.pivot = new Vector2(0.5f, 0.5f);
                tileRt.sizeDelta = new Vector2(tileW, tileH);

                Image tileBg = tileGo.GetComponent<Image>();
                tileBg.sprite = TacticalTheme.WhiteSprite;
                tileBg.color = isSel ? TacticalTheme.BgSelected : TacticalTheme.BgCardTranslucent;

                Color bCol = isSel ? TacticalTheme.AccentOrange : (isEquipped ? TacticalTheme.BorderFocus : TacticalTheme.BorderSubtle);
                Image borderImg = TacticalTheme.AddBorder(tileRt, bCol);

                // Subtle slate inner well behind 3D icon so dark-metal attachments stay razor-clear
                Image thumbWell = TacticalTheme.CreatePanel(tileRt, "ThumbWell", TacticalTheme.BgThumbWell, null, raycast: false);
                TacticalTheme.Place(thumbWell.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 0f), new Vector2(tileW - 10f, 44f));

                // Real 3D rendered attachment thumbnail inside the tile!
                Texture2D thumbTex = studio.GetAttachmentThumbnail(slot, equippedIdx);
                if (thumbTex != null)
                {
                    GameObject tGo = new GameObject("Thumb3D", typeof(RectTransform), typeof(RawImage));
                    tGo.transform.SetParent(thumbWell.transform, false);
                    RawImage rImg = tGo.GetComponent<RawImage>();
                    rImg.texture = thumbTex;
                    rImg.color = isEquipped ? Color.white : new Color(0.74f, 0.78f, 0.84f, 0.72f);
                    rImg.raycastTarget = false;
                    TacticalTheme.Place(rImg.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(54f, 44f));
                }
                else
                {
                    Text emptyPlus = TacticalTheme.CreateText(thumbWell.transform, "+", 20, TacticalTheme.TextMuted, TextAnchor.MiddleCenter, false);
                    TacticalTheme.Fill(emptyPlus.rectTransform);
                }

                // Top-left slot category label
                Text titleTxt = TacticalTheme.CreateText(tileRt, SlotTitlesRu[(int)slot], 11, isSel ? TacticalTheme.AccentOrange : TacticalTheme.TextSecondary, TextAnchor.UpperLeft, false);
                TacticalTheme.Place(titleTxt.rectTransform, new Vector2(0f, 1f), new Vector2(6f, -2f), new Vector2(tileW - 20f, 16f));

                // Bottom-left equipped module short name
                string shortVal = Truncate(GetSlotValueShort(p, slot), 24);
                Text valTxt = TacticalTheme.CreateText(tileRt, shortVal, 10, isEquipped ? TacticalTheme.TextPrimary : TacticalTheme.TextMuted, TextAnchor.LowerLeft, false);
                TacticalTheme.Place(valTxt.rectTransform, new Vector2(0f, 0f), new Vector2(6f, 2f), new Vector2(tileW - (slot == GunsmithSlot.MagAmmo ? 34f : 12f), 16f));

                // Bottom-right capacity or status badge (like "50" on P90 magazine in reference!)
                if (slot == GunsmithSlot.MagAmmo)
                {
                    int cap = ComputeEffectiveMagCapacity(wDef, p);
                    Text capTxt = TacticalTheme.CreateText(tileRt, cap.ToString(), 11, TacticalTheme.AccentGold, TextAnchor.LowerRight, true);
                    TacticalTheme.Place(capTxt.rectTransform, new Vector2(1f, 0f), new Vector2(-8f, 2f), new Vector2(28f, 16f));
                }
                else if (isEquipped)
                {
                    Image eqChk = new GameObject("EqCheck", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                    eqChk.transform.SetParent(tileRt, false);
                    eqChk.sprite = TacticalTheme.CornerCheckSprite;
                    eqChk.raycastTarget = false;
                    TacticalTheme.Place(eqChk.rectTransform, new Vector2(1f, 1f), Vector2.zero, new Vector2(18f, 18f));
                }

                GunsmithSlot capturedSlot = slot;
                Button btn = tileGo.GetComponent<Button>();
                btn.transition = Selectable.Transition.None;
                btn.onClick.AddListener(() =>
                {
                    try { UISound.Click(); } catch (Exception ex) { ModDiagnostics.LogCaught("Gunsmith.Click", ex); }
                    showBuildsDropdown = false;
                    if (openPopoverSlot.HasValue && openPopoverSlot.Value == capturedSlot)
                    {
                        openPopoverSlot = null;
                        studio.SetRightDrawerOpen(false);
                        studio.FocusSlot(GunsmithSlot.None);
                    }
                    else
                    {
                        openPopoverSlot = capturedSlot;
                        selectedSlot = capturedSlot;
                        studio.SetMode(StudioPreviewMode.Weapon, resetCamera: false);
                        studio.SetRightDrawerOpen(true);
                        studio.FocusSlot(GunsmithSlot.None);
                    }
                    RebuildContent();
                });

                // Smooth hover highlight + interactive slot tooltip!
                SlotHoverRelay hRelay = tileGo.AddComponent<SlotHoverRelay>();
                string tipTitle = SlotCategoryHeaderRu[(int)slot];
                string tipBody = $"Установлено: {GetSlotValueFull(p, slot)}\nНажмите для просмотра совместимых деталей";
                hRelay.OnEnter = () =>
                {
                    tileBg.color = TacticalTheme.BgHover;
                    borderImg.color = TacticalTheme.AccentGold;
                    line.color = new Color(0.365f, 0.818f, 0.961f, 0.92f);
                    ShowSlotTooltip(tipTitle, tipBody, tileRt.anchoredPosition);
                };
                hRelay.OnExit = () =>
                {
                    tileBg.color = isSel ? TacticalTheme.BgSelected : TacticalTheme.BgCardTranslucent;
                    borderImg.color = bCol;
                    line.color = lineCol;
                    HideSlotTooltip();
                };

                bool isTop = slot == GunsmithSlot.Optic
                    || slot == GunsmithSlot.Muzzle
                    || slot == GunsmithSlot.Barrel
                    || slot == GunsmithSlot.Laser
                    || slot == GunsmithSlot.Flashlight;

                callouts.Add(new FloatingCalloutWidget
                {
                    Slot = slot,
                    PillRt = tileRt,
                    DotRt = dot.rectTransform,
                    LineRt = line.rectTransform,
                    PillBg = tileBg,
                    BorderImg = borderImg,
                    LineImg = line,
                    TitleTxt = titleTxt,
                    ValueTxt = valTxt,
                    IsTopRow = isTop
                });
            }
        }

        private void UpdateFloatingCallouts()
        {
            if (callouts.Count == 0 || studio == null || viewportRt == null) return;
            bool show = IsFullScreenGunsmith && !hideUiOverlay && studio.Mode == StudioPreviewMode.Weapon && !studio.AdsPreview;
            bool drawerOpen = openPopoverSlot.HasValue || showBuildsDropdown;

            Rect r = viewportRt.rect;
            float vpW = r.width > 100f ? r.width : RefW;
            float vpH = r.height > 100f ? r.height : (RefH - DockH);
            float rightDrawerEdgeX = drawerOpen ? (vpW * 0.5f - 438f) : (vpW * 0.5f - 68f);

            var topItems = new List<int>(6);
            var botItems = new List<int>(6);
            Vector2[] anchors = new Vector2[callouts.Count];

            for (int i = 0; i < callouts.Count; i++)
            {
                FloatingCalloutWidget c = callouts[i];
                if (c.PillRt == null) continue;

                Vector2 vp = default;
                bool ok = show && studio.TryGetSlotViewportPos(c.Slot, out vp);
                float ax = ok ? (Mathf.Clamp(vp.x, 0.08f, 0.92f) - 0.5f) * vpW : 0f;
                float ay = ok ? (Mathf.Clamp(vp.y, 0.12f, 0.88f) - 0.5f) * vpH : 0f;

                // Hide non-selected callouts whose 3D socket is covered by the open right drawer
                bool isSelected = openPopoverSlot.HasValue && openPopoverSlot.Value == c.Slot;
                if (ok && drawerOpen && !isSelected && ax > rightDrawerEdgeX + 10f)
                {
                    ok = false;
                }

                c.PillRt.gameObject.SetActive(ok);
                c.DotRt.gameObject.SetActive(ok);
                c.LineRt.gameObject.SetActive(ok);
                if (!ok) continue;

                anchors[i] = new Vector2(ax, ay);
                c.DotRt.anchoredPosition = anchors[i];

                if (c.IsTopRow) topItems.Add(i);
                else botItems.Add(i);
            }

            // Push callout rows strictly outside the weapon's live projected screen-space AABB so cards NEVER overlap the gun!
            float wpnTopY = vpH * 0.14f;
            float wpnBotY = -vpH * 0.16f;
            if (studio.TryGetWeaponScreenBounds01(out Vector2 wMin01, out Vector2 wMax01))
            {
                wpnTopY = (wMax01.y - 0.5f) * vpH;
                wpnBotY = (wMin01.y - 0.5f) * vpH;
            }

            // Clamp top row strictly BELOW top-left toolbar (y=-120 from top, plus 18px gap + 39px halfH = 178px from top)
            // so Дульник / Ствол / Фонарь NEVER collide with ВИД В ПРИЦЕЛ, ФОН: СТУДИЯ, or ЦЕНТР!
            float maxSafeTopY = vpH * 0.5f - 178f;
            float minSafeTopY = Mathf.Min(205f, maxSafeTopY);
            float topY = Mathf.Clamp(Mathf.Max(vpH * 0.25f, wpnTopY + 56f), minSafeTopY, maxSafeTopY);
            float minSafeBotY = -vpH * 0.5f + 132f;
            float maxSafeBotY = Mathf.Max(-205f, minSafeBotY);
            float botY = Mathf.Clamp(Mathf.Min(-vpH * 0.27f, wpnBotY - 56f), minSafeBotY, maxSafeBotY);

            float topMinX = Mathf.Max(-vpW * 0.5f + 220f, -420f);
            float topMaxX = Mathf.Min(rightDrawerEdgeX - 66f, 460f);
            // Keep bottom row strictly clear of bottom-left telemetry panel (x >= -vpW*0.5 + 390) and right drawer/CTA
            float botMinX = Mathf.Max(-vpW * 0.5f + 425f, -340f);
            float botMaxX = Mathf.Min(rightDrawerEdgeX - 66f, 470f);
            if (drawerOpen)
            {
                topMinX = -vpW * 0.5f + 165f;
                botMinX = -vpW * 0.5f + 395f;
            }

            PlaceDistributedRow(topItems, anchors, topY, topMinX, topMaxX, isTop: true);
            PlaceDistributedRow(botItems, anchors, botY, botMinX, botMaxX, isTop: false);
        }

        private void PlaceDistributedRow(List<int> indices, Vector2[] anchors, float rowY, float minX, float maxX, bool isTop)
        {
            int n = indices.Count;
            if (n == 0) return;

            // Sort initially by anchor X so left sockets map to left tiles
            indices.Sort((a, b) => anchors[a].x.CompareTo(anchors[b].x));

            float span = Mathf.Max(136f, maxX - minX);
            float step = n > 1 ? Mathf.Min(156f, span / (n - 1)) : 0f;
            float totalW = step * (n - 1);
            float startX = (minX + maxX) * 0.5f - totalW * 0.5f;
            const float halfH = 39f;

            // Compute fixed horizontal tile slots (zero vertical zigzag that could cause edge crossings!)
            var tilePositions = new Vector2[n];
            var edgeStarts = new Vector2[n];
            for (int k = 0; k < n; k++)
            {
                tilePositions[k] = new Vector2(startX + k * step, rowY);
                edgeStarts[k] = tilePositions[k] + new Vector2(0f, isTop ? -halfH : halfH);
            }

            // 2-opt segment-intersection uncrossing guarantee: mathematically eliminates ALL crossing leader lines!
            for (int pass = 0; pass < 16; pass++)
            {
                bool swapped = false;
                for (int a = 0; a < n - 1; a++)
                {
                    for (int b = a + 1; b < n; b++)
                    {
                        Vector2 p1 = edgeStarts[a], q1 = anchors[indices[a]];
                        Vector2 p2 = edgeStarts[b], q2 = anchors[indices[b]];
                        if (SegmentsIntersect(p1, q1, p2, q2))
                        {
                            int tmp = indices[a];
                            indices[a] = indices[b];
                            indices[b] = tmp;
                            swapped = true;
                        }
                    }
                }
                if (!swapped) break;
            }

            for (int k = 0; k < n; k++)
            {
                int idx = indices[k];
                PlaceCalloutWithEdgeLeader(callouts[idx], tilePositions[k], anchors[idx], isTop, halfH);
            }
        }

        private static bool SegmentsIntersect(Vector2 a1, Vector2 a2, Vector2 b1, Vector2 b2)
        {
            float d1 = Cross2D(b2 - b1, a1 - b1);
            float d2 = Cross2D(b2 - b1, a2 - b1);
            float d3 = Cross2D(a2 - a1, b1 - a1);
            float d4 = Cross2D(a2 - a1, b2 - a1);
            return ((d1 > 0.01f && d2 < -0.01f) || (d1 < -0.01f && d2 > 0.01f))
                && ((d3 > 0.01f && d4 < -0.01f) || (d3 < -0.01f && d4 > 0.01f));
        }

        private static float Cross2D(Vector2 u, Vector2 v) => u.x * v.y - u.y * v.x;

        private static void PlaceCalloutWithEdgeLeader(FloatingCalloutWidget c, Vector2 tilePos, Vector2 anchorPos, bool isTopTile, float halfH)
        {
            c.PillRt.anchoredPosition = tilePos;
            Vector2 edgeStart = tilePos + new Vector2(0f, isTopTile ? -halfH : halfH);
            Vector2 delta = anchorPos - edgeStart;
            float len = delta.magnitude;
            if (len > 4f)
            {
                c.LineRt.anchoredPosition = edgeStart;
                c.LineRt.sizeDelta = new Vector2(len, 1.3f);
                float ang = Mathf.Atan2(delta.y, delta.x) * Rad2Deg;
                c.LineRt.localRotation = Quaternion.Euler(0f, 0f, ang);
            }
            else
            {
                c.LineRt.sizeDelta = Vector2.zero;
            }
        }

        // =========================================================================
        // COMPATIBLE PARTS DRAWER (Right side — Real 3D Thumbnails + Stat Deltas + Prices)
        // =========================================================================
        private void BuildCompatiblePartsDrawer(RectTransform parent, GunsmithSlot slot, OperatorProfile p, OperatorLoadoutSystem sys, WeaponDef wDef)
        {
            const float drawerW = 382f;
            const float drawerH = 688f;

            Image drawer = TacticalTheme.CreatePanel(parent, "CompatiblePartsDrawer", TacticalTheme.BgBenchDrawer, TacticalTheme.BorderFocus, raycast: true);
            TacticalTheme.Place(drawer.rectTransform, new Vector2(1f, 1f), new Vector2(-36f, -108f), new Vector2(drawerW, drawerH));
            drawer.gameObject.AddComponent<TacticalCanvasFade>();

            Image topBar = TacticalTheme.CreateHairline(drawer.transform, "DrawerAccent", TacticalTheme.AccentOrange);
            TacticalTheme.Place(topBar.rectTransform, new Vector2(0f, 1f), Vector2.zero, new Vector2(drawerW, 2f));

            Text hdr = TacticalTheme.CreateText(drawer.transform, SlotCategoryHeaderRu[(int)slot], 13, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
            TacticalTheme.Place(hdr.rectTransform, new Vector2(0f, 1f), new Vector2(16f, -12f), new Vector2(drawerW - 118f, 22f));

            Text sub = TacticalTheme.CreateText(drawer.transform, "Наведите для сравнения характеристик · Клик — установить", 11, TacticalTheme.TextMuted, TextAnchor.MiddleLeft, false);
            TacticalTheme.Place(sub.rectTransform, new Vector2(0f, 1f), new Vector2(16f, -34f), new Vector2(drawerW - 64f, 16f));

            Button closeBtn = TacticalTheme.CreateButton(drawer.transform, "✕", TacticalButtonStyle.Ghost, () =>
            {
                openPopoverSlot = null;
                studio.SetRightDrawerOpen(false);
                studio.FocusSlot(GunsmithSlot.None);
                RebuildContent();
            }, 13);
            TacticalTheme.Place((RectTransform)closeBtn.transform, new Vector2(1f, 1f), new Vector2(-10f, -10f), new Vector2(32f, 28f));

            // Strip single slot quick action (if non-stock equipped)
            if (GetSlotOptionIndex(p, slot) > 0)
            {
                Button stripBtn = TacticalTheme.CreateButton(drawer.transform, "СНЯТЬ", TacticalButtonStyle.Danger, () =>
                {
                    SetSlotOptionIndex(p, slot, 0);
                    sys.Save();
                    studio.SyncProfile(p, forceRebuild: true);
                    RebuildContent();
                }, 10);
                TacticalTheme.Place((RectTransform)stripBtn.transform, new Vector2(1f, 1f), new Vector2(-48f, -10f), new Vector2(62f, 28f));
            }

            Image sep = TacticalTheme.CreateHairline(drawer.transform, "DrawerSep", TacticalTheme.BorderHairline);
            TacticalTheme.Place(sep.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -56f), new Vector2(drawerW - 24f, 1f));

            RectTransform content = TacticalTheme.CreateScrollView(drawer.transform, "PartsScroll", new Vector2(0f, 1f), new Vector2(10f, -64f), new Vector2(drawerW - 20f, drawerH - 74f), new Color(0f, 0f, 0f, 0f));
            float y = -4f;
            float cardW = drawerW - 32f;

            int count = GetSlotOptionCount(slot);
            int curIdx = GetSlotOptionIndex(p, slot);

            for (int i = 0; i < count; i++)
            {
                int idx = i;
                bool compatible = IsOptionCompatible(wDef, slot, idx);
                if (!compatible && idx != curIdx) continue;

                string name = GetOptionNameRu(slot, idx);
                int price = OperatorLoadoutModel.GetAttachmentPriceRub((int)slot, idx);
                bool selected = curIdx == idx;

                y = AddPartPreviewCard(content, y, cardW, slot, idx, name, price, selected, p, wDef, () =>
                {
                    SetSlotOptionIndex(p, slot, idx);
                    studio.SetExplodedView(false);
                    sys.Save();
                    studio.SyncProfile(p, forceRebuild: true);
                    RebuildContent();
                });
            }

            // Thermal palette sub-selector when FLIR Thermal is equipped
            if (slot == GunsmithSlot.Optic && p.Optic == (int)OpticType.FLIR_Thermal_2_8x)
            {
                y -= 6f;
                y = TacticalTheme.CreateSectionHeader(content, y, cardW, "ПАЛИТРА ТЕПЛОВИЗОРА FLIR", 6f);
                for (int i = 0; i < ThermalPaletteNamesRu.Length; i++)
                {
                    int idx = i;
                    bool sel = p.ThermalPalette == idx;
                    Button pb = TacticalTheme.CreateButton(content, ThermalPaletteNamesRu[i], sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                    {
                        p.ThermalPalette = idx;
                        sys.Save();
                        RebuildContent();
                    }, 12, align: TextAnchor.MiddleLeft);
                    TacticalTheme.Place((RectTransform)pb.transform, new Vector2(0f, 1f), new Vector2(6f, y), new Vector2(cardW, 32f));
                    y -= 37f;
                }
            }

            // Laser / Flashlight active power toggles
            if (slot == GunsmithSlot.Laser && p.Laser > 0)
            {
                y -= 6f;
                Button lTog = TacticalTheme.CreateButton(content, p.LaserOn ? "● ЛАЗЕР АКТИВЕН В БОЮ" : "○ ЛАЗЕР ВЫКЛ ПО УМОЛЧ.",
                    p.LaserOn ? TacticalButtonStyle.Selected : TacticalButtonStyle.Ghost, () =>
                {
                    p.LaserOn = !p.LaserOn;
                    sys.Save();
                    RebuildContent();
                }, 11);
                TacticalTheme.Place((RectTransform)lTog.transform, new Vector2(0f, 1f), new Vector2(6f, y), new Vector2(cardW, 32f));
                y -= 38f;
            }
            if (slot == GunsmithSlot.Flashlight && p.Flashlight > 0)
            {
                y -= 6f;
                Button fTog = TacticalTheme.CreateButton(content, p.FlashlightOn ? "● ФОНАРЬ АКТИВЕН В БОЮ" : "○ ФОНАРЬ ВЫКЛ ПО УМОЛЧ.",
                    p.FlashlightOn ? TacticalButtonStyle.Selected : TacticalButtonStyle.Ghost, () =>
                {
                    p.FlashlightOn = !p.FlashlightOn;
                    sys.Save();
                    RebuildContent();
                }, 11);
                TacticalTheme.Place((RectTransform)fTog.transform, new Vector2(0f, 1f), new Vector2(6f, y), new Vector2(cardW, 32f));
                y -= 38f;
            }

            content.sizeDelta = new Vector2(0f, Mathf.Max(drawerH - 74f, Mathf.Abs(y) + 12f));
        }

        private float AddPartPreviewCard(
            RectTransform parent,
            float y,
            float width,
            GunsmithSlot slot,
            int optionIdx,
            string name,
            int priceRub,
            bool selected,
            OperatorProfile p,
            WeaponDef wDef,
            Action onEquip)
        {
            const float cardH = 66f;
            GameObject cardGo = new GameObject($"PartCard_{slot}_{optionIdx}", typeof(RectTransform), typeof(Image), typeof(Button));
            cardGo.transform.SetParent(parent, false);
            RectTransform rt = (RectTransform)cardGo.transform;
            TacticalTheme.Place(rt, new Vector2(0f, 1f), new Vector2(6f, y), new Vector2(width, cardH));

            Image bg = cardGo.GetComponent<Image>();
            bg.sprite = TacticalTheme.WhiteSprite;
            bg.color = selected ? TacticalTheme.BgSelected : TacticalTheme.BgCard;
            Image border = TacticalTheme.AddBorder(rt, selected ? TacticalTheme.AccentOrange : TacticalTheme.BorderSubtle);

            if (selected)
            {
                Image bar = TacticalTheme.CreateHairline(rt, "SelBar", TacticalTheme.AccentGold);
                TacticalTheme.Place(bar.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(3f, cardH));
                Image chk = new GameObject("CornerCheck", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                chk.transform.SetParent(rt, false);
                chk.sprite = TacticalTheme.CornerCheckSprite;
                chk.raycastTarget = false;
                TacticalTheme.Place(chk.rectTransform, new Vector2(1f, 1f), Vector2.zero, new Vector2(20f, 20f));
            }

            // Left 3D thumbnail box (58x54) with slate backdrop so dark-metal silhouettes pop
            Image thumbBox = TacticalTheme.CreatePanel(rt, "ThumbBox", TacticalTheme.BgThumbWell, TacticalTheme.BorderSubtle, raycast: false);
            TacticalTheme.Place(thumbBox.rectTransform, new Vector2(0f, 0.5f), new Vector2(8f, 0f), new Vector2(58f, 52f));

            Texture2D thumbTex = studio.GetAttachmentThumbnail(slot, optionIdx);
            if (thumbTex != null)
            {
                GameObject tGo = new GameObject("ThumbImg", typeof(RectTransform), typeof(RawImage));
                tGo.transform.SetParent(thumbBox.transform, false);
                RawImage rImg = tGo.GetComponent<RawImage>();
                rImg.texture = thumbTex;
                rImg.color = Color.white;
                rImg.raycastTarget = false;
                TacticalTheme.Fill(rImg.rectTransform, 2f, 2f, 2f, 2f);
            }
            else
            {
                Text dash = TacticalTheme.CreateText(thumbBox.transform, optionIdx == 0 ? "СТОК" : "—", 10, TacticalTheme.TextMuted, TextAnchor.MiddleCenter, false);
                TacticalTheme.Fill(dash.rectTransform);
            }

            // Part name
            Text nameTxt = TacticalTheme.CreateText(rt, name, 13, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, selected);
            TacticalTheme.Place(nameTxt.rectTransform, new Vector2(0f, 1f), new Vector2(74f, -6f), new Vector2(width - 154f, 20f));

            // Real compact stat summary badge compared to current build!
            OperatorProfile cand = p.Clone();
            SetSlotOptionIndex(cand, slot, optionIdx);
            OperatorStatSummary candS = EvaluateProfileStats(cand, wDef);
            OperatorStatDiff diff = OperatorLoadoutModel.CompareStats(currentStats, candS);
            string deltaSummary = BuildCompactDeltaSummary(diff, selected);
            Color deltaCol = selected ? TacticalTheme.AccentOrange : (diff.RecoilDiff + diff.AccuracyDiff + diff.ErgoDiff >= 0f ? TacticalTheme.TextSecondary : TacticalTheme.TextMuted);
            Text statTxt = TacticalTheme.CreateText(rt, deltaSummary, 11, deltaCol, TextAnchor.MiddleLeft, false);
            TacticalTheme.Place(statTxt.rectTransform, new Vector2(0f, 0f), new Vector2(74f, 8f), new Vector2(width - 152f, 18f));

            // Right price tag (slim crisp regular numerals)
            string priceStr = priceRub > 0 ? OperatorLoadoutModel.FormatPriceRub(priceRub) : "Базовый";
            Text priceTxt = TacticalTheme.CreateText(rt, priceStr, 12, priceRub > 0 ? TacticalTheme.AccentBrass : TacticalTheme.TextMuted, TextAnchor.MiddleRight, false);
            TacticalTheme.Place(priceTxt.rectTransform, new Vector2(1f, 1f), new Vector2(-10f, -8f), new Vector2(78f, 18f));

            if (selected)
            {
                Text eqTag = TacticalTheme.CreateText(rt, "УСТАНОВ.", 10, TacticalTheme.AccentOrange, TextAnchor.LowerRight, false);
                TacticalTheme.Place(eqTag.rectTransform, new Vector2(1f, 0f), new Vector2(-10f, 8f), new Vector2(72f, 16f));
            }

            Button btn = cardGo.GetComponent<Button>();
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() =>
            {
                try { UISound.Click(); } catch (Exception ex) { ModDiagnostics.LogCaught("Gunsmith.Click", ex); }
                onEquip?.Invoke();
            });

            // Live hover comparison on left 8-bar telemetry panel + green 3D Ghost Preview!
            SlotHoverRelay relay = cardGo.AddComponent<SlotHoverRelay>();
            relay.OnEnter = () =>
            {
                bg.color = TacticalTheme.BgHover;
                border.color = TacticalTheme.AccentGold;
                hoverStats = candS;
                hoverLabel = name;
                hasHoverStats = true;
                if (!selected) studio?.SetHoverAttachmentPreview(slot, optionIdx);
                RefreshTelemetryDisplay();
            };
            relay.OnExit = () =>
            {
                bg.color = selected ? TacticalTheme.BgSelected : TacticalTheme.BgCard;
                border.color = selected ? TacticalTheme.AccentGold : TacticalTheme.BorderSubtle;
                hasHoverStats = false;
                hoverLabel = "";
                studio?.SetHoverAttachmentPreview(GunsmithSlot.None, -1);
                RefreshTelemetryDisplay();
            };

            return y - (cardH + 6f);
        }

        private static string BuildCompactDeltaSummary(OperatorStatDiff d, bool isEquipped)
        {
            if (isEquipped) return "Текущая установленная деталь";
            var bits = new List<string>(4);
            if (Mathf.Abs(d.VRecoilDiff) >= 0.8f) bits.Add($"Отд {(d.VRecoilDiff > 0 ? "+" : "")}{d.VRecoilDiff:0}");
            if (Mathf.Abs(d.ErgoDiff) >= 0.8f) bits.Add($"Эрго {(d.ErgoDiff > 0 ? "+" : "")}{d.ErgoDiff:0}");
            if (Mathf.Abs(d.AccuracyDiff) >= 0.8f) bits.Add($"Точн {(d.AccuracyDiff > 0 ? "+" : "")}{d.AccuracyDiff:0}");
            if (Mathf.Abs(d.StabilityDiff) >= 0.8f) bits.Add($"Стаб {(d.StabilityDiff > 0 ? "+" : "")}{d.StabilityDiff:0}");
            if (Mathf.Abs(d.VelocityDiffMs) >= 5f) bits.Add($"Скор {(d.VelocityDiffMs > 0 ? "+" : "")}{d.VelocityDiffMs:0}м/с");
            if (Mathf.Abs(d.StealthDiff) >= 5f) bits.Add($"Скрыт {(d.StealthDiff > 0 ? "+" : "")}{d.StealthDiff:0}");
            return bits.Count > 0 ? string.Join("  ·  ", bits) : "Без изменения баллистики";
        }

        // =========================================================================
        // BOTTOM-RIGHT ACTION BAR (Exact Reference: Reference Price + Range/Reset/Save + Orange CTA)
        // =========================================================================
        private void BuildBottomRightActionCluster(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys, bool inBattle)
        {
            const float rightPad = -36f;

            // Control hint cleanly positioned LEFT of ПОЛИГОН / ТИР with >=28px breathing room at all resolutions!
            Text ctrlHint = TacticalTheme.CreateText(parent, "ЛКМ Вращ. · Колесо Зум · СКМ Сдвиг · ПКМ Скрыть UI", 12, TacticalTheme.TextMuted, TextAnchor.MiddleRight, false);
            TacticalTheme.Place(ctrlHint.rectTransform, new Vector2(1f, 0f), new Vector2(-726f, 34f), new Vector2(400f, 22f));

            // Reference Price pill right above Primary CTA (exact Arena Breakout placement!)
            Image priceBar = TacticalTheme.CreatePanel(parent, "RefPriceBar", TacticalTheme.BgPanelSoft, TacticalTheme.BorderSubtle, raycast: false);
            TacticalTheme.Place(priceBar.rectTransform, new Vector2(1f, 0f), new Vector2(rightPad, 74f), new Vector2(264f, 28f));

            Text pLbl = TacticalTheme.CreateText(priceBar.transform, "Стоимость сборки", 12, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false);
            TacticalTheme.Place(pLbl.rectTransform, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(132f, 22f));

            Text pVal = TacticalTheme.CreateText(priceBar.transform, OperatorLoadoutModel.FormatPriceRub(currentStats.ReferencePriceRub), 13, TacticalTheme.TextPrimary, TextAnchor.MiddleRight, false);
            TacticalTheme.Place(pVal.rectTransform, new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(114f, 22f));

            // Action row: [Полигон] [Сброс] [Сохранить] [ПРИМЕНИТЬ СБОРКУ (Burnt Orange)]
            Button rangeBtn = TacticalTheme.CreateButton(parent, "ПОЛИГОН / ТИР", TacticalButtonStyle.Secondary, () =>
            {
                HideInternal();
                sys.LaunchFiringRange();
            }, 13);
            TacticalTheme.Place((RectTransform)rangeBtn.transform, new Vector2(1f, 0f), new Vector2(rightPad - 504f, 22f), new Vector2(156f, 44f));

            Button resetBtn = TacticalTheme.CreateButton(parent, "СБРОС", TacticalButtonStyle.Secondary, () =>
            {
                StripAllAttachments(p, sys);
                RebuildContent();
            }, 13);
            TacticalTheme.Place((RectTransform)resetBtn.transform, new Vector2(1f, 0f), new Vector2(rightPad - 394f, 22f), new Vector2(102f, 44f));

            Button saveBtn = TacticalTheme.CreateButton(parent, "СОХРАНИТЬ", TacticalButtonStyle.Secondary, () =>
            {
                sys.Save();
                SetToast($"Сборка «{p.PresetName}» сохранена ({OperatorLoadoutModel.EncodeBuildCode(p)})");
                RebuildContent();
            }, 13);
            TacticalTheme.Place((RectTransform)saveBtn.transform, new Vector2(1f, 0f), new Vector2(rightPad - 272f, 22f), new Vector2(114f, 44f));

            string ctaLabel = inBattle ? "ПРИМЕНИТЬ И В БОЙ" : "ПРИМЕНИТЬ СБОРКУ";
            Button ctaBtn = TacticalTheme.CreateButton(parent, ctaLabel, TacticalButtonStyle.PrimaryOrange, () =>
            {
                sys.Save();
                if (inBattle)
                {
                    HideInternal();
                    sys.ApplyToCurrentOrSpawn();
                }
                else
                {
                    SetToast($"Сборка применена к профилю «{p.Callsign}» · В бою [F10]");
                    RebuildContent();
                }
            }, 14, bold: true);
            TacticalTheme.Place((RectTransform)ctaBtn.transform, new Vector2(1f, 0f), new Vector2(rightPad, 22f), new Vector2(264f, 44f));
        }

        // =========================================================================
        // HOVER TOOLTIP WIDGET
        // =========================================================================
        private void BuildHoverTooltipWidget(RectTransform parent)
        {
            Image tip = TacticalTheme.CreatePanel(parent, "SlotTooltip", TacticalTheme.BgPanel, TacticalTheme.AccentOrange, raycast: false);
            tooltipRt = tip.rectTransform;
            tooltipRt.anchorMin = tooltipRt.anchorMax = tooltipRt.pivot = new Vector2(0.5f, 0.5f);
            tooltipRt.sizeDelta = new Vector2(268f, 54f);

            tooltipTitleTxt = TacticalTheme.CreateText(tooltipRt, "", 12, TacticalTheme.AccentOrange, TextAnchor.UpperLeft, false);
            TacticalTheme.Place(tooltipTitleTxt.rectTransform, new Vector2(0f, 1f), new Vector2(10f, -6f), new Vector2(248f, 16f));

            tooltipBodyTxt = TacticalTheme.CreateText(tooltipRt, "", 11, TacticalTheme.TextSecondary, TextAnchor.UpperLeft, false, wrap: true);
            TacticalTheme.Place(tooltipBodyTxt.rectTransform, new Vector2(0f, 1f), new Vector2(10f, -22f), new Vector2(248f, 28f));

            tooltipRt.gameObject.SetActive(false);
        }

        private void ShowSlotTooltip(string title, string body, Vector2 tileCenterPos)
        {
            if (tooltipRt == null) return;
            tooltipTitleTxt.text = title;
            tooltipBodyTxt.text = body;
            float yOff = tileCenterPos.y > 0f ? -74f : 74f;
            tooltipRt.anchoredPosition = new Vector2(Mathf.Clamp(tileCenterPos.x, -560f, 420f), tileCenterPos.y + yOff);
            tooltipRt.SetAsLastSibling();
            tooltipRt.gameObject.SetActive(true);
        }

        private void HideSlotTooltip()
        {
            if (tooltipRt != null) tooltipRt.gameObject.SetActive(false);
        }

        // =========================================================================
        // SLOT ACCESSORS & COMPATIBILITY HELPERS
        // =========================================================================
        private void StripAllAttachments(OperatorProfile p, OperatorLoadoutSystem sys)
        {
            p.Optic = 0;
            p.Muzzle = 0;
            p.Grip = 0;
            p.HasUnderbarrelGp25 = false;
            p.LaserOn = p.FlashlightOn = false;
            p.Laser = 0;
            p.Flashlight = 0;
            p.MagAmmo = 0;
            p.Barrel = 0;
            p.Stock = 0;
            p.Handguard = 0;
            p.Accessory = 0;
            p.WeaponFinishIndex = 0;
            sys.Save();
            studio.SyncProfile(p, forceRebuild: true);
            SetToast("Все модификации сброшены в сток");
        }

        internal static bool IsSlotSupportedOnWeapon(WeaponDef wDef, GunsmithSlot slot)
        {
            if (wDef == null) return true;
            if (wDef.Pistol)
            {
                return slot != GunsmithSlot.Grip && slot != GunsmithSlot.Stock && slot != GunsmithSlot.Handguard && slot != GunsmithSlot.Accessory;
            }
            return true;
        }

        internal static bool IsOptionCompatible(WeaponDef wDef, GunsmithSlot slot, int idx)
        {
            if (idx == 0 || wDef == null) return true;
            switch (slot)
            {
                case GunsmithSlot.Optic: return AttachmentCatalog.IsOpticCompatible(wDef, (OpticType)idx);
                case GunsmithSlot.Muzzle: return AttachmentCatalog.IsMuzzleCompatible(wDef, (MuzzleType)idx);
                case GunsmithSlot.Grip: return AttachmentCatalog.IsGripCompatible(wDef, (GripType)idx);
                case GunsmithSlot.Barrel: return AttachmentCatalog.IsBarrelCompatible(wDef, (BarrelType)idx);
                case GunsmithSlot.Stock: return AttachmentCatalog.IsStockCompatible(wDef, (StockType)idx);
                case GunsmithSlot.Handguard: return AttachmentCatalog.IsHandguardCompatible(wDef, (HandguardType)idx);
                case GunsmithSlot.MagAmmo: return AttachmentCatalog.IsMagCompatible(wDef, (MagAmmoType)idx);
                case GunsmithSlot.Accessory: return AttachmentCatalog.IsAccessoryCompatible(wDef, (AccessoryType)idx);
                default: return true;
            }
        }

        internal static int GetSlotOptionCount(GunsmithSlot slot)
        {
            switch (slot)
            {
                case GunsmithSlot.Optic: return AttachmentCatalog.Optics.Length;
                case GunsmithSlot.Muzzle: return AttachmentCatalog.MuzzleNamesRu.Length;
                case GunsmithSlot.Grip: return AttachmentCatalog.GripNamesRu.Length;
                case GunsmithSlot.Laser: return AttachmentCatalog.LaserNamesRu.Length;
                case GunsmithSlot.Flashlight: return AttachmentCatalog.FlashlightNamesRu.Length;
                case GunsmithSlot.MagAmmo: return AttachmentCatalog.MagAmmoNamesRu.Length;
                case GunsmithSlot.Finish: return OperatorLoadoutModel.WeaponFinishNamesRu.Length;
                case GunsmithSlot.Barrel: return AttachmentCatalog.BarrelNamesRu.Length;
                case GunsmithSlot.Stock: return AttachmentCatalog.StockNamesRu.Length;
                case GunsmithSlot.Handguard: return AttachmentCatalog.HandguardNamesRu.Length;
                case GunsmithSlot.Accessory: return AttachmentCatalog.AccessoryNamesRu.Length;
                default: return 0;
            }
        }

        internal static int GetSlotOptionIndex(OperatorProfile p, GunsmithSlot slot)
        {
            switch (slot)
            {
                case GunsmithSlot.Optic: return p.Optic;
                case GunsmithSlot.Muzzle: return p.Muzzle;
                case GunsmithSlot.Grip: return p.Grip;
                case GunsmithSlot.Laser: return p.Laser;
                case GunsmithSlot.Flashlight: return p.Flashlight;
                case GunsmithSlot.MagAmmo: return p.MagAmmo;
                case GunsmithSlot.Finish: return p.WeaponFinishIndex;
                case GunsmithSlot.Barrel: return p.Barrel;
                case GunsmithSlot.Stock: return p.Stock;
                case GunsmithSlot.Handguard: return p.Handguard;
                case GunsmithSlot.Accessory: return p.Accessory;
                default: return 0;
            }
        }

        internal static void SetSlotOptionIndex(OperatorProfile p, GunsmithSlot slot, int idx)
        {
            switch (slot)
            {
                case GunsmithSlot.Optic: p.Optic = idx; break;
                case GunsmithSlot.Muzzle: p.Muzzle = idx; break;
                case GunsmithSlot.Grip: p.Grip = idx; if (idx > 0) p.HasUnderbarrelGp25 = false; break;
                case GunsmithSlot.Laser: p.Laser = idx; p.LaserOn = idx > 0; break;
                case GunsmithSlot.Flashlight: p.Flashlight = idx; p.FlashlightOn = idx > 0; break;
                case GunsmithSlot.MagAmmo: p.MagAmmo = idx; break;
                case GunsmithSlot.Finish: p.WeaponFinishIndex = idx; break;
                case GunsmithSlot.Barrel: p.Barrel = idx; break;
                case GunsmithSlot.Stock: p.Stock = idx; break;
                case GunsmithSlot.Handguard: p.Handguard = idx; break;
                case GunsmithSlot.Accessory: p.Accessory = idx; break;
            }
            p.Sanitize();
        }

        internal static string GetOptionNameRu(GunsmithSlot slot, int idx)
        {
            switch (slot)
            {
                case GunsmithSlot.Optic: return AttachmentCatalog.GetOptic((OpticType)idx).NameRu;
                case GunsmithSlot.Muzzle: return SafeAt(AttachmentCatalog.MuzzleNamesRu, idx);
                case GunsmithSlot.Grip: return SafeAt(AttachmentCatalog.GripNamesRu, idx);
                case GunsmithSlot.Laser: return SafeAt(AttachmentCatalog.LaserNamesRu, idx);
                case GunsmithSlot.Flashlight: return SafeAt(AttachmentCatalog.FlashlightNamesRu, idx);
                case GunsmithSlot.MagAmmo: return SafeAt(AttachmentCatalog.MagAmmoNamesRu, idx);
                case GunsmithSlot.Finish: return SafeAt(OperatorLoadoutModel.WeaponFinishNamesRu, idx);
                case GunsmithSlot.Barrel: return SafeAt(AttachmentCatalog.BarrelNamesRu, idx);
                case GunsmithSlot.Stock: return SafeAt(AttachmentCatalog.StockNamesRu, idx);
                case GunsmithSlot.Handguard: return SafeAt(AttachmentCatalog.HandguardNamesRu, idx);
                case GunsmithSlot.Accessory: return SafeAt(AttachmentCatalog.AccessoryNamesRu, idx);
                default: return "";
            }
        }

        private static string GetSlotValueFull(OperatorProfile p, GunsmithSlot slot)
        {
            return GetOptionNameRu(slot, GetSlotOptionIndex(p, slot));
        }

        private static string GetSlotValueShort(OperatorProfile p, GunsmithSlot slot)
        {
            string raw = GetSlotValueFull(p, slot);
            if (string.IsNullOrEmpty(raw)) return "Нет";
            int paren = raw.IndexOf(" (");
            if (paren > 2) raw = raw.Substring(0, paren).Trim();
            raw = raw.Replace("Каннелированный ", "")
                     .Replace("Перст-4 Зелёный ", "Перст-4 ")
                     .Replace("Увеличенный магазин", "Увелич. маг.");
            return raw;
        }

        private static string SafeAt(string[] arr, int idx)
        {
            if (arr == null || arr.Length == 0) return "";
            return arr[Mathf.Clamp(idx, 0, arr.Length - 1)];
        }

        private static int ComputeEffectiveMagCapacity(WeaponDef wDef, OperatorProfile p)
        {
            int baseMag = wDef != null ? wDef.Magazine : 30;
            return p != null ? GunsmithModuleModel.MagazineCapacity(p.MagAmmo, baseMag) : baseMag;
        }

        private static string ResolveFireModeRu(WeaponDef w)
        {
            if (w == null) return "Одиноч. / Авто";
            if (w.Class == WeaponClass.Marksman && w.Rpm < 95f) return "Продольно-скольз.";
            if (w.Class == WeaponClass.Shotgun && w.Rpm < 120f) return "Помповый / Одиноч.";
            if (w.Pistol && w.Rpm < 500f) return "Полуавтомат";
            if (w.Rpm >= 520f) return "Одиноч. / Авто";
            return "Полуавтомат";
        }
    }
}
