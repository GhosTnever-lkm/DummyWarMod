using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DummyWarMod.UI
{
    /// <summary>
    /// Unified Full-Screen Tactical Hub (Escape from Tarkov / Arena Breakout: Infinite visual architecture):
    /// - Tab 0: Боец (3D Operator &amp; Uniform/Armor Customization)
    /// - Tab 1: Склад / Оружие (Armory Weapon Catalog + Live 3D Showcase)
    /// - Tab 2: Оружейная (Full-Screen 3D Gunsmith with 3D attachment thumbnails, 10 real categories,
    ///          1px leader callouts, 8 live telemetry bars, build codes, builds dropdown &amp; Hide-UI inspection)
    /// - Tab 3: Снаряжение (Tactical Gear &amp; Grenades with 3D Operator preview)
    /// - Tab 4: Сборки (5 Operator Profiles, Presets &amp; Build Code Manager)
    /// </summary>
    public sealed partial class OperatorLoadoutUI : MonoBehaviour
    {
        public static OperatorLoadoutUI Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.rootCanvas != null && Instance.rootCanvas.gameObject.activeSelf;

        internal const float RefW = 1920f;
        internal const float RefH = 1080f;
        internal const float DockH = 54f;
        internal const float LeftPanelW = 420f;
        internal const float Rad2Deg = 57.2957795f;

        // Catalog-specific presentation scale: the native CanvasScaler blends width/height equally.
        // Leave every other tab and the full-resolution catalog on the original geometry.
        private static float CatalogCanvasScale => Mathf.Sqrt(
            Mathf.Max(1f, Screen.width) / RefW * (Mathf.Max(1f, Screen.height) / RefH));
        private bool UseCompactCatalog => activeTab == 1 && CatalogCanvasScale < .85f;
        private int CatalogFont(int standardSize, float minScreenPixels) => UseCompactCatalog
            ? Mathf.Max(standardSize, Mathf.CeilToInt(minScreenPixels / Mathf.Max(.35f, CatalogCanvasScale)))
            : standardSize;
        private float SidebarLayoutWidth => UseCompactCatalog
            ? Mathf.Min(Mathf.Clamp(320f / Mathf.Max(.35f, CatalogCanvasScale), 480f, 640f),
                Mathf.Max(LeftPanelW, Screen.width * .44f / Mathf.Max(.35f, CatalogCanvasScale)))
            : LeftPanelW;
        private float DockLayoutHeight => UseCompactCatalog
            ? Mathf.Max(DockH, 42f / Mathf.Max(.35f, CatalogCanvasScale))
            : DockH;

        internal static readonly string[] CallsignPresets =
        {
            "ПРИЗРАК-01", "ТЕНЬ-02", "СОКОЛ-03", "МОЛОТ-04", "БАСТИОН-05",
            "АЛЬФА-1", "ВАРЯГ-07", "БЕРКУТ-09", "ШТОРМ-11"
        };

        internal static readonly string[] ThermalPaletteNamesRu =
        {
            "Белый горячий",
            "Чёрный горячий",
            "Янтарный"
        };

        internal static readonly string[] WeaponFilterLabels =
        {
            "Все", "Автомат", "ПП", "Снайп.", "Пулем.", "Дроб."
        };

        internal static readonly string[] SlotTitlesRu =
        {
            "Прицел",          // 0 Optic
            "Дульник",         // 1 Muzzle
            "Рукоятка",        // 2 Grip
            "ЛЦУ",             // 3 Laser
            "Фонарь",          // 4 Flashlight
            "Магазин",         // 5 MagAmmo
            "Окраска",         // 6 Finish
            "Ствол",           // 7 Barrel
            "Приклад",         // 8 Stock
            "Цевьё",           // 9 Handguard
            "Аксессуар"        // 10 Accessory
        };

        internal static readonly string[] SlotCategoryHeaderRu =
        {
            "ПРИЦЕЛЫ И ОПТИКА",
            "ДУЛЬНЫЕ УСТРОЙСТВА",
            "ПОДСТВОЛЬНЫЕ РУКОЯТКИ И СОШКИ",
            "ТАКТИЧЕСКИЕ ЛЦУ",
            "ТАКТИЧЕСКИЕ ФОНАРИ",
            "МАГАЗИНЫ И БОЕПРИПАСЫ",
            "ПОКРЫТИЕ И ОКРАСКА",
            "СТВОЛЫ",
            "ПРИКЛАДЫ",
            "ЦЕВЬЯ И НАПРАВЛЯЮЩИЕ",
            "АКСЕССУАРЫ"
        };

        internal sealed class FloatingCalloutWidget
        {
            public GunsmithSlot Slot;
            public RectTransform PillRt;
            public RectTransform DotRt;
            public RectTransform LineRt;
            public Image PillBg;
            public Image BorderImg;
            public Image LineImg;
            public Text TitleTxt;
            public Text ValueTxt;
            public bool IsTopRow;
        }

        internal sealed class GunsmithStatBarWidget
        {
            public Image FillBase;
            public Image FillDelta;
            public Text ValueTxt;
            public Text DeltaTxt;
            public float TrackWidth;
            public float MaxValue;
            public string Suffix;
            public bool ShowInt;
        }

        private Canvas rootCanvas;
        private RectTransform fullRoot;
        private RectTransform contentRoot;
        private RectTransform viewportRt;
        private RawImage studioRawImage;
        private OperatorPreviewStudio studio;

        private readonly List<FloatingCalloutWidget> callouts = new List<FloatingCalloutWidget>(10);
        private readonly GunsmithStatBarWidget[] statBars = new GunsmithStatBarWidget[8];
        private Text hoverHintText;
        private RectTransform tooltipRt;
        private Text tooltipTitleTxt;
        private Text tooltipBodyTxt;
        private InputField buildCodeInput;

        private int activeTab = 2; // Default straight into Hero Full-Screen Gunsmith!
        private int weaponFilter = 0;
        private GunsmithSlot selectedSlot = GunsmithSlot.Optic;
        private GunsmithSlot? openPopoverSlot = null;
        private bool simpleMode = false; // false = all 10 slots; true = 6 core slots (like ABI Simple Mode toggle)
        private bool showBuildsDropdown = false;
        private bool hideUiOverlay = false;
        private string statusToast = "";
        private float statusToastUntil;
        private readonly Dictionary<string, float> savedScrollOffsets = new Dictionary<string, float>(12);
        // A layout can outlive the tab/filter that requested it. Remember each rendered scroll
        // identity independently of the mutable destination state.
        private readonly Dictionary<ScrollRect, string> renderedScrollKeys = new Dictionary<ScrollRect, string>(12);

        private bool IsFullScreenGunsmith => activeTab == 2;
        private bool IsFullScreenOperatorStudio => activeTab == 0;

        private OperatorStatSummary stockStats;
        private OperatorStatSummary currentStats;
        private bool hasHoverStats;
        private OperatorStatSummary hoverStats;
        private string hoverLabel = "";

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (studio != null)
            {
                studio.SetActive(false);
            }
            if (rootCanvas != null) Destroy(rootCanvas.gameObject);
            if (Instance == this) Instance = null;
        }

        public static void Open()
        {
            if (Instance == null) return;
            Instance.ShowInternal();
        }

        public static void Open(int tabIndex)
        {
            if (Instance == null) return;
            Instance.activeTab = Mathf.Clamp(tabIndex, 0, 4);
            Instance.openPopoverSlot = null;
            Instance.showBuildsDropdown = false;
            Instance.hideUiOverlay = false;
            Instance.openOpDrawerSlot = null;
            Instance.opSubCustomizeOpen = false;
            Instance.opIsolatedMode = false;
            Instance.hoveredOpSlot = null;
            Instance.ShowInternal();
        }

        public static void Close()
        {
            if (Instance == null) return;
            Instance.HideInternal();
        }

        public static void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        public static void SetTabForAudit(int tabIndex)
        {
            SetAuditMode(tabIndex, exploded: false, ads: false, slotFocus: -1);
        }

        public static void SetAuditLoadout(
            string weaponId,
            OpticType optic,
            MuzzleType muzzle,
            GripType grip,
            LaserType laser,
            FlashlightType flash,
            int slotFocus = -1,
            float? orbitYaw = null,
            float? orbitPitch = null,
            float? zoomDist = null)
        {
            if (Instance == null) return;
            OperatorProfile p = OperatorLoadoutSystem.Instance?.ActiveProfile;
            if (p != null)
            {
                if (!string.IsNullOrEmpty(weaponId)) p.PrimaryWeaponId = weaponId;
                p.Optic = (int)optic;
                p.Muzzle = (int)muzzle;
                p.Grip = (int)grip;
                p.Laser = (int)laser;
                p.Flashlight = (int)flash;
            }

            Instance.activeTab = 2;
            Instance.hideUiOverlay = false;
            Instance.showBuildsDropdown = false;
            if (!IsOpen) Instance.ShowInternal();

            if (Instance.studio != null)
            {
                Instance.studio.SetMode(StudioPreviewMode.Weapon, resetCamera: true);
                Instance.studio.SetRightDrawerOpen(false);
                Instance.studio.SetExplodedView(false);
                Instance.studio.SetAdsPreview(false);
                Instance.studio.SyncProfile(OperatorLoadoutSystem.Instance?.ActiveProfile, forceRebuild: true);
                if (slotFocus >= 0 && slotFocus <= (int)GunsmithSlot.Accessory)
                {
                    Instance.selectedSlot = (GunsmithSlot)slotFocus;
                    Instance.studio.FocusSlot(Instance.selectedSlot);
                }
                if (orbitYaw.HasValue || orbitPitch.HasValue || zoomDist.HasValue)
                {
                    Instance.studio.SetAuditCamera(
                        orbitYaw ?? -6f,
                        orbitPitch ?? 5f,
                        zoomDist ?? 0.78f);
                }
                else
                {
                    Instance.studio.SnapCameraImmediate();
                }
            }
            Instance.openPopoverSlot = null;
            Instance.RebuildContent();
        }

        public static void SetAuditMode(int tabIndex, bool exploded, bool ads, int slotFocus = -1)
        {
            if (Instance == null) return;
            Instance.activeTab = Mathf.Clamp(tabIndex, 0, 4);
            Instance.hideUiOverlay = false;
            Instance.showBuildsDropdown = false;
            Instance.openOpDrawerSlot = null;
            Instance.opSubCustomizeOpen = false;
            Instance.opIsolatedMode = false;
            Instance.hoveredOpSlot = null;
            if (!IsOpen) Instance.ShowInternal();

            if (Instance.studio != null)
            {
                StudioPreviewMode targetMode = (Instance.activeTab == 1 || Instance.activeTab == 2 || Instance.activeTab == 4)
                    ? StudioPreviewMode.Weapon
                    : StudioPreviewMode.Operator;
                Instance.studio.SetMode(targetMode, resetCamera: true);
                if (slotFocus >= 0 && slotFocus <= (int)GunsmithSlot.Accessory)
                {
                    Instance.selectedSlot = (GunsmithSlot)slotFocus;
                    Instance.openPopoverSlot = Instance.activeTab == 2 ? (GunsmithSlot?)Instance.selectedSlot : null;
                    Instance.studio.SetRightDrawerOpen(Instance.openPopoverSlot.HasValue);
                    if (!Instance.openPopoverSlot.HasValue)
                    {
                        Instance.studio.FocusSlot(Instance.selectedSlot);
                    }
                }
                else
                {
                    Instance.openPopoverSlot = null;
                    Instance.studio.SetRightDrawerOpen(false);
                }
                Instance.studio.SetExplodedView(exploded);
                Instance.studio.SetAdsPreview(ads);
                Instance.studio.SnapCameraImmediate();
            }

            Instance.RebuildContent();
        }

        private void EnsureStudio()
        {
            if (studio == null)
            {
                studio = GetComponent<OperatorPreviewStudio>();
                if (studio == null) studio = gameObject.AddComponent<OperatorPreviewStudio>();
            }
            studio.EnsureInitialized();
        }

        private void Update()
        {
            if (!IsOpen) return;

            if (Input.GetKeyDown(KeyCode.Space) && (IsFullScreenGunsmith || IsFullScreenOperatorStudio))
            {
                // Avoid hijacking Space while user is typing in an InputField
                var ev = EventSystem.current;
                bool typing = ev != null && ev.currentSelectedGameObject != null
                    && ev.currentSelectedGameObject.GetComponent<InputField>() != null;
                if (!typing)
                {
                    hideUiOverlay = !hideUiOverlay;
                    RebuildContent();
                    return;
                }
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (hideUiOverlay)
                {
                    hideUiOverlay = false;
                    RebuildContent();
                    return;
                }
                if (opSubCustomizeOpen)
                {
                    opSubCustomizeOpen = false;
                    RebuildContent();
                    return;
                }
                if (openOpDrawerSlot.HasValue)
                {
                    openOpDrawerSlot = null;
                    opIsolatedMode = false;
                    hoveredOpSlot = null;
                    studio?.FocusOperatorZone(null, false);
                    RebuildContent();
                    return;
                }
                if (openPopoverSlot.HasValue)
                {
                    openPopoverSlot = null;
                    studio?.SetHoverAttachmentPreview(GunsmithSlot.None, -1);
                    studio?.FocusSlot(GunsmithSlot.None);
                    RebuildContent();
                    return;
                }
                if (showBuildsDropdown)
                {
                    showBuildsDropdown = false;
                    RebuildContent();
                    return;
                }
                ModUI.ConsumeEscapeThisFrame();
                HideInternal();
                return;
            }

            if (IsFullScreenGunsmith) UpdateFloatingCallouts();
            if (IsFullScreenOperatorStudio) UpdateOperatorZoneHighlight();
        }

        private void ShowInternal()
        {
            try
            {
                EnsureStudio();
                if (rootCanvas == null)
                {
                    BuildShell();
                }

                rootCanvas.gameObject.SetActive(true);
                studio.SetActive(true);

                StudioPreviewMode desired = (activeTab == 1 || activeTab == 2 || activeTab == 4)
                    ? StudioPreviewMode.Weapon
                    : StudioPreviewMode.Operator;
                studio.SetMode(desired, resetCamera: true);

                RebuildContent();
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("OperatorLoadoutUI.Show", ex);
            }
        }

        private void HideInternal()
        {
            hideUiOverlay = false;
            showBuildsDropdown = false;
            openPopoverSlot = null;
            openOpDrawerSlot = null;
            opSubCustomizeOpen = false;
            opIsolatedMode = false;
            hoveredOpSlot = null;
            if (studio != null)
            {
                studio.SetHoverAttachmentPreview(GunsmithSlot.None, -1);
                studio.SetActive(false);
            }
            if (rootCanvas != null)
            {
                rootCanvas.gameObject.SetActive(false);
            }
            OperatorLoadoutSystem.Instance?.Save();
        }

        private void BuildShell()
        {
            rootCanvas = UIKit.Canvas(transform, "OperatorLoadoutEditorCanvas", 88);
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = rootCanvas.GetComponent<CanvasScaler>();
            if (scaler == null) scaler = rootCanvas.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(RefW, RefH);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            fullRoot = (RectTransform)rootCanvas.transform;

            // Full-screen solid matte dark charcoal studio base (zero distracting background bleed)
            Image baseBg = TacticalTheme.CreatePanel(fullRoot, "FullScreenBackdrop", TacticalTheme.BgVoid, null, raycast: true);
            TacticalTheme.Fill(baseBg.rectTransform);

            // Dynamic content root (rebuilt cleanly on tab/part change, smooth fade on open)
            GameObject crGo = new GameObject("ContentRoot", typeof(RectTransform), typeof(CanvasGroup), typeof(TacticalCanvasFade));
            crGo.transform.SetParent(fullRoot, false);
            contentRoot = (RectTransform)crGo.transform;
            TacticalTheme.Fill(contentRoot);

            rootCanvas.gameObject.SetActive(false);
        }

        private string GetScrollKeyFor(string scrollObjName)
        {
            int slotId = openPopoverSlot.HasValue ? (int)openPopoverSlot.Value : -1;
            return $"{activeTab}:{weaponFilter}:{slotId}:{scrollObjName}";
        }

        internal void RebuildContent()
        {
            if (contentRoot == null || OperatorLoadoutSystem.Instance == null) return;

            ScrollRect[] existingScrolls = contentRoot.GetComponentsInChildren<ScrollRect>(true);
            var outgoingScrolls = new HashSet<ScrollRect>();
            for (int i = 0; i < existingScrolls.Length; i++)
            {
                ScrollRect sr = existingScrolls[i];
                if (sr == null) continue;
                outgoingScrolls.Add(sr);
                if (sr.content == null || !renderedScrollKeys.TryGetValue(sr, out string renderedKey)) continue;
                float sy = sr.content.anchoredPosition.y;
                if (!float.IsNaN(sy) && !float.IsInfinity(sy))
                    savedScrollOffsets[renderedKey] = Mathf.Max(0f, sy);
            }
            renderedScrollKeys.Clear();

            EnsureStudio();
            hasHoverStats = false;
            hoverLabel = "";
            callouts.Clear();
            for (int i = 0; i < statBars.Length; i++) statBars[i] = null;
            tooltipRt = null;
            buildCodeInput = null;

            for (int i = contentRoot.childCount - 1; i >= 0; i--)
            {
                Transform ch = contentRoot.GetChild(i);
                if (ch != null) Destroy(ch.gameObject);
            }

            OperatorLoadoutSystem sys = OperatorLoadoutSystem.Instance;
            OperatorPresetStoreData store = sys.Store;
            OperatorProfile p = sys.ActiveProfile;
            bool inBattle = BattleDirector.Instance != null;

            studio.SetRightDrawerOpen(IsFullScreenGunsmith && !hideUiOverlay && (openPopoverSlot.HasValue || showBuildsDropdown));
            WeaponDef wDef = OperatorLoadoutSystem.FindWeaponDef(p.PrimaryWeaponId);
            OperatorLoadoutSystem.FitProfile(p, wDef);
            studio.SyncProfile(p);

            currentStats = EvaluateProfileStats(p, wDef);
            OperatorProfile stockClone = CreateStockWeaponClone(p);
            stockStats = EvaluateProfileStats(stockClone, wDef);

            // 1. Live 3D Studio Viewport (Full-Screen on Gunsmith; Hero Right Area on Split Tabs)
            BuildStudioBackdropViewport(contentRoot, p, sys, wDef);

            // 2. Per-Tab Specialized Tactical Layout
            if (IsFullScreenGunsmith)
            {
                studio.SetHoverAttachmentPreview(GunsmithSlot.None, -1);
                BuildGunsmithOverlay(contentRoot, p, store, sys, wDef, inBattle);
            }
            else if (IsFullScreenOperatorStudio)
            {
                studio.SetHoverAttachmentPreview(GunsmithSlot.None, -1);
                if (!hideUiOverlay)
                    BuildOperatorStudioOverlay(viewportRt, p, store, sys, wDef, inBattle);
            }
            else if (!hideUiOverlay)
            {
                studio.SetHoverAttachmentPreview(GunsmithSlot.None, -1);
                BuildSplitTabLayout(contentRoot, p, store, sys, wDef, inBattle);
            }

            // 3. Full-Width Bottom Navigation Dock (shown on split tabs & Gunsmith; Operator Studio uses its frameless OPERATOR bar)
            if (!hideUiOverlay && !IsFullScreenOperatorStudio)
            {
                BuildBottomNavigationDock(contentRoot, p, sys, inBattle);
            }
            else if (hideUiOverlay)
            {
                // Minimal subtle hint pill when UI is hidden via Space / RMB (Photo Mode)
                Image hint = TacticalTheme.CreatePanel(contentRoot, "HideUiHint", TacticalTheme.BgPanelSoft, TacticalTheme.AccentGoldDim, raycast: false);
                TacticalTheme.Place(hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 18f), new Vector2(430f, 30f));
                Text ht = TacticalTheme.CreateText(hint.transform, "SPACE / ПКМ / ESC — вернуть интерфейс  ·  ЛКМ Вращать  ·  Колесо Зум", 11, TacticalTheme.TextSecondary, TextAnchor.MiddleCenter);
                TacticalTheme.Fill(ht.rectTransform);
            }

            TacticalTheme.ApplyTypography(contentRoot);
            ScrollRect[] newScrolls = contentRoot.GetComponentsInChildren<ScrollRect>(true);
            for (int i = 0; i < newScrolls.Length; i++)
            {
                ScrollRect sr = newScrolls[i];
                // Destroy is deferred, so this enumeration can also contain the old page.
                // Never restore or bind those outgoing scroll views to the destination key.
                if (sr == null || sr.content == null || outgoingScrolls.Contains(sr)) continue;
                string renderedKey = GetScrollKeyFor(sr.gameObject.name);
                if (savedScrollOffsets.TryGetValue(renderedKey, out float sy) && sy > 0.5f)
                {
                    TacticalTheme.RestoreScrollY(sr.content, sy);
                }
                renderedScrollKeys[sr] = renderedKey;
            }
            UpdateFloatingCallouts();
        }

        private void BuildStudioBackdropViewport(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys, WeaponDef wDef)
        {
            GameObject vpGo = new GameObject("StudioViewport", typeof(RectTransform));
            vpGo.transform.SetParent(parent, false);
            viewportRt = (RectTransform)vpGo.transform;

            // Use the same actual canvas-unit insets for both the visual viewport and its
            // physical pixel aspect. Fixed fractions of RefW/RefH distort non-16:9 layouts.
            bool fullWidth = IsFullScreenGunsmith || IsFullScreenOperatorStudio || hideUiOverlay;
            float leftInset = fullWidth ? 0f : SidebarLayoutWidth;
            float bottomInset = hideUiOverlay || IsFullScreenOperatorStudio ? 0f : (fullWidth ? DockH : DockLayoutHeight);
            TacticalTheme.Fill(viewportRt, leftInset, bottomInset, 0f, 0f);

            float canvasScale = CatalogCanvasScale; // same 0.5 blended scale as the canvas
            float vpW = Screen.width - leftInset * canvasScale;
            float vpH = Screen.height - bottomInset * canvasScale;
            if (vpW > 0f && vpH > 0f)
                studio.SetViewportAspect(vpW / vpH);

            GameObject rawGo = new GameObject("StudioRawImage", typeof(RectTransform), typeof(RawImage), typeof(StudioViewportInput));
            rawGo.transform.SetParent(viewportRt, false);
            studioRawImage = rawGo.GetComponent<RawImage>();
            studioRawImage.texture = studio.OutputTexture;
            studioRawImage.color = Color.white;
            studioRawImage.raycastTarget = true;
            TacticalTheme.Fill(studioRawImage.rectTransform);

            StudioViewportInput relay = rawGo.GetComponent<StudioViewportInput>();
            relay.Studio = studio;
            relay.OnBackgroundClick = () =>
            {
                if (openPopoverSlot.HasValue || showBuildsDropdown)
                {
                    openPopoverSlot = null;
                    showBuildsDropdown = false;
                    studio.FocusSlot(GunsmithSlot.None);
                    RebuildContent();
                }
            };
            relay.OnRightClick = () =>
            {
                if (IsFullScreenGunsmith)
                {
                    hideUiOverlay = !hideUiOverlay;
                    RebuildContent();
                }
            };

            // Subtle left-side dark gradient scrim behind Gunsmith telemetry stats so text pops with zero boxy clutter!
            if (IsFullScreenGunsmith && !hideUiOverlay)
            {
                GameObject scrimGo = new GameObject("LeftTelemetryScrim", typeof(RectTransform), typeof(RawImage));
                scrimGo.transform.SetParent(viewportRt, false);
                RawImage scrim = scrimGo.GetComponent<RawImage>();
                scrim.texture = TacticalTheme.LeftScrimTexture;
                scrim.color = Color.white;
                scrim.raycastTarget = false;
                RectTransform srt = scrim.rectTransform;
                srt.anchorMin = new Vector2(0f, 0f);
                srt.anchorMax = new Vector2(0f, 1f);
                srt.pivot = new Vector2(0f, 0.5f);
                srt.anchoredPosition = Vector2.zero;
                srt.sizeDelta = new Vector2(390f, 0f);
            }
        }

        private void BuildBottomNavigationDock(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys, bool inBattle)
        {
            Image dock = TacticalTheme.CreatePanel(parent, "BottomNavDock", TacticalTheme.BgDock, null, raycast: true);
            RectTransform drt = dock.rectTransform;
            drt.anchorMin = new Vector2(0f, 0f);
            drt.anchorMax = new Vector2(1f, 0f);
            drt.pivot = new Vector2(0.5f, 0f);
            drt.anchoredPosition = Vector2.zero;
            float dockHeight = DockLayoutHeight;
            drt.sizeDelta = new Vector2(0f, dockHeight);

            Image topRule = TacticalTheme.CreateHairline(dock.transform, "DockTopBorder", TacticalTheme.BorderSubtle);
            RectTransform trt = topRule.rectTransform;
            trt.anchorMin = new Vector2(0f, 1f);
            trt.anchorMax = new Vector2(1f, 1f);
            trt.pivot = new Vector2(0.5f, 1f);
            trt.sizeDelta = new Vector2(0f, 1f);

            // Reserve real columns instead of centering a fixed strip over the status area.
            float canvasW = UseCompactCatalog ? Screen.width / Mathf.Max(.35f, CatalogCanvasScale)
                : (parent.rect.width > 1f ? parent.rect.width : RefW);
            bool compact = canvasW < 1500f || UseCompactCatalog;
            float gutter = compact ? 8f : 16f;
            float backW = UseCompactCatalog ? Mathf.Max(100f, CatalogFont(12, 12f) * 5.5f) : (compact ? 76f : 96f);
            float cfgW = UseCompactCatalog ? Mathf.Max(130f, CatalogFont(11, 12f) * 7.3f) : (compact ? 82f : 104f);
            float navX = gutter + backW + 12f;
            float usable = Mathf.Max(5f, canvasW - navX - cfgW - 2f * gutter);
            const int count = 5;
            float statusW = usable >= 920f ? Mathf.Clamp(usable * 0.22f, 152f, 288f) : 0f;
            float tabW = Mathf.Max(1f, (usable - statusW - (statusW > 0f ? 12f : 0f)) / count);

            Button backBtn = TacticalTheme.CreateButton(dock.transform, "НАЗАД", TacticalButtonStyle.Tab, HideInternal, CatalogFont(12, 12f), bold: true);
            TacticalTheme.Place((RectTransform)backBtn.transform, new Vector2(0f, 0.5f), new Vector2(gutter, 0f), new Vector2(backW, UseCompactCatalog ? dockHeight - 12f : 36f));
            Image vSep = TacticalTheme.CreateHairline(dock.transform, "DockSepL", TacticalTheme.BorderHairline);
            TacticalTheme.Place(vSep.rectTransform, new Vector2(0f, 0.5f), new Vector2(navX - 6f, 0f), new Vector2(1f, 24f));

            (int idx, string label, StudioPreviewMode previewMode)[] navTabs =
            {
                (1, "СКЛАД", StudioPreviewMode.Weapon),
                (2, "ОРУЖЕЙНАЯ", StudioPreviewMode.Weapon),
                (0, "БОЕЦ", StudioPreviewMode.Operator),
                (3, "СНАРЯЖЕНИЕ", StudioPreviewMode.Operator),
                (4, "ПРОФИЛИ", StudioPreviewMode.Weapon)
            };

            for (int i = 0; i < navTabs.Length; i++)
            {
                int tabIdx = navTabs[i].idx;
                StudioPreviewMode mode = navTabs[i].previewMode;
                bool isSel = activeTab == tabIdx;
                Button tb = TacticalTheme.CreateButton(dock.transform, navTabs[i].label,
                    isSel ? TacticalButtonStyle.TabActive : TacticalButtonStyle.Tab, () =>
                    {
                        activeTab = tabIdx;
                        openPopoverSlot = null;
                        showBuildsDropdown = false;
                        studio.SetMode(mode, resetCamera: true);
                        RebuildContent();
                    }, CatalogFont(compact ? 11 : 13, 12f), bold: isSel);
                TacticalTheme.Place((RectTransform)tb.transform, new Vector2(0f, 0.5f), new Vector2(navX + i * tabW, 0f), new Vector2(Mathf.Max(1f, tabW - 2f), dockHeight - 8f));
            }

            bool hasToast = !string.IsNullOrEmpty(statusToast) && Time.unscaledTime < statusToastUntil;
            string toastOrInfo = hasToast ? statusToast : $"{p.Callsign}   /   Слот {sys.Store.ActiveSlot + 1}   /   {currentStats.EffectiveMaxHp:0} HP";
            if (statusW > 0f)
            {
                Text statusLbl = TacticalTheme.CreateText(dock.transform, toastOrInfo, CatalogFont(12, 12f),
                    hasToast ? TacticalTheme.TextPrimary : TacticalTheme.TextSecondary, TextAnchor.MiddleRight, false, wrap: true);
                TacticalTheme.Place(statusLbl.rectTransform, new Vector2(1f, 0.5f), new Vector2(-cfgW - 2f * gutter, 0f), new Vector2(statusW, dockHeight - 6f));
            }
            else if (hasToast)
            {
                float toastW = Mathf.Min(384f, canvasW - 2f * gutter);
                Image notice = TacticalTheme.CreatePanel(dock.transform, "DockNotice", TacticalTheme.BgPanelOpaque, TacticalTheme.BorderSubtle, raycast: false);
                float noticeHeight = UseCompactCatalog ? Mathf.Max(40f, CatalogFont(12, 12f) * 2.4f + 12f) : 40f;
                TacticalTheme.Place(notice.rectTransform, new Vector2(1f, 1f), new Vector2(-gutter, noticeHeight + 8f), new Vector2(toastW, noticeHeight));
                Text label = TacticalTheme.CreateText(notice.transform, statusToast, CatalogFont(12, 12f), TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, false, wrap: true);
                TacticalTheme.Fill(label.rectTransform, 10f, 2f, 10f, 2f);
            }
            Button cfgBtn = TacticalTheme.CreateButton(dock.transform, "НАСТРОЙКИ", TacticalButtonStyle.Ghost, () =>
            {
                HideInternal();
                ModUI.Instance?.OpenModMenuDirect();
            }, CatalogFont(11, 12f));
            TacticalTheme.Place((RectTransform)cfgBtn.transform, new Vector2(1f, 0.5f), new Vector2(-gutter, 0f), new Vector2(cfgW, UseCompactCatalog ? dockHeight - 12f : 34f));
        }

        internal static OperatorProfile CreateStockWeaponClone(OperatorProfile p)
        {
            OperatorProfile c = p.Clone();
            c.Optic = 0;
            c.Muzzle = 0;
            c.Grip = 0;
            c.HasUnderbarrelGp25 = false;
            c.Laser = 0;
            c.Flashlight = 0;
            c.MagAmmo = 0;
            c.Barrel = 0;
            c.Stock = 0;
            c.Handguard = 0;
            c.Accessory = 0;
            c.WeaponFinishIndex = 0;
            return c;
        }

        internal static OperatorStatSummary EvaluateProfileStats(OperatorProfile p, WeaponDef wDef)
        {
            return wDef != null
                ? OperatorLoadoutModel.EvaluateStats(p, wDef.MuzzleVelocity, wDef.Recoil, wDef.Dispersion, wDef.Mass, wDef.Suppressed)
                : OperatorLoadoutModel.EvaluateStats(p);
        }

        internal void SetToast(string msg)
        {
            statusToast = msg ?? "";
            statusToastUntil = Time.unscaledTime + 4.0f;
        }

        internal static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= maxLen) return s ?? "";
            return s.Substring(0, maxLen - 1) + "…";
        }

        internal static bool MatchesWeaponFilter(WeaponDef w, int filter)
        {
            if (filter == 0) return true;
            bool isSmg = w.Class == WeaponClass.Rifle && w.Caliber != null &&
                (w.Caliber.Contains("9×") || w.Caliber.Contains("9x") || w.Caliber.Contains(".45") || w.Caliber.Contains("4.6") || w.Caliber.Contains("5.7"));
            switch (filter)
            {
                case 1: return w.Class == WeaponClass.Rifle && !isSmg && !w.Pistol;
                case 2: return isSmg;
                case 3: return w.Class == WeaponClass.Marksman;
                case 4: return w.Class == WeaponClass.MachineGun;
                case 5: return w.Class == WeaponClass.Shotgun;
                default: return true;
            }
        }

        private sealed class StudioViewportInput : MonoBehaviour, IPointerDownHandler, IPointerClickHandler, IDragHandler, IScrollHandler
        {
            public OperatorPreviewStudio Studio;
            public Action OnBackgroundClick;
            public Action OnRightClick;
            private bool dragged;

            public void OnPointerDown(PointerEventData eventData)
            {
                dragged = false;
            }

            public void OnDrag(PointerEventData eventData)
            {
                dragged = true;
                if (Studio == null) return;
                if (eventData.button == PointerEventData.InputButton.Middle)
                {
                    Studio.AddPanDrag(eventData.delta.x, eventData.delta.y);
                }
                else if (eventData.button == PointerEventData.InputButton.Left)
                {
                    Studio.AddOrbitDrag(eventData.delta.x, eventData.delta.y);
                }
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                if (dragged) return;
                if (eventData.button == PointerEventData.InputButton.Right)
                {
                    OnRightClick?.Invoke();
                }
                else if (eventData.button == PointerEventData.InputButton.Left)
                {
                    OnBackgroundClick?.Invoke();
                }
            }

            public void OnScroll(PointerEventData eventData)
            {
                if (Studio == null) return;
                Studio.AddZoom(eventData.scrollDelta.y);
            }
        }

        internal sealed class SlotHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public Action OnEnter;
            public Action OnExit;

            public void OnPointerEnter(PointerEventData eventData) => OnEnter?.Invoke();
            public void OnPointerExit(PointerEventData eventData) => OnExit?.Invoke();
        }
    }
}
