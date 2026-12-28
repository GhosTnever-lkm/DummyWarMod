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
        // OPERATOR-STYLE 3-LEVEL CHARACTER CUSTOMIZATION STUDIO (TAB 0)
        // - Level 1: Frameless numbered 01..12 slot list + live Gear Weight + 2D↔3D dashed box
        // - Level 2: Full-width translucent bottom drawer (#16160F) + search + cards + Color/Camo + Isolated toggle
        // - Level 3: Helmet / Vest / Backpack sub-customization (NVG, pouches, ATAK, radio, IFAK, special gear)
        // =========================================================================
        private OperatorSlotId? hoveredOpSlot;
        private OperatorSlotId? openOpDrawerSlot;
        private bool opSubCustomizeOpen;
        private bool opIsolatedMode;
        private string opSearchQuery = "";
        private readonly Stack<OperatorProfile> opUndoStack = new Stack<OperatorProfile>(16);

        private RectTransform opHighlightFrameRt;
        private Text opHighlightTagTxt;
        private RectTransform opHighlightTagRt;

        private void PushOperatorUndo(OperatorProfile p)
        {
            if (p == null) return;
            if (opUndoStack.Count >= 16) opUndoStack.Clear();
            opUndoStack.Push(p.Clone());
        }

        private void PopOperatorUndo(OperatorLoadoutSystem sys)
        {
            if (opUndoStack.Count == 0 || sys == null) return;
            OperatorProfile prev = opUndoStack.Pop();
            sys.Store.Slots[sys.Store.ActiveSlot] = prev;
            sys.Save();
            studio?.SyncProfile(prev, forceRebuild: true);
            SetToast("Отменено последнее изменение");
            RebuildContent();
        }

        // TestLab-only neutral category drawer lookup. No option selection or save.
        internal static bool TryOpenNeutralAuditDrawer(string code)
        {
            if (!DummyWarMod.TestLab.TestLabConfig.AutoRunEnabled || Instance == null || !IsOpen) return false;
            if (code != "FCE" && code != "EYE" && code != "GLV" && code != "PNT" && code != "HLM") return false;

            var slots = OperatorLoadoutModel.SlotCatalog;
            if (slots == null) return false;
            OperatorSlotId? targetSlot = null;
            for (int i = 0; i < slots.Length; i++)
            {
                OperatorSlotMeta meta = slots[i];
                if (!string.Equals(meta.Code, code, StringComparison.Ordinal)) continue;
                if (targetSlot.HasValue) return false; // ambiguous display metadata: fail closed
                targetSlot = meta.Id;
            }
            if (!targetSlot.HasValue) return false;

            SetOperatorAuditState(null, targetSlot.Value, false, false, false);
            return Instance != null && IsOpen && Instance.activeTab == 0
                && Instance.openOpDrawerSlot == targetSlot && !Instance.opSubCustomizeOpen
                && !Instance.opIsolatedMode && !Instance.hideUiOverlay;
        }

        public static void SetOperatorAuditState(
            OperatorSlotId? hoveredSlot,
            OperatorSlotId? drawerSlot,
            bool subCustomize,
            bool isolated,
            bool photoMode)
        {
            if (Instance == null) return;
            Instance.activeTab = 0;
            Instance.hoveredOpSlot = hoveredSlot;
            Instance.openOpDrawerSlot = drawerSlot;
            Instance.opSubCustomizeOpen = subCustomize && drawerSlot.HasValue;
            Instance.opIsolatedMode = isolated && drawerSlot.HasValue;
            Instance.hideUiOverlay = photoMode;
            Instance.openPopoverSlot = null;
            Instance.showBuildsDropdown = false;
            if (!IsOpen) Instance.ShowInternal();

            if (Instance.studio != null)
            {
                Instance.studio.SetMode(StudioPreviewMode.Operator, resetCamera: false);
                Instance.studio.FocusOperatorZone(drawerSlot, Instance.opIsolatedMode);
                Instance.studio.SyncProfile(OperatorLoadoutSystem.Instance?.ActiveProfile, forceRebuild: true);
                Instance.studio.SnapCameraImmediate();
            }
            Instance.RebuildContent();
        }

        private void BuildOperatorStudioOverlay(
            RectTransform vp,
            OperatorProfile p,
            OperatorPresetStoreData store,
            OperatorLoadoutSystem sys,
            WeaponDef wDef,
            bool inBattle)
        {
            opHighlightFrameRt = null;
            opHighlightTagRt = null;
            opHighlightTagTxt = null;

            // Left atmospheric vignette scrim for frameless readability
            GameObject scrimGo = new GameObject("OpLeftScrim", typeof(RectTransform), typeof(RawImage));
            scrimGo.transform.SetParent(vp, false);
            RawImage scrim = scrimGo.GetComponent<RawImage>();
            scrim.texture = TacticalTheme.LeftScrimTexture;
            scrim.color = Color.white;
            scrim.raycastTarget = false;
            RectTransform srt = scrim.rectTransform;
            srt.anchorMin = new Vector2(0f, 0f);
            srt.anchorMax = new Vector2(0f, 1f);
            srt.pivot = new Vector2(0f, 0.5f);
            srt.anchoredPosition = Vector2.zero;
            srt.sizeDelta = new Vector2(420f, 0f);

            // --- 1. TOP FRAMELESS BAR ---
            Text crumb = TacticalTheme.CreateText(vp, "КАРТОЧКА ОПЕРАТИВНИКА", 11, TacticalTheme.AccentGold, TextAnchor.MiddleLeft, bold: true);
            TacticalTheme.Place(crumb.rectTransform, new Vector2(0f, 1f), new Vector2(36f, -18f), new Vector2(180f, 16f));

            Text csTitle = TacticalTheme.CreateText(vp, p.Callsign, 28, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, bold: true);
            TacticalTheme.Place(csTitle.rectTransform, new Vector2(0f, 1f), new Vector2(36f, -36f), new Vector2(340f, 34f));

            Button teamBtn = TacticalTheme.CreateButton(vp,
                p.Team == 0 ? "АЛЬФА · СИНИЕ" : "БРАВО · КРАСНЫЕ",
                TacticalButtonStyle.Ghost, () =>
                {
                    PushOperatorUndo(p);
                    p.Team = p.Team == 0 ? 1 : 0;
                    sys.Save();
                    studio.SyncProfile(p, forceRebuild: true);
                    RebuildContent();
                }, 10, bold: true, customTextColor: p.Team == 0 ? TacticalTheme.AccentEyeBlue : TacticalTheme.AccentWarning);
            TacticalTheme.Place((RectTransform)teamBtn.transform, new Vector2(0f, 1f), new Vector2(36f, -74f), new Vector2(132f, 24f));

            Button csCycleBtn = TacticalTheme.CreateButton(vp, "СМЕНИТЬ ПОЗЫВНОЙ", TacticalButtonStyle.Ghost, () =>
            {
                PushOperatorUndo(p);
                int idx = Array.FindIndex(CallsignPresets, x => string.Equals(x, p.Callsign, StringComparison.OrdinalIgnoreCase));
                p.Callsign = CallsignPresets[(idx + 1) % CallsignPresets.Length];
                sys.Save();
                RebuildContent();
            }, 10);
            TacticalTheme.Place((RectTransform)csCycleBtn.transform, new Vector2(0f, 1f), new Vector2(174f, -74f), new Vector2(138f, 24f));

            // Top-right action strip matching OPERATOR reference ("Inventory | Presets | Weapon Bench | Done | Photo")
            float rx = -32f;
            Button photoBtn = TacticalTheme.CreateButton(vp, "ФОТО [SPACE]", TacticalButtonStyle.Ghost, () =>
            {
                hideUiOverlay = true;
                RebuildContent();
            }, 10);
            TacticalTheme.Place((RectTransform)photoBtn.transform, new Vector2(1f, 1f), new Vector2(rx, -28f), new Vector2(108f, 32f));
            rx -= 116f;

            string doneLbl = inBattle ? "В БОЙ [F10]" : "ГОТОВО";
            Button doneBtn = TacticalTheme.CreateButton(vp, doneLbl, TacticalButtonStyle.PrimaryOrange, () =>
            {
                sys.Save();
                if (inBattle)
                {
                    HideInternal();
                    sys.SpawnAndPossessOperator();
                }
                else
                {
                    SetToast($"Сохранено: {p.Callsign}");
                    HideInternal();
                }
            }, 12, bold: true);
            TacticalTheme.Place((RectTransform)doneBtn.transform, new Vector2(1f, 1f), new Vector2(rx, -28f), new Vector2(118f, 32f));
            rx -= 126f;

            Button benchBtn = TacticalTheme.CreateButton(vp, "ВЕРСТАК ОРУЖИЯ ▸", TacticalButtonStyle.Selected, () =>
            {
                activeTab = 2;
                openOpDrawerSlot = null;
                opSubCustomizeOpen = false;
                opIsolatedMode = false;
                hoveredOpSlot = null;
                studio.SetMode(StudioPreviewMode.Weapon, resetCamera: true);
                RebuildContent();
            }, 11, bold: true);
            TacticalTheme.Place((RectTransform)benchBtn.transform, new Vector2(1f, 1f), new Vector2(rx, -28f), new Vector2(158f, 32f));
            rx -= 166f;

            Button presetsBtn = TacticalTheme.CreateButton(vp, "ПРЕСЕТЫ", TacticalButtonStyle.Ghost, () =>
            {
                activeTab = 4;
                openOpDrawerSlot = null;
                studio.SetMode(StudioPreviewMode.Weapon, resetCamera: true);
                RebuildContent();
            }, 11);
            TacticalTheme.Place((RectTransform)presetsBtn.transform, new Vector2(1f, 1f), new Vector2(rx, -28f), new Vector2(92f, 32f));
            rx -= 100f;

            Button invBtn = TacticalTheme.CreateButton(vp, "СНАРЯЖЕНИЕ", TacticalButtonStyle.Ghost, () =>
            {
                activeTab = 3;
                openOpDrawerSlot = null;
                studio.SetMode(StudioPreviewMode.Operator, resetCamera: true);
                RebuildContent();
            }, 11);
            TacticalTheme.Place((RectTransform)invBtn.transform, new Vector2(1f, 1f), new Vector2(rx, -28f), new Vector2(114f, 32f));

            // --- 2. 2D↔3D DASHED HIGHLIGHT FRAME OVER OPERATOR ZONE ---
            BuildOperatorZoneHighlightWidget(vp, p);

            // --- 3. LEVEL 1 LEFT FRAMELESS 12-SLOT LIST (or hidden when bottom drawer is open) ---
            if (!openOpDrawerSlot.HasValue)
            {
                BuildOperatorLeftSlotList(vp, p, sys, wDef);
                TacticalTheme.CreateKeycapLegend(vp,
                    new[] { "ЛКМ", "Вращать", "КОЛЕСО", "Зум", "СКМ", "Сдвиг", "ПРОБЕЛ", "Фото" },
                    new Vector2(0f, 18f));
            }
            else
            {
                // --- 4. LEVEL 2 FULL-WIDTH TRANSLUCENT BOTTOM DRAWER (#16160F 86%) ---
                BuildOperatorBottomDrawer(vp, openOpDrawerSlot.Value, p, sys, wDef);
            }
        }

        private void BuildOperatorLeftSlotList(RectTransform vp, OperatorProfile p, OperatorLoadoutSystem sys, WeaponDef wDef)
        {
            const float listW = 348f;
            float topY = -136f;
            Text slotHeading = TacticalTheme.CreateText(vp, "ЯЧЕЙКА", 10, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, true);
            TacticalTheme.Place(slotHeading.rectTransform, new Vector2(0f, 1f), new Vector2(40f, -112f), new Vector2(136f, 16f));
            Text valueHeading = TacticalTheme.CreateText(vp, "СНАРЯЖЕНО", 10, TacticalTheme.TextSecondary, TextAnchor.MiddleRight, true);
            TacticalTheme.Place(valueHeading.rectTransform, new Vector2(0f, 1f), new Vector2(212f, -112f), new Vector2(160f, 16f));
            float rowH = Screen.height <= 640 ? 33f : 38f;
            float stepY = rowH + 2f;

            var slots = OperatorLoadoutModel.SlotCatalog;
            for (int i = 0; i < slots.Length; i++)
            {
                OperatorSlotMeta meta = slots[i];
                bool isHov = hoveredOpSlot.HasValue && hoveredOpSlot.Value == meta.Id;
                string curVal = OperatorLoadoutModel.GetSlotValueLabel(p, meta.Id);

                var rowGo = new GameObject("OpSlot_" + meta.Code, typeof(RectTransform), typeof(Image), typeof(Button));
                rowGo.transform.SetParent(vp, false);
                RectTransform rt = (RectTransform)rowGo.transform;
                TacticalTheme.Place(rt, new Vector2(0f, 1f), new Vector2(32f, topY - i * stepY), new Vector2(listW, rowH));

                Image bg = rowGo.GetComponent<Image>();
                bg.sprite = TacticalTheme.WhiteSprite;
                bg.color = isHov ? TacticalTheme.BgHover : TacticalTheme.BgCardTranslucent;

                // Ultra-thin bottom hairline divider (frameless OPERATOR feel!)
                Image under = TacticalTheme.CreateHairline(rt, "Rule", isHov ? TacticalTheme.AccentGold : TacticalTheme.BorderHairline);
                under.rectTransform.anchorMin = new Vector2(0f, 0f);
                under.rectTransform.anchorMax = new Vector2(1f, 0f);
                under.rectTransform.pivot = new Vector2(0.5f, 0f);
                under.rectTransform.sizeDelta = new Vector2(0f, isHov ? 1.5f : 1f);

                Text codeTxt = TacticalTheme.CreateText(rt, meta.Code, 10, TacticalTheme.TextMuted, TextAnchor.MiddleLeft, true);
                TacticalTheme.Place(codeTxt.rectTransform, new Vector2(0f, 0.5f), new Vector2(8f, 0f), new Vector2(36f, rowH));
                Text nameTxt = TacticalTheme.CreateText(rt, meta.NameRu, 13, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
                nameTxt.resizeTextForBestFit = true;
                nameTxt.resizeTextMinSize = 11;
                nameTxt.resizeTextMaxSize = 13;
                TacticalTheme.Place(nameTxt.rectTransform, new Vector2(0f, 0.5f), new Vector2(48f, 0f), new Vector2(124f, rowH));
                Text valTxt = TacticalTheme.CreateText(rt, Truncate(curVal, 23), 12, TacticalTheme.TextSecondary, TextAnchor.MiddleRight, false);
                TacticalTheme.Place(valTxt.rectTransform, new Vector2(1f, 0.5f), new Vector2(-8f, 0f), new Vector2(160f, rowH));

                OperatorSlotId captured = meta.Id;
                Button btn = rowGo.GetComponent<Button>();
                btn.transition = Selectable.Transition.None;
                btn.onClick.AddListener(() =>
                {
                    try { UISound.Click(); } catch (Exception ex) { Diagnostics.ModDiagnostics.LogCaught("OperatorStudio.ClickSlot", ex); }
                    openOpDrawerSlot = captured;
                    hoveredOpSlot = captured;
                    opSubCustomizeOpen = false;
                    opSearchQuery = "";
                    studio.FocusOperatorZone(captured, opIsolatedMode);
                    RebuildContent();
                });

                SlotHoverRelay hr = rowGo.AddComponent<SlotHoverRelay>();
                hr.OnEnter = () =>
                {
                    hoveredOpSlot = captured;
                    bg.color = TacticalTheme.BgHover;
                    under.color = TacticalTheme.AccentGold;
                    under.rectTransform.sizeDelta = new Vector2(0f, 1.5f);
                    UpdateOperatorZoneHighlight();
                };
                hr.OnExit = () =>
                {
                    if (hoveredOpSlot.HasValue && hoveredOpSlot.Value == captured) hoveredOpSlot = null;
                    bg.color = TacticalTheme.BgCardTranslucent;
                    under.color = TacticalTheme.BorderHairline;
                    under.rectTransform.sizeDelta = new Vector2(0f, 1f);
                    UpdateOperatorZoneHighlight();
                };
            }

            // Bottom Gear Weight & Armor summary (exact OPERATOR readout)
            float footerY = topY - slots.Length * stepY - 12f;
            float gearKg = OperatorLoadoutModel.EvaluateGearWeightKg(p, currentStats.TotalMassKg);

            Image sep = TacticalTheme.CreateHairline(vp, "WeightSep", TacticalTheme.AccentGoldDim);
            TacticalTheme.Place(sep.rectTransform, new Vector2(0f, 1f), new Vector2(32f, footerY), new Vector2(listW, 1f));

            Text wtLbl = TacticalTheme.CreateText(vp, "ВЕС СНАРЯЖЕНИЯ", 10, TacticalTheme.TextMuted, TextAnchor.MiddleLeft, bold: true);
            TacticalTheme.Place(wtLbl.rectTransform, new Vector2(0f, 1f), new Vector2(36f, footerY - 8f), new Vector2(180f, 16f));

            Text wtVal = TacticalTheme.CreateText(vp, $"{gearKg:0.0} КГ", 16, TacticalTheme.AccentGoldHot, TextAnchor.MiddleRight, bold: true);
            TacticalTheme.Place(wtVal.rectTransform, new Vector2(0f, 1f), new Vector2(216f, footerY - 8f), new Vector2(162f, 20f));

            Text hpLbl = TacticalTheme.CreateText(vp, $"БРОНЯ: {currentStats.EffectiveMaxHp:0} HP  ·  СКОР.: {Mathf.RoundToInt(currentStats.MoveSpeedMult * 100f)}%", 10, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false);
            TacticalTheme.Place(hpLbl.rectTransform, new Vector2(0f, 1f), new Vector2(36f, footerY - 30f), new Vector2(listW, 16f));
        }

        private void BuildOperatorZoneHighlightWidget(RectTransform vp, OperatorProfile p)
        {
            var frameGo = new GameObject("OpZoneHighlight", typeof(RectTransform), typeof(Image));
            frameGo.transform.SetParent(vp, false);
            Image frameImg = frameGo.GetComponent<Image>();
            frameImg.sprite = TacticalTheme.DashedBorderSprite;
            frameImg.type = Image.Type.Sliced;
            frameImg.color = TacticalTheme.AccentGoldHot;
            frameImg.raycastTarget = false;
            opHighlightFrameRt = frameImg.rectTransform;
            opHighlightFrameRt.anchorMin = opHighlightFrameRt.anchorMax = opHighlightFrameRt.pivot = new Vector2(0.5f, 0.5f);

            Image tagBg = TacticalTheme.CreatePanel(vp, "OpZoneTag", TacticalTheme.AccentGoldHot, null, raycast: false);
            opHighlightTagRt = tagBg.rectTransform;
            opHighlightTagRt.anchorMin = opHighlightTagRt.anchorMax = opHighlightTagRt.pivot = new Vector2(0f, 0f);
            opHighlightTagRt.sizeDelta = new Vector2(180f, 22f);
            opHighlightTagTxt = TacticalTheme.CreateText(tagBg.transform, "", 10, TacticalTheme.TextOnGold, TextAnchor.MiddleCenter, bold: true);
            TacticalTheme.Fill(opHighlightTagTxt.rectTransform, 6f, 0f, 6f, 0f);

            UpdateOperatorZoneHighlight();
        }

        private void UpdateOperatorZoneHighlight()
        {
            if (opHighlightFrameRt == null || opHighlightTagRt == null || studio == null || viewportRt == null) return;
            // Hide 2D↔3D highlight bracket whenever the bottom drawer is open so it never bleeds over drawer cards.
            bool show = activeTab == 0 && !hideUiOverlay && !openOpDrawerSlot.HasValue && hoveredOpSlot.HasValue
                && studio.Mode == StudioPreviewMode.Operator && !opIsolatedMode;
            Vector2 min01 = Vector2.zero, max01 = Vector2.zero;
            if (show) show = studio.TryGetOperatorZoneViewportRect(hoveredOpSlot.Value, out min01, out max01);

            opHighlightFrameRt.gameObject.SetActive(show);
            opHighlightTagRt.gameObject.SetActive(show);
            if (!show) return;

            Rect vr = viewportRt.rect;
            float vw = vr.width > 100f ? vr.width : RefW;
            float vh = vr.height > 100f ? vr.height : RefH;
            float pad = 10f;
            float x0 = (min01.x - 0.5f) * vw - pad;
            float y0 = (min01.y - 0.5f) * vh - pad;
            float w = Mathf.Max(54f, (max01.x - min01.x) * vw + pad * 2f);
            float h = Mathf.Max(42f, (max01.y - min01.y) * vh + pad * 2f);
            float cx = x0 + w * 0.5f;
            float cy = y0 + h * 0.5f;

            opHighlightFrameRt.anchoredPosition = new Vector2(cx, cy);
            opHighlightFrameRt.sizeDelta = new Vector2(w, h);

            OperatorSlotMeta meta = OperatorLoadoutModel.SlotCatalog[(int)hoveredOpSlot.Value];
            opHighlightTagTxt.text = $"{meta.IndexLabel} · {meta.NameRu.ToUpperInvariant()}";
            opHighlightTagRt.anchoredPosition = new Vector2(cx - w * 0.5f, cy + h * 0.5f + 2f);
            opHighlightTagRt.sizeDelta = new Vector2(Mathf.Max(118f, opHighlightTagTxt.text.Length * 7.8f + 16f), 20f);
        }

        private void BuildOperatorBottomDrawer(RectTransform vp, OperatorSlotId slot, OperatorProfile p, OperatorLoadoutSystem sys, WeaponDef wDef)
        {
            OperatorSlotMeta meta = OperatorLoadoutModel.SlotCatalog[(int)slot];
            float drawerH = Screen.height <= 640 ? 236f : 276f;

            Image drawer = TacticalTheme.CreatePanel(vp, "OpBottomDrawer", TacticalTheme.BgPanelSoft, null, raycast: true);
            RectTransform drt = drawer.rectTransform;
            drt.anchorMin = new Vector2(0f, 0f);
            drt.anchorMax = new Vector2(1f, 0f);
            drt.pivot = new Vector2(0.5f, 0f);
            drt.anchoredPosition = Vector2.zero;
            drt.sizeDelta = new Vector2(0f, drawerH);
            drawer.gameObject.AddComponent<TacticalCanvasFade>();

            Image topRule = TacticalTheme.CreateHairline(drawer.transform, "TopGoldRule", TacticalTheme.AccentGold);
            topRule.rectTransform.anchorMin = new Vector2(0f, 1f);
            topRule.rectTransform.anchorMax = new Vector2(1f, 1f);
            topRule.rectTransform.pivot = new Vector2(0.5f, 1f);
            topRule.rectTransform.sizeDelta = new Vector2(0f, 1.5f);

            // Header bar (height 44px)
            Button backBtn = TacticalTheme.CreateButton(drawer.transform, "← НАЗАД", TacticalButtonStyle.Ghost, () =>
            {
                if (opSubCustomizeOpen) { opSubCustomizeOpen = false; }
                else { openOpDrawerSlot = null; opIsolatedMode = false; hoveredOpSlot = null; studio.FocusOperatorZone(null, false); }
                RebuildContent();
            }, 11, bold: true);
            TacticalTheme.Place((RectTransform)backBtn.transform, new Vector2(0f, 1f), new Vector2(20f, -8f), new Vector2(96f, 28f));

            string hdrLabel = opSubCustomizeOpen
                ? $"{meta.IndexLabel} · ОБВЕС: {meta.NameRu.ToUpperInvariant()}"
                : $"{meta.IndexLabel} · {meta.NameRu.ToUpperInvariant()}";
            Text hdrTxt = TacticalTheme.CreateText(drawer.transform, hdrLabel, 15, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, bold: true);
            TacticalTheme.Place(hdrTxt.rectTransform, new Vector2(0f, 1f), new Vector2(128f, -8f), new Vector2(360f, 28f));

            // Search box (when browsing Level-2 items)
            if (!opSubCustomizeOpen)
            {
                InputField search = TacticalTheme.CreateInputField(drawer.transform, opSearchQuery, "Поиск...", 210f, 26f, 11);
                TacticalTheme.Place((RectTransform)search.transform, new Vector2(0f, 1f), new Vector2(458f, -9f), new Vector2(210f, 26f));
                search.onEndEdit.AddListener(val =>
                {
                    opSearchQuery = val ?? "";
                    RebuildContent();
                });
            }

            // Right header controls: Undo + Isolated | On Character (crisp Secondary contrast)
            Button isoBtn = TacticalTheme.CreateButton(drawer.transform,
                opIsolatedMode ? "НА БОЙЦЕ" : "ИЗОЛИРОВАННО",
                opIsolatedMode ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary,
                () =>
                {
                    opIsolatedMode = !opIsolatedMode;
                    studio.FocusOperatorZone(slot, opIsolatedMode);
                    RebuildContent();
                }, 11, bold: true);
            TacticalTheme.Place((RectTransform)isoBtn.transform, new Vector2(1f, 1f), new Vector2(-20f, -8f), new Vector2(140f, 28f));

            Button undoBtn = TacticalTheme.CreateButton(drawer.transform,
                opUndoStack.Count > 0 ? $"← ОТМЕНА ({opUndoStack.Count})" : "← ОТМЕНА",
                TacticalButtonStyle.Secondary,
                () => PopOperatorUndo(sys), 11);
            TacticalTheme.Place((RectTransform)undoBtn.transform, new Vector2(1f, 1f), new Vector2(-168f, -8f), new Vector2(122f, 28f));

            Image hSep = TacticalTheme.CreateHairline(drawer.transform, "HdrRule", TacticalTheme.BorderHairline);
            hSep.rectTransform.anchorMin = new Vector2(0f, 1f);
            hSep.rectTransform.anchorMax = new Vector2(1f, 1f);
            hSep.rectTransform.pivot = new Vector2(0.5f, 1f);
            hSep.rectTransform.anchoredPosition = new Vector2(0f, -44f);
            hSep.rectTransform.sizeDelta = new Vector2(0f, 1f);

            // Content: Level 3 sub-customization OR Level 2 item cards + right Colour/Camo swatches
            float rightColW = (meta.SupportsColor || meta.SupportsSubCustomize) && !opSubCustomizeOpen ? 310f : 0f;

            if (opSubCustomizeOpen)
            {
                BuildOperatorLevel3SubCustomize(drawer.transform, slot, p, sys, drawerH - 54f);
                return;
            }

            // Horizontal item card strip
            string[] options = OperatorLoadoutModel.GetSlotOptions(slot);
            int curIdx = OperatorLoadoutModel.GetSlotValue(p, slot);
            string q = (opSearchQuery ?? "").Trim();

            float cardX = 24f;
            float cardW = 192f;
            float cardH = drawerH - 76f;
            float cardY = -58f;

            for (int i = 0; i < options.Length; i++)
            {
                string optName = options[i];
                if (q.Length > 0 && optName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;

                int capturedIdx = i;
                bool sel = i == curIdx;

                var cGo = new GameObject("OpItemCard_" + i, typeof(RectTransform), typeof(Image), typeof(Button));
                cGo.transform.SetParent(drawer.transform, false);
                RectTransform crt = (RectTransform)cGo.transform;
                TacticalTheme.Place(crt, new Vector2(0f, 1f), new Vector2(cardX, cardY), new Vector2(cardW, cardH));

                Image cbg = cGo.GetComponent<Image>();
                cbg.sprite = TacticalTheme.WhiteSprite;
                cbg.color = sel ? TacticalTheme.BgSelected : TacticalTheme.BgCard;
                TacticalTheme.AddBorder(crt, sel ? TacticalTheme.AccentGold : TacticalTheme.BorderSubtle);

                // Styled visual well with top accent rule, category subtitle & code badge
                Image well = TacticalTheme.CreatePanel(crt, "Well", TacticalTheme.BgThumbWell, sel ? TacticalTheme.AccentGoldDim : TacticalTheme.BorderHairline, raycast: false);
                TacticalTheme.Place(well.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -10f), new Vector2(cardW - 20f, cardH - 76f));
                Image wellRule = TacticalTheme.CreateHairline(well.transform, "WellAccent", sel ? TacticalTheme.AccentGoldHot : TacticalTheme.AccentBrassDim);
                wellRule.rectTransform.anchorMin = new Vector2(0f, 1f);
                wellRule.rectTransform.anchorMax = new Vector2(1f, 1f);
                wellRule.rectTransform.pivot = new Vector2(0.5f, 1f);
                wellRule.rectTransform.sizeDelta = new Vector2(-28f, 2f);
                Color glyphColor = sel ? TacticalTheme.AccentGoldHot : TacticalTheme.TextPrimary;
                if (TryBuildCosmeticCategoryGlyph(well.transform, meta.Code, glyphColor))
                {
                    Text category = TacticalTheme.CreateText(well.transform, "СХЕМА КАТЕГОРИИ · #" + (i + 1), 10, TacticalTheme.TextSecondary, TextAnchor.MiddleCenter, bold: true);
                    TacticalTheme.Place(category.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -26f), new Vector2(cardW - 32f, 16f));
                }
                else
                {
                    Text wSub = TacticalTheme.CreateText(well.transform, meta.NameRu.ToUpperInvariant(), 9, TacticalTheme.TextMuted, TextAnchor.MiddleCenter, bold: true);
                    TacticalTheme.Place(wSub.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 12f), new Vector2(cardW - 32f, 16f));
                    Text wCode = TacticalTheme.CreateText(well.transform, meta.Code + " #" + (i + 1), 17, sel ? TacticalTheme.AccentGoldHot : TacticalTheme.TextPrimary, TextAnchor.MiddleCenter, bold: true);
                    TacticalTheme.Place(wCode.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -10f), new Vector2(cardW - 32f, 24f));
                }

                Text nm = TacticalTheme.CreateText(crt, optName, 12, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, bold: sel, wrap: true);
                TacticalTheme.Place(nm.rectTransform, new Vector2(0f, 0f), new Vector2(12f, 32f), new Vector2(cardW - 24f, 32f));

                Text st = TacticalTheme.CreateText(crt, sel ? "ЭКИПИРОВАНО" : "ВЫБРАТЬ", 10, sel ? TacticalTheme.AccentGold : TacticalTheme.TextMuted, TextAnchor.MiddleLeft, bold: sel);
                TacticalTheme.Place(st.rectTransform, new Vector2(0f, 0f), new Vector2(12f, 10f), new Vector2(cardW - 24f, 16f));

                if (sel)
                {
                    Image chk = new GameObject("CornerCheck", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                    chk.transform.SetParent(crt, false);
                    chk.sprite = TacticalTheme.CornerCheckSprite;
                    chk.raycastTarget = false;
                    TacticalTheme.Place(chk.rectTransform, new Vector2(1f, 1f), Vector2.zero, new Vector2(24f, 24f));
                }

                Button cbtn = cGo.GetComponent<Button>();
                cbtn.transition = Selectable.Transition.None;
                cbtn.onClick.AddListener(() =>
                {
                    PushOperatorUndo(p);
                    OperatorLoadoutModel.SetSlotValue(p, slot, capturedIdx);
                    sys.Save();
                    studio.SyncProfile(p, forceRebuild: true);
                    RebuildContent();
                });

                cardX += cardW + 12f;
            }

            // Right side: COLOUR / CAMO 4x2 swatch grid + Level-3 Modify button
            if (rightColW > 0f)
            {
                Image vRule = TacticalTheme.CreateHairline(drawer.transform, "RightColRule", TacticalTheme.BorderHairline);
                vRule.rectTransform.anchorMin = new Vector2(1f, 0f);
                vRule.rectTransform.anchorMax = new Vector2(1f, 1f);
                vRule.rectTransform.pivot = new Vector2(1f, 0.5f);
                vRule.rectTransform.offsetMin = new Vector2(-rightColW, 12f);
                vRule.rectTransform.offsetMax = new Vector2(-rightColW + 1f, -52f);

                float rx = -rightColW + 20f;
                if (meta.SupportsColor)
                {
                    Text clHdr = TacticalTheme.CreateText(drawer.transform, "ЦВЕТ / КАМУФЛЯЖ", 10, TacticalTheme.AccentGold, TextAnchor.MiddleLeft, bold: true);
                    TacticalTheme.Place(clHdr.rectTransform, new Vector2(1f, 1f), new Vector2(rx + 180f, -58f), new Vector2(180f, 16f));
                    clHdr.rectTransform.anchorMin = clHdr.rectTransform.anchorMax = clHdr.rectTransform.pivot = new Vector2(1f, 1f);
                    clHdr.rectTransform.anchoredPosition = new Vector2(-24f, -58f);
                    clHdr.rectTransform.sizeDelta = new Vector2(rightColW - 44f, 16f);

                    int activeColor = OperatorLoadoutModel.GetSlotColor(p, slot);
                    float swW = 58f, swH = 34f, gap = 8f;
                    for (int ci = 0; ci < OperatorLoadoutModel.CamoNamesRu.Length; ci++)
                    {
                        int capturedColor = ci;
                        int col = ci % 4;
                        int row = ci / 4;
                        bool cSel = ci == activeColor;

                        Image sw = TacticalTheme.CreatePanel(drawer.transform, "Swatch_" + ci, OperatorLoadoutSystem.GetCamoPreviewColor(ci), cSel ? TacticalTheme.AccentGoldHot : TacticalTheme.BorderSubtle, raycast: true);
                        sw.rectTransform.anchorMin = sw.rectTransform.anchorMax = sw.rectTransform.pivot = new Vector2(1f, 1f);
                        sw.rectTransform.anchoredPosition = new Vector2(-24f - (3 - col) * (swW + gap), -84f - row * (swH + gap));
                        sw.rectTransform.sizeDelta = new Vector2(swW, swH);

                        if (cSel)
                        {
                            Image chk = new GameObject("SwCheck", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                            chk.transform.SetParent(sw.transform, false);
                            chk.sprite = TacticalTheme.CornerCheckSprite;
                            chk.raycastTarget = false;
                            TacticalTheme.Place(chk.rectTransform, new Vector2(1f, 1f), Vector2.zero, new Vector2(16f, 16f));
                        }

                        Button sb = sw.gameObject.AddComponent<Button>();
                        sb.transition = Selectable.Transition.None;
                        sb.onClick.AddListener(() =>
                        {
                            PushOperatorUndo(p);
                            OperatorLoadoutModel.SetSlotColor(p, slot, capturedColor);
                            sys.Save();
                            studio.SyncProfile(p, forceRebuild: true);
                            RebuildContent();
                        });
                    }
                }

                if (meta.SupportsSubCustomize)
                {
                    Button modSub = TacticalTheme.CreateButton(drawer.transform, "⚙  НАСТРОИТЬ ОБВЕС", TacticalButtonStyle.PrimaryOrange, () =>
                    {
                        opSubCustomizeOpen = true;
                        RebuildContent();
                    }, 11, bold: true);
                    RectTransform mrt = (RectTransform)modSub.transform;
                    mrt.anchorMin = mrt.anchorMax = mrt.pivot = new Vector2(1f, 0f);
                    mrt.anchoredPosition = new Vector2(-24f, 20f);
                    mrt.sizeDelta = new Vector2(rightColW - 44f, 38f);
                }
            }
        }

        // Category pictograms only: no simulated option thumbnail or preview/profile mutation.
        // Fixed masks share the existing white UI sprite; every generated rectangle is non-raycast.
        private static bool TryBuildCosmeticCategoryGlyph(Transform parent, string code, Color color)
        {
            string[] rows;
            switch (code)
            {
                case "FCE": rows = new[] { "....####....", "...######...", "..########..", "..##.##.##..", "..########..", "...##..##...", "...######...", "....####....", "..########..", ".##########." }; break;
                case "EYE": rows = new[] { "............", "............", "#####..#####", "#...#..#...#", "#...####...#", "#...####...#", "#...#..#...#", "#####..#####", "............", "............" }; break;
                case "GLV": rows = new[] { "...#........", ".#.#.#.#....", ".#######....", ".########.#.", ".##########.", "..########..", "...######...", "...######...", "...######...", "...######..." }; break;
                case "PNT": rows = new[] { "..########..", "..########..", "..###..###..", "..###..###..", "..###..###..", "..###..###..", "..###..###..", "..###..###..", ".####..####.", ".####..####." }; break;
                case "HLM": rows = new[] { "....####....", "...######...", "..########..", ".##########.", ".##########.", ".##########.", "############", "............", "............", "............" }; break;
                default: return false;
            }

            const float cell = 4f;
            const float centerY = 8f;
            for (int y = 0; y < rows.Length; y++)
            {
                string row = rows[y];
                int x = 0;
                while (x < row.Length)
                {
                    if (row[x] != '#') { x++; continue; }
                    int start = x;
                    while (x < row.Length && row[x] == '#') x++;
                    // Merge identical vertical runs into one rectangle to reduce UI objects.
                    if (y > 0 && CosmeticGlyphHasRun(rows[y - 1], start, x)) continue;
                    int height = 1;
                    while (y + height < rows.Length && CosmeticGlyphHasRun(rows[y + height], start, x)) height++;
                    float width = x - start;
                    Image bar = TacticalTheme.CreateHairline(parent, "CategoryGlyph_" + y + "_" + start, color);
                    TacticalTheme.Place(bar.rectTransform, new Vector2(0.5f, 0.5f),
                        new Vector2((start + width * 0.5f - row.Length * 0.5f) * cell,
                            centerY + (rows.Length * 0.5f - y - height * 0.5f) * cell),
                        new Vector2(width * cell, height * cell));
                }
            }
            return true;
        }

        private static bool CosmeticGlyphHasRun(string row, int start, int end)
        {
            if ((start > 0 && row[start - 1] == '#') || (end < row.Length && row[end] == '#')) return false;
            for (int x = start; x < end; x++)
                if (row[x] != '#') return false;
            return true;
        }

        private void BuildOperatorLevel3SubCustomize(Transform parent, OperatorSlotId slot, OperatorProfile p, OperatorLoadoutSystem sys, float availH)
        {
            float x = 24f;
            float y = -62f;

            if (slot == OperatorSlotId.Vest)
            {
                Text pHdr = TacticalTheme.CreateText(parent, "ПОДСУМКИ ПЛИТНИКА", 10, TacticalTheme.AccentGold, TextAnchor.MiddleLeft, bold: true);
                TacticalTheme.Place(pHdr.rectTransform, new Vector2(0f, 1f), new Vector2(x, y), new Vector2(260f, 16f));
                for (int i = 0; i < OperatorLoadoutModel.VestPouchPresetNamesRu.Length; i++)
                {
                    int idx = i;
                    bool sel = p.VestPouchPreset == i;
                    Button b = TacticalTheme.CreateButton(parent, OperatorLoadoutModel.VestPouchPresetNamesRu[i],
                        sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                        {
                            PushOperatorUndo(p);
                            p.VestPouchPreset = idx;
                            sys.Save();
                            studio.SyncProfile(p, forceRebuild: true);
                            RebuildContent();
                        }, 11, bold: sel);
                    TacticalTheme.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(x + i * 168f, y - 24f), new Vector2(160f, 40f));
                }

                float ty = y - 84f;
                Text mHdr = TacticalTheme.CreateText(parent, "МОДУЛИ НА ГРУДИ (ЖИВОЕ 3D)", 10, TacticalTheme.AccentGold, TextAnchor.MiddleLeft, bold: true);
                TacticalTheme.Place(mHdr.rectTransform, new Vector2(0f, 1f), new Vector2(x, ty), new Vector2(360f, 16f));

                AddLevel3TogglePill(parent, x, ty - 24f, 290f, "Нагрудный телефон ATAK", p.HasChestPhone, v => { PushOperatorUndo(p); p.HasChestPhone = v; sys.Save(); studio.SyncProfile(p, true); RebuildContent(); });
                AddLevel3TogglePill(parent, x + 306f, ty - 24f, 290f, "Рация PRC-152 + антенна", p.HasChestRadio, v => { PushOperatorUndo(p); p.HasChestRadio = v; sys.Save(); studio.SyncProfile(p, true); RebuildContent(); });
                AddLevel3TogglePill(parent, x + 612f, ty - 24f, 290f, "Аптечка IFAK (крас. крест)", p.HasIfakPouch, v => { PushOperatorUndo(p); p.HasIfakPouch = v; sys.Save(); studio.SyncProfile(p, true); RebuildContent(); });

                // Right-hand live vest summary card so Level-3 drawer feels balanced
                int activeMods = (p.HasChestPhone ? 1 : 0) + (p.HasChestRadio ? 1 : 0) + (p.HasIfakPouch ? 1 : 0);
                float gearKg = OperatorLoadoutModel.EvaluateGearWeightKg(p, currentStats.TotalMassKg);
                Image sumCard = TacticalTheme.CreatePanel(parent, "VestSummaryCard", TacticalTheme.BgCard, TacticalTheme.AccentGoldDim, raycast: false);
                sumCard.rectTransform.anchorMin = sumCard.rectTransform.anchorMax = sumCard.rectTransform.pivot = new Vector2(1f, 1f);
                sumCard.rectTransform.anchoredPosition = new Vector2(-24f, -64f);
                sumCard.rectTransform.sizeDelta = new Vector2(268f, 146f);
                Text sh = TacticalTheme.CreateText(sumCard.transform, "СВОДКА БРОНЕЖИЛЕТА", 10, TacticalTheme.AccentGold, TextAnchor.MiddleLeft, bold: true);
                TacticalTheme.Place(sh.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -12f), new Vector2(240f, 16f));
                Text sm1 = TacticalTheme.CreateText(sumCard.transform, $"Бронезащита: {currentStats.EffectiveMaxHp:0} HP", 12, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, bold: true);
                TacticalTheme.Place(sm1.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -40f), new Vector2(240f, 20f));
                Text sm2 = TacticalTheme.CreateText(sumCard.transform, $"Модули на груди: {activeMods} / 3", 12, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft);
                TacticalTheme.Place(sm2.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -66f), new Vector2(240f, 20f));
                Text sm3 = TacticalTheme.CreateText(sumCard.transform, $"Вес комплекта: {gearKg:0.0} кг", 12, TacticalTheme.AccentGoldHot, TextAnchor.MiddleLeft, bold: true);
                TacticalTheme.Place(sm3.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -92f), new Vector2(240f, 20f));
                Text sm4 = TacticalTheme.CreateText(sumCard.transform, $"Скорость: {Mathf.RoundToInt(currentStats.MoveSpeedMult * 100f)}%", 11, TacticalTheme.TextMuted, TextAnchor.MiddleLeft);
                TacticalTheme.Place(sm4.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -116f), new Vector2(240f, 18f));
            }
            else if (slot == OperatorSlotId.Helmet)
            {
                AddLevel3TogglePill(parent, x, y - 16f, 300f, "ПНВ Gen-3 на кронштейне [F4]", p.HasNvg, v => { PushOperatorUndo(p); p.HasNvg = v; sys.Save(); studio.SyncProfile(p, true); RebuildContent(); });
            }
            else if (slot == OperatorSlotId.Backpack)
            {
                AddLevel3TogglePill(parent, x, y - 16f, 290f, "FPV-дрон камикадзе [Alt+K]", p.HasFpvDrone, v => { PushOperatorUndo(p); p.HasFpvDrone = v; sys.Save(); studio.SyncProfile(p, true); RebuildContent(); });
                AddLevel3TogglePill(parent, x + 306f, y - 16f, 290f, "ПТРК Корнет-М [Alt+L]", p.HasAtgm, v => { PushOperatorUndo(p); p.HasAtgm = v; sys.Save(); studio.SyncProfile(p, true); RebuildContent(); });
                AddLevel3TogglePill(parent, x + 612f, y - 16f, 290f, "Штурмовой щит [F3]", p.HasRiotShield, v => { PushOperatorUndo(p); p.HasRiotShield = v; sys.Save(); studio.SyncProfile(p, true); RebuildContent(); });
            }
        }

        private void AddLevel3TogglePill(Transform parent, float x, float y, float w, string label, bool isOn, Action<bool> onChanged)
        {
            Image box = TacticalTheme.CreatePanel(parent, "SubMod_" + label, isOn ? TacticalTheme.BgSelected : TacticalTheme.BgCard, isOn ? TacticalTheme.AccentGold : TacticalTheme.BorderSubtle, raycast: true);
            TacticalTheme.Place(box.rectTransform, new Vector2(0f, 1f), new Vector2(x, y), new Vector2(w, 52f));
            Text lbl = TacticalTheme.CreateText(box.transform, label, 12, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, bold: isOn);
            TacticalTheme.Place(lbl.rectTransform, new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(w - 72f, 34f));
            Button sw = TacticalTheme.CreateCompactSwitch(box.transform, isOn, onChanged);
            TacticalTheme.Place((RectTransform)sw.transform, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(44f, 22f));
        }
    }
}
