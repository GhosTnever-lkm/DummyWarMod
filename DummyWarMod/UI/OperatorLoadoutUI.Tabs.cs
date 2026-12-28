using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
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
        // UNIFIED SPLIT-VIEW LAYOUTS (Tabs 0=Боец, 1=Склад/Оружие, 3=Снаряжение, 4=Профили/Сборки)
        // Each tab has a purpose-built layout sharing the exact TacticalTheme design language!
        // =========================================================================
        private void BuildSplitTabLayout(
            RectTransform parent,
            OperatorProfile p,
            OperatorPresetStoreData store,
            OperatorLoadoutSystem sys,
            WeaponDef wDef,
            bool inBattle)
        {
            // Left full-height sidebar drawer (100% opaque matte graphite — zero Main Menu bleed-through!)
            Image sidebar = TacticalTheme.CreatePanel(parent, "LeftSidebar", TacticalTheme.BgPanelOpaque, null, raycast: true);
            RectTransform sRt = sidebar.rectTransform;
            sRt.anchorMin = new Vector2(0f, 0f);
            sRt.anchorMax = new Vector2(0f, 1f);
            sRt.pivot = new Vector2(0f, 0.5f);
            float sidebarWidth = SidebarLayoutWidth;
            bool readableCatalog = UseCompactCatalog;
            sRt.offsetMin = new Vector2(0f, DockLayoutHeight);
            sRt.offsetMax = new Vector2(sidebarWidth, 0f);

            Image rightRule = TacticalTheme.CreateHairline(sidebar.transform, "SidebarRightBorder", TacticalTheme.BorderSubtle);
            RectTransform rrt = rightRule.rectTransform;
            rrt.anchorMin = new Vector2(1f, 0f);
            rrt.anchorMax = new Vector2(1f, 1f);
            rrt.pivot = new Vector2(1f, 0.5f);
            rrt.sizeDelta = new Vector2(1f, 0f);

            // Equipment index: section, page title, then a single useful instruction.
            string secTitle = activeTab == 0 ? "Личное дело"
                : activeTab == 1 ? "Склад оружия"
                : activeTab == 3 ? "Снаряжение" : "Профили и сборки";
            string secSub = activeTab == 0 ? "Позывной, роль и форма бойца"
                : activeTab == 1 ? "Выберите образец в списке для экипировки."
                : activeTab == 3 ? "Боекомплект и оснащение выбранного бойца."
                : "Сохранённые комплекты и коды сборок.";
            Text section = TacticalTheme.CreateText(sidebar.transform, "СНАРЯЖЕНИЕ  /  " + p.Callsign, CatalogFont(11, 12f), TacticalTheme.AccentGold, TextAnchor.MiddleLeft, true, wrap: readableCatalog);
            Text hLbl = TacticalTheme.CreateText(sidebar.transform, secTitle, CatalogFont(23, 15f), TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true, wrap: readableCatalog);
            Text subLbl = TacticalTheme.CreateText(sidebar.transform, secSub, CatalogFont(12, 12f), TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false, wrap: readableCatalog);
            float headerWidth = sidebarWidth - 40f;
            float headerRuleY = -88f;
            if (readableCatalog)
            {
                float yHeader = -12f;
                yHeader -= PlaceCatalogText(section, 20f, yHeader, headerWidth, section.fontSize * 1.3f) + 4f;
                yHeader -= PlaceCatalogText(hLbl, 20f, yHeader, headerWidth, hLbl.fontSize * 1.3f) + 4f;
                yHeader -= PlaceCatalogText(subLbl, 20f, yHeader, headerWidth, subLbl.fontSize * 1.3f) + 8f;
                headerRuleY = yHeader;
            }
            else
            {
                TacticalTheme.Place(section.rectTransform, new Vector2(0f, 1f), new Vector2(20f, -12f), new Vector2(headerWidth, 16f));
                TacticalTheme.Place(hLbl.rectTransform, new Vector2(0f, 1f), new Vector2(20f, -30f), new Vector2(headerWidth, 30f));
                TacticalTheme.Place(subLbl.rectTransform, new Vector2(0f, 1f), new Vector2(20f, -62f), new Vector2(headerWidth, 20f));
            }
            Image hSep = TacticalTheme.CreateHairline(sidebar.transform, "HdrSep", TacticalTheme.BorderHairline);
            TacticalTheme.Place(hSep.rectTransform, new Vector2(0f, 1f), new Vector2(20f, headerRuleY), new Vector2(headerWidth, 1f));

            // Scrollable sidebar body with sleek 4px vertical scrollbar
            RectTransform scrollHost = UIKit.Node(sidebar.transform, "SidebarScrollContainer");
            float scrollBottom = Screen.height <= 640 ? 22f : 14f;
            TacticalTheme.Fill(scrollHost, 12f, scrollBottom, 6f, -headerRuleY + 8f);

            RectTransform scrollVp = UIKit.Node(scrollHost, "SidebarScrollHost");
            TacticalTheme.Fill(scrollVp, 0f, 0f, 8f, 0f);
            scrollVp.gameObject.AddComponent<RectMask2D>();
            Image vpImg = scrollVp.gameObject.AddComponent<Image>();
            vpImg.color = new Color(0f, 0f, 0f, 0f);
            vpImg.raycastTarget = true;

            RectTransform content = UIKit.Node(scrollVp, "SidebarContent");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;

            ScrollRect sr = scrollHost.gameObject.AddComponent<ScrollRect>();
            sr.content = content;
            sr.viewport = scrollVp;
            sr.horizontal = false;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 48f;
            sr.inertia = true;
            TacticalTheme.AttachVerticalScrollbar(sr, scrollHost);

            float innerW = sidebarWidth - 44f;
            float contentH = 0f;
            switch (activeTab)
            {
                case 0: contentH = BuildTabOperatorBody(content, innerW, p, sys); break;
                case 1: contentH = BuildTabStorageWeaponsBody(content, innerW, p, sys); break;
                case 3: contentH = BuildTabGearBody(content, innerW, p, sys); break;
                case 4: contentH = BuildTabProfilesBody(content, innerW, p, store, sys); break;
            }
            content.sizeDelta = new Vector2(0f, contentH + 24f);

            // Right viewport floating showcase overlays (Top-left subject info + Bottom-right quick stats/actions)
            BuildSplitViewportShowcaseHUD(viewportRt, p, sys, wDef, inBattle);
        }

        private void BuildSplitViewportShowcaseHUD(RectTransform vp, OperatorProfile p, OperatorLoadoutSystem sys, WeaponDef wDef, bool inBattle)
        {
            bool isWpn = studio.Mode == StudioPreviewMode.Weapon;

            // Top-left floating subject header over 3D studio
            if (isWpn)
            {
                string wName = wDef != null ? wDef.Name : p.PrimaryWeaponId;
                Text title = TacticalTheme.CreateText(vp, wName, 26, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
                TacticalTheme.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(32f, -24f), new Vector2(560f, 34f));

                string sub = wDef != null
                    ? $"{wDef.Caliber}  ·  {wDef.Rpm:0} в/м  ·  {ComputeEffectiveMagCapacity(wDef, p)} патр.  ·  {currentStats.TotalMassKg:0.00} кг"
                    : p.PrimaryWeaponId;
                Text subT = TacticalTheme.CreateText(vp, sub, 13, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false);
                TacticalTheme.Place(subT.rectTransform, new Vector2(0f, 1f), new Vector2(32f, -60f), new Vector2(560f, 20f));
            }
            else
            {
                Image swatch = TacticalTheme.CreatePanel(vp, "OpCamoMark", OperatorLoadoutSystem.GetCamoPreviewColor(p.CamoIndex), TacticalTheme.BorderSubtle, raycast: false);
                TacticalTheme.Place(swatch.rectTransform, new Vector2(0f, 1f), new Vector2(32f, -26f), new Vector2(6f, 52f));

                Text title = TacticalTheme.CreateText(vp, p.Callsign, 26, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
                TacticalTheme.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(48f, -24f), new Vector2(520f, 34f));

                string sub = $"{OperatorLoadoutModel.RoleNamesRu[p.RoleIndex]}  ·  {OperatorLoadoutModel.CamoNamesRu[p.CamoIndex]}  ·  {currentStats.EffectiveMaxHp:0} HP  ·  Скор. {Mathf.RoundToInt(currentStats.MoveSpeedMult * 100f)}%";
                Text subT = TacticalTheme.CreateText(vp, sub, 13, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false);
                TacticalTheme.Place(subT.rectTransform, new Vector2(0f, 1f), new Vector2(48f, -60f), new Vector2(580f, 20f));
            }

            // Top-right view toggle (Weapon / Operator + Center Camera)
            Button modeBtn = TacticalTheme.CreateButton(vp, isWpn ? "ПОКАЗАТЬ БОЙЦА" : "ПОКАЗАТЬ ОРУЖИЕ", TacticalButtonStyle.Secondary, () =>
            {
                studio.SetMode(isWpn ? StudioPreviewMode.Operator : StudioPreviewMode.Weapon, resetCamera: true);
                RebuildContent();
            }, 11);
            TacticalTheme.Place((RectTransform)modeBtn.transform, new Vector2(1f, 1f), new Vector2(-128f, -26f), new Vector2(154f, 32f));

            Button rstCam = TacticalTheme.CreateButton(vp, "ЦЕНТР", TacticalButtonStyle.Ghost, () =>
            {
                studio.ResetView();
            }, 11);
            TacticalTheme.Place((RectTransform)rstCam.transform, new Vector2(1f, 1f), new Vector2(-32f, -26f), new Vector2(86f, 32f));

            // Right compact telemetry summary card
            BuildRightShowcaseTelemetryCard(vp, p, wDef, isWpn);

            // Bottom-right contextual CTA buttons (extra safe bottom margin on compact H<=640 screens like 1024x600)
            float safeBottom = Screen.height <= 640 ? 34f : 24f;
            if (activeTab == 1)
            {
                Button modBtn = TacticalTheme.CreateButton(vp, "НАСТРОИТЬ В ОРУЖЕЙНОЙ ▸", TacticalButtonStyle.PrimaryOrange, () =>
                {
                    activeTab = 2;
                    openPopoverSlot = null;
                    studio.SetMode(StudioPreviewMode.Weapon, resetCamera: true);
                    RebuildContent();
                }, 13, bold: true);
                TacticalTheme.Place((RectTransform)modBtn.transform, new Vector2(1f, 0f), new Vector2(-32f, safeBottom), new Vector2(268f, 44f));
            }
            else
            {
                Button rangeBtn = TacticalTheme.CreateButton(vp, "ПОЛИГОН / ТИР", TacticalButtonStyle.Secondary, () =>
                {
                    HideInternal();
                    sys.LaunchFiringRange();
                }, 13);
                TacticalTheme.Place((RectTransform)rangeBtn.transform, new Vector2(1f, 0f), new Vector2(-308f, safeBottom), new Vector2(162f, 44f));

                string ctaLbl = inBattle ? "В БОЙ ЗА БОЙЦА [F10]" : "СОХРАНИТЬ ПРОФИЛЬ";
                Button ctaBtn = TacticalTheme.CreateButton(vp, ctaLbl, TacticalButtonStyle.PrimaryOrange, () =>
                {
                    sys.Save();
                    if (inBattle)
                    {
                        HideInternal();
                        sys.SpawnAndPossessOperator();
                    }
                    else
                    {
                        SetToast($"Профиль «{p.Callsign}» сохранён! В бою [F10]");
                        RebuildContent();
                    }
                }, 13, bold: true);
                TacticalTheme.Place((RectTransform)ctaBtn.transform, new Vector2(1f, 0f), new Vector2(-32f, safeBottom), new Vector2(268f, 44f));
            }
        }

        private void BuildRightShowcaseTelemetryCard(RectTransform vp, OperatorProfile p, WeaponDef wDef, bool isWpn)
        {
            const float cw = 290f;
            const float ch = 264f;
            Image card = TacticalTheme.CreatePanel(vp, "ShowcaseStatsCard", TacticalTheme.BgPanelSoft, TacticalTheme.BorderSubtle, raycast: false);
            float safeBottom = Screen.height <= 640 ? 34f : 24f;
            TacticalTheme.Place(card.rectTransform, new Vector2(1f, 0f), new Vector2(-32f, safeBottom + 58f), new Vector2(cw, ch));

            Text hdr = TacticalTheme.CreateText(card.transform, isWpn ? "БАЛЛИСТИКА И ПАРАМЕТРЫ" : "БОЕГОТОВНОСТЬ ОПЕРАТИВНИКА", 11, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, true);
            TacticalTheme.Place(hdr.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -10f), new Vector2(cw - 28f, 18f));

            Image rule = TacticalTheme.CreateHairline(card.transform, "Rule", TacticalTheme.BorderHairline);
            TacticalTheme.Place(rule.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -30f), new Vector2(cw - 28f, 1f));

            (string lbl, float val, float max, string fmt)[] rows = isWpn
                ? new[]
                {
                    ("Верт. отдача", currentStats.VerticalRecoilControl, 100f, $"{currentStats.VerticalRecoilControl:0}"),
                    ("Гориз. отдача", currentStats.HorizontalRecoilControl, 100f, $"{currentStats.HorizontalRecoilControl:0}"),
                    ("Эргономика", currentStats.Ergonomics, 100f, $"{currentStats.Ergonomics:0}"),
                    ("Точность", currentStats.Accuracy, 100f, $"{currentStats.Accuracy:0}"),
                    ("Устойчивость", currentStats.WeaponStability, 100f, $"{currentStats.WeaponStability:0}"),
                    ("Скорость пули", currentStats.MuzzleVelocityMs, 1150f, $"{currentStats.MuzzleVelocityMs:0} м/с"),
                    ("Стоимость", currentStats.ReferencePriceRub, 350000f, OperatorLoadoutModel.FormatPriceRub(currentStats.ReferencePriceRub))
                }
                : new[]
                {
                    ("Запас здоровья", currentStats.EffectiveMaxHp, 220f, $"{currentStats.EffectiveMaxHp:0} HP"),
                    ("Подвижность", currentStats.MoveSpeedMult * 100f, 120f, $"{Mathf.RoundToInt(currentStats.MoveSpeedMult * 100f)}%"),
                    ("Контроль огня", currentStats.RecoilControl, 100f, $"{currentStats.RecoilControl:0}"),
                    ("Эргономика", currentStats.Ergonomics, 100f, $"{currentStats.Ergonomics:0}"),
                    ("Скрытность", currentStats.Stealth, 100f, $"{currentStats.Stealth:0}"),
                    ("Масса оружия", currentStats.TotalMassKg, 12f, $"{currentStats.TotalMassKg:0.00} кг"),
                    ("Гранаты", p.GrenadeCount, 6f, $"{p.GrenadeCount} шт.")
                };

            float y = -38f;
            for (int i = 0; i < rows.Length; i++)
            {
                Text l = TacticalTheme.CreateText(card.transform, rows[i].lbl, 12, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false);
                TacticalTheme.Place(l.rectTransform, new Vector2(0f, 1f), new Vector2(14f, y), new Vector2(140f, 16f));

                Text v = TacticalTheme.CreateText(card.transform, rows[i].fmt, 12, TacticalTheme.TextPrimary, TextAnchor.MiddleRight, false);
                TacticalTheme.Place(v.rectTransform, new Vector2(1f, 1f), new Vector2(-14f, y), new Vector2(120f, 16f));

                Image track = TacticalTheme.CreatePanel(card.transform, "Trk_" + i, TacticalTheme.BarTrack, null, raycast: false);
                TacticalTheme.Place(track.rectTransform, new Vector2(0f, 1f), new Vector2(14f, y - 19f), new Vector2(cw - 28f, 3f));

                Image fill = TacticalTheme.CreatePanel(track.transform, "Fill", i == 0 && !isWpn ? TacticalTheme.AccentPositive : TacticalTheme.BarFillNeutral, null, raycast: false);
                TacticalTheme.Place(fill.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(Mathf.Clamp01(rows[i].val / rows[i].max) * (cw - 28f), 3f));

                y -= 31f;
            }
        }

        // =========================================================================
        // TAB 0: OPERATOR (Callsign, Faction, Role, Camo, Armor)
        // =========================================================================
        private float BuildTabOperatorBody(RectTransform parent, float w, OperatorProfile p, OperatorLoadoutSystem sys)
        {
            float y = -6f;
            float halfW = (w - 8f) * 0.5f;
            float thirdW = (w - 16f) / 3f;

            y = TacticalTheme.CreateSectionHeader(parent, y, w, "ПОЗЫВНОЙ ОПЕРАТИВНИКА", 8f);
            for (int i = 0; i < CallsignPresets.Length; i++)
            {
                string cs = CallsignPresets[i];
                bool sel = string.Equals(p.Callsign, cs, StringComparison.OrdinalIgnoreCase);
                int col = i % 3;
                int row = i / 3;
                Button b = TacticalTheme.CreateButton(parent, cs, sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    p.Callsign = cs;
                    sys.Save();
                    RebuildContent();
                }, 11);
                TacticalTheme.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f + col * (thirdW + 8f), y - row * 38f), new Vector2(thirdW, 32f));
            }
            y -= 124f;

            y = TacticalTheme.CreateSectionHeader(parent, y, w, "ПОДРАЗДЕЛЕНИЕ / СТОРОНА", 8f);
            for (int t = 0; t < OperatorLoadoutModel.TeamNamesRu.Length; t++)
            {
                int idx = t;
                bool sel = p.Team == idx;
                Button b = TacticalTheme.CreateButton(parent, idx == 0 ? "Альфа (Синие)" : "Браво (Красные)",
                    sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    p.Team = idx;
                    sys.Save();
                    RebuildContent();
                }, 12, customTextColor: sel ? (idx == 0 ? TacticalTheme.AccentSteel : TacticalTheme.AccentNegative) : (Color?)null);
                TacticalTheme.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f + idx * (halfW + 8f), y), new Vector2(halfW, 36f));
            }
            y -= 48f;

            y = TacticalTheme.CreateSectionHeader(parent, y, w, "СПЕЦИАЛИЗАЦИЯ", 8f);
            for (int r = 0; r < OperatorLoadoutModel.RoleNamesRu.Length; r++)
            {
                int idx = r;
                bool sel = p.RoleIndex == idx;
                int col = r % 2;
                int row = r / 2;
                Button b = TacticalTheme.CreateButton(parent, OperatorLoadoutModel.RoleNamesRu[r],
                    sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    p.RoleIndex = idx;
                    sys.Save();
                    RebuildContent();
                }, 11, align: TextAnchor.MiddleLeft);
                TacticalTheme.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f + col * (halfW + 8f), y - row * 38f), new Vector2(halfW, 32f));
            }
            y -= ((OperatorLoadoutModel.RoleNamesRu.Length + 1) / 2) * 38f + 10f;

            y = TacticalTheme.CreateSectionHeader(parent, y, w, "КАМУФЛЯЖ И РАСЦВЕТКА ФОРМЫ", 8f);
            for (int c = 0; c < OperatorLoadoutModel.CamoNamesRu.Length; c++)
            {
                int idx = c;
                bool sel = p.CamoIndex == idx;
                int col = c % 2;
                int row = c / 2;
                Button b = TacticalTheme.CreateButton(parent, "     " + OperatorLoadoutModel.CamoNamesRu[c],
                    sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    p.CamoIndex = idx;
                    sys.Save();
                    RebuildContent();
                }, 11, align: TextAnchor.MiddleLeft);
                RectTransform brt = (RectTransform)b.transform;
                TacticalTheme.Place(brt, new Vector2(0f, 1f), new Vector2(8f + col * (halfW + 8f), y - row * 40f), new Vector2(halfW, 34f));

                Image sw = TacticalTheme.CreatePanel(brt, "Swatch", OperatorLoadoutSystem.GetCamoPreviewColor(idx), TacticalTheme.BorderSubtle, raycast: false);
                TacticalTheme.Place(sw.rectTransform, new Vector2(0f, 0.5f), new Vector2(8f, 0f), new Vector2(12f, 20f));
            }
            y -= ((OperatorLoadoutModel.CamoNamesRu.Length + 1) / 2) * 40f + 10f;

            y = TacticalTheme.CreateSectionHeader(parent, y, w, "БРОНЕЗАЩИТА И РАЗГРУЗКА", 8f);
            for (int a = 0; a < OperatorLoadoutModel.ArmorNamesRu.Length; a++)
            {
                int idx = a;
                bool sel = p.ArmorTier == idx;
                Button b = TacticalTheme.CreateButton(parent, OperatorLoadoutModel.ArmorNamesRu[a],
                    sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    p.ArmorTier = idx;
                    sys.Save();
                    RebuildContent();
                }, 12, align: TextAnchor.MiddleLeft);
                TacticalTheme.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(w, 36f));
                y -= 42f;
            }
            y -= 8f;

            y = AddSidebarToggleCard(parent, y, w, "Автоспавн бойца при старте боя", "Иначе нажмите [F10] в бою для входа за бойца", p.AutoSpawnOnBattleStart, val =>
            {
                p.AutoSpawnOnBattleStart = val;
                sys.Save();
                RebuildContent();
            });

            return Mathf.Abs(y);
        }

        // =========================================================================
        // TAB 1: STORAGE / WEAPONS CATALOG
        // =========================================================================
        // Measure text after assigning its width, never shrink compact catalog labels down to tiny glyphs.
        private static float PlaceCatalogText(Text text, float x, float y, float width, float minimumHeight)
        {
            text.resizeTextForBestFit = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            TacticalTheme.Place(text.rectTransform, new Vector2(0f, 1f), new Vector2(x, y), new Vector2(width, minimumHeight));
            float height = Mathf.Max(minimumHeight, Mathf.Ceil(text.preferredHeight) + 4f);
            text.rectTransform.sizeDelta = new Vector2(width, height);
            return height;
        }

        private float CatalogSectionHeader(Transform parent, float y, float width, string title)
        {
            if (!UseCompactCatalog) return TacticalTheme.CreateSectionHeader(parent, y, width, title, 8f);
            Text label = TacticalTheme.CreateText(parent, title, CatalogFont(13, 12f),
                TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true, wrap: true);
            float height = PlaceCatalogText(label, 8f, y, width, label.fontSize * 1.3f);
            Image line = TacticalTheme.CreateHairline(parent, "SecLine", TacticalTheme.BorderHairline);
            TacticalTheme.Place(line.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y - height - 2f), new Vector2(width, 1f));
            return y - height - 10f;
        }

        private static float CatalogButtonPreferredHeight(Button button, float minimumHeight)
        {
            Text label = button.GetComponentInChildren<Text>();
            return label != null ? Mathf.Max(minimumHeight, Mathf.Ceil(label.preferredHeight) + 10f) : minimumHeight;
        }

        private float BuildTabStorageWeaponsBody(RectTransform parent, float w, OperatorProfile p, OperatorLoadoutSystem sys)
        {
            float y = -6f;
            bool readableCatalog = UseCompactCatalog;
            int filterColumns = readableCatalog ? Mathf.Min(3, WeaponFilterLabels.Length) : WeaponFilterLabels.Length;
            int filterFont = CatalogFont(10, 12f);
            float pillHeight = readableCatalog ? Mathf.Max(54f, filterFont * 2.4f + 10f) : 28f;
            float pillW = (w - (filterColumns - 1) * 4f) / filterColumns;
            RectTransform[] filterRects = readableCatalog ? new RectTransform[WeaponFilterLabels.Length] : null;

            y = CatalogSectionHeader(parent, y, w, "КЛАССЫ ОРУЖИЯ");
            for (int f = 0; f < WeaponFilterLabels.Length; f++)
            {
                int idx = f;
                bool sel = weaponFilter == idx;
                Button fb = TacticalTheme.CreateButton(parent, WeaponFilterLabels[f],
                    sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Ghost, () =>
                {
                    weaponFilter = idx;
                    RebuildContent();
                }, filterFont);
                TacticalTheme.Place((RectTransform)fb.transform, new Vector2(0f, 1f),
                    new Vector2(8f + (f % filterColumns) * (pillW + 4f), y - (f / filterColumns) * (pillHeight + 6f)), new Vector2(pillW, pillHeight));
                if (filterRects != null)
                {
                    filterRects[f] = (RectTransform)fb.transform;
                    pillHeight = CatalogButtonPreferredHeight(fb, pillHeight);
                }
            }
            if (filterRects != null)
                for (int f = 0; f < filterRects.Length; f++)
                    TacticalTheme.Place(filterRects[f], new Vector2(0f, 1f),
                        new Vector2(8f + (f % filterColumns) * (pillW + 4f), y - (f / filterColumns) * (pillHeight + 6f)), new Vector2(pillW, pillHeight));
            y -= Mathf.CeilToInt((float)WeaponFilterLabels.Length / filterColumns) * (pillHeight + 6f) + 4f;

            y = CatalogSectionHeader(parent, y, w, "ОСНОВНОЕ ВООРУЖЕНИЕ");
            WeaponDef[] all = WeaponCatalog.All ?? Array.Empty<WeaponDef>();
            for (int i = 0; i < all.Length; i++)
            {
                WeaponDef wd = all[i];
                if (wd == null || wd.Class == WeaponClass.Pistol || wd.Class == WeaponClass.Launcher) continue;
                if (!MatchesWeaponFilter(wd, weaponFilter)) continue;

                string wid = wd.Id;
                bool sel = string.Equals(p.PrimaryWeaponId, wid, StringComparison.OrdinalIgnoreCase);

                // One accessible target per item; equipped state remains legible without color.
                Image card = TacticalTheme.CreatePanel(parent, "Wpn_" + wid, Color.white,
                    sel ? TacticalTheme.BorderFocus : (Color?)null, raycast: true);
                TacticalTheme.Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(w, 56f));
                Button pickBtn = card.gameObject.AddComponent<Button>();
                pickBtn.targetGraphic = card;
                ColorBlock tones = pickBtn.colors;
                tones.normalColor = sel ? TacticalTheme.BgSelected : TacticalTheme.BgCard;
                tones.highlightedColor = TacticalTheme.BgHover;
                tones.pressedColor = TacticalTheme.BgSelected;
                tones.selectedColor = TacticalTheme.BgHover;
                tones.fadeDuration = 0.07f;
                pickBtn.colors = tones;
                pickBtn.onClick.AddListener(() =>
                {
                    try { UISound.Click(); } catch (Exception ex) { Diagnostics.ModDiagnostics.LogCaught("Loadout.SelectItem", ex); }
                    p.PrimaryWeaponId = wid;
                    sys.Save();
                    studio.SetMode(StudioPreviewMode.Weapon, resetCamera: false);
                    RebuildContent();
                });

                Image selectedBar = null;
                Text state = null;
                if (sel)
                {
                    selectedBar = TacticalTheme.CreateHairline(card.transform, "SelBar", TacticalTheme.AccentGold);
                    TacticalTheme.Place(selectedBar.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(3f, 56f));
                    state = TacticalTheme.CreateText(card.transform, "В КОМПЛЕКТЕ", CatalogFont(10, 12f), TacticalTheme.AccentGold, TextAnchor.MiddleRight, true, wrap: readableCatalog);
                    if (!readableCatalog)
                        TacticalTheme.Place(state.rectTransform, new Vector2(1f, 1f), new Vector2(-12f, -8f), new Vector2(82f, 18f));
                }
                Text nameT = TacticalTheme.CreateText(card.transform, wd.Name, CatalogFont(15, 14f), TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true, wrap: readableCatalog);
                if (!readableCatalog)
                {
                    nameT.resizeTextForBestFit = true;
                    nameT.resizeTextMinSize = 12;
                    nameT.resizeTextMaxSize = 15;
                    TacticalTheme.Place(nameT.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -6f), new Vector2(w - (sel ? 116f : 24f), 22f));
                }
                int cardMag = sel ? ComputeEffectiveMagCapacity(wd, p) : wd.Magazine;
                float cardMass = sel ? currentStats.TotalMassKg : wd.Mass;
                Text metaT = TacticalTheme.CreateText(card.transform, $"{wd.Caliber}   /   {wd.Rpm:0} в/м   /   {cardMag} патр.   /   {cardMass:0.00} кг",
                    CatalogFont(12, 12f), TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false, wrap: readableCatalog);
                if (readableCatalog)
                {
                    // Reserve the same status column on every card, avoiding selection-dependent text width.
                    float badgeWidth = Mathf.Min(w * .40f, Mathf.Max(132f, CatalogFont(10, 12f) * 8f));
                    float titleWidth = w - 32f - badgeWidth;
                    float headerMinimum = Mathf.Max(nameT.fontSize * 1.5f, CatalogFont(10, 12f) * 2.4f + 4f);
                    float headerHeight = PlaceCatalogText(nameT, 12f, -8f, titleWidth, headerMinimum);
                    if (state != null)
                        headerHeight = Mathf.Max(headerHeight, PlaceCatalogText(state, w - 12f - badgeWidth, -8f, badgeWidth, headerMinimum));
                    float lowerY = -8f - headerHeight - 5f;
                    float metaHeight = PlaceCatalogText(metaT, 12f, lowerY, w - 24f, metaT.fontSize * 1.4f);
                    float cardHeight = -lowerY + metaHeight + 8f;
                    card.rectTransform.sizeDelta = new Vector2(w, cardHeight);
                    if (selectedBar != null) selectedBar.rectTransform.sizeDelta = new Vector2(3f, cardHeight);
                    y -= cardHeight + 6f;
                }
                else
                {
                    TacticalTheme.Place(metaT.rectTransform, new Vector2(0f, 0f), new Vector2(12f, 6f), new Vector2(w - 24f, 18f));
                    y -= 60f;
                }
            }

            y -= 8f;
            y = CatalogSectionHeader(parent, y, w, "ВТОРИЧНОЕ ОРУЖИЕ (ПИСТОЛЕТ)");
            float halfW = (w - 8f) * 0.5f;
            int sideFont = CatalogFont(11, 12f);
            float sideHeight = readableCatalog ? Mathf.Max(54f, sideFont * 2.4f + 10f) : 32f;
            RectTransform[] sideRects = readableCatalog ? new RectTransform[OperatorLoadoutModel.SidearmIds.Length] : null;
            for (int i = 0; i < OperatorLoadoutModel.SidearmIds.Length; i++)
            {
                string sid = OperatorLoadoutModel.SidearmIds[i];
                bool sel = string.Equals(p.SidearmWeaponId, sid, StringComparison.OrdinalIgnoreCase);
                int col = i % 2;
                int row = i / 2;
                Button sb = TacticalTheme.CreateButton(parent, OperatorLoadoutModel.SidearmNamesRu[i],
                    sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    p.SidearmWeaponId = sid;
                    sys.Save();
                    RebuildContent();
                }, sideFont, align: TextAnchor.MiddleLeft);
                TacticalTheme.Place((RectTransform)sb.transform, new Vector2(0f, 1f), new Vector2(8f + col * (halfW + 8f), y - row * (sideHeight + 6f)), new Vector2(halfW, sideHeight));
                if (sideRects != null)
                {
                    sideRects[i] = (RectTransform)sb.transform;
                    sideHeight = CatalogButtonPreferredHeight(sb, sideHeight);
                }
            }
            if (sideRects != null)
                for (int i = 0; i < sideRects.Length; i++)
                    TacticalTheme.Place(sideRects[i], new Vector2(0f, 1f),
                        new Vector2(8f + (i % 2) * (halfW + 8f), y - (i / 2) * (sideHeight + 6f)), new Vector2(halfW, sideHeight));
            y -= ((OperatorLoadoutModel.SidearmIds.Length + 1) / 2) * (sideHeight + 6f) + 12f;

            return Mathf.Abs(y);
        }

        // =========================================================================
        // TAB 3: TACTICAL GEAR & GRENADES
        // =========================================================================
        private float BuildTabGearBody(RectTransform parent, float w, OperatorProfile p, OperatorLoadoutSystem sys)
        {
            float y = -6f;
            y = TacticalTheme.CreateSectionHeader(parent, y, w, "БОЕКОМПЛЕКТ ГРАНАТ", 8f);

            Image gCard = TacticalTheme.CreatePanel(parent, "GrenadeCard", TacticalTheme.BgCard, TacticalTheme.BorderSubtle, raycast: true);
            TacticalTheme.Place(gCard.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(w, 54f));

            Text gLbl = TacticalTheme.CreateText(gCard.transform, $"Гранаты Ф-1 / тактические:  {p.GrenadeCount} шт.", 13, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true, wrap: true);
            gLbl.resizeTextForBestFit = true;
            gLbl.resizeTextMinSize = 10;
            gLbl.resizeTextMaxSize = 13;
            TacticalTheme.Place(gLbl.rectTransform, new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(w - 118f, 26f));

            Button minusBtn = TacticalTheme.CreateButton(gCard.transform, "−", TacticalButtonStyle.Secondary, () =>
            {
                p.GrenadeCount = Math.Max(0, p.GrenadeCount - 1);
                sys.Save();
                RebuildContent();
            }, 16, bold: true);
            TacticalTheme.Place((RectTransform)minusBtn.transform, new Vector2(1f, 0.5f), new Vector2(-56f, 0f), new Vector2(36f, 32f));

            Button plusBtn = TacticalTheme.CreateButton(gCard.transform, "+", TacticalButtonStyle.Secondary, () =>
            {
                p.GrenadeCount = Math.Min(6, p.GrenadeCount + 1);
                sys.Save();
                RebuildContent();
            }, 16, bold: true);
            TacticalTheme.Place((RectTransform)plusBtn.transform, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(36f, 32f));
            y -= 66f;

            y = TacticalTheme.CreateSectionHeader(parent, y, w, "СПЕЦСНАРЯЖЕНИЕ (ОТОБРАЖАЕТСЯ НА 3D-БОЙЦЕ)", 8f);
            y = AddSidebarToggleCard(parent, y, w, "Прибор ночного видения (ПНВ Gen-3)", "Активация в бою клавишей [F4] и ИК-подсветка", p.HasNvg, v => { p.HasNvg = v; sys.Save(); RebuildContent(); });
            y = AddSidebarToggleCard(parent, y, w, "Подствольный гранатомёт ГП-25", "Выстрелы ВОГ-25 / Дым / Зажиг. в бою [Alt+C]", p.HasUnderbarrelGp25, v => { p.HasUnderbarrelGp25 = v; if (v) p.Grip = 0; sys.Save(); RebuildContent(); });
            y = AddSidebarToggleCard(parent, y, w, "Штурмовой щит «Вант-ВМ» БР-5", "Экипируется при спавне · [F3] убрать/поднять", p.HasRiotShield, v => { p.HasRiotShield = v; sys.Save(); RebuildContent(); });
            y = AddSidebarToggleCard(parent, y, w, "Ударный FPV-дрон камикадзе", "Запуск и управление FPV в бою [Alt+K]", p.HasFpvDrone, v => { p.HasFpvDrone = v; sys.Save(); RebuildContent(); });
            y = AddSidebarToggleCard(parent, y, w, "Переносной ПТРК (Корнет-М / Javelin)", "Наведение и пуск по технике [Alt+L]", p.HasAtgm, v => { p.HasAtgm = v; sys.Save(); RebuildContent(); });

            return Mathf.Abs(y);
        }

        // =========================================================================
        // TAB 4: PROFILES, SAVED BUILDS & BUILD CODE MANAGER
        // =========================================================================
        private float BuildTabProfilesBody(RectTransform parent, float w, OperatorProfile p, OperatorPresetStoreData store, OperatorLoadoutSystem sys)
        {
            float y = -6f;
            y = TacticalTheme.CreateSectionHeader(parent, y, w, "СЛОТЫ ПРОФИЛЯ ОПЕРАТИВНИКА (5)", 8f);

            for (int s = 0; s < OperatorLoadoutModel.PresetSlotCount; s++)
            {
                int slotIdx = s;
                OperatorProfile sp = store.Slots[s];
                WeaponDef sw = OperatorLoadoutSystem.FindWeaponDef(sp.PrimaryWeaponId);
                OperatorStatSummary ss = EvaluateProfileStats(sp, sw);
                bool active = store.ActiveSlot == s;

                Image card = TacticalTheme.CreatePanel(parent, "ProfSlot_" + s, active ? TacticalTheme.BgSelected : TacticalTheme.BgCard, active ? TacticalTheme.AccentOrange : TacticalTheme.BorderSubtle, raycast: true);
                TacticalTheme.Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(w, 72f));

                if (active)
                {
                    Image bar = TacticalTheme.CreateHairline(card.transform, "SelBar", TacticalTheme.AccentOrange);
                    TacticalTheme.Place(bar.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(3f, 72f));
                }

                string cleanPresetName = sp.PresetName ?? "";
                string dupPrefix = (s + 1) + ". ";
                if (cleanPresetName.StartsWith(dupPrefix, StringComparison.Ordinal))
                {
                    cleanPresetName = cleanPresetName.Substring(dupPrefix.Length).Trim();
                }

                Text t1 = TacticalTheme.CreateText(card.transform, $"СЛОТ {s + 1} · {cleanPresetName}", 13, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
                TacticalTheme.Place(t1.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -6f), new Vector2(w - 114f, 20f));

                Text t2 = TacticalTheme.CreateText(card.transform, $"{sp.Callsign}  ·  {(sw != null ? sw.Name : sp.PrimaryWeaponId)}  ·  {OperatorLoadoutModel.FormatPriceRub(ss.ReferencePriceRub)}", 11, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false);
                TacticalTheme.Place(t2.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -28f), new Vector2(w - 114f, 18f));

                string slotCode = OperatorLoadoutModel.EncodeBuildCode(sp);
                Text t3 = TacticalTheme.CreateText(card.transform, $"Код: {slotCode}", 11, TacticalTheme.TextMuted, TextAnchor.LowerLeft, false);
                TacticalTheme.Place(t3.rectTransform, new Vector2(0f, 0f), new Vector2(12f, 6f), new Vector2(w - 166f, 16f));

                Button copySlotBtn = TacticalTheme.CreateButton(card.transform, "КОП.", TacticalButtonStyle.Ghost, () =>
                {
                    GUIUtility.systemCopyBuffer = slotCode;
                    SetToast($"Код слота {slotIdx + 1} скопирован: {slotCode}");
                    RebuildContent();
                }, 10);
                TacticalTheme.Place((RectTransform)copySlotBtn.transform, new Vector2(1f, 0f), new Vector2(-100f, 5f), new Vector2(46f, 20f));

                Button loadBtn = TacticalTheme.CreateButton(card.transform, active ? "АКТИВЕН" : "ВЫБРАТЬ",
                    active ? TacticalButtonStyle.PrimaryOrange : TacticalButtonStyle.Secondary, () =>
                {
                    sys.SelectSlot(slotIdx);
                    RebuildContent();
                }, 10, bold: active);
                TacticalTheme.Place((RectTransform)loadBtn.transform, new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(84f, 30f));

                y -= 78f;
            }

            y -= 8f;
            y = TacticalTheme.CreateSectionHeader(parent, y, w, "УПРАВЛЕНИЕ ТЕКУЩИМ СЛОТОМ", 8f);

            Button openGunsmith = TacticalTheme.CreateButton(parent, "РЕДАКТИРОВАТЬ СБОРКУ В ОРУЖЕЙНОЙ ▸", TacticalButtonStyle.PrimaryOrange, () =>
            {
                activeTab = 2;
                studio.SetMode(StudioPreviewMode.Weapon, resetCamera: true);
                RebuildContent();
            }, 12, bold: true);
            TacticalTheme.Place((RectTransform)openGunsmith.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(w, 38f));
            y -= 46f;

            Button resetSlot = TacticalTheme.CreateButton(parent, "Сбросить слот к заводскому шаблону", TacticalButtonStyle.Danger, () =>
            {
                sys.ResetActiveSlotToDefault();
                SetToast("Текущий слот сброшен к заводскому шаблону");
                RebuildContent();
            }, 12);
            TacticalTheme.Place((RectTransform)resetSlot.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(w, 36f));
            y -= 44f;

            return Mathf.Abs(y);
        }

        private float AddSidebarToggleCard(RectTransform parent, float y, float w, string title, string desc, bool value, Action<bool> onChanged)
        {
            Image card = TacticalTheme.CreatePanel(parent, "Toggle_" + title, value ? TacticalTheme.BgSelected : TacticalTheme.BgCard, value ? TacticalTheme.AccentGold : TacticalTheme.BorderSubtle, raycast: true);
            TacticalTheme.Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(w, 56f));

            if (value)
            {
                Image bar = TacticalTheme.CreateHairline(card.transform, "OnBar", TacticalTheme.AccentGoldHot);
                TacticalTheme.Place(bar.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(2.5f, 56f));
            }

            Text tLbl = TacticalTheme.CreateText(card.transform, title, 12, value ? TacticalTheme.AccentGoldHot : TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
            TacticalTheme.Place(tLbl.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -7f), new Vector2(w - 78f, 20f));

            Text dLbl = TacticalTheme.CreateText(card.transform, desc, 11, value ? TacticalTheme.TextSecondary : TacticalTheme.TextMuted, TextAnchor.MiddleLeft, false);
            TacticalTheme.Place(dLbl.rectTransform, new Vector2(0f, 0f), new Vector2(12f, 8f), new Vector2(w - 78f, 16f));

            Button sw = TacticalTheme.CreateCompactSwitch(card.transform, value, onChanged);
            TacticalTheme.Place((RectTransform)sw.transform, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(46f, 22f));

            return y - 62f;
        }
    }
}
