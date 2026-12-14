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
    /// Arena Breakout: Infinite-inspired 3D Operator & Gunsmith Customization Editor.
    /// Features a live 3D RenderTexture studio (360-degree drag orbit, scroll zoom, Exploded View, ADS Preview),
    /// floating 3D attachment slot callouts with leader lines, live hover stat comparison deltas,
    /// and a 1-click Firing Range ("В ТИР / ПОЛИГОН").
    /// Accessible from Main Menu ("МОЙ БОЕЦ"), Pause Menu ("МОЙ БОЕЦ"), or in-battle [Shift+F10].
    /// </summary>
    public sealed class OperatorLoadoutUI : MonoBehaviour
    {
        public static OperatorLoadoutUI Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.rootCanvas != null && Instance.rootCanvas.gameObject.activeSelf;

        private const float WinW = 1240f;
        private const float WinH = 688f;
        private const float LeftPanelW = 350f;
        private const float ViewportW = 834f;
        private const float FullViewportW = WinW - 40f;
        private const float BodyH = 516f;
        private const float Rad2Deg = 57.2957795f;

        // Strict, matte military-tactical Tarkov palette (no bright neon blues/greens)
        private static readonly Color BgDark = new Color(0.042f, 0.048f, 0.058f, 0.97f);
        private static readonly Color PanelBg = new Color(0.022f, 0.026f, 0.034f, 0.84f);
        private static readonly Color CardBg = new Color(1f, 1f, 1f, 0.042f);
        private static readonly Color CardSelected = new Color(0.24f, 0.34f, 0.44f, 0.48f);
        private static readonly Color CardGreenSel = new Color(0.24f, 0.36f, 0.28f, 0.52f);
        private static readonly Color CardAmberSel = new Color(0.46f, 0.37f, 0.18f, 0.52f);
        private static readonly Color AccentBlue = new Color(0.56f, 0.68f, 0.78f, 1f);
        private static readonly Color AccentGreen = new Color(0.52f, 0.74f, 0.56f, 1f);
        private static readonly Color AccentAmber = new Color(0.84f, 0.70f, 0.38f, 1f);
        private static readonly Color AccentRed = new Color(0.82f, 0.38f, 0.36f, 1f);
        private static readonly Color AccentCyan = new Color(0.50f, 0.68f, 0.72f, 1f);
        private static readonly Color AccentPurple = new Color(0.62f, 0.56f, 0.74f, 1f);
        private static readonly Color MutedText = new Color(0.62f, 0.66f, 0.72f, 1f);

        private static readonly string[] CallsignPresets =
        {
            "ПРИЗРАК-01", "ТЕНЬ-02", "СОКОЛ-03", "МОЛОТ-04", "БАСТИОН-05",
            "АЛЬФА-1", "ВАРЯГ-07", "БЕРКУТ-09", "ШТОРМ-11"
        };

        private static readonly string[] ThermalPaletteNamesRu =
        {
            "Белый горячий",
            "Чёрный горячий",
            "Янтарный"
        };

        private static readonly string[] WeaponFilterLabels =
        {
            "Все", "Автомат", "ПП", "Снайп", "Пулем.", "Дроб."
        };

        private static readonly string[] SlotShortTitles =
        {
            "ПРИЦЕЛ", "ДУЛЬНИК", "РУКОЯТЬ", "ЛЦУ", "ФОНАРЬ", "МАГАЗИН", "ОКРАСКА"
        };

        private sealed class FloatingCalloutWidget
        {
            public GunsmithSlot Slot;
            public RectTransform PillRt;
            public RectTransform DotRt;
            public RectTransform LineRt;
            public Image PillBg;
            public Image LineImg;
            public Text TitleTxt;
            public Text ValueTxt;
        }

        private sealed class StatBarWidget
        {
            public Image Fill;
            public Text ValueTxt;
            public Color BaseColor;
            public float TrackWidth;
        }

        private Canvas rootCanvas;
        private RectTransform panelRoot;
        private RectTransform leftBody;
        private RectTransform viewportRt;
        private RawImage studioRawImage;
        private OperatorPreviewStudio studio;

        private readonly List<FloatingCalloutWidget> callouts = new List<FloatingCalloutWidget>(8);
        private readonly StatBarWidget[] statBars = new StatBarWidget[5];
        private Text hoverHintText;

        private int activeTab = 0; // 0=Боец, 1=Оружие, 2=Модификация (Full-screen Tarkov), 3=Снаряг
        private int weaponFilter = 0;
        private GunsmithSlot selectedSlot = GunsmithSlot.Optic;
        private GunsmithSlot? openPopoverSlot = null;
        private bool showModNodes = true;
        private bool showAllSlots = false;
        private float activeViewportW = ViewportW;
        private string statusToast = "";
        private float statusToastUntil;

        private bool IsFullScreenModding => activeTab == 2;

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
            if (!IsOpen) Instance.ShowInternal();

            if (Instance.studio != null)
            {
                Instance.studio.SetMode(StudioPreviewMode.Weapon, resetCamera: true);
                Instance.studio.SetExplodedView(false);
                Instance.studio.SetAdsPreview(false);
                if (slotFocus >= 0 && slotFocus <= (int)GunsmithSlot.Finish)
                {
                    Instance.selectedSlot = (GunsmithSlot)slotFocus;
                    Instance.showAllSlots = false;
                    Instance.studio.FocusSlot(Instance.selectedSlot);
                }
                Instance.studio.SyncProfile(OperatorLoadoutSystem.Instance?.ActiveProfile, forceRebuild: true);
                if (orbitYaw.HasValue || orbitPitch.HasValue || zoomDist.HasValue)
                {
                    Instance.studio.SetAuditCamera(
                        orbitYaw ?? -10f,
                        orbitPitch ?? 6f,
                        zoomDist ?? 0.65f);
                }
            }
            Instance.openPopoverSlot = null;
            Instance.showModNodes = true;
            Instance.RebuildContent();
        }

        public static void SetAuditMode(int tabIndex, bool exploded, bool ads, int slotFocus = -1)
        {
            if (Instance == null) return;
            Instance.activeTab = Mathf.Clamp(tabIndex, 0, 3);
            if (!IsOpen) Instance.ShowInternal();

            if (Instance.studio != null)
            {
                StudioPreviewMode targetMode = (Instance.activeTab == 1 || Instance.activeTab == 2)
                    ? StudioPreviewMode.Weapon
                    : StudioPreviewMode.Operator;
                Instance.studio.SetMode(targetMode, resetCamera: true);
                if (slotFocus >= 0 && slotFocus <= (int)GunsmithSlot.Finish)
                {
                    Instance.selectedSlot = (GunsmithSlot)slotFocus;
                    Instance.openPopoverSlot = Instance.activeTab == 2 ? (GunsmithSlot?)Instance.selectedSlot : null;
                    Instance.showAllSlots = false;
                    Instance.studio.FocusSlot(Instance.selectedSlot);
                }
                else
                {
                    Instance.openPopoverSlot = null;
                }
                Instance.showModNodes = true;
                Instance.studio.SetExplodedView(exploded);
                Instance.studio.SetAdsPreview(ads);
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

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                HideInternal();
                return;
            }

            UpdateFloatingCallouts();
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

                StudioPreviewMode desired = (activeTab == 1 || activeTab == 2)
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
            if (studio != null)
            {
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
            CanvasScaler scaler = rootCanvas.GetComponent<CanvasScaler>();
            if (scaler == null) scaler = rootCanvas.gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            RectTransform canvasRt = (RectTransform)rootCanvas.transform;

            // Full-screen dim backdrop
            Image dim = UIKit.Plain(canvasRt, "DimBackdrop", new Color(0.01f, 0.014f, 0.024f, 0.82f));
            dim.raycastTarget = true;
            UIKit.Fill(dim.rectTransform);

            // Main responsive frosted-glass window (fits cleanly at 1920x1080, 1280x720, and 1024x600)
            Image mainImg = UIKit.Box(canvasRt, "OperatorWindow", BgDark);
            UIKit.Glass(mainImg, new Color(0.18f, 0.21f, 0.25f, 0.90f), true);
            mainImg.raycastTarget = true;

            panelRoot = mainImg.rectTransform;
            panelRoot.anchorMin = new Vector2(0.5f, 0.5f);
            panelRoot.anchorMax = new Vector2(0.5f, 0.5f);
            panelRoot.pivot = new Vector2(0.5f, 0.5f);
            panelRoot.anchoredPosition = Vector2.zero;
            panelRoot.sizeDelta = new Vector2(WinW, WinH);

            // Top accent line (strict tactical matte olive-bronze hairline)
            Image topLine = UIKit.Box(panelRoot, "TopAccentLine", new Color(0.42f, 0.39f, 0.32f, 0.65f), UIKit.Pill);
            UIKit.Place(topLine.rectTransform, new Vector2(0f, 1f), new Vector2(20f, -2f), new Vector2(WinW - 40f, 2f));

            rootCanvas.gameObject.SetActive(false);
        }

        private void RebuildContent()
        {
            if (panelRoot == null || OperatorLoadoutSystem.Instance == null) return;

            EnsureStudio();
            hasHoverStats = false;
            hoverLabel = "";
            callouts.Clear();
            for (int i = 0; i < statBars.Length; i++) statBars[i] = null;

            for (int i = panelRoot.childCount - 1; i >= 0; i--)
            {
                Transform ch = panelRoot.GetChild(i);
                if (ch != null && ch.name != "TopAccentLine")
                {
                    Destroy(ch.gameObject);
                }
            }

            OperatorLoadoutSystem sys = OperatorLoadoutSystem.Instance;
            OperatorPresetStoreData store = sys.Store;
            OperatorProfile p = sys.ActiveProfile;
            bool inBattle = BattleDirector.Instance != null;

            // Sync 3D studio with current profile
            studio.SyncProfile(p);

            // Compute current stats for live stat card + hover deltas
            WeaponDef wDef = OperatorLoadoutSystem.FindWeaponDef(p.PrimaryWeaponId);
            currentStats = EvaluateProfileStats(p, wDef);

            // =========================================================================
            // 1. TOP HEADER BAR (Title + 5 Preset Slots + Reset + Close)
            // =========================================================================
            UIKit.Place(
                UIKit.Label(panelRoot, "ОРУЖЕЙНАЯ И БОЕЦ", 20, UIKit.Text, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(20f, -12f), new Vector2(340f, 26f));

            UIKit.Place(
                UIKit.Label(panelRoot, "3D-СТУДИЯ · НАСТРОЙКА ОРУЖИЯ И СНАРЯЖЕНИЯ", 10, MutedText, TextAnchor.MiddleLeft, false).rectTransform,
                new Vector2(0f, 1f), new Vector2(20f, -38f), new Vector2(340f, 16f));

            float slotX = 368f;
            for (int s = 0; s < OperatorLoadoutModel.PresetSlotCount; s++)
            {
                int slotIdx = s;
                bool active = store.ActiveSlot == s;
                var slotBtn = UIKit.MakeButton(panelRoot, $"СЛОТ {s + 1}", "", active ? AccentBlue : MutedText, () =>
                {
                    sys.SelectSlot(slotIdx);
                    RebuildContent();
                }, 12);
                UIKit.Place((RectTransform)slotBtn.Button.transform, new Vector2(0f, 1f), new Vector2(slotX, -16f), new Vector2(88f, 32f));
                if (active) TintButton(slotBtn.Button, CardSelected);
                slotX += 94f;
            }

            var resetBtn = UIKit.MakeButton(panelRoot, "Сброс", "restart", AccentAmber, () =>
            {
                sys.ResetActiveSlotToDefault();
                SetToast("Слот сброшен к базовому шаблону");
                RebuildContent();
            }, 12);
            UIKit.Place((RectTransform)resetBtn.Button.transform, new Vector2(1f, 1f), new Vector2(-64f, -16f), new Vector2(92f, 32f));

            var closeBtn = UIKit.MakeButton(panelRoot, "", "close", MutedText, HideInternal, 14);
            UIKit.Place((RectTransform)closeBtn.Button.transform, new Vector2(1f, 1f), new Vector2(-20f, -16f), new Vector2(36f, 32f));

            // =========================================================================
            // 2. NAVIGATION TABS (Left) + 3D STUDIO CONTROLS BAR (Right)
            // =========================================================================
            string[] tabLabels = { "1. БОЕЦ", "2. ОРУЖИЕ", "3. МОДИФИКАЦИЯ", "4. СНАРЯГ" };
            float tabX = 20f;
            for (int t = 0; t < tabLabels.Length; t++)
            {
                int tabIdx = t;
                bool isSel = activeTab == t;
                float tabW = t == 2 ? 132f : 104f;
                var tb = UIKit.MakeButton(panelRoot, tabLabels[t], "", isSel ? AccentGreen : MutedText, () =>
                {
                    activeTab = tabIdx;
                    if (tabIdx != 2) openPopoverSlot = null;
                    StudioPreviewMode target = (tabIdx == 1 || tabIdx == 2) ? StudioPreviewMode.Weapon : StudioPreviewMode.Operator;
                    studio.SetMode(target, resetCamera: true);
                    RebuildContent();
                }, 11);
                UIKit.Place((RectTransform)tb.Button.transform, new Vector2(0f, 1f), new Vector2(tabX, -62f), new Vector2(tabW, 34f));
                if (isSel) TintButton(tb.Button, CardGreenSel);
                tabX += tabW + 5f;
            }

            // Studio toolbar above 3D viewport (clean spacing before right hint)
            float stX = 486f;
            bool isWpnMode = studio.Mode == StudioPreviewMode.Weapon;

            var modeBtn = UIKit.MakeButton(panelRoot, isWpnMode ? "ВИД: ОРУЖИЕ" : "ВИД: БОЕЦ", "", AccentBlue, () =>
            {
                studio.SetMode(isWpnMode ? StudioPreviewMode.Operator : StudioPreviewMode.Weapon, resetCamera: true);
                RebuildContent();
            }, 11);
            UIKit.Place((RectTransform)modeBtn.Button.transform, new Vector2(0f, 1f), new Vector2(stX, -62f), new Vector2(102f, 34f));
            TintButton(modeBtn.Button, CardSelected);
            stX += 107f;

            if (isWpnMode)
            {
                var expBtn = UIKit.MakeButton(panelRoot, "ВЗРЫВ-СХЕМА", "", studio.ExplodedView ? AccentAmber : MutedText, () =>
                {
                    studio.SetExplodedView(!studio.ExplodedView);
                    RebuildContent();
                }, 11);
                UIKit.Place((RectTransform)expBtn.Button.transform, new Vector2(0f, 1f), new Vector2(stX, -62f), new Vector2(108f, 34f));
                if (studio.ExplodedView) TintButton(expBtn.Button, CardAmberSel);
                stX += 113f;

                var adsBtn = UIKit.MakeButton(panelRoot, "ВИД В ПРИЦЕЛ", "", studio.AdsPreview ? AccentGreen : MutedText, () =>
                {
                    studio.SetAdsPreview(!studio.AdsPreview);
                    RebuildContent();
                }, 11);
                UIKit.Place((RectTransform)adsBtn.Button.transform, new Vector2(0f, 1f), new Vector2(stX, -62f), new Vector2(108f, 34f));
                if (studio.AdsPreview) TintButton(adsBtn.Button, CardGreenSel);
                stX += 113f;

                var stripBtn = UIKit.MakeButton(panelRoot, "Снять обвесы", "", AccentAmber, () =>
                {
                    p.Optic = 0;
                    p.Muzzle = 0;
                    p.Grip = 0;
                    p.Laser = 0;
                    p.Flashlight = 0;
                    p.MagAmmo = 0;
                    p.WeaponFinishIndex = 0;
                    sys.Save();
                    studio.SyncProfile(p, forceRebuild: true);
                    SetToast("Все обвесы и окраска сняты");
                    RebuildContent();
                }, 11);
                UIKit.Place((RectTransform)stripBtn.Button.transform, new Vector2(0f, 1f), new Vector2(stX, -62f), new Vector2(104f, 34f));
                stX += 109f;
            }

            var camResetBtn = UIKit.MakeButton(panelRoot, "Центр камеры", "", MutedText, () =>
            {
                studio.ResetView();
                RebuildContent();
            }, 11);
            UIKit.Place((RectTransform)camResetBtn.Button.transform, new Vector2(0f, 1f), new Vector2(stX, -62f), new Vector2(102f, 34f));

            UIKit.Place(
                UIKit.Label(panelRoot, "ЛКМ · Колесо", 10, MutedText, TextAnchor.MiddleRight, false).rectTransform,
                new Vector2(1f, 1f), new Vector2(-20f, -68f), new Vector2(110f, 22f));

            // =========================================================================
            // 3. LEFT PANEL (Tabs 1, 2, 4) OR FULL-SCREEN TARKOV MODDING (Tab 3)
            // =========================================================================
            if (!IsFullScreenModding)
            {
                activeViewportW = ViewportW;
                studio.SetViewportAspect(activeViewportW / BodyH);

                Image leftFrame = UIKit.Box(panelRoot, "LeftFrame", PanelBg);
                UIKit.Place(leftFrame.rectTransform, new Vector2(0f, 1f), new Vector2(20f, -104f), new Vector2(LeftPanelW, BodyH));
                leftFrame.raycastTarget = true;
                leftFrame.gameObject.AddComponent<RectMask2D>();

                leftBody = UIKit.Node(leftFrame.transform, "LeftContent");
                leftBody.anchorMin = new Vector2(0f, 1f);
                leftBody.anchorMax = new Vector2(1f, 1f);
                leftBody.pivot = new Vector2(0.5f, 1f);
                leftBody.anchoredPosition = Vector2.zero;

                ScrollRect sr = leftFrame.gameObject.AddComponent<ScrollRect>();
                sr.content = leftBody;
                sr.viewport = leftFrame.rectTransform;
                sr.horizontal = false;
                sr.movementType = ScrollRect.MovementType.Clamped;
                sr.scrollSensitivity = 46f;
                sr.inertia = true;

                Image scrollBg = leftBody.gameObject.AddComponent<Image>();
                scrollBg.color = new Color(0f, 0f, 0f, 0f);
                scrollBg.raycastTarget = true;

                float contentH = 0f;
                switch (activeTab)
                {
                    case 0: contentH = BuildTabOperator(leftBody, p, sys); break;
                    case 1: contentH = BuildTabWeapons(leftBody, p, sys); break;
                    case 3: contentH = BuildTabGear(leftBody, p, sys); break;
                }
                leftBody.sizeDelta = new Vector2(0f, Mathf.Max(BodyH, contentH + 18f));
            }
            else
            {
                leftBody = null;
                activeViewportW = FullViewportW;
                studio.SetViewportAspect(activeViewportW / BodyH);
            }

            // =========================================================================
            // 4. 3D STUDIO VIEWPORT (Split or Full-Screen Tarkov) + CALLOUTS + STATS
            // =========================================================================
            BuildStudioViewport(panelRoot, p, sys, wDef);

            // =========================================================================
            // 5. BOTTOM ACTION FOOTER (Firing Range + Spawn/Save)
            // =========================================================================
            BuildBottomFooter(panelRoot, p, sys, inBattle);

            UIKit.ApplyFont(panelRoot);
            UpdateFloatingCallouts();
        }

        private void BuildStudioViewport(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys, WeaponDef wDef)
        {
            bool fullMod = IsFullScreenModding;
            float vpX = fullMod ? 20f : (20f + LeftPanelW + 16f);
            float vpW = fullMod ? FullViewportW : ViewportW;

            Image vpFrame = UIKit.Box(parent, "StudioViewport", new Color(0.024f, 0.033f, 0.046f, 1f));
            viewportRt = vpFrame.rectTransform;
            UIKit.Place(viewportRt, new Vector2(0f, 1f), new Vector2(vpX, -104f), new Vector2(vpW, BodyH));
            vpFrame.gameObject.AddComponent<RectMask2D>();

            // Live 3D RenderTexture RawImage
            GameObject rawGo = new GameObject("StudioRawImage", typeof(RectTransform), typeof(RawImage), typeof(StudioViewportInput));
            rawGo.transform.SetParent(viewportRt, false);
            studioRawImage = rawGo.GetComponent<RawImage>();
            studioRawImage.texture = studio.OutputTexture;
            studioRawImage.color = Color.white;
            studioRawImage.raycastTarget = true;
            UIKit.Fill(studioRawImage.rectTransform);

            StudioViewportInput inputRelay = rawGo.GetComponent<StudioViewportInput>();
            inputRelay.Studio = studio;
            inputRelay.OnBackgroundClick = () =>
            {
                if (openPopoverSlot.HasValue)
                {
                    openPopoverSlot = null;
                    studio.FocusSlot(GunsmithSlot.None);
                    RebuildContent();
                }
            };

            bool isWpn = studio.Mode == StudioPreviewMode.Weapon;

            if (fullMod && isWpn)
            {
                // =====================================================================
                // ESCAPE FROM TARKOV STYLE TOP-CENTER WEAPON MODDING HEADER
                // =====================================================================
                Image topHeaderBg = UIKit.Box(viewportRt, "TarkovHeaderBg", new Color(0.02f, 0.028f, 0.04f, 0.56f));
                UIKit.Place(topHeaderBg.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -8f), new Vector2(540f, 70f));
                topHeaderBg.raycastTarget = false;

                UIKit.Place(
                    UIKit.Label(viewportRt, "МОДИФИКАЦИЯ ОРУЖИЯ", 17, UIKit.Text, TextAnchor.MiddleCenter, true).rectTransform,
                    new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(520f, 22f));

                string title = wDef != null ? wDef.Name : p.PrimaryWeaponId;
                string sub = wDef != null
                    ? $"{title}  ·  {wDef.Caliber}  ·  {wDef.Rpm:0} в/м  ·  {wDef.Magazine} патр.  ·  {OperatorLoadoutModel.WeaponFinishNamesRu[p.WeaponFinishIndex]}"
                    : title;
                UIKit.Place(
                    UIKit.Label(viewportRt, sub, 10, new Color(0.70f, 0.78f, 0.86f, 0.92f), TextAnchor.MiddleCenter, false).rectTransform,
                    new Vector2(0.5f, 1f), new Vector2(0f, -34f), new Vector2(520f, 16f));

                // Compact Tarkov inline filter toggle directly under subtitle
                var nodesBtn = UIKit.MakeButton(viewportRt, showModNodes ? "✓ Узлы обвеса" : "○ Узлы обвеса", "",
                    showModNodes ? AccentAmber : MutedText, () =>
                {
                    showModNodes = !showModNodes;
                    if (!showModNodes) openPopoverSlot = null;
                    RebuildContent();
                }, 10);
                UIKit.Place((RectTransform)nodesBtn.Button.transform, new Vector2(0.5f, 1f), new Vector2(-84f, -54f), new Vector2(130f, 20f));
                if (showModNodes) TintButton(nodesBtn.Button, new Color(0.90f, 0.65f, 0.20f, 0.20f));

                var switchWpnBtn = UIKit.MakeButton(viewportRt, "Сменить оружие", "", AccentBlue, () =>
                {
                    activeTab = 1;
                    openPopoverSlot = null;
                    studio.SetMode(StudioPreviewMode.Weapon, resetCamera: true);
                    RebuildContent();
                }, 10);
                UIKit.Place((RectTransform)switchWpnBtn.Button.transform, new Vector2(0.5f, 1f), new Vector2(68f, -54f), new Vector2(130f, 20f));
            }
            else
            {
                // Top-left transparent info overlay (Split-view Weapon or Operator badge)
                Image badge = UIKit.Box(viewportRt, "ViewportBadge", new Color(0.03f, 0.04f, 0.06f, 0.72f));
                UIKit.Place(badge.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -12f), new Vector2(310f, 56f));
                badge.raycastTarget = false;

                if (isWpn)
                {
                    string title = wDef != null ? wDef.Name : p.PrimaryWeaponId;
                    string sub = wDef != null
                        ? $"{wDef.Caliber} · {wDef.Rpm:0} в/м · {wDef.Magazine} патр. · {OperatorLoadoutModel.WeaponFinishNamesRu[p.WeaponFinishIndex]}"
                        : OperatorLoadoutModel.WeaponFinishNamesRu[p.WeaponFinishIndex];
                    UIKit.Place(
                        UIKit.Label(badge.transform, title, 16, AccentAmber, TextAnchor.MiddleLeft, true).rectTransform,
                        new Vector2(0f, 1f), new Vector2(12f, -6f), new Vector2(288f, 22f));
                    UIKit.Place(
                        UIKit.Label(badge.transform, sub, 10, MutedText, TextAnchor.MiddleLeft, false).rectTransform,
                        new Vector2(0f, 1f), new Vector2(12f, -30f), new Vector2(288f, 18f));
                }
                else
                {
                    Color teamCol = p.Team == 0 ? AccentBlue : AccentRed;
                    Image swatch = UIKit.Box(badge.transform, "CamoBar", OperatorLoadoutSystem.GetCamoPreviewColor(p.CamoIndex));
                    UIKit.Place(swatch.rectTransform, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(8f, 38f));

                    UIKit.Place(
                        UIKit.Label(badge.transform, p.Callsign, 16, UIKit.Text, TextAnchor.MiddleLeft, true).rectTransform,
                        new Vector2(0f, 1f), new Vector2(26f, -6f), new Vector2(274f, 22f));
                    string sub = $"{OperatorLoadoutModel.RoleNamesRu[p.RoleIndex]} · {OperatorLoadoutModel.CamoNamesRu[p.CamoIndex]} · {currentStats.EffectiveMaxHp:0} HP";
                    UIKit.Place(
                        UIKit.Label(badge.transform, sub, 10, teamCol, TextAnchor.MiddleLeft, false).rectTransform,
                        new Vector2(0f, 1f), new Vector2(26f, -30f), new Vector2(274f, 18f));
                }
            }

            // Floating 3D Tarkov / Arena Breakout Slot Nodes (in Weapon Mode when not in ADS preview)
            if (isWpn && !studio.AdsPreview)
            {
                BuildFloatingCallouts(viewportRt, p);
            }

            // ADS mode banner if active
            if (isWpn && studio.AdsPreview)
            {
                Image adsTag = UIKit.Box(viewportRt, "AdsTag", new Color(0.08f, 0.30f, 0.20f, 0.82f));
                UIKit.Place(adsTag.rectTransform, new Vector2(1f, 1f), new Vector2(-12f, -12f), new Vector2(280f, 28f));
                UIKit.Place(
                    UIKit.Label(adsTag.transform, $"ВИД В ПРИЦЕЛ: {AttachmentCatalog.GetOptic((OpticType)p.Optic).NameRu}", 10, AccentGreen, TextAnchor.MiddleCenter, true).rectTransform,
                    new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(272f, 24f));
            }

            // Compact Stat Card (Bottom-Left in Full-Screen Tarkov Modding, Bottom-Right in Split-View)
            BuildCompactStatCard(viewportRt, bottomLeft: fullMod);

            // Contextual Tarkov Mod Picker Drawer (when a floating node is clicked in Full-Screen Modding)
            if (fullMod && isWpn && !studio.AdsPreview && openPopoverSlot.HasValue)
            {
                BuildTarkovSlotPopover(viewportRt, openPopoverSlot.Value, p, sys, wDef);
            }
        }

        private static bool IsSlotEquippedCustom(OperatorProfile p, GunsmithSlot slot)
        {
            switch (slot)
            {
                case GunsmithSlot.Optic: return p.Optic > 0;
                case GunsmithSlot.Muzzle: return p.Muzzle > 0;
                case GunsmithSlot.Grip: return p.Grip > 0;
                case GunsmithSlot.Laser: return p.Laser > 0;
                case GunsmithSlot.Flashlight: return p.Flashlight > 0;
                case GunsmithSlot.MagAmmo: return p.MagAmmo > 0;
                case GunsmithSlot.Finish: return p.WeaponFinishIndex > 0;
                default: return false;
            }
        }

        private static string GetSlotIconGlyph(GunsmithSlot slot, bool equipped)
        {
            switch (slot)
            {
                case GunsmithSlot.Optic: return equipped ? "[ + ]" : "[ · ]";
                case GunsmithSlot.Muzzle: return equipped ? "═══▪" : "══";
                case GunsmithSlot.Grip: return equipped ? "═╦═" : "───";
                case GunsmithSlot.Laser: return equipped ? "◉ ──" : "○";
                case GunsmithSlot.Flashlight: return equipped ? "☀ ▸" : "◌";
                case GunsmithSlot.MagAmmo: return equipped ? "▮▮" : "▮";
                case GunsmithSlot.Finish: return "◈";
                default: return "•";
            }
        }

        private void BuildFloatingCallouts(RectTransform parent, OperatorProfile p)
        {
            bool fullMod = IsFullScreenModding;
            GunsmithSlot[] slots =
            {
                GunsmithSlot.Optic,
                GunsmithSlot.Muzzle,
                GunsmithSlot.Laser,
                GunsmithSlot.Finish,
                GunsmithSlot.MagAmmo,
                GunsmithSlot.Grip,
                GunsmithSlot.Flashlight
            };

            // Separate background layer for lines & dots so leader lines NEVER render over node cards
            RectTransform linesLayer = UIKit.Node(parent, "CalloutLinesLayer");
            UIKit.Fill(linesLayer);
            RectTransform pillsLayer = UIKit.Node(parent, "CalloutPillsLayer");
            UIKit.Fill(pillsLayer);

            float cardW = fullMod ? 116f : 118f;
            float cardH = fullMod ? 58f : 34f;

            for (int i = 0; i < slots.Length; i++)
            {
                GunsmithSlot slot = slots[i];
                bool isSel = fullMod
                    ? (openPopoverSlot.HasValue && openPopoverSlot.Value == slot)
                    : ((activeTab == 2 && !showAllSlots && selectedSlot == slot) || studio.FocusedSlot == slot);
                bool isEquipped = IsSlotEquippedCustom(p, slot);

                Color lineCol = isSel
                    ? new Color(0.98f, 0.74f, 0.24f, 0.92f)
                    : (isEquipped ? new Color(0.38f, 0.78f, 1f, 0.56f) : new Color(0.55f, 0.65f, 0.76f, 0.34f));

                // Hairline connector BEHIND cards
                Image line = UIKit.Plain(linesLayer, "Line_" + slot, lineCol);
                line.raycastTarget = false;
                line.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
                line.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                line.rectTransform.pivot = new Vector2(0f, 0.5f);

                // 3D anchor dot on the weapon
                Color dotCol = isSel ? AccentAmber : (isEquipped ? AccentBlue : new Color(0.65f, 0.72f, 0.80f, 0.75f));
                Image dot = UIKit.Box(linesLayer, "Dot_" + slot, dotCol, UIKit.Pill);
                dot.raycastTarget = false;
                dot.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
                dot.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                dot.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                dot.rectTransform.sizeDelta = new Vector2(7f, 7f);

                // Clickable Tarkov square node card (in foreground layer)
                GameObject pillGo = new GameObject("Callout_" + slot, typeof(RectTransform), typeof(Image), typeof(Button));
                pillGo.transform.SetParent(pillsLayer, false);
                RectTransform pillRt = (RectTransform)pillGo.transform;
                pillRt.anchorMin = new Vector2(0.5f, 0.5f);
                pillRt.anchorMax = new Vector2(0.5f, 0.5f);
                pillRt.pivot = new Vector2(0.5f, 0.5f);
                pillRt.sizeDelta = new Vector2(cardW, cardH);

                Image pillBg = pillGo.GetComponent<Image>();
                pillBg.color = isSel
                    ? new Color(0.18f, 0.28f, 0.40f, 0.94f)
                    : new Color(0.045f, 0.062f, 0.088f, 0.86f);

                // Top thin highlight bar on card
                Color accentCol = isSel ? AccentAmber : (isEquipped ? AccentBlue : new Color(0.32f, 0.40f, 0.50f, 0.75f));
                Image accent = UIKit.Plain(pillRt, "Accent", accentCol);
                accent.raycastTarget = false;
                UIKit.Place(accent.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(cardW, 2f));

                Text titleTxt = UIKit.Label(pillRt, SlotShortTitles[(int)slot], 9, isSel ? AccentAmber : (isEquipped ? AccentBlue : MutedText), TextAnchor.MiddleLeft, true);
                titleTxt.raycastTarget = false;
                UIKit.Place(titleTxt.rectTransform, new Vector2(0f, 1f), new Vector2(7f, -3f), new Vector2(cardW - 22f, 13f));

                if (fullMod)
                {
                    // Status dot top-right of square Tarkov card
                    Image stDot = UIKit.Box(pillRt, "StatusDot", isEquipped ? AccentGreen : new Color(0.35f, 0.40f, 0.46f, 0.55f), UIKit.Pill);
                    stDot.raycastTarget = false;
                    UIKit.Place(stDot.rectTransform, new Vector2(1f, 1f), new Vector2(-7f, -7f), new Vector2(6f, 6f));

                    // Center icon / finish color swatch
                    if (slot == GunsmithSlot.Finish)
                    {
                        Image sw = UIKit.Box(pillRt, "Swatch", OperatorLoadoutSystem.GetWeaponFinishColor(p.WeaponFinishIndex));
                        sw.raycastTarget = false;
                        UIKit.Place(sw.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 0f), new Vector2(46f, 14f));
                    }
                    else
                    {
                        Color glyphCol = isSel ? AccentAmber : (isEquipped ? UIKit.Text : new Color(0.52f, 0.58f, 0.66f, 0.75f));
                        if (slot == GunsmithSlot.Laser && p.Laser == (int)LaserType.Red_PEQ15) glyphCol = AccentRed;
                        else if (slot == GunsmithSlot.Laser && p.Laser == (int)LaserType.Green_Perst4) glyphCol = AccentGreen;
                        Text glyph = UIKit.Label(pillRt, GetSlotIconGlyph(slot, isEquipped), 13, glyphCol, TextAnchor.MiddleCenter, true);
                        glyph.raycastTarget = false;
                        UIKit.Place(glyph.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 0f), new Vector2(cardW - 12f, 20f));
                    }
                }

                string valStr = Truncate(GetSlotValueShort(p, slot), 15);
                Text valTxt = UIKit.Label(pillRt, valStr, 10, isEquipped ? UIKit.Text : MutedText, fullMod ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft, false);
                valTxt.raycastTarget = false;
                UIKit.Place(valTxt.rectTransform, new Vector2(0f, 0f), new Vector2(6f, 3f), new Vector2(cardW - 12f, 16f));

                GunsmithSlot capturedSlot = slot;
                Button btn = pillGo.GetComponent<Button>();
                btn.onClick.AddListener(() =>
                {
                    if (IsFullScreenModding)
                    {
                        if (openPopoverSlot.HasValue && openPopoverSlot.Value == capturedSlot)
                        {
                            openPopoverSlot = null;
                            studio.FocusSlot(GunsmithSlot.None);
                        }
                        else
                        {
                            openPopoverSlot = capturedSlot;
                            selectedSlot = capturedSlot;
                            studio.SetMode(StudioPreviewMode.Weapon, resetCamera: false);
                            studio.FocusSlot(capturedSlot);
                        }
                    }
                    else
                    {
                        activeTab = 2;
                        selectedSlot = capturedSlot;
                        openPopoverSlot = capturedSlot;
                        showModNodes = true;
                        studio.SetMode(StudioPreviewMode.Weapon, resetCamera: false);
                        studio.FocusSlot(capturedSlot);
                    }
                    RebuildContent();
                });

                callouts.Add(new FloatingCalloutWidget
                {
                    Slot = slot,
                    PillRt = pillRt,
                    DotRt = dot.rectTransform,
                    LineRt = line.rectTransform,
                    PillBg = pillBg,
                    LineImg = line,
                    TitleTxt = titleTxt,
                    ValueTxt = valTxt
                });
            }
        }

        private void BuildTarkovSlotPopover(RectTransform parent, GunsmithSlot slot, OperatorProfile p, OperatorLoadoutSystem sys, WeaponDef wDef)
        {
            const float popW = 294f;
            const float popH = 408f;

            Image popFrame = UIKit.Box(parent, "TarkovSlotPopover", new Color(0.032f, 0.044f, 0.062f, 0.94f));
            UIKit.Place(popFrame.rectTransform, new Vector2(1f, 1f), new Vector2(-14f, -86f), new Vector2(popW, popH));
            popFrame.raycastTarget = true;

            // Top amber accent strip
            Image topBar = UIKit.Plain(popFrame.rectTransform, "PopoverAccent", AccentAmber);
            topBar.raycastTarget = false;
            UIKit.Place(topBar.rectTransform, new Vector2(0f, 1f), Vector2.zero, new Vector2(popW, 2.5f));

            UIKit.Place(
                UIKit.Label(popFrame.transform, $"УЗЕЛ: {SlotShortTitles[(int)slot]}", 12, AccentAmber, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(12f, -8f), new Vector2(226f, 22f));

            var closePop = UIKit.MakeButton(popFrame.transform, "✕", "", MutedText, () =>
            {
                openPopoverSlot = null;
                studio.FocusSlot(GunsmithSlot.None);
                RebuildContent();
            }, 12);
            UIKit.Place((RectTransform)closePop.Button.transform, new Vector2(1f, 1f), new Vector2(-8f, -6f), new Vector2(28f, 24f));

            // Scrollable options list
            Image listVp = UIKit.Box(popFrame.transform, "PopoverScrollVp", new Color(0f, 0f, 0f, 0.14f));
            UIKit.Place(listVp.rectTransform, new Vector2(0f, 1f), new Vector2(8f, -38f), new Vector2(popW - 16f, popH - 46f));
            listVp.gameObject.AddComponent<RectMask2D>();

            RectTransform content = UIKit.Node(listVp.transform, "PopoverContent");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;

            ScrollRect sr = listVp.gameObject.AddComponent<ScrollRect>();
            sr.content = content;
            sr.viewport = listVp.rectTransform;
            sr.horizontal = false;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 42f;
            sr.inertia = true;

            Image scrollBg = content.gameObject.AddComponent<Image>();
            scrollBg.color = new Color(0f, 0f, 0f, 0f);
            scrollBg.raycastTarget = true;

            float y = -6f;
            float rowW = popW - 28f;

            switch (slot)
            {
                case GunsmithSlot.Optic:
                    for (int i = 0; i < AttachmentCatalog.Optics.Length; i++)
                    {
                        int idx = i;
                        OpticSpec spec = AttachmentCatalog.Optics[i];
                        y = AddPopoverOptionRow(content, y, rowW, spec.NameRu, p.Optic == idx, p, wDef,
                            clone => clone.Optic = idx,
                            () => { p.Optic = idx; sys.Save(); RebuildContent(); });
                    }
                    if (p.Optic == (int)OpticType.FLIR_Thermal_2_8x)
                    {
                        UIKit.Place(UIKit.Label(content, "ПАЛИТРА ТЕПЛОВИЗОРА", 9, AccentBlue, TextAnchor.MiddleLeft, true).rectTransform,
                            new Vector2(0f, 1f), new Vector2(6f, y - 4f), new Vector2(rowW, 16f));
                        y -= 22f;
                        for (int i = 0; i < ThermalPaletteNamesRu.Length; i++)
                        {
                            int idx = i;
                            y = AddPopoverOptionRow(content, y, rowW, ThermalPaletteNamesRu[i], p.ThermalPalette == idx, p, wDef, null,
                                () => { p.ThermalPalette = idx; sys.Save(); RebuildContent(); });
                        }
                    }
                    break;

                case GunsmithSlot.Muzzle:
                    for (int i = 0; i < AttachmentCatalog.MuzzleNamesRu.Length; i++)
                    {
                        int idx = i;
                        y = AddPopoverOptionRow(content, y, rowW, AttachmentCatalog.MuzzleNamesRu[i], p.Muzzle == idx, p, wDef,
                            clone => clone.Muzzle = idx,
                            () => { p.Muzzle = idx; sys.Save(); RebuildContent(); });
                    }
                    break;

                case GunsmithSlot.Grip:
                    for (int i = 0; i < AttachmentCatalog.GripNamesRu.Length; i++)
                    {
                        int idx = i;
                        y = AddPopoverOptionRow(content, y, rowW, AttachmentCatalog.GripNamesRu[i], p.Grip == idx, p, wDef,
                            clone => clone.Grip = idx,
                            () => { p.Grip = idx; sys.Save(); RebuildContent(); });
                    }
                    break;

                case GunsmithSlot.Laser:
                    for (int i = 0; i < AttachmentCatalog.LaserNamesRu.Length; i++)
                    {
                        int idx = i;
                        y = AddPopoverOptionRow(content, y, rowW, AttachmentCatalog.LaserNamesRu[i], p.Laser == idx, p, wDef,
                            clone => clone.Laser = idx,
                            () => { p.Laser = idx; p.LaserOn = idx > 0; sys.Save(); RebuildContent(); });
                    }
                    break;

                case GunsmithSlot.Flashlight:
                    for (int i = 0; i < AttachmentCatalog.FlashlightNamesRu.Length; i++)
                    {
                        int idx = i;
                        y = AddPopoverOptionRow(content, y, rowW, AttachmentCatalog.FlashlightNamesRu[i], p.Flashlight == idx, p, wDef,
                            clone => clone.Flashlight = idx,
                            () => { p.Flashlight = idx; p.FlashlightOn = idx > 0; sys.Save(); RebuildContent(); });
                    }
                    break;

                case GunsmithSlot.MagAmmo:
                    for (int i = 0; i < AttachmentCatalog.MagAmmoNamesRu.Length; i++)
                    {
                        int idx = i;
                        y = AddPopoverOptionRow(content, y, rowW, AttachmentCatalog.MagAmmoNamesRu[i], p.MagAmmo == idx, p, wDef,
                            clone => clone.MagAmmo = idx,
                            () => { p.MagAmmo = idx; sys.Save(); RebuildContent(); });
                    }
                    break;

                case GunsmithSlot.Finish:
                    for (int i = 0; i < OperatorLoadoutModel.WeaponFinishNamesRu.Length; i++)
                    {
                        int idx = i;
                        bool sel = p.WeaponFinishIndex == idx;
                        var btn = UIKit.MakeButton(content, OperatorLoadoutModel.WeaponFinishNamesRu[i], "", sel ? AccentAmber : UIKit.Text, () =>
                        {
                            p.WeaponFinishIndex = idx;
                            sys.Save();
                            RebuildContent();
                        }, 11);
                        RectTransform brt = (RectTransform)btn.Button.transform;
                        UIKit.Place(brt, new Vector2(0f, 1f), new Vector2(6f, y), new Vector2(rowW, 30f));
                        if (sel) TintButton(btn.Button, CardAmberSel);
                        Image sw = UIKit.Box(brt, "Swatch", OperatorLoadoutSystem.GetWeaponFinishColor(idx));
                        sw.raycastTarget = false;
                        UIKit.Place(sw.rectTransform, new Vector2(0f, 0.5f), new Vector2(8f, 0f), new Vector2(12f, 16f));
                        y -= 34f;
                    }
                    break;
            }

            content.sizeDelta = new Vector2(0f, Mathf.Max(popH - 46f, Mathf.Abs(y) + 10f));
        }

        private float AddPopoverOptionRow(
            RectTransform parent,
            float y,
            float width,
            string label,
            bool selected,
            OperatorProfile p,
            WeaponDef wDef,
            Action<OperatorProfile> hoverMutate,
            Action onClick)
        {
            var btn = UIKit.MakeButton(parent, selected ? ("● " + label) : label, "", selected ? AccentAmber : UIKit.Text, onClick, 11);
            RectTransform rt = (RectTransform)btn.Button.transform;
            UIKit.Place(rt, new Vector2(0f, 1f), new Vector2(6f, y), new Vector2(width, 30f));
            if (selected) TintButton(btn.Button, CardAmberSel);

            if (hoverMutate != null)
            {
                SlotHoverRelay relay = btn.Button.gameObject.AddComponent<SlotHoverRelay>();
                relay.OnEnter = () => SetHoverPreview(p, wDef, label, hoverMutate);
                relay.OnExit = ClearHoverPreview;
            }

            return y - 34f;
        }

        private void UpdateFloatingCallouts()
        {
            if (callouts.Count == 0 || studio == null || viewportRt == null) return;

            bool fullMod = IsFullScreenModding;
            bool show = studio.Mode == StudioPreviewMode.Weapon && !studio.AdsPreview && (!fullMod || showModNodes);
            OperatorProfile p = OperatorLoadoutSystem.Instance?.ActiveProfile;
            WeaponDef wDef = p != null ? OperatorLoadoutSystem.FindWeaponDef(p.PrimaryWeaponId) : null;
            bool isPistol = wDef != null && wDef.Pistol;

            // Collect projected anchors for Top row (Optic, Laser, Muzzle) and Bottom row (Finish, MagAmmo, Grip, Flashlight)
            // Sorting each row dynamically by projected X guarantees leader lines NEVER cross each other even at 180-degree orbit!
            var topItems = new List<int>(3);
            var botItems = new List<int>(4);
            Vector2[] anchors = new Vector2[callouts.Count];

            for (int i = 0; i < callouts.Count; i++)
            {
                FloatingCalloutWidget c = callouts[i];
                if (c.PillRt == null) continue;

                bool slotAllowed = show && !(isPistol && c.Slot == GunsmithSlot.Grip);
                Vector2 vp = default;
                bool ok = slotAllowed && studio.TryGetSlotViewportPos(c.Slot, out vp);
                c.PillRt.gameObject.SetActive(ok);
                c.DotRt.gameObject.SetActive(ok);
                c.LineRt.gameObject.SetActive(ok);
                if (!ok) continue;

                float ax = (Mathf.Clamp(vp.x, 0.04f, 0.96f) - 0.5f) * activeViewportW;
                float ay = (Mathf.Clamp(vp.y, 0.06f, 0.94f) - 0.5f) * BodyH;
                anchors[i] = new Vector2(ax, ay);
                c.DotRt.anchoredPosition = anchors[i];

                if (c.Slot == GunsmithSlot.Optic || c.Slot == GunsmithSlot.Laser || c.Slot == GunsmithSlot.Muzzle)
                {
                    topItems.Add(i);
                }
                else
                {
                    botItems.Add(i);
                }
            }

            float halfH = fullMod ? 29f : 17f;
            float popShiftX = (fullMod && openPopoverSlot.HasValue) ? -120f : 0f;

            // Sort Top items left-to-right by live projected anchor X
            topItems.Sort((a, b) => anchors[a].x.CompareTo(anchors[b].x));
            Vector2[] topSlots = fullMod
                ? new[]
                {
                    new Vector2(-260f + popShiftX, 134f),
                    new Vector2(0f + popShiftX, 142f),
                    new Vector2(260f + popShiftX, 134f)
                }
                : new[]
                {
                    new Vector2(24f, 214f),
                    new Vector2(158f, 214f),
                    new Vector2(292f, 214f)
                };
            for (int k = 0; k < topItems.Count && k < topSlots.Length; k++)
            {
                int idx = topItems[k];
                PlaceCalloutWithEdgeLeader(callouts[idx], topSlots[k], anchors[idx], isTopPill: true, halfH: halfH);
            }

            // Sort Bottom items left-to-right by live projected anchor X (strictly clear of Stat Card, Popover & bottom edge!)
            botItems.Sort((a, b) => anchors[a].x.CompareTo(anchors[b].x));
            Vector2[] botSlots = fullMod
                ? new[]
                {
                    new Vector2(-245f + popShiftX * 0.45f, -166f),
                    new Vector2(-78f + popShiftX * 0.55f, -176f),
                    new Vector2(88f + popShiftX * 0.65f, -176f),
                    new Vector2(255f + popShiftX * 0.85f, -166f)
                }
                : new[]
                {
                    new Vector2(-292f, -138f),
                    new Vector2(-292f, -186f),
                    new Vector2(-158f, -186f),
                    new Vector2(-24f, -186f)
                };
            for (int k = 0; k < botItems.Count && k < botSlots.Length; k++)
            {
                int idx = botItems[k];
                PlaceCalloutWithEdgeLeader(callouts[idx], botSlots[k], anchors[idx], isTopPill: false, halfH: halfH);
            }
        }

        private static void PlaceCalloutWithEdgeLeader(FloatingCalloutWidget c, Vector2 pillPos, Vector2 anchorPos, bool isTopPill, float halfH)
        {
            c.PillRt.anchoredPosition = pillPos;
            // Start leader cleanly at card's bottom or top edge instead of behind text
            Vector2 edgeStart = pillPos + new Vector2(0f, isTopPill ? -halfH : halfH);
            Vector2 delta = anchorPos - edgeStart;
            float len = delta.magnitude;
            if (len > 4f)
            {
                c.LineRt.anchoredPosition = edgeStart;
                c.LineRt.sizeDelta = new Vector2(len, 1.35f);
                float ang = Mathf.Atan2(delta.y, delta.x) * Rad2Deg;
                c.LineRt.localRotation = Quaternion.Euler(0f, 0f, ang);
            }
            else
            {
                c.LineRt.sizeDelta = Vector2.zero;
            }
        }

        private void BuildCompactStatCard(RectTransform parent, bool bottomLeft = false)
        {
            Image card = UIKit.Box(parent, "StatCard", new Color(0.030f, 0.040f, 0.058f, 0.84f));
            UIKit.Place(card.rectTransform,
                bottomLeft ? new Vector2(0f, 0f) : new Vector2(1f, 0f),
                bottomLeft ? new Vector2(14f, 14f) : new Vector2(-12f, 12f),
                new Vector2(240f, 170f));
            card.raycastTarget = false;

            hoverHintText = UIKit.Label(card.transform, "ХАРАКТЕРИСТИКИ СБОРКИ", 10, AccentBlue, TextAnchor.MiddleLeft, true);
            hoverHintText.raycastTarget = false;
            UIKit.Place(hoverHintText.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -8f), new Vector2(222f, 16f));

            string[] labels = { "Огневая мощь", "Контроль отдачи", "Точность", "Скрытность", "Эргономика" };
            Color[] colors = { AccentAmber, AccentBlue, AccentGreen, AccentPurple, AccentCyan };

            float y = -28f;
            for (int i = 0; i < 5; i++)
            {
                Text lbl = UIKit.Label(card.transform, labels[i], 10, UIKit.Text, TextAnchor.MiddleLeft, false);
                lbl.raycastTarget = false;
                UIKit.Place(lbl.rectTransform, new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(126f, 15f));

                Text val = UIKit.Label(card.transform, "0", 10, MutedText, TextAnchor.MiddleRight, true);
                val.raycastTarget = false;
                UIKit.Place(val.rectTransform, new Vector2(1f, 1f), new Vector2(-12f, y), new Vector2(106f, 15f));

                Image track = UIKit.Box(card.transform, "Track_" + i, new Color(1f, 1f, 1f, 0.09f));
                track.raycastTarget = false;
                UIKit.Place(track.rectTransform, new Vector2(0f, 1f), new Vector2(12f, y - 16f), new Vector2(222f, 6f));

                Image fill = UIKit.Box(track.transform, "Fill", colors[i]);
                fill.raycastTarget = false;
                UIKit.Place(fill.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(100f, 6f));

                statBars[i] = new StatBarWidget
                {
                    Fill = fill,
                    ValueTxt = val,
                    BaseColor = colors[i],
                    TrackWidth = 222f
                };

                y -= 28f;
            }

            RefreshStatCardDisplay();
        }

        private void RefreshStatCardDisplay()
        {
            if (statBars[0] == null) return;

            OperatorStatSummary display = hasHoverStats ? hoverStats : currentStats;
            OperatorStatDiff diff = hasHoverStats
                ? OperatorLoadoutModel.CompareStats(currentStats, hoverStats)
                : new OperatorStatDiff(0f, currentStats.RecoilDelta, currentStats.AccuracyDelta, currentStats.StealthDelta, currentStats.ErgoDelta);

            if (hoverHintText != null)
            {
                hoverHintText.text = hasHoverStats && !string.IsNullOrEmpty(hoverLabel)
                    ? ("СРАВНЕНИЕ: " + Truncate(hoverLabel, 20))
                    : "ХАРАКТЕРИСТИКИ СБОРКИ";
                hoverHintText.color = hasHoverStats ? AccentAmber : AccentBlue;
            }

            float[] vals = { display.Firepower, display.RecoilControl, display.Accuracy, display.Stealth, display.Ergonomics };
            float[] deltas = { diff.FirepowerDiff, diff.RecoilDiff, diff.AccuracyDiff, diff.StealthDiff, diff.ErgoDiff };

            for (int i = 0; i < 5; i++)
            {
                StatBarWidget w = statBars[i];
                if (w == null || w.Fill == null || w.ValueTxt == null) continue;

                float v = Mathf.Clamp(vals[i], 0f, 100f);
                float d = deltas[i];
                w.Fill.rectTransform.sizeDelta = new Vector2(Mathf.Clamp(v / 100f, 0.03f, 1f) * w.TrackWidth, 6f);

                if (d > 0.5f)
                {
                    w.ValueTxt.text = $"{v:0} (+{d:0})";
                    w.ValueTxt.color = AccentGreen;
                }
                else if (d < -0.5f)
                {
                    w.ValueTxt.text = $"{v:0} ({d:0})";
                    w.ValueTxt.color = AccentRed;
                }
                else
                {
                    w.ValueTxt.text = $"{v:0}/100";
                    w.ValueTxt.color = MutedText;
                }
            }
        }

        private void SetHoverPreview(OperatorProfile baseProfile, WeaponDef wDef, string label, Action<OperatorProfile> mutate)
        {
            if (baseProfile == null || mutate == null)
            {
                ClearHoverPreview();
                return;
            }
            OperatorProfile clone = baseProfile.Clone();
            mutate(clone);
            hoverStats = EvaluateProfileStats(clone, wDef);
            hoverLabel = label ?? "";
            hasHoverStats = true;
            RefreshStatCardDisplay();
        }

        private void ClearHoverPreview()
        {
            if (!hasHoverStats) return;
            hasHoverStats = false;
            hoverLabel = "";
            RefreshStatCardDisplay();
        }

        private static OperatorStatSummary EvaluateProfileStats(OperatorProfile p, WeaponDef wDef)
        {
            return wDef != null
                ? OperatorLoadoutModel.EvaluateStats(p, wDef.MuzzleVelocity, wDef.Recoil, wDef.Dispersion, wDef.Mass, wDef.Suppressed)
                : OperatorLoadoutModel.EvaluateStats(p);
        }

        private void BuildBottomFooter(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys, bool inBattle)
        {
            // Left: toast or concise operator status strip
            string leftStatus;
            Color leftCol;
            if (!string.IsNullOrEmpty(statusToast) && Time.unscaledTime < statusToastUntil)
            {
                leftStatus = statusToast;
                leftCol = AccentGreen;
            }
            else
            {
                var gearList = new List<string>(5);
                if (p.HasNvg) gearList.Add("ПНВ");
                if (p.HasUnderbarrelGp25) gearList.Add("ГП-25");
                if (p.HasRiotShield) gearList.Add("Щит");
                if (p.HasFpvDrone) gearList.Add("FPV");
                if (p.HasAtgm) gearList.Add("ПТРК");
                string gStr = gearList.Count > 0 ? string.Join(" · ", gearList) : "Базовая экипировка";
                leftStatus = $"{p.Callsign} · {currentStats.EffectiveMaxHp:0} HP · Гранаты: {p.GrenadeCount} · {gStr}";
                leftCol = MutedText;
            }

            UIKit.Place(
                UIKit.Label(parent, leftStatus, 11, leftCol, TextAnchor.MiddleLeft, false).rectTransform,
                new Vector2(0f, 0f), new Vector2(20f, 14f), new Vector2(LeftPanelW, 34f));

            // Right: 1-Click Firing Range + Primary Action
            var rangeBtn = UIKit.MakeButton(parent, "В ТИР (ПОЛИГОН)", "play", AccentAmber, () =>
            {
                HideInternal();
                sys.LaunchFiringRange();
            }, 12);
            UIKit.Place((RectTransform)rangeBtn.Button.transform, new Vector2(0f, 0f), new Vector2(386f, 14f), new Vector2(200f, 38f));
            TintButton(rangeBtn.Button, CardAmberSel);

            if (inBattle)
            {
                var applyBtn = UIKit.MakeButton(parent, "Применить к текущему", "", AccentBlue, () =>
                {
                    sys.Save();
                    HideInternal();
                    sys.ApplyToCurrentOrSpawn();
                }, 12);
                UIKit.Place((RectTransform)applyBtn.Button.transform, new Vector2(0f, 0f), new Vector2(598f, 14f), new Vector2(226f, 38f));

                var spawnBtn = UIKit.MakeButton(parent, "В БОЙ ЗА БОЙЦА [F10]", "play", AccentGreen, () =>
                {
                    sys.Save();
                    HideInternal();
                    sys.SpawnAndPossessOperator();
                }, 13, big: true);
                UIKit.Place((RectTransform)spawnBtn.Button.transform, new Vector2(1f, 0f), new Vector2(-20f, 14f), new Vector2(278f, 38f));
                TintButton(spawnBtn.Button, CardGreenSel);
            }
            else
            {
                UIKit.Place(
                    UIKit.Label(parent, "В бою: [F10] спавн · [Shift+F10] редактор", 11, MutedText, TextAnchor.MiddleCenter, false).rectTransform,
                    new Vector2(0f, 0f), new Vector2(598f, 14f), new Vector2(264f, 38f));

                var saveBtn = UIKit.MakeButton(parent, "СОХРАНИТЬ ПРОФИЛЬ", "play", AccentGreen, () =>
                {
                    sys.Save();
                    SetToast($"Профиль «{p.Callsign}» сохранён! В бою [F10]");
                    RebuildContent();
                }, 13, big: true);
                UIKit.Place((RectTransform)saveBtn.Button.transform, new Vector2(1f, 0f), new Vector2(-20f, 14f), new Vector2(244f, 38f));
                TintButton(saveBtn.Button, CardGreenSel);
            }
        }

        // =========================================================================
        // TAB 1: OPERATOR (350px wide column, inner width 326px)
        // =========================================================================
        private float BuildTabOperator(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys)
        {
            float y = -12f;
            float innerW = LeftPanelW - 24f;
            float halfW = (innerW - 6f) * 0.5f;
            float thirdW = (innerW - 12f) / 3f;

            y = AddSectionTitle(parent, y, "ПОЗЫВНОЙ БОЙЦА");
            float cx = 12f;
            for (int i = 0; i < CallsignPresets.Length; i++)
            {
                string cs = CallsignPresets[i];
                bool sel = string.Equals(p.Callsign, cs, StringComparison.OrdinalIgnoreCase);
                var btn = UIKit.MakeButton(parent, cs, "", sel ? AccentBlue : UIKit.Text, () =>
                {
                    p.Callsign = cs;
                    sys.Save();
                    RebuildContent();
                }, 10);
                UIKit.Place((RectTransform)btn.Button.transform, new Vector2(0f, 1f), new Vector2(cx, y), new Vector2(thirdW, 30f));
                if (sel) TintButton(btn.Button, CardSelected);
                cx += thirdW + 6f;
                if ((i + 1) % 3 == 0) { cx = 12f; y -= 35f; }
            }
            y -= 8f;

            y = AddSectionTitle(parent, y, "СТОРОНА / ОТРЯД");
            for (int t = 0; t < OperatorLoadoutModel.TeamNamesRu.Length; t++)
            {
                int idx = t;
                bool sel = p.Team == idx;
                Color c = idx == 0 ? AccentBlue : AccentRed;
                var btn = UIKit.MakeButton(parent, idx == 0 ? "Альфа (Синие)" : "Браво (Красные)", "team", sel ? c : MutedText, () =>
                {
                    p.Team = idx;
                    sys.Save();
                    RebuildContent();
                }, 11);
                UIKit.Place((RectTransform)btn.Button.transform, new Vector2(0f, 1f), new Vector2(12f + idx * (halfW + 6f), y), new Vector2(halfW, 32f));
                if (sel) TintButton(btn.Button, new Color(c.r, c.g, c.b, 0.22f));
            }
            y -= 42f;

            y = AddSectionTitle(parent, y, "СПЕЦИАЛИЗАЦИЯ / КЛАСС");
            int col = 0;
            for (int r = 0; r < OperatorLoadoutModel.RoleNamesRu.Length; r++)
            {
                int idx = r;
                bool sel = p.RoleIndex == idx;
                var btn = UIKit.MakeButton(parent, OperatorLoadoutModel.RoleNamesRu[r], "", sel ? AccentGreen : UIKit.Text, () =>
                {
                    p.RoleIndex = idx;
                    sys.Save();
                    RebuildContent();
                }, 10);
                UIKit.Place((RectTransform)btn.Button.transform, new Vector2(0f, 1f), new Vector2(12f + col * (halfW + 6f), y), new Vector2(halfW, 30f));
                if (sel) TintButton(btn.Button, CardGreenSel);
                col++;
                if (col >= 2) { col = 0; y -= 35f; }
            }
            if (col != 0) y -= 35f;
            y -= 6f;

            y = AddSectionTitle(parent, y, "КАМУФЛЯЖ ФОРМЫ (3D ПРЕВЬЮ)");
            col = 0;
            for (int c = 0; c < OperatorLoadoutModel.CamoNamesRu.Length; c++)
            {
                int idx = c;
                bool sel = p.CamoIndex == idx;
                var btn = UIKit.MakeButton(parent, OperatorLoadoutModel.CamoNamesRu[c], "", sel ? AccentBlue : UIKit.Text, () =>
                {
                    p.CamoIndex = idx;
                    sys.Save();
                    RebuildContent();
                }, 10);
                RectTransform brt = (RectTransform)btn.Button.transform;
                UIKit.Place(brt, new Vector2(0f, 1f), new Vector2(12f + col * (halfW + 6f), y), new Vector2(halfW, 32f));
                if (sel) TintButton(btn.Button, CardSelected);

                Image swatch = UIKit.Box(brt, "Swatch", OperatorLoadoutSystem.GetCamoPreviewColor(idx));
                swatch.raycastTarget = false;
                UIKit.Place(swatch.rectTransform, new Vector2(0f, 0.5f), new Vector2(8f, 0f), new Vector2(10f, 18f));

                col++;
                if (col >= 2) { col = 0; y -= 37f; }
            }
            if (col != 0) y -= 37f;
            y -= 6f;

            y = AddSectionTitle(parent, y, "КЛАСС БРОНЕЗАЩИТЫ");
            for (int a = 0; a < OperatorLoadoutModel.ArmorNamesRu.Length; a++)
            {
                int idx = a;
                bool sel = p.ArmorTier == idx;
                var btn = UIKit.MakeButton(parent, OperatorLoadoutModel.ArmorNamesRu[a], "", sel ? AccentAmber : UIKit.Text, () =>
                {
                    p.ArmorTier = idx;
                    sys.Save();
                    RebuildContent();
                }, 11);
                UIKit.Place((RectTransform)btn.Button.transform, new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(innerW, 32f));
                if (sel) TintButton(btn.Button, CardAmberSel);
                y -= 36f;
            }
            y -= 6f;

            y = AddToggleRow(
                parent, y,
                "Автоспавн бойца при старте боя",
                "Иначе нажмите [F10] в бою для входа за бойца",
                p.AutoSpawnOnBattleStart,
                val =>
                {
                    p.AutoSpawnOnBattleStart = val;
                    sys.Save();
                    RebuildContent();
                });

            return Mathf.Abs(y);
        }

        // =========================================================================
        // TAB 2: WEAPONS (350px wide column, inner width 326px)
        // =========================================================================
        private float BuildTabWeapons(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys)
        {
            float y = -12f;
            float innerW = LeftPanelW - 24f;
            float halfW = (innerW - 6f) * 0.5f;

            y = AddSectionTitle(parent, y, "ОСНОВНОЕ ОРУЖИЕ (КЛИК - 3D ПРЕВЬЮ)");
            float fx = 12f;
            float pillW = (innerW - (WeaponFilterLabels.Length - 1) * 4f) / WeaponFilterLabels.Length;
            for (int f = 0; f < WeaponFilterLabels.Length; f++)
            {
                int idx = f;
                bool sel = weaponFilter == idx;
                var fb = UIKit.MakeButton(parent, WeaponFilterLabels[f], "", sel ? AccentBlue : MutedText, () =>
                {
                    weaponFilter = idx;
                    RebuildContent();
                }, 9);
                UIKit.Place((RectTransform)fb.Button.transform, new Vector2(0f, 1f), new Vector2(fx, y), new Vector2(pillW, 28f));
                if (sel) TintButton(fb.Button, CardSelected);
                fx += pillW + 4f;
            }
            y -= 36f;

            WeaponDef[] all = WeaponCatalog.All ?? Array.Empty<WeaponDef>();
            for (int i = 0; i < all.Length; i++)
            {
                WeaponDef w = all[i];
                if (w == null || w.Class == WeaponClass.Pistol || w.Class == WeaponClass.Launcher) continue;
                if (!MatchesWeaponFilter(w, weaponFilter)) continue;

                string wid = w.Id;
                bool sel = string.Equals(p.PrimaryWeaponId, wid, StringComparison.OrdinalIgnoreCase);

                Image card = UIKit.Box(parent, "WpnCard_" + wid, sel ? CardSelected : CardBg);
                UIKit.Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(innerW, 48f));

                UIKit.Place(
                    UIKit.Label(card.transform, w.Name, 12, sel ? AccentBlue : UIKit.Text, TextAnchor.MiddleLeft, true).rectTransform,
                    new Vector2(0f, 1f), new Vector2(10f, -5f), new Vector2(innerW - 102f, 20f));

                UIKit.Place(
                    UIKit.Label(card.transform, $"{w.Caliber} · {w.Rpm:0} в/м · {w.Magazine} патр.", 10, MutedText, TextAnchor.MiddleLeft, false).rectTransform,
                    new Vector2(0f, 1f), new Vector2(10f, -25f), new Vector2(innerW - 102f, 16f));

                var pickBtn = UIKit.MakeButton(card.transform, sel ? "АКТИВНО" : "ВЫБРАТЬ", "", sel ? AccentGreen : UIKit.Text, () =>
                {
                    p.PrimaryWeaponId = wid;
                    sys.Save();
                    studio.SetMode(StudioPreviewMode.Weapon, resetCamera: false);
                    RebuildContent();
                }, 10);
                UIKit.Place((RectTransform)pickBtn.Button.transform, new Vector2(1f, 0.5f), new Vector2(-8f, 0f), new Vector2(78f, 28f));

                y -= 53f;
            }
            y -= 8f;

            y = AddSectionTitle(parent, y, "ВТОРИЧНОЕ ОРУЖИЕ (ПИСТОЛЕТ)");
            int col = 0;
            for (int i = 0; i < OperatorLoadoutModel.SidearmIds.Length; i++)
            {
                string sid = OperatorLoadoutModel.SidearmIds[i];
                bool sel = string.Equals(p.SidearmWeaponId, sid, StringComparison.OrdinalIgnoreCase);
                var sb = UIKit.MakeButton(parent, OperatorLoadoutModel.SidearmNamesRu[i], "", sel ? AccentGreen : UIKit.Text, () =>
                {
                    p.SidearmWeaponId = sid;
                    sys.Save();
                    RebuildContent();
                }, 10);
                UIKit.Place((RectTransform)sb.Button.transform, new Vector2(0f, 1f), new Vector2(12f + col * (halfW + 6f), y), new Vector2(halfW, 30f));
                if (sel) TintButton(sb.Button, CardGreenSel);
                col++;
                if (col >= 2) { col = 0; y -= 35f; }
            }
            if (col != 0) y -= 35f;

            return Mathf.Abs(y);
        }

        // =========================================================================
        // TAB 3: GUNSMITH (Arena Breakout Slot Picker + Hover Stat Deltas)
        // =========================================================================
        private float BuildTabGunsmith(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys, WeaponDef wDef)
        {
            float y = -12f;

            y = AddSectionTitle(parent, y, "УЗЕЛ ОРУЖИЯ (ИЛИ КЛИКНИТЕ НА 3D-МОДЕЛЬ)");

            // 8 compact slot buttons (2 rows x 4 cols)
            float slotPillW = (LeftPanelW - 24f - 12f) / 4f;
            string[] slotPills = { "Прицел", "Дульник", "Рукоять", "ЛЦУ", "Фонарь", "Магазин", "Окраска", "Все узлы" };
            for (int i = 0; i < slotPills.Length; i++)
            {
                int idx = i;
                bool isAll = i == 7;
                bool sel = isAll ? showAllSlots : (!showAllSlots && (int)selectedSlot == idx);
                int c = i % 4;
                int r = i / 4;
                var btn = UIKit.MakeButton(parent, slotPills[i], "", sel ? AccentAmber : MutedText, () =>
                {
                    if (isAll)
                    {
                        showAllSlots = true;
                        studio.FocusSlot(GunsmithSlot.None);
                    }
                    else
                    {
                        showAllSlots = false;
                        selectedSlot = (GunsmithSlot)idx;
                        studio.SetMode(StudioPreviewMode.Weapon, resetCamera: false);
                        studio.FocusSlot(selectedSlot);
                    }
                    RebuildContent();
                }, 10);
                UIKit.Place((RectTransform)btn.Button.transform, new Vector2(0f, 1f), new Vector2(12f + c * (slotPillW + 4f), y - r * 33f), new Vector2(slotPillW, 29f));
                if (sel) TintButton(btn.Button, CardAmberSel);
            }
            y -= 74f;

            if (showAllSlots || selectedSlot == GunsmithSlot.Optic)
            {
                y = AddSectionTitle(parent, y, "ОПТИКА И КОЛЛИМАТОРЫ (НАВЕДИТЕ ДЛЯ СРАВНЕНИЯ)");
                for (int i = 0; i < AttachmentCatalog.Optics.Length; i++)
                {
                    int idx = i;
                    OpticSpec spec = AttachmentCatalog.Optics[i];
                    y = AddGunsmithOptionRow(parent, y, spec.NameRu, p.Optic == idx, p, wDef,
                        clone => clone.Optic = idx,
                        () =>
                        {
                            p.Optic = idx;
                            sys.Save();
                            RebuildContent();
                        });
                }

                if (p.Optic == (int)OpticType.FLIR_Thermal_2_8x)
                {
                    y -= 4f;
                    y = AddSectionTitle(parent, y, "ПАЛИТРА ТЕПЛОВИЗОРА FLIR");
                    for (int i = 0; i < ThermalPaletteNamesRu.Length; i++)
                    {
                        int idx = i;
                        y = AddGunsmithOptionRow(parent, y, ThermalPaletteNamesRu[i], p.ThermalPalette == idx, p, wDef, null, () =>
                        {
                            p.ThermalPalette = idx;
                            sys.Save();
                            RebuildContent();
                        });
                    }
                }
                y -= 6f;
            }

            if (showAllSlots || selectedSlot == GunsmithSlot.Muzzle)
            {
                y = AddSectionTitle(parent, y, "ДУЛЬНЫЕ УСТРОЙСТВА (ГЛУШИТЕЛИ / ДТК)");
                for (int i = 0; i < AttachmentCatalog.MuzzleNamesRu.Length; i++)
                {
                    int idx = i;
                    y = AddGunsmithOptionRow(parent, y, AttachmentCatalog.MuzzleNamesRu[i], p.Muzzle == idx, p, wDef,
                        clone => clone.Muzzle = idx,
                        () =>
                        {
                            p.Muzzle = idx;
                            sys.Save();
                            RebuildContent();
                        });
                }
                y -= 6f;
            }

            if (showAllSlots || selectedSlot == GunsmithSlot.Grip)
            {
                y = AddSectionTitle(parent, y, "ПОДСТВОЛЬНАЯ РУКОЯТЬ И СОШКИ");
                for (int i = 0; i < AttachmentCatalog.GripNamesRu.Length; i++)
                {
                    int idx = i;
                    y = AddGunsmithOptionRow(parent, y, AttachmentCatalog.GripNamesRu[i], p.Grip == idx, p, wDef,
                        clone => clone.Grip = idx,
                        () =>
                        {
                            p.Grip = idx;
                            sys.Save();
                            RebuildContent();
                        });
                }
                y -= 6f;
            }

            if (showAllSlots || selectedSlot == GunsmithSlot.Laser)
            {
                y = AddSectionTitle(parent, y, "ЛАЗЕРНЫЙ ЦЕЛЕУКАЗАТЕЛЬ (ЛЦУ)");
                for (int i = 0; i < AttachmentCatalog.LaserNamesRu.Length; i++)
                {
                    int idx = i;
                    y = AddGunsmithOptionRow(parent, y, AttachmentCatalog.LaserNamesRu[i], p.Laser == idx, p, wDef,
                        clone => clone.Laser = idx,
                        () =>
                        {
                            p.Laser = idx;
                            p.LaserOn = idx > 0;
                            sys.Save();
                            RebuildContent();
                        });
                }
                y -= 6f;
            }

            if (showAllSlots || selectedSlot == GunsmithSlot.Flashlight)
            {
                y = AddSectionTitle(parent, y, "ТАКТИЧЕСКИЙ ФОНАРЬ");
                for (int i = 0; i < AttachmentCatalog.FlashlightNamesRu.Length; i++)
                {
                    int idx = i;
                    y = AddGunsmithOptionRow(parent, y, AttachmentCatalog.FlashlightNamesRu[i], p.Flashlight == idx, p, wDef,
                        clone => clone.Flashlight = idx,
                        () =>
                        {
                            p.Flashlight = idx;
                            p.FlashlightOn = idx > 0;
                            sys.Save();
                            RebuildContent();
                        });
                }
                y -= 6f;
            }

            if (showAllSlots || selectedSlot == GunsmithSlot.MagAmmo)
            {
                y = AddSectionTitle(parent, y, "МАГАЗИН И ТИП БОЕПРИПАСОВ");
                for (int i = 0; i < AttachmentCatalog.MagAmmoNamesRu.Length; i++)
                {
                    int idx = i;
                    y = AddGunsmithOptionRow(parent, y, AttachmentCatalog.MagAmmoNamesRu[i], p.MagAmmo == idx, p, wDef,
                        clone => clone.MagAmmo = idx,
                        () =>
                        {
                            p.MagAmmo = idx;
                            sys.Save();
                            RebuildContent();
                        });
                }
                y -= 6f;
            }

            if (showAllSlots || selectedSlot == GunsmithSlot.Finish)
            {
                y = AddSectionTitle(parent, y, "ПОКРЫТИЕ / ОКРАСКА ОРУЖИЯ");
                for (int i = 0; i < OperatorLoadoutModel.WeaponFinishNamesRu.Length; i++)
                {
                    int idx = i;
                    bool sel = p.WeaponFinishIndex == idx;
                    var btn = UIKit.MakeButton(parent, OperatorLoadoutModel.WeaponFinishNamesRu[i], "", sel ? AccentAmber : UIKit.Text, () =>
                    {
                        p.WeaponFinishIndex = idx;
                        sys.Save();
                        RebuildContent();
                    }, 12);
                    RectTransform brt = (RectTransform)btn.Button.transform;
                    UIKit.Place(brt, new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(LeftPanelW - 24f, 32f));
                    if (sel) TintButton(btn.Button, CardAmberSel);

                    Image sw = UIKit.Box(brt, "FinishSwatch", OperatorLoadoutSystem.GetWeaponFinishColor(idx));
                    sw.raycastTarget = false;
                    UIKit.Place(sw.rectTransform, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(14f, 18f));

                    y -= 36f;
                }
            }

            return Mathf.Abs(y);
        }

        private float AddGunsmithOptionRow(
            RectTransform parent,
            float y,
            string label,
            bool selected,
            OperatorProfile p,
            WeaponDef wDef,
            Action<OperatorProfile> hoverMutate,
            Action onClick)
        {
            var btn = UIKit.MakeButton(parent, selected ? ("●  " + label) : label, "", selected ? AccentBlue : UIKit.Text, onClick, 11);
            RectTransform rt = (RectTransform)btn.Button.transform;
            UIKit.Place(rt, new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(LeftPanelW - 24f, 32f));
            if (selected) TintButton(btn.Button, CardSelected);

            if (hoverMutate != null)
            {
                SlotHoverRelay relay = btn.Button.gameObject.AddComponent<SlotHoverRelay>();
                relay.OnEnter = () => SetHoverPreview(p, wDef, label, hoverMutate);
                relay.OnExit = ClearHoverPreview;
            }

            return y - 36f;
        }

        // =========================================================================
        // TAB 4: TACTICAL GEAR (350px wide column, inner width 326px)
        // =========================================================================
        private float BuildTabGear(RectTransform parent, OperatorProfile p, OperatorLoadoutSystem sys)
        {
            float y = -12f;
            float innerW = LeftPanelW - 24f;

            y = AddSectionTitle(parent, y, "БОЕКОМПЛЕКТ ГРАНАТ");
            Image gCard = UIKit.Box(parent, "GrenadeCard", CardBg);
            UIKit.Place(gCard.rectTransform, new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(innerW, 46f));
            UIKit.Place(
                UIKit.Label(gCard.transform, $"Гранаты (Ф-1 / такт.):  {p.GrenadeCount} шт.", 12, UIKit.Text, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(innerW - 110f, 26f));

            var minusBtn = UIKit.MakeButton(gCard.transform, "-", "", AccentRed, () =>
            {
                p.GrenadeCount = Math.Max(0, p.GrenadeCount - 1);
                sys.Save();
                RebuildContent();
            }, 18);
            UIKit.Place((RectTransform)minusBtn.Button.transform, new Vector2(1f, 0.5f), new Vector2(-88f, 0f), new Vector2(36f, 28f));

            var plusBtn = UIKit.MakeButton(gCard.transform, "+", "", AccentGreen, () =>
            {
                p.GrenadeCount = Math.Min(6, p.GrenadeCount + 1);
                sys.Save();
                RebuildContent();
            }, 18);
            UIKit.Place((RectTransform)plusBtn.Button.transform, new Vector2(1f, 0.5f), new Vector2(-44f, 0f), new Vector2(36f, 28f));
            y -= 56f;

            y = AddSectionTitle(parent, y, "СПЕЦИАЛЬНОЕ СНАРЯЖЕНИЕ (ВИДНО НА 3D-БОЙЦЕ)");

            y = AddToggleRow(parent, y, "Прибор ночного видения (ПНВ)", "Активация в бою клавишей [N] и ИК-лазер", p.HasNvg, v =>
            {
                p.HasNvg = v; sys.Save(); RebuildContent();
            });
            y = AddToggleRow(parent, y, "Подствольный гранатомёт ГП-25", "Выстрел ВОГ-25 в бою по клавише [U]", p.HasUnderbarrelGp25, v =>
            {
                p.HasUnderbarrelGp25 = v; sys.Save(); RebuildContent();
            });
            y = AddToggleRow(parent, y, "Штурмовой баллистический щит", "Экипируется при спавне ([J] - убрать/достать)", p.HasRiotShield, v =>
            {
                p.HasRiotShield = v; sys.Save(); RebuildContent();
            });
            y = AddToggleRow(parent, y, "Ударный FPV-дрон камикадзе", "Запуск FPV в бою клавишей [F8]", p.HasFpvDrone, v =>
            {
                p.HasFpvDrone = v; sys.Save(); RebuildContent();
            });
            y = AddToggleRow(parent, y, "Переносной ПТРК (Корнет / Javelin)", "Запуск ракеты по технике клавишей [F9]", p.HasAtgm, v =>
            {
                p.HasAtgm = v; sys.Save(); RebuildContent();
            });

            return Mathf.Abs(y);
        }

        private float AddSectionTitle(RectTransform parent, float y, string title)
        {
            UIKit.Place(
                UIKit.Label(parent, title, 10, AccentBlue, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(LeftPanelW - 24f, 18f));
            return y - 22f;
        }

        private float AddToggleRow(RectTransform parent, float y, string title, string desc, bool value, Action<bool> onChanged)
        {
            float innerW = LeftPanelW - 24f;
            Image card = UIKit.Box(parent, "Toggle_" + title, value ? new Color(0.18f, 0.28f, 0.20f, 0.30f) : CardBg);
            UIKit.Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(innerW, 50f));

            UIKit.Place(
                UIKit.Label(card.transform, title, 11, UIKit.Text, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(10f, -6f), new Vector2(innerW - 88f, 20f));

            UIKit.Place(
                UIKit.Label(card.transform, desc, 9, MutedText, TextAnchor.MiddleLeft, false).rectTransform,
                new Vector2(0f, 1f), new Vector2(10f, -26f), new Vector2(innerW - 88f, 16f));

            var btn = UIKit.MakeButton(card.transform, value ? "ВКЛ" : "ВЫКЛ", "", value ? AccentGreen : MutedText, () => onChanged(!value), 10);
            UIKit.Place((RectTransform)btn.Button.transform, new Vector2(1f, 0.5f), new Vector2(-8f, 0f), new Vector2(68f, 28f));
            if (value) TintButton(btn.Button, CardGreenSel);

            return y - 56f;
        }

        private static string GetSlotValueShort(OperatorProfile p, GunsmithSlot slot)
        {
            string raw;
            switch (slot)
            {
                case GunsmithSlot.Optic: raw = AttachmentCatalog.GetOptic((OpticType)p.Optic).NameRu; break;
                case GunsmithSlot.Muzzle: raw = AttachmentCatalog.MuzzleNamesRu[p.Muzzle]; break;
                case GunsmithSlot.Grip: raw = AttachmentCatalog.GripNamesRu[p.Grip]; break;
                case GunsmithSlot.Laser: raw = AttachmentCatalog.LaserNamesRu[p.Laser]; break;
                case GunsmithSlot.Flashlight: raw = AttachmentCatalog.FlashlightNamesRu[p.Flashlight]; break;
                case GunsmithSlot.MagAmmo: raw = AttachmentCatalog.MagAmmoNamesRu[p.MagAmmo]; break;
                case GunsmithSlot.Finish: raw = OperatorLoadoutModel.WeaponFinishNamesRu[p.WeaponFinishIndex]; break;
                default: return "";
            }
            if (string.IsNullOrEmpty(raw)) return "";
            int paren = raw.IndexOf(" (");
            if (paren > 2) raw = raw.Substring(0, paren).Trim();
            return raw;
        }

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= maxLen) return s ?? "";
            return s.Substring(0, maxLen - 1) + "…";
        }

        private static bool MatchesWeaponFilter(WeaponDef w, int filter)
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

        private static void TintButton(Button btn, Color c)
        {
            if (btn == null) return;
            Image img = btn.GetComponent<Image>();
            if (img != null) img.color = c;
        }

        private void SetToast(string msg)
        {
            statusToast = msg ?? "";
            statusToastUntil = Time.unscaledTime + 4.0f;
        }

        private sealed class StudioViewportInput : MonoBehaviour, IPointerDownHandler, IPointerClickHandler, IDragHandler, IScrollHandler
        {
            public OperatorPreviewStudio Studio;
            public Action OnBackgroundClick;
            private bool dragged;

            public void OnPointerDown(PointerEventData eventData)
            {
                dragged = false;
            }

            public void OnDrag(PointerEventData eventData)
            {
                dragged = true;
                if (Studio == null) return;
                Studio.AddOrbitDrag(eventData.delta.x, eventData.delta.y);
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                if (!dragged)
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

        private sealed class SlotHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public Action OnEnter;
            public Action OnExit;

            public void OnPointerEnter(PointerEventData eventData) => OnEnter?.Invoke();
            public void OnPointerExit(PointerEventData eventData) => OnExit?.Invoke();
        }
    }
}
