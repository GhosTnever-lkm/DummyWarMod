using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Autopilot;
using DummyWarMod.CameraFx;
using DummyWarMod.Civilians;
using DummyWarMod.Maps;
using DummyWarMod.Missions;
using DummyWarMod.Optimization;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.TestLab;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.UI;

namespace DummyWarMod.UI
{
    /// <summary>
    /// Native DummyWar UIKit-based ScreenSpaceOverlay Canvas UI (100% razor-sharp at native resolution
    /// even when 3D Render Scale is lowered to 480p or 360p!):
    ///   - Compact Live FPS / FrameTime / 3D vs UI resolution HUD (top-right)
    ///   - Smart Autopilot tactical status banner (top-center when L is active)
    ///   - F8: Quick Optimization, 3D Render Scale & Autopilot Control Panel
    ///   - U : Live Weapon Customization Workbench (modifies the gun right in your hands!)
    /// </summary>
    public sealed partial class ModUI : MonoBehaviour
    {
        public static ModUI Instance { get; private set; }
        public static bool IsAnyWindowOpen => (Instance != null && (Instance.showMenu || Instance.showWorkbench || Instance.IsMissionResultVisible)) || QuickBattleConstructorUI.IsOpen;
        public static int LastEscConsumedFrame { get; private set; } = -1;
        public static void ConsumeEscapeThisFrame() { LastEscConsumedFrame = Time.frameCount; }
        public void OpenModMenuDirect() { SetWindows(true, false); }
        public void CloseMenu() { SetWindows(false, false); }
        public void OpenWorkbenchFromRadial() { SetWindows(false, true); }
        private bool IsMissionResultVisible => MissionDirector.Instance != null && MissionDirector.Instance.IsResultCardVisible;

        private Canvas canvas;
        private RectTransform root;

        // Always-on HUDs
        private GameObject perfHudObj;
        private Text perfHudText;
        private GameObject botBannerObj;
        private Text botBannerText;
        private GameObject powHudObj;
        private Text powHudTitle;
        private Text powHudBody;
        private GameObject squadHudObj;
        private Text squadHudTitle;
        private Text squadHudBody;
        private GameObject pickupHudObj;
        private Text pickupHudText;
        private GameObject gunCamHudObj;
        private Text gunCamHudText;
        private GameObject labHudObj;
        private Text labHudText;
        private GameObject physHudObj;
        private Text physHudText;
        private RectTransform xrayPanel;
        internal bool XrayPanelVisible => xrayPanel != null && xrayPanel.gameObject.activeInHierarchy;
        private Text xrayTitleText;
        private Text xraySubject;
        private readonly Text[] xrayKeys = new Text[4];
        private readonly Text[] xrayValues = new Text[4];
        private AnatomyModel shownAnatomy;
        private int shownNumber, shownHits, shownRigCount = -1;
        private string shownEffect;
        private GameObject missionHudObj;
        private Text missionHudTitle;
        private Text missionHudBody;
        private GameObject missionStartBarObj;
        private string lastStartBarMissionId;
        private GameObject missionResultObj;
        private string lastResultMissionId;
        private MissionStatus lastResultStatus;
        private Image flashOverlayImg;

        // Windows
        private GameObject menuPanelObj;
        private GameObject workbenchPanelObj;
        private bool showMenu;
        private bool showWorkbench;
        private int menuTab;      // 0 = Optimization, 1 = Combat/TestLab, 2 = Missions, 3 = Campaign, 4 = Autopilot, 5 = Keys
        private int arsenalTab;   // 0 = Weapons/Grenades, 1 = Attachments/Mods, 2 = Player/Cheats/Spawn
        private int vehicleSpawnMode; // 0 = Free (Player), 1 = Alpha AI, 2 = Bravo AI
        private readonly Dictionary<string, float> savedScrollY = new Dictionary<string, float>(20);
        private string lastMenuScrollKey;
        private string lastWorkbenchScrollKey;
        private ArsenalModCategory activeModCategory = ArsenalModCategory.All;
        private ArsenalWeaponFilter activeWeaponFilter = ArsenalWeaponFilter.All;

        private bool cursorOverridden;
        private float nextHudRefresh;
        private CarriedRifle lastWorkbenchRifle;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            BuildBaseCanvas();
        }

        private static float SafeFinite(float v, float fallback = 0f)
        {
            return (float.IsNaN(v) || float.IsInfinity(v)) ? fallback : v;
        }

        private void OnDisable()
        {
            RestoreCursor();
        }

        private void OnDestroy()
        {
            RestoreCursor();
            showMenu = false;
            showWorkbench = false;
            lastWorkbenchRifle = null;
            lastStartBarMissionId = null;
            lastResultMissionId = null;
            lastResultStatus = MissionStatus.NotStarted;
            menuPanelObj = null;
            workbenchPanelObj = null;
            missionStartBarObj = null;
            missionResultObj = null;
            if (canvas != null)
            {
                Destroy(canvas.gameObject);
                canvas = null;
            }
            root = null;
            if (Instance == this)
            {
                Instance = null;
                TacticalTheme.ClearCaches();
            }
        }

        private static Image CreateHudBox(Transform parent, string name, Vector2 anchor, Vector2 pos, Vector2 size, Color leftStripe)
        {
            Image box = TacticalTheme.CreatePanel(parent, name, TacticalTheme.BgPanel, TacticalTheme.BorderHairline, raycast: false);
            Place(box.rectTransform, anchor, pos, size);
            Image bar = TacticalTheme.CreateHairline(box.transform, "Stripe", leftStripe);
            bar.rectTransform.anchorMin = new Vector2(0f, 0f);
            bar.rectTransform.anchorMax = new Vector2(0f, 1f);
            bar.rectTransform.pivot = new Vector2(0f, 0.5f);
            bar.rectTransform.anchoredPosition = Vector2.zero;
            bar.rectTransform.sizeDelta = new Vector2(2f, -4f);
            return box;
        }

        private void BuildBaseCanvas()
        {
            canvas = UIKit.Canvas(transform, "DummyWarMod_OverlayCanvas", 95);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            root = (RectTransform)canvas.transform;

            // 1. Live FPS / Resolution HUD (Top-Right, matte graphite pill — hidden on menus/pause/gunsmith!)
            Image hudBox = CreateHudBox(root, "PerfHud", new Vector2(1f, 1f), new Vector2(-14f, -74f), new Vector2(680f, 28f), TacticalTheme.AccentSteel);
            perfHudText = TacticalTheme.CreateText(hudBox.transform, "FPS: -- | 3D: --  UI: --", 12, TacticalTheme.TextPrimary, TextAnchor.MiddleRight, false);
            Place(perfHudText.rectTransform, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(654f, 24f));
            perfHudObj = hudBox.gameObject;

            // 1b. Dedicated AI_TEST_LAB status pill
            Image labBox = CreateHudBox(root, "TestLabHud", new Vector2(1f, 1f), new Vector2(-14f, -108f), new Vector2(560f, 26f), TacticalTheme.AccentSteel);
            labHudText = TacticalTheme.CreateText(labBox.transform, "", 12, TacticalTheme.AccentSteel, TextAnchor.MiddleRight, true);
            Place(labHudText.rectTransform, new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(538f, 22f));
            labHudObj = labBox.gameObject;
            labHudObj.SetActive(false);

            // 1c. Compact Clinical Physiology HUD pill
            Image physBox = CreateHudBox(root, "PhysHud", new Vector2(1f, 1f), new Vector2(-14f, -108f), new Vector2(680f, 26f), TacticalTheme.AccentNegative);
            physHudText = TacticalTheme.CreateText(physBox.transform, "", 12, TacticalTheme.TextPrimary, TextAnchor.MiddleRight, true);
            Place(physHudText.rectTransform, new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(658f, 22f));
            physHudObj = physBox.gameObject;
            physHudObj.SetActive(false);
            BuildXrayPanel();

            // 2. Autopilot Tactical Status Banner (Top-Center)
            Image banBox = CreateHudBox(root, "BotBanner", new Vector2(0.5f, 1f), new Vector2(0f, -50f), new Vector2(780f, 34f), TacticalTheme.AccentPositive);
            botBannerText = TacticalTheme.CreateText(banBox.transform, "АВТОПИЛОТ-БОТ АКТИВЕН (L — ВЫКЛ)", 14, TacticalTheme.AccentPositive, TextAnchor.MiddleCenter, true);
            Place(botBannerText.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(756f, 30f));
            botBannerObj = banBox.gameObject;
            botBannerObj.SetActive(false);

            // 3. Interactive Prisoner Command HUD
            Image powBox = CreateHudBox(root, "PowCommandHud", new Vector2(1f, 0.5f), new Vector2(-22f, -40f), new Vector2(368f, 248f), TacticalTheme.AccentBrass);
            powHudTitle = TacticalTheme.CreateText(powBox.transform, "ПЛЕННЫЙ — ПРИКАЗЫ [Y]", 14, TacticalTheme.AccentBrass, TextAnchor.MiddleLeft, true);
            Place(powHudTitle.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -10f), new Vector2(340f, 24f));
            Image powSep = TacticalTheme.CreateHairline(powBox.transform, "PowSep", TacticalTheme.BorderHairline);
            Place(powSep.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -36f), new Vector2(340f, 1f));
            powHudBody = TacticalTheme.CreateText(powBox.transform, "", 13, TacticalTheme.TextPrimary, TextAnchor.UpperLeft, false, wrap: true);
            Place(powHudBody.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -42f), new Vector2(340f, 198f));
            powHudObj = powBox.gameObject;
            powHudObj.SetActive(false);

            // 3b. Interactive Player Squad Tactical Command HUD
            Image sqBox = CreateHudBox(root, "SquadCommandHud", new Vector2(1f, 0.5f), new Vector2(-22f, -40f), new Vector2(368f, 224f), TacticalTheme.AccentOrange);
            squadHudTitle = TacticalTheme.CreateText(sqBox.transform, "ОТРЯД — ПРИКАЗЫ [U]", 14, TacticalTheme.AccentOrange, TextAnchor.MiddleLeft, true);
            Place(squadHudTitle.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -10f), new Vector2(340f, 24f));
            Image sqSep = TacticalTheme.CreateHairline(sqBox.transform, "SqSep", TacticalTheme.BorderHairline);
            Place(sqSep.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -36f), new Vector2(340f, 1f));
            squadHudBody = TacticalTheme.CreateText(sqBox.transform, "", 13, TacticalTheme.TextPrimary, TextAnchor.UpperLeft, false, wrap: true);
            Place(squadHudBody.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -42f), new Vector2(340f, 174f));
            squadHudObj = sqBox.gameObject;
            squadHudObj.SetActive(false);

            // 4. Dropped Weapon Pickup Prompt (Bottom-Center)
            Image pickBox = CreateHudBox(root, "WeaponPickupHud", new Vector2(0.5f, 0f), new Vector2(0f, 112f), new Vector2(548f, 32f), TacticalTheme.AccentOrange);
            pickupHudText = TacticalTheme.CreateText(pickBox.transform, "", 13, TacticalTheme.TextPrimary, TextAnchor.MiddleCenter, true);
            Place(pickupHudText.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(524f, 28f));
            pickupHudObj = pickBox.gameObject;
            pickupHudObj.SetActive(false);

            // 5. Weapon-Mounted Gun Cam REC Badge (Top-Left)
            Image gcBox = CreateHudBox(root, "GunCamHud", new Vector2(0f, 1f), new Vector2(16f, -74f), new Vector2(520f, 28f), TacticalTheme.AccentNegative);
            gunCamHudText = TacticalTheme.CreateText(gcBox.transform, "", 13, TacticalTheme.AccentNegative, TextAnchor.MiddleLeft, true);
            Place(gunCamHudText.rectTransform, new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(496f, 24f));
            gunCamHudObj = gcBox.gameObject;
            gunCamHudObj.SetActive(false);

            // 6. Tactical Mission Objective HUD (Top-Left, below GunCam bar)
            Image misBox = CreateHudBox(root, "MissionHud", new Vector2(0f, 1f), new Vector2(16f, -108f), new Vector2(610f, 68f), TacticalTheme.AccentOrange);
            missionHudTitle = TacticalTheme.CreateText(misBox.transform, "", 16, TacticalTheme.AccentOrange, TextAnchor.MiddleLeft, true);
            Place(missionHudTitle.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -6f), new Vector2(584f, 24f));
            missionHudBody = TacticalTheme.CreateText(misBox.transform, "", 14, TacticalTheme.TextPrimary, TextAnchor.UpperLeft, false, wrap: true);
            Place(missionHudBody.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -31f), new Vector2(584f, 35f));
            missionHudObj = misBox.gameObject;
            missionHudObj.SetActive(false);

            // 7. Fullscreen non-blocking Flashbang ("Zarya-2") white blind overlay
            flashOverlayImg = UIKit.Box(root, "FlashbangOverlay", new Color(1f, 0.99f, 0.95f, 0f));
            flashOverlayImg.raycastTarget = false;
            RectTransform frt = flashOverlayImg.rectTransform;
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.offsetMin = Vector2.zero;
            frt.offsetMax = Vector2.zero;
            flashOverlayImg.transform.SetAsFirstSibling();
            flashOverlayImg.gameObject.SetActive(false);

            TacticalTheme.ApplyTypography(root);
        }

        private void Update()
        {
            if (canvas == null) BuildBaseCanvas();

            if (flashOverlayImg != null)
            {
                float fa = SafeFinite(FlashbangSystem.CurrentPlayerFlashAlpha, 0f);
                bool activeFlash = fa > 0.002f;
                if (flashOverlayImg.gameObject.activeSelf != activeFlash)
                    flashOverlayImg.gameObject.SetActive(activeFlash);
                if (activeFlash)
                    flashOverlayImg.color = new Color(1f, 0.99f, 0.95f, Mathf.Clamp01(fa));
            }

            if (SandboxEditor.Typing) return;

            if (Input.GetKeyDown(ModConfig.MenuKey.Value))
            {
                if (OperatorLoadoutUI.IsOpen) OperatorLoadoutUI.Close();
                SetWindows(!showMenu, false);
            }

            if (Input.GetKeyDown(ModConfig.WorkbenchKey.Value))
            {
                if (!GameMenu.Blocking && !AutopilotManager.IsActive)
                {
                    if (OperatorLoadoutUI.IsOpen) OperatorLoadoutUI.Close();
                    SetWindows(false, !showWorkbench);
                }
            }

            if ((showMenu || showWorkbench || IsMissionResultVisible) && Input.GetKeyDown(KeyCode.Escape))
            {
                LastEscConsumedFrame = Time.frameCount;
                if (showMenu || showWorkbench) SetWindows(false, false);
                else if (MissionDirector.Instance != null && MissionDirector.Instance.IsResultCardVisible)
                {
                    MissionDirector.Instance.DismissResultCard();
                    DestroyMissionResultCard();
                    SyncCursor();
                }
            }

            // Refresh Workbench if player's rifle changed while open
            if (showWorkbench)
            {
                CarriedRifle cur = GetPlayerRifle();
                if (cur != lastWorkbenchRifle)
                {
                    lastWorkbenchRifle = cur;
                    RebuildWorkbench();
                }
            }

            if (xrayPanel != null && xrayPanel.gameObject.activeSelf && (GameMenu.Blocking || OperatorLoadoutUI.IsOpen || IsAnyWindowOpen))
                xrayPanel.gameObject.SetActive(false);

            // Immediately suppress PerfHud on Pause / Menus / ModUI / Gunsmith (zero 0.20s lag!)
            if (perfHudObj != null && (GameMenu.Blocking || OperatorLoadoutUI.IsOpen || showMenu || showWorkbench))
            {
                if (perfHudObj.activeSelf) perfHudObj.SetActive(false);
            }

            // Update HUDs cleanly (4x/sec for text to save zero GC!)
            if (Time.unscaledTime >= nextHudRefresh)
            {
                nextHudRefresh = Time.unscaledTime + 0.20f;
                RefreshHuds();
            }
        }

        private void RefreshHuds()
        {
            bool gunsmithOpen = OperatorLoadoutUI.IsOpen;
            if (perfHudObj != null)
            {
                bool showPerf = ModConfig.ShowPerfHud.Value && !gunsmithOpen && !GameMenu.Blocking && !showMenu && !showWorkbench && BattleDirector.Instance != null;
                if (perfHudObj.activeSelf != showPerf) perfHudObj.SetActive(showPerf);
                if (showPerf && perfHudText != null && OptimizationManager.Instance != null)
                {
                    float fps = SafeFinite(OptimizationManager.Instance.CurrentFps, 0f);
                    float ms = SafeFinite(OptimizationManager.Instance.FrameMs, 0f);
                    int w3d = RenderScaleSystem.Instance != null ? RenderScaleSystem.Instance.Current3DWidth : Screen.width;
                    int h3d = RenderScaleSystem.Instance != null ? RenderScaleSystem.Instance.Current3DHeight : Screen.height;
                    float ramMb = SafeFinite(OptimizationManager.Instance.CurrentRamMb, 0f);
                    string god = PlayerSandboxController.GodModeEnabled ? " | GOD" : "";
                    string inf = PlayerSandboxController.InfiniteAmmoEnabled ? " | ∞" : "";
                    string vehStr = "";
                    TacticalVehicleSystem vs = TacticalVehicleSystem.Instance;
                    if (vs != null && vs.IsPlayerInVehicle && vs.DrivenVehicle != null)
                    {
                        TacticalVehicle dv = vs.DrivenVehicle;
                        float maxHp = Mathf.Max(1f, SafeFinite(dv.Spec.MaxHp, 100f));
                        int hpPct = Mathf.Clamp(Mathf.RoundToInt((SafeFinite(dv.CurrentHp, 0f) / maxHp) * 100f), 0, 100);
                        int kmh = Mathf.RoundToInt(Mathf.Abs(SafeFinite(dv.CurrentSpeedMps, 0f)) * 3.6f);
                        string fireTag = dv.EngineOnFire ? " [ОГОНЬ!]" : "";
                        vehStr = $" | [{dv.Spec.DisplayNameRu}: {hpPct}% | {kmh} км/ч | {dv.Spec.CannonCaliberMm:0.#}мм | WASD+ЛКМ+ПКМ | F выход]{fireTag}";
                    }
                    perfHudText.text = $"FPS: {Mathf.RoundToInt(fps)} ({ms:0.0}ms) | RAM:{ramMb:0}MB | 3D:{w3d}×{h3d} UI:{Screen.width}×{Screen.height}{god}{inf}{vehStr} | {ModConfig.AutopilotKey.Value} {ModConfig.WorkbenchKey.Value} {ModConfig.MenuKey.Value} | H Осмотр | F Техника";
                }
            }

            if (labHudObj != null)
            {
                bool showLab = !gunsmithOpen && TestLabRunner.Instance != null && TestLabRunner.Instance.IsRunning && !string.IsNullOrEmpty(TestLabRunner.Instance.LiveStatusLine);
                if (labHudObj.activeSelf != showLab) labHudObj.SetActive(showLab);
                if (showLab) labHudText.text = TestLabRunner.Instance.LiveStatusLine;
            }

            if (physHudObj != null)
            {
                HemodynamicsState ps = HemodynamicsState.CreateHealthy();
                bool hasPhys = DeepPhysiologyRuntime.Instance != null
                    && DeepPhysiologyRuntime.Instance.TryGetPlayerState(out ps, out _);
                bool injured = hasPhys && (ps.BloodVolumeMl < 4950f || ps.Shock != ShockStage.None
                    || ps.PneumothoraxSeverity01 > 0.05f || ps.SpinalLevel != SpinalInjuryLevel.None
                    || ps.LimbBleedMlPerSec > 0.1f || ps.TorsoBleedMlPerSec > 0.1f);
                bool showPhys = !gunsmithOpen && injured && (labHudObj == null || !labHudObj.activeSelf);
                if (physHudObj.activeSelf != showPhys) physHudObj.SetActive(showPhys);
                if (showPhys && physHudText != null)
                {
                    string shockLbl = ps.Shock == ShockStage.None ? "Норма"
                        : (ps.Shock == ShockStage.Stage1_Compensated ? "Шок I"
                        : (ps.Shock == ShockStage.Stage2_Decompensated ? "Шок II"
                        : (ps.Shock == ShockStage.Stage3_Critical ? "Шок III!" : "ТЕРМИН. IV!")));
                    string extra = ps.PneumothoraxSeverity01 > 0.05f && !ps.ChestSealApplied ? " | ПНЕВМОТОРАКС" : "";
                    physHudText.text = $"Кровь: {SafeFinite(ps.BloodVolumeMl, 0f):0}мл | АД: {SafeFinite(ps.SystolicBp, 0f):0}/{SafeFinite(ps.DiastolicBp, 0f):0} | ЧСС: {SafeFinite(ps.HeartRateBpm, 0f):0} | SpO2: {SafeFinite(ps.SpO2Percent, 0f):0}% | {shockLbl}{extra}";
                    physHudText.color = ps.Shock >= ShockStage.Stage3_Critical ? TacticalTheme.AccentNegative : (ps.Shock >= ShockStage.Stage1_Compensated ? TacticalTheme.AccentBrass : TacticalTheme.AccentPositive);
                }
            }

            if (powHudObj != null)
            {
                TacticalCombatManager tac = TacticalCombatManager.Instance;
                bool showPow = !gunsmithOpen && tac != null && tac.IsPowMenuOpen && !IsAnyWindowOpen;
                if (powHudObj.activeSelf != showPow) powHudObj.SetActive(showPow);
                if (showPow)
                {
                    CombatBrain tgt = tac.ActivePowMenuTarget;
                    SoldierTacticalState st = tgt != null ? tac.GetState(tgt) : null;
                    if (tgt != null && st != null)
                    {
                        string cmdStr = PrisonerModel.CommandLabelRu(st.PowCommand);
                        string phaseStr = PrisonerModel.PhaseLabelRu(st.LastPowPosture.Phase);
                        string arch = BotPersonalityModel.ArchetypeNameRu(st.LastDecision.EffectiveArchetype);
                        string emo = BotPersonalityModel.EmotionNameRu(st.CurrentEmotion);
                        bool suspiciousClose = !st.CompletelyDisarmed && st.Perfidy == PerfidyState.FakingSurrender
                            && BattleDirector.Instance != null && BattleDirector.Instance.Possessed != null
                            && Vector3.Distance(TacticalCombatManager.SafePos(BattleDirector.Instance.Possessed), TacticalCombatManager.SafePos(tgt)) <= 6.5f;
                        string armHint = st.CompletelyDisarmed
                            ? "Обыскан (безоружен)"
                            : (suspiciousClose ? "НЕ обыскан! (нервно тянется к поясу — [4]!)" : "НЕ обыскан! ([4] обыскать)");
                        powHudTitle.text = $"ПЛЕННЫЙ: {tgt.name}";
                        powHudBody.text =
                            $"Поза: {phaseStr} ({cmdStr})\n" +
                            $"Характер: {arch} ({emo})  |  {armHint}\n\n" +
                            "[1]  Идти за мной (Конвой)\n" +
                            "[2]  Встать на колени!\n" +
                            "[3]  Лечь на землю!\n" +
                            "[4]  Обыскать и сбросить ВСЁ оружие/гранаты\n" +
                            "[5]  Отправить в тыл (пункт пленных)\n" +
                            "[6]  Отпустить (повышает сдачу врагов)\n" +
                            "[Y / Esc]  Закрыть";
                    }
                    else
                    {
                        powHudObj.SetActive(false);
                    }
                }
            }

            if (squadHudObj != null)
            {
                TacticalCombatManager tac = TacticalCombatManager.Instance;
                bool showSquad = !gunsmithOpen && tac != null && tac.IsSquadMenuOpen && !tac.IsPowMenuOpen && !IsAnyWindowOpen;
                if (squadHudObj.activeSelf != showSquad) squadHudObj.SetActive(showSquad);
                if (showSquad)
                {
                    string kSq = ModConfig.SquadCommandKey.Value.ToString();
                    var ord = tac.ActivePlayerSquadOrder;
                    string curStatus = ord.IsActive(Time.time) && tac.ActivePlayerOrderUnitCount > 0
                        ? $"{TacticalCoordinatorModel.PlayerOrderNameRu(ord.Kind)} ({tac.ActivePlayerOrderUnitCount} б., {ord.RemainingSeconds(Time.time):0}с)"
                        : "Вольно (нет активного приказа)";
                    squadHudTitle.text = $"ОТРЯД — ПРИКАЗЫ [{kSq}]";
                    squadHudBody.text =
                        $"Текущий: {curStatus}\n\n" +
                        "[1]  За мной (сопровождение)\n" +
                        "[2]  Держать точку прицела\n" +
                        "[3]  Подавить точку прицела\n" +
                        "[4]  Фланг / Штурм точки\n" +
                        "[5]  Вольно (отменить приказ)\n" +
                        $"[{kSq} / Esc]  Закрыть";
                }
            }

            if (botBannerObj != null)
            {
                bool showBot = !gunsmithOpen && AutopilotManager.IsActive && ModConfig.BotShowStatusHud.Value && AutopilotManager.Instance != null;
                if (botBannerObj.activeSelf != showBot) botBannerObj.SetActive(showBot);
                if (showBot)
                {
                    string tgt = string.IsNullOrEmpty(AutopilotManager.Instance.TargetInfo) ? "" : ("  •  " + AutopilotManager.Instance.TargetInfo);
                    botBannerText.text = $"[АВТОПИЛОТ-БОТ • {ModConfig.AutopilotKey.Value} — ВЫКЛ]   {AutopilotManager.Instance.StatusText}{tgt}";
                }
            }

            if (pickupHudObj != null)
            {
                string missionPrompt = MissionDirector.Instance != null ? MissionDirector.Instance.InteractPromptText : null;
                string jamPrompt = WeaponModSystem.ActiveJamPromptText();
                string prompt = !string.IsNullOrEmpty(missionPrompt)
                    ? missionPrompt
                    : (!string.IsNullOrEmpty(jamPrompt)
                        ? jamPrompt
                        : (WeaponDropPickupSystem.Instance != null ? WeaponDropPickupSystem.Instance.PickupPromptText : null));
                bool showPick = !gunsmithOpen && !string.IsNullOrEmpty(prompt) && !IsAnyWindowOpen;
                if (pickupHudObj.activeSelf != showPick) pickupHudObj.SetActive(showPick);
                if (showPick) pickupHudText.text = prompt;
            }

            if (gunCamHudObj != null)
            {
                string gcLabel = WeaponCameraController.ActiveHudLabel();
                bool showGc = !gunsmithOpen && !string.IsNullOrEmpty(gcLabel) && !IsAnyWindowOpen;
                if (gunCamHudObj.activeSelf != showGc) gunCamHudObj.SetActive(showGc);
                if (showGc) gunCamHudText.text = gcLabel;
            }

            RefreshMissionHudAndResultCard(gunsmithOpen);
            RefreshXrayPanel();
        }

        private void BuildXrayPanel()
        {
            var corner = new Vector2(0f, 1f);
            xrayPanel = TacticalTheme.CreatePanel(root, "XRayHud", TacticalTheme.BgPanelOpaque, TacticalTheme.BorderSubtle, false).rectTransform;
            var title = TacticalTheme.CreateText(xrayPanel, "РЕНТГЕН", 13, TacticalTheme.AccentOrange, TextAnchor.MiddleLeft, true);
            xrayTitleText = title;
            Place(title.rectTransform, corner, new Vector2(12f, -9f), new Vector2(120f, 20f));
            xraySubject = TacticalTheme.CreateText(xrayPanel, "", 14, TacticalTheme.TextPrimary, TextAnchor.MiddleRight);
            Place(xraySubject.rectTransform, corner, new Vector2(132f, -9f), new Vector2(144f, 20f));
            var line = TacticalTheme.CreateHairline(xrayPanel, "Divider", TacticalTheme.BorderSubtle);
            Place(line.rectTransform, corner, new Vector2(1f, -38f), new Vector2(286f, 1f));
            string[] labels = { "Кость", "Орган", "Путь", "Эффект" };
            for (int i = 0; i < labels.Length; i++)
            {
                xrayKeys[i] = TacticalTheme.CreateText(xrayPanel, labels[i], 14, TacticalTheme.TextSecondary, TextAnchor.UpperLeft);
                xrayValues[i] = TacticalTheme.CreateText(xrayPanel, "", 14, TacticalTheme.TextPrimary, TextAnchor.UpperLeft, wrap: true);
            }
            xrayPanel.gameObject.SetActive(false);
        }

        private void RefreshXrayPanel()
        {
            var view = DeepAnatomyVisualSystem.Instance;
            bool show = view != null && view.XRayEnabled && !GameMenu.Blocking && !OperatorLoadoutUI.IsOpen && !IsAnyWindowOpen;
            bool wasVisible = xrayPanel.gameObject.activeSelf;
            if (wasVisible != show) xrayPanel.gameObject.SetActive(show);
            if (!show) { shownAnatomy = null; return; }

            float top = missionHudObj.activeSelf ? 180f : gunCamHudObj.activeSelf ? 112f : 20f;
            if (ModConfig.ShowFormationWindHud != null && ModConfig.ShowFormationWindHud.Value)
            {
                bool perfHudOn = PerformanceGovernorSystem.Instance != null && PerformanceGovernorSystem.Instance.ShowPerfHud;
                float chipBottomScreenPx = (perfHudOn ? 88f : 58f) + 22f;
                float canvasScale = (canvas != null && canvas.scaleFactor > 0.01f)
                    ? canvas.scaleFactor
                    : (Screen.height > 0 ? Screen.height / 1080f : 1f);
                float minTopBelowChip = Mathf.Ceil(chipBottomScreenPx / Mathf.Max(0.25f, canvasScale)) + 10f;
                if (top < minTopBelowChip) top = minTopBelowChip;
            }
            var target = view.SelectedTarget;
            int number = target != null ? view.SelectedNumber : 0;
            var model = ModConfig.EnableDeepAnatomy.Value ? TacticalCombatManager.Instance?.InspectAnatomy(target) : null;
            int hits = model?.PathCount ?? 0;
            string effect = model == null ? "Нет данных" : XrayEffect(model.GetSnapshot(), hits);
            if (target != null && DeepPhysiologyRuntime.Instance != null
                && DeepPhysiologyRuntime.Instance.TryGetState(target, out var vital, out _))
            {
                if (vital.SpO2Percent < 90f) effect = "Нехватка кислорода";
                else if (vital.PneumothoraxSeverity01 > 0.05f && !vital.ChestSealApplied) effect = "Дыхание затруднено";
                else if (vital.LimbBleedMlPerSec + vital.TorsoBleedMlPerSec > 0.1f)
                    effect = hits == 0 || effect == "Без ограничений" ? "Кровопотеря" : effect;
            }
            int activeRigs = view.ActiveRigCount;
            if (wasVisible && model == shownAnatomy && number == shownNumber && hits == shownHits && effect == shownEffect
                && activeRigs == shownRigCount && Mathf.Abs(xrayPanel.anchoredPosition.y + top) < 0.5f) return;
            shownAnatomy = model;
            shownHits = hits;
            shownNumber = number;
            shownEffect = effect;
            shownRigCount = activeRigs;
            if (xrayTitleText != null) xrayTitleText.text = $"РЕНТГЕН ({activeRigs}/8)";
            xraySubject.text = number == 0 ? "Цель не выбрана" : $"Боец № {number:00}";
            var corner = new Vector2(0f, 1f);
            if (number == 0)
            {
                for (int i = 0; i < xrayKeys.Length; i++) xrayKeys[i].enabled = xrayValues[i].enabled = false;
                Place(xrayPanel, corner, new Vector2(20f, -top), new Vector2(288f, 39f));
                return;
            }

            string lifeStatus = target == null || target.Body == null ? "—"
                : (target.Body.Dead ? "Убит"
                : (target.Vitals != null && target.Vitals.Consciousness < 0.30f ? "Без сознания" : "Жив"));
            if (target != null && target.Vitals != null && !target.Body.Dead)
            {
                float bloodLeft = Mathf.Max(0f, 5000f - target.Vitals.BloodLost);
                lifeStatus += $" · {bloodLeft:0} мл · SpO2 {target.Vitals.Oxygen * 100f:0}%";
            }
            if (effect == "Нет данных" || effect == "Ранений нет" || effect == "Без ограничений")
                effect = lifeStatus;
            else
                effect = lifeStatus + " — " + effect;

            AnatomyPath path = model?.LastPath ?? default;
            string bone = FlagName((int)path.FirstBone, BoneLabels);
            string organ = FlagName((int)path.FirstOrgan, OrganLabels);
            string route = hits == 0 ? "—" : RegionLabels[(int)path.Region];
            if (path.OrganFirst) route += " → " + organ;
            if (path.FirstBone != 0) route += " → " + bone;
            if (path.FirstOrgan != 0 && !path.OrganFirst) route += " → " + organ;
            if (hits > 0 && path.FirstBone == 0 && path.FirstOrgan == 0) route += " → мягкие ткани";
            if (path.Stopped) route += " → стоп";
            if (hits > 1) route = $"#{hits}  {route}";
            if (path.Fractures != 0) bone = "Перелом: " + FlagName((int)path.Fractures, BoneLabels);
            float y = 48f;
            void Row(int index, string value)
            {
                xrayKeys[index].enabled = xrayValues[index].enabled = true;
                xrayValues[index].text = value;
                Place(xrayKeys[index].rectTransform, corner, new Vector2(12f, -y), new Vector2(68f, 20f));
                var rect = xrayValues[index].rectTransform;
                Place(rect, corner, new Vector2(80f, -y), new Vector2(196f, 20f));
                float height = Mathf.Max(20f, Mathf.Ceil(xrayValues[index].preferredHeight));
                rect.sizeDelta = new Vector2(196f, height);
                y += height + 3f;
            }
            Row(0, bone);
            Row(1, organ);
            Row(2, route);
            Row(3, effect);
            Place(xrayPanel, corner, new Vector2(20f, -top), new Vector2(288f, y + 8f));
        }

        private static string XrayEffect(AnatomySnapshot state, int hits)
        {
            if (state.BreathingParalyzed) return "Дыхание остановлено";
            if (state.LegsParalyzed) return "Паралич ног";
            if (state.ArmsParalyzed) return "Паралич рук";
            if (state.Blinded) return "Зрение потеряно";
            if (state.LungDamaged || state.WindKnockedOut || state.ThroatDamaged) return "Дыхание затруднено";
            if (state.AimSwayMult > 1.01f) return "Хват ослаблен";
            if (state.MoveSpeedMult < 0.99f) return "Движение замедлено";
            if (state.ExtraInternalBleedRate > 0f) return "Кровопотеря";
            return hits == 0 && state.AllInjuries == 0 && state.AllFractures == 0 ? "Ранений нет" : "Без ограничений";
        }

        // Index by region or bit position, matching the simulation enums.
        private static readonly string[] RegionLabels = { "Голова", "Грудь", "Таз", "Бедро", "Голень", "Плечо", "Предплечье", "Кисть", "Стопа" };
        private static readonly string[] BoneLabels = { "череп", "челюсть", "шейный отдел", "грудной отдел", "поясница", "рёбра / грудина", "таз",
            "левая ключица", "правая ключица", "левая рука", "правая рука", "левое бедро", "правое бедро", "левое колено", "правое колено",
            "левая голень", "правая голень", "левый локоть", "правый локоть", "левый голеностоп", "правый голеностоп", "лопатка" };
        private static readonly string[] OrganLabels = { "мозг", "глаза", "челюсть", "трахея", "сонная артерия", "шейный отдел", "грудной отдел",
            "поясница", "сердце", "левое лёгкое", "правое лёгкое", "диафрагма", "аорта", "печень", "селезёнка", "ЖКТ", "почки", "таз",
            "бедренная артерия", "бедро", "плечевая артерия", "плечо", "подключичная артерия", "подвздошная артерия", "подколенная артерия",
            "лучевая артерия", "полая вена" };

        private static string FlagName(int mask, string[] names)
        {
            for (int i = 0; i < names.Length; i++)
                if ((mask & (1 << i)) != 0) return names[i];
            return "—";
        }

        private void RefreshMissionHudAndResultCard(bool gunsmithOpen)
        {
            MissionDirector md = MissionDirector.Instance;
            bool active = md != null && md.IsMissionActive && md.ActiveDef != null;

            if (missionHudObj != null)
            {
                bool showHud = !gunsmithOpen && active && !md.IsAwaitingStart && !showMenu && !showWorkbench;
                if (missionHudObj.activeSelf != showHud) missionHudObj.SetActive(showHud);
                if (showHud && missionHudTitle != null && missionHudBody != null)
                {
                    MissionDefinition def = md.ActiveDef;
                    MissionRuntimeState st = md.State;
                    float elapsed = Mathf.Max(0f, SafeFinite(st.ElapsedSec, 0f));
                    int mins = Mathf.FloorToInt(elapsed / 60f);
                    int secs = Mathf.FloorToInt(elapsed % 60f);
                    string badge = st.Status == MissionStatus.Victory ? " [ПОБЕДА]"
                        : (st.Status == MissionStatus.Defeat ? " [ПОРАЖЕНИЕ]" : "");
                    missionHudTitle.color = st.Status == MissionStatus.Victory ? TacticalTheme.AccentPositive
                        : (st.Status == MissionStatus.Defeat ? TacticalTheme.AccentNegative : TacticalTheme.AccentOrange);
                    string banner = string.IsNullOrEmpty(st.StatusBannerRu) ? $"{def.TitleRu}{badge}" : st.StatusBannerRu;
                    missionHudTitle.text = $"{banner}  •  {mins:00}:{secs:00}" + (def.IsCampaign ? "" : "  (F2 — сброс)");
                    missionHudBody.text = string.IsNullOrEmpty(st.ProgressLineRu) ? def.ObjectiveShortRu : st.ProgressLineRu;
                }
            }

            bool wantStartBar = !gunsmithOpen && active && md.IsAwaitingStart && !showMenu && !showWorkbench && !GameMenu.Blocking;
            if (wantStartBar)
            {
                if (missionStartBarObj == null || lastStartBarMissionId != md.ActiveDef.Id)
                {
                    RebuildMissionStartBar(md.ActiveDef);
                    lastStartBarMissionId = md.ActiveDef.Id;
                }
            }
            else if (missionStartBarObj != null)
            {
                Destroy(missionStartBarObj);
                missionStartBarObj = null;
                lastStartBarMissionId = null;
            }

            bool wantResult = md != null && md.IsResultCardVisible && md.ActiveDef != null;
            if (wantResult)
            {
                string curId = md.ActiveDef.Id;
                MissionStatus curSt = md.State.Status;
                if (missionResultObj == null || lastResultMissionId != curId || lastResultStatus != curSt)
                {
                    CampaignReport campaignReport = md.ActiveDef.IsCampaign ? SquadCampaignSystem.Instance?.LastReport : null;
                    if (campaignReport != null) RebuildCampaignResultCard(md.ActiveDef, md.State, campaignReport);
                    else RebuildMissionResultCard(md.ActiveDef, md.State);
                    lastResultMissionId = curId;
                    lastResultStatus = curSt;
                    SyncCursor();
                }
            }
            else if (missionResultObj != null)
            {
                DestroyMissionResultCard();
                SyncCursor();
            }
        }

        private void RebuildMissionStartBar(MissionDefinition def)
        {
            if (root == null || def == null) return;
            if (missionStartBarObj != null) Destroy(missionStartBarObj);

            Image bar = TacticalTheme.CreatePanel(root, "MissionStartBar", TacticalTheme.BgPanel, TacticalTheme.BorderSubtle, raycast: true);
            bar.gameObject.AddComponent<TacticalCanvasFade>();
            Place(bar.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -86f), new Vector2(780f, 108f));
            missionStartBarObj = bar.gameObject;

            Image topLine = TacticalTheme.CreateHairline(bar.transform, "TopLine", TacticalTheme.AccentOrange);
            topLine.rectTransform.anchorMin = new Vector2(0f, 1f);
            topLine.rectTransform.anchorMax = new Vector2(1f, 1f);
            topLine.rectTransform.pivot = new Vector2(0.5f, 1f);
            topLine.rectTransform.sizeDelta = new Vector2(-28f, 2f);

            Place(TacticalTheme.CreateText(bar.transform, $"{def.TitleRu}   ·   {(def.IsCampaign ? "РАССТАВЬТЕ ОТРЯД И НАЖМИТЕ СТАРТ" : "ПОДГОТОВКА (МОЖНО ДОБАВИТЬ БОЙЦОВ И НАЖАТЬ СТАРТ)")}", 14, TacticalTheme.AccentOrange, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(16f, -10f), new Vector2(748f, 22f));

            Text goal = TacticalTheme.CreateText(bar.transform, $"Цель: {def.ObjectiveShortRu}   |   Карта: {def.MapNameRu}", 12, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft);
            Place(goal.rectTransform, new Vector2(0f, 1f), new Vector2(16f, -33f), new Vector2(748f, 18f));

            Button startPlayBtn = TacticalTheme.CreateButton(bar.transform, "СТАРТ БОЯ (За бойца) [F2]", TacticalButtonStyle.PrimaryOrange, () =>
            {
                MissionDirector.Instance?.BeginMissionCombat(possessLead: true);
            }, 14, bold: true);
            Place((RectTransform)startPlayBtn.transform, new Vector2(0f, 0f), new Vector2(16f, 12f), new Vector2(310f, 38f));

            Button startSpecBtn = TacticalTheme.CreateButton(bar.transform, "СТАРТ (Наблюдатель)", TacticalButtonStyle.Secondary, () =>
            {
                MissionDirector.Instance?.BeginMissionCombat(possessLead: false);
            }, 13, bold: true);
            Place((RectTransform)startSpecBtn.transform, new Vector2(0f, 0f), new Vector2(336f, 12f), new Vector2(236f, 38f));

            Button resetBtn = TacticalTheme.CreateButton(bar.transform, "Сброс расстановки", TacticalButtonStyle.Ghost, () =>
            {
                MissionDirector.Instance?.ResetCurrentMissionToSetup();
            }, 12);
            Place((RectTransform)resetBtn.transform, new Vector2(1f, 0f), new Vector2(-16f, 12f), new Vector2(182f, 38f));

            TacticalTheme.ApplyTypography(bar.transform);
        }

        private void DestroyMissionResultCard()
        {
            if (missionResultObj != null)
            {
                Destroy(missionResultObj);
                missionResultObj = null;
            }
            lastResultMissionId = null;
            lastResultStatus = MissionStatus.NotStarted;
        }

        private void RebuildMissionResultCard(MissionDefinition def, MissionRuntimeState st)
        {
            if (root == null || def == null) return;
            DestroyMissionResultCard();

            bool win = st.Status == MissionStatus.Victory;
            Color headerCol = win ? TacticalTheme.AccentPositive : TacticalTheme.AccentNegative;
            Image card = TacticalTheme.CreatePanel(root, "MissionResultCard", TacticalTheme.BgPanel, TacticalTheme.BorderSubtle, raycast: true);
            card.gameObject.AddComponent<TacticalCanvasFade>();
            Place(card.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(548f, 254f));
            missionResultObj = card.gameObject;

            Image topLine = TacticalTheme.CreateHairline(card.transform, "TopLine", headerCol);
            topLine.rectTransform.anchorMin = new Vector2(0f, 1f);
            topLine.rectTransform.anchorMax = new Vector2(1f, 1f);
            topLine.rectTransform.pivot = new Vector2(0.5f, 1f);
            topLine.rectTransform.sizeDelta = new Vector2(-28f, 2f);

            Place(TacticalTheme.CreateText(card.transform, win ? "МИССИЯ ВЫПОЛНЕНА" : "МИССИЯ ПРОВАЛЕНА", 24, headerCol, TextAnchor.MiddleCenter, true).rectTransform,
                new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(500f, 34f));

            Place(TacticalTheme.CreateText(card.transform, def.TitleRu, 16, TacticalTheme.TextPrimary, TextAnchor.MiddleCenter, true).rectTransform,
                new Vector2(0.5f, 1f), new Vector2(0f, -58f), new Vector2(500f, 24f));

            Image sep = TacticalTheme.CreateHairline(card.transform, "ResSep", TacticalTheme.BorderHairline);
            Place(sep.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -88f), new Vector2(490f, 1f));

            float elapsedRes = Mathf.Max(0f, SafeFinite(st.ElapsedSec, 0f));
            int mins = Mathf.FloorToInt(elapsedRes / 60f);
            int secs = Mathf.FloorToInt(elapsedRes % 60f);
            string summary = $"{st.ResultReasonRu}\nВремя: {mins:00}:{secs:00}  ·  Карта: {def.MapNameRu}";
            Text body = TacticalTheme.CreateText(card.transform, summary, 13, TacticalTheme.TextSecondary, TextAnchor.UpperCenter, false, wrap: true);
            Place(body.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -98f), new Vector2(490f, 76f));

            Button replayBtn = TacticalTheme.CreateButton(card.transform, "Повторить", TacticalButtonStyle.Secondary, () =>
            {
                DestroyMissionResultCard();
                SyncCursor();
                MissionDirector.Instance?.ReplayCurrentMission();
            }, 14, bold: true);
            Place((RectTransform)replayBtn.transform, new Vector2(0f, 0f), new Vector2(22f, 20f), new Vector2(154f, 42f));

            Button nextBtn = TacticalTheme.CreateButton(card.transform, "Следующая →", TacticalButtonStyle.PrimaryOrange, () =>
            {
                DestroyMissionResultCard();
                SyncCursor();
                MissionDirector.Instance?.LaunchNextMission();
            }, 14, bold: true);
            Place((RectTransform)nextBtn.transform, new Vector2(0.5f, 0f), new Vector2(0f, 20f), new Vector2(172f, 42f));

            Button closeBtn = TacticalTheme.CreateButton(card.transform, "Закрыть", TacticalButtonStyle.Ghost, () =>
            {
                MissionDirector.Instance?.DismissResultCard();
                DestroyMissionResultCard();
                SyncCursor();
            }, 14);
            Place((RectTransform)closeBtn.transform, new Vector2(1f, 0f), new Vector2(-22f, 20f), new Vector2(142f, 42f));

            TacticalTheme.ApplyTypography(card.transform);
        }

        private void SetWindows(bool menu, bool workbench)
        {
            showMenu = menu;
            showWorkbench = workbench;

            if (showMenu) RebuildMenu();
            else if (menuPanelObj != null) { Destroy(menuPanelObj); menuPanelObj = null; }

            if (showWorkbench) { lastWorkbenchRifle = GetPlayerRifle(); RebuildWorkbench(); }
            else if (workbenchPanelObj != null) { Destroy(workbenchPanelObj); workbenchPanelObj = null; }

            SyncCursor();
            UISound.Click();
        }

        private void SyncCursor()
        {
            bool any = showMenu || showWorkbench || IsMissionResultVisible;
            if (any && !cursorOverridden)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                cursorOverridden = true;
            }
            else if (!any && cursorOverridden)
            {
                RestoreCursor();
            }
        }

        private void RestoreCursor()
        {
            if (!cursorOverridden) return;
            cursorOverridden = false;
            if (!GameMenu.Blocking && BattleDirector.Instance != null && BattleDirector.Instance.Mode == BattleDirector.ViewMode.Possessed)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            else
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        private static CarriedRifle GetPlayerRifle()
        {
            BattleDirector dir = BattleDirector.Instance;
            return (dir != null && dir.Possessed != null && dir.Possessed.Body != null) ? dir.Possessed.Body.Rifle : null;
        }

        // =========================================================================
        //  [P] QUICK MOD & OPTIMIZATION MENU (Unified TacticalTheme)
        // =========================================================================
        // Preserve the logical row width while fitting a more readable physical window on short displays.
        private void FitFieldWindow(float width, float preferredHeight, float minHeight, out float scale, out float height)
        {
            float availableW = root != null ? root.rect.width - 36f : width;
            float availableH = root != null ? root.rect.height - 36f : preferredHeight;
            if (availableW < 50f || availableH < 50f) { scale = 1f; height = preferredHeight; return; }
            float preferredScale = Mathf.Clamp(800f / Mathf.Max(1f, Screen.height), 1f, 1.38f);
            scale = Mathf.Max(0.45f, Mathf.Min(preferredScale, Mathf.Min(availableW / width, availableH / minHeight)));
            height = Mathf.Min(preferredHeight, availableH / scale);
        }

        private void RebuildMenu()
        {
            if (menuPanelObj != null)
            {
                if (!string.IsNullOrEmpty(lastMenuScrollKey))
                    savedScrollY[lastMenuScrollKey] = TacticalTheme.CaptureScrollY(menuPanelObj.transform, "ScrollFrame");
                Destroy(menuPanelObj);
            }
            string menuScrollKey = $"menu_{menuTab}";
            lastMenuScrollKey = menuScrollKey;

            // Dimmed backdrop, then one centred window with the section list on the left
            Image scrim = TacticalTheme.CreatePanel(root, "ModMenuPanel", new Color(0.035f, 0.041f, 0.032f, 0.72f), null, raycast: true);
            scrim.sprite = TacticalTheme.WhiteSprite;
            TacticalTheme.Fill(scrim.rectTransform);
            menuPanelObj = scrim.gameObject;

            TacticalTheme.NavItem[] nav =
            {
                new TacticalTheme.NavItem { Title = "Графика", Hint = "Разрешение, свет, детали" },
                new TacticalTheme.NavItem { Title = "Бой и ИИ", Hint = "Поведение, ранения, тесты" },
                new TacticalTheme.NavItem { Title = "Карты и миссии", Hint = $"Миссий: {MissionCatalog.All.Length}, лабиринт" },
                new TacticalTheme.NavItem { Title = "Кампания", Hint = "Свой отряд, связанные бои" },
                new TacticalTheme.NavItem { Title = "Автопилот", Hint = $"Бот вместо игрока [{ModConfig.AutopilotKey.Value}]" },
                new TacticalTheme.NavItem { Title = "Управление", Hint = "Все клавиши" }
            };
            float menuWidth = TacticalTheme.NavWidth + 768f;
            FitFieldWindow(menuWidth, 860f, 552f, out float menuScale, out float menuHeight);
            Image panel = TacticalTheme.CreateNavWindow(scrim.transform, "ModMenuWindow", "НАСТРОЙКИ МОДА", nav, menuTab,
                t => { menuTab = t; confirmNewCampaign = false; RebuildMenu(); }, () => SetWindows(false, false), ModConfig.MenuKey.Value.ToString(),
                new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(menuWidth, menuHeight));
            panel.rectTransform.localScale = new Vector3(menuScale, menuScale, 1f);

            RectTransform content = CreateScrollArea(panel.transform, new Vector2(TacticalTheme.NavWidth + 20f, -84f), new Vector2(728f, Mathf.Max(120f, menuHeight - 102f)));
            float y = -8f;

            if (menuTab == 0)
            {
                y = BuildOptimizationMenuContent(content, y);
            }
            else if (menuTab == 1)
            {
                y = BuildTacticsAndTestLabMenuContent(content, y);
            }
            else if (menuTab == 2)
            {
                y = BuildMissionsMenuContent(content, y);
            }
            else if (menuTab == CampaignTab)
            {
                y = BuildCampaignMenuContent(content, y);
            }
            else if (menuTab == 4)
            {
                y = BuildAutopilotMenuContent(content, y);
            }
            else
            {
                y = BuildKeysMenuContent(content, y);
            }

            content.sizeDelta = new Vector2(0f, Mathf.Abs(y) + 24f);
            TacticalTheme.ApplyTypography(panel.transform);
            if (savedScrollY.TryGetValue(menuScrollKey, out float savedMenuY) && savedMenuY > 0.5f)
            {
                TacticalTheme.RestoreScrollY(content, savedMenuY);
            }
        }

        private float BuildOptimizationMenuContent(RectTransform content, float y)
        {
            y = AddSection(content, y, "БЫСТРЫЕ ПРЕСЕТЫ (1 КЛИК)");
            string[] pNames = { "Ваниль", "Баланс (Красиво+FPS)", "480p Чёткий UI", "Ультра FPS" };
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                Button pb = TacticalTheme.CreateButton(content, pNames[i], i == 2 ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    ModConfig.ApplyPreset(idx);
                    RebuildMenu();
                }, 13, bold: i == 2);
                Place((RectTransform)pb.transform, new Vector2(0f, 1f), new Vector2(8f + i * 176f, y), new Vector2(170f, 36f));
            }
            y -= 46f;

            y = AddSection(content, y, "3D РАЗРЕШЕНИЕ — ТЕКСТ И ИНТЕРФЕЙС НЕ МУТНЕЮТ");
            int curH = ModConfig.RenderTargetHeight.Value;
            int[] heights = { 360, 480, 540, 720, 900, 0 };
            string[] hLbls = { "360p", "480p", "540p", "720p", "900p", "По %" };
            for (int i = 0; i < heights.Length; i++)
            {
                int hv = heights[i];
                bool sel = curH == hv;
                Button hb = TacticalTheme.CreateButton(content, hLbls[i], sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    ModConfig.RenderTargetHeight.Value = hv;
                    if (hv == 0) ModConfig.RenderScale.Value = 1.0f;
                    ModConfig.NotifyOptimizationChanged();
                    RebuildMenu();
                }, 12, bold: sel);
                Place((RectTransform)hb.transform, new Vector2(0f, 1f), new Vector2(8f + i * 104f, y), new Vector2(98f, 34f));
            }
            y -= 44f;

            y = AddSliderRow(content, y, "Масштаб 3D рендера (%)", 0.25f, 1.0f, ModConfig.RenderScale.Value,
                f => $"{Mathf.RoundToInt(f * 100f)}% ({Mathf.RoundToInt(Screen.height * f)}p)",
                f => { ModConfig.RenderTargetHeight.Value = 0; ModConfig.RenderScale.Value = Mathf.Round(f * 20f) / 20f; ModConfig.NotifyOptimizationChanged(); });

            y = AddSelectRow(content, y, "Фильтр апскейла 3D", new[] { "Bilinear (Мягкий)", "Point (Чёткие пиксели)" }, ModConfig.UpscaleFilter.Value,
                i => { ModConfig.UpscaleFilter.Value = i; ModConfig.NotifyOptimizationChanged(); });

            y = AddSwitchRow(content, y, "Держать UI/текст в родном разрешении экрана (1080p)", ModConfig.KeepNativeUiResolution.Value,
                b => { ModConfig.KeepNativeUiResolution.Value = b; RenderScaleSystem.Instance?.EnforceNativeResolutionForCrispUi(false); });

            y = AddSection(content, y, "CPU: ФИЗИКА РЭГДОЛЛОВ И ДАЛЬНИЙ ИИ");
            y = AddSelectRow(content, y, "Физика рэгдоллов (48 -> LOD)", new[] { "Ваниль (48/12)", "Баланс (28->10)", "Быстро (18->7)", "Ультра (12->5)" }, ModConfig.RagdollSolverPreset.Value,
                i => { ModConfig.RagdollSolverPreset.Value = i; ModConfig.NotifyOptimizationChanged(); });

            y = AddSelectRow(content, y, "Троттлинг дальнего ИИ", new[] { "Ваниль", "Баланс (>65м)", "Агрессив (>42м)" }, ModConfig.DistantAiThrottle.Value,
                i => { ModConfig.DistantAiThrottle.Value = i; ModConfig.NotifyOptimizationChanged(); });

            int[] hzList = { 33, 40, 50 };
            y = AddSelectRow(content, y, "Частота физики (Hz)", new[] { "33 Hz", "40 Hz", "50 Hz (Ваниль)" }, Mathf.Max(0, Array.IndexOf(hzList, ModConfig.PhysicsTickHz.Value)),
                i => { ModConfig.PhysicsTickHz.Value = hzList[i]; ModConfig.NotifyOptimizationChanged(); });

            y = AddSwitchRow(content, y, "Быстрая заморозка и очистка трупов", ModConfig.FastCorpseCleanup.Value,
                b => { ModConfig.FastCorpseCleanup.Value = b; ModConfig.NotifyOptimizationChanged(); });

            y = AddSliderRow(content, y, "Неосязаемость трупов через", 10f, 300f, Mathf.Clamp(ModConfig.CorpseTangibleDurationSec.Value, 10f, 300f),
                f => Mathf.RoundToInt(Mathf.Round(f / 10f) * 10f) + " с",
                f => { ModConfig.CorpseTangibleDurationSec.Value = Mathf.Round(f / 10f) * 10f; ModConfig.NotifyOptimizationChanged(); });

            y = AddSwitchRow(content, y, "PhysX/AI LOD и контроль лимита физ. объектов (50v50/100v100)", ModConfig.EnablePhysicsAiLod.Value,
                b => { ModConfig.EnablePhysicsAiLod.Value = b; ModConfig.NotifyOptimizationChanged(); });

            y = AddSection(content, y, "ТЕНИ, ОПТИКА И ПОСТОБРАБОТКА");
            y = AddSelectRow(content, y, "Режим теней", new[] { "Выкл", "Hard (Быстрые)", "Soft", "Ваниль" }, ModConfig.ShadowMode.Value,
                i => { ModConfig.ShadowMode.Value = i; ModConfig.NotifyOptimizationChanged(); });

            y = AddSliderRow(content, y, "Дальность теней", 0f, 180f, ModConfig.ShadowDistance.Value < 0f ? 90f : ModConfig.ShadowDistance.Value,
                f => Mathf.RoundToInt(f) + " м",
                f => { ModConfig.ShadowDistance.Value = Mathf.Round(f); ModConfig.NotifyOptimizationChanged(); });

            int[] scopeRes = { 256, 384, 512, 768, 1024 };
            y = AddSelectRow(content, y, "Разрешение оптики PiP", new[] { "256×256", "384×384", "512×512", "768×768", "1024×1024" }, Mathf.Max(0, Array.IndexOf(scopeRes, ModConfig.ScopeResolution.Value)),
                i => { ModConfig.ScopeResolution.Value = scopeRes[i]; ModConfig.NotifyOptimizationChanged(); });

            y = AddSelectRow(content, y, "UltraLook (Bloom/SSAO)", new[] { "Ваниль", "Fast (Цвет)", "Выкл", "Smart (Micro-Bloom)", "SSAO Lite + Micro-Bloom" }, Mathf.Clamp(ModConfig.UltraLookMode.Value, 0, 4),
                i => { ModConfig.UltraLookMode.Value = i; ModConfig.NotifyOptimizationChanged(); });
            y = AddSwitchRow(content, y, "One-Shot отражения неба (128px)", ModConfig.EnableOneShotSkyReflections.Value,
                b => { ModConfig.EnableOneShotSkyReflections.Value = b; ModConfig.NotifyOptimizationChanged(); });
            y = AddSwitchRow(content, y, "Объёмный свет и живой воздух", ModConfig.EnableAtmosphericVolumetrics.Value,
                b => { ModConfig.EnableAtmosphericVolumetrics.Value = b; ModConfig.NotifyOptimizationChanged(); });
            y = AddSwitchRow(content, y, "Полировка оружия, визора и ПНВ", ModConfig.EnableFirstPersonPolish.Value,
                b => { ModConfig.EnableFirstPersonPolish.Value = b; ModConfig.NotifyOptimizationChanged(); });

            y = AddSelectRow(content, y, "Цветовой профиль", new[] { "Реализм", "Кино", "Bodycam", "Ваниль" },
                ModConfig.ColorGradingProfile != null ? Mathf.Clamp(ModConfig.ColorGradingProfile.Value, 0, 3) : 0,
                i => { if (ModConfig.ColorGradingProfile != null) ModConfig.ColorGradingProfile.Value = i; ModConfig.NotifyOptimizationChanged(); });

            y = AddSelectRow(content, y, "Качество VFX (Zero-Loss)", new[] { "Авто (0 потерь)", "Ультра", "Лёгкий", "Выкл" },
                ModConfig.VfxQualityMode != null ? Mathf.Clamp(ModConfig.VfxQualityMode.Value, 0, 3) : 0,
                i => { if (ModConfig.VfxQualityMode != null) ModConfig.VfxQualityMode.Value = i; ModConfig.NotifyOptimizationChanged(); });

            y = AddSwitchRow(content, y, "PBR-рельеф и намокание карт", ModConfig.EnablePbrArenaMaterials == null || ModConfig.EnablePbrArenaMaterials.Value,
                b => { if (ModConfig.EnablePbrArenaMaterials != null) ModConfig.EnablePbrArenaMaterials.Value = b; ModConfig.NotifyOptimizationChanged(); });

            y = AddSwitchRow(content, y, "Долговечные следы боя (GPU)", ModConfig.EnablePersistentBattleScars == null || ModConfig.EnablePersistentBattleScars.Value,
                b => { if (ModConfig.EnablePersistentBattleScars != null) ModConfig.EnablePersistentBattleScars.Value = b; ModConfig.NotifyOptimizationChanged(); });

            y = AddSwitchRow(content, y, "Откл. вспышки/точечный свет", ModConfig.DisableDynamicLights.Value,
                b => { ModConfig.DisableDynamicLights.Value = b; ModConfig.NotifyOptimizationChanged(); });

            y = AddSwitchRow(content, y, "Откл. Reflection Probe (убирает фризы)", ModConfig.DisableReflectionProbe.Value,
                b => { ModConfig.DisableReflectionProbe.Value = b; ModConfig.NotifyOptimizationChanged(); });

            y = AddSection(content, y, "КРОВЬ, ДЕКОР И ДЕТАЛИЗАЦИЯ");
            int[] atlasList = { 0, 1024, 2048, 4096 };
            y = AddSelectRow(content, y, "Атлас луж крови (след. карта)", new[] { "Выкл", "1024×1024", "2048×2048", "4096 (Ваниль)" }, Mathf.Max(0, Array.IndexOf(atlasList, ModConfig.BloodFieldAtlas.Value)),
                i => { ModConfig.BloodFieldAtlas.Value = atlasList[i]; ModConfig.NotifyOptimizationChanged(); });

            int[] divList = { 0, 4, 2, 1 };
            y = AddSelectRow(content, y, "GPU-симуляция растекания крови", new[] { "Выкл", "1/4 (Эконом)", "1/2 (Баланс)", "Полная" }, Mathf.Max(0, Array.IndexOf(divList, ModConfig.BloodSimDivisor.Value)),
                i => { ModConfig.BloodSimDivisor.Value = divList[i]; ModConfig.NotifyOptimizationChanged(); });

            y = AddSliderRow(content, y, "Дальность мелких деталей (LOD)", 0.25f, 1.25f, ModConfig.DetailDistanceScale.Value,
                f => Mathf.RoundToInt(f * 100f) + "%",
                f => { ModConfig.DetailDistanceScale.Value = Mathf.Round(f * 20f) / 20f; ModConfig.NotifyOptimizationChanged(); });

            y = AddSliderRow(content, y, "Капли крови", 0f, 1f, ModConfig.BloodDropletScale.Value,
                f => Mathf.RoundToInt(f * 100f) + "%",
                f => { ModConfig.BloodDropletScale.Value = f; ModConfig.NotifyOptimizationChanged(); });

            y = AddSliderRow(content, y, "Количество гильз", 0f, 1f, ModConfig.ShellCasingRate.Value,
                f => Mathf.RoundToInt(f * 100f) + "%",
                f => { ModConfig.ShellCasingRate.Value = f; ModConfig.NotifyOptimizationChanged(); });

            y = AddSwitchRow(content, y, "Скрыть мелкую траву и сорняки", ModConfig.HideGrassAndWeeds.Value,
                b => { ModConfig.HideGrassAndWeeds.Value = b; ModConfig.NotifyOptimizationChanged(); });

            y = AddSwitchRow(content, y, "Откл. декор (птицы, пыль, далёкий дым)", ModConfig.DisableDecorVfx.Value,
                b => { ModConfig.DisableDecorVfx.Value = b; ModConfig.NotifyOptimizationChanged(); });

            y = AddSelectRow(content, y, "Оптимизация карт (дым/дальний декор)", new[] { "Выкл (Ваниль)", "Баланс (Без дыма/птиц)", "Макс FPS (Без декора/травы)" }, ModConfig.MapOptimizationLevel.Value,
                i => { ModConfig.MapOptimizationLevel.Value = i; ModConfig.NotifyOptimizationChanged(); RebuildMenu(); });

            y = AddSelectRow(content, y, "Время суток / Освещение карты", new[] { "День (Ваниль)", "Сумерки", "Ночь (ПНВ/Фонарь)" }, ModConfig.LightingMode.Value,
                i => { ModConfig.LightingMode.Value = i; ModConfig.NotifyOptimizationChanged(); RebuildMenu(); });

            if (MapOptimizer.Instance != null)
            {
                var mo = MapOptimizer.Instance;
                Text mapOptInfo = TacticalTheme.CreateText(content,
                    $"Оптимизатор карты: убрано дальнего дыма: {mo.CulledSmokeCount} | дальн. декора: {mo.CulledSceneryCount} | мелочи: {mo.CulledClutterCount} | теней: {mo.StrippedShadowCount}",
                    12, TacticalTheme.AccentPositive, TextAnchor.MiddleLeft);
                Place(mapOptInfo.rectTransform, new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(690f, 22f));
                y -= 28f;
            }

            y = AddSwitchRow(content, y, "Монитор FPS и 3D/UI разрешения в углу", ModConfig.ShowPerfHud.Value,
                b => ModConfig.ShowPerfHud.Value = b);

            return y;
        }

        private float BuildTacticsAndTestLabMenuContent(RectTransform content, float y)
        {
            y = AddSection(content, y, "РЕАЛИСТИЧНЫЕ БОЕВЫЕ СИСТЕМЫ И ИСПРАВЛЕНИЯ ИИ");
            y = AddSwitchRow(content, y, "Верхняя строка: строй отряда и ветер", ModConfig.ShowFormationWindHud.Value, b => ModConfig.ShowFormationWindHud.Value = b);
            y = AddSwitchRow(content, y, "Показывать, откуда в вас попали", ModConfig.ShowHitDirection.Value, b => ModConfig.ShowHitDirection.Value = b);
            y = AddSwitchRow(content, y, "Система подавления (страх огня, прижимание к земле / лёжа)", ModConfig.EnableSuppressionOverhaul.Value, b => ModConfig.EnableSuppressionOverhaul.Value = b);
            y = AddSwitchRow(content, y, "Мораль подразделений (паника, отступление, потеря боеспособности)", ModConfig.EnableMoraleSystem.Value, b => ModConfig.EnableMoraleSystem.Value = b);
            y = AddSwitchRow(content, y, "Медицинская система (ранения, кровотечение, сортировка, эвакуация)", ModConfig.EnableMedicalOverhaul.Value, b => ModConfig.EnableMedicalOverhaul.Value = b);
            y = AddSwitchRow(content, y, $"Захват пленных (сдача при сломе морали + конвой на клавише {ModConfig.PrisonerCommandKey.Value})", ModConfig.EnablePrisonerOverhaul.Value, b => ModConfig.EnablePrisonerOverhaul.Value = b);
            y = AddSwitchRow(content, y, "Гуманный конвой пленных (отводить в тыл вместо расстрела)", ModConfig.HumanePrisonerEscort.Value, b => ModConfig.HumanePrisonerEscort.Value = b);
            y = AddSwitchRow(content, y, "Тактический ИИ (фланги, подавление + обход, захват точек)", ModConfig.EnableTacticalCoordination.Value, b => ModConfig.EnableTacticalCoordination.Value = b);
            y = AddSwitchRow(content, y, $"Команды отряду игрока ({ModConfig.SquadCommandKey.Value} -> 1..5: за мной, держать, подавить, фланг)", ModConfig.EnablePlayerSquadCommands.Value, b => ModConfig.EnablePlayerSquadCommands.Value = b);
            y = AddSwitchRow(content, y, "Детальная баллистика (дистанция, пробитие преград, рикошет)", ModConfig.EnableBallisticsOverhaul.Value, b => ModConfig.EnableBallisticsOverhaul.Value = b);
            y = AddSwitchRow(content, y, "Anti-Stuck, SpatialGrid O(1) и улучшенная навигация по рельефу", ModConfig.EnableAntiStuckAndNavFixes.Value, b => ModConfig.EnableAntiStuckAndNavFixes.Value = b);
            y = AddSwitchRow(content, y, "Реалистичная летальность (СВД убивает за 1-2 попадания в тело, не 4-5!)", ModConfig.EnableRealisticLethality.Value, b => ModConfig.EnableRealisticLethality.Value = b);
            y = AddSwitchRow(content, y, "Глубокая анатомия (20 органов: спинной мозг, трахея, сердце, лёгкие, глаза, почки)", ModConfig.EnableDeepAnatomy.Value, b => ModConfig.EnableDeepAnatomy.Value = b);
            y = AddSwitchRow(content, y, "Локальная деформация тела в месте попадания (кратеры, выходы, переломы)", ModConfig.EnableBodyDeformation.Value, b => ModConfig.EnableBodyDeformation.Value = b);
            y = AddSwitchRow(content, y, "Расчленение от близких взрывов (отрыв конечностей, кости, артериальный спрей)", ModConfig.EnableBlastDismemberment.Value, b => ModConfig.EnableBlastDismemberment.Value = b);
            y = AddSwitchRow(content, y, "Физика попаданий и смертей (ЦНС-коллапс, спазм, агональное сгибание)", ModConfig.EnableEnhancedDeathPhysics.Value, b => ModConfig.EnableEnhancedDeathPhysics.Value = b);
            y = AddSwitchRow(content, y, "Реакция союзников на сдачу (окрики командиров, расстрел дезертиров)", ModConfig.EnableFriendlyDeserterResponse.Value, b => ModConfig.EnableFriendlyDeserterResponse.Value = b);
            y = AddSwitchRow(content, y, "Усиленные трассеры пуль в CQB и днём", ModConfig.EnableEnhancedTracers.Value, b => ModConfig.EnableEnhancedTracers.Value = b);
            y = AddSwitchRow(content, y, "Эффекты попаданий по материалам (искры, щепки, пыль, осколки)", ModConfig.EnableMaterialImpactVfx.Value, b => ModConfig.EnableMaterialImpactVfx.Value = b);
            y = AddSwitchRow(content, y, "Озвучка боя и хрипы раненых (русские голоса, командир, мольбы, анти-спам)", ModConfig.EnableVoiceOverhaul.Value, b => ModConfig.EnableVoiceOverhaul.Value = b);
            y = AddSliderRow(content, y, "Громкость голосов и хрипов мода", 0f, 1.5f, ModConfig.VoiceVolume.Value,
                v => $"{Mathf.RoundToInt(v * 100f)}%", v => ModConfig.VoiceVolume.Value = v);
            y = AddSwitchRow(content, y, "Характеры, реакции на попадания и запрет перевязки посреди поля", ModConfig.EnableHitReactionsAndSmartBandage.Value, b => ModConfig.EnableHitReactionsAndSmartBandage.Value = b);
            y = AddSwitchRow(content, y, "Детальные анимации ранений (паралич спины, артерии, шея, глаза, живот, грудь, каска)", ModConfig.EnableDetailedWoundAnimations.Value, b => ModConfig.EnableDetailedWoundAnimations.Value = b);
            y = AddSwitchRow(content, y, "Обман и ложная сдача пленных (прячут оружие, обыск на Y -> [4]!)", ModConfig.EnableFakeSurrenderPerfidy.Value, b => ModConfig.EnableFakeSurrenderPerfidy.Value = b);
            y = AddSwitchRow(content, y, "Камера от автомата в цикле клавиши V (Gun Cam, Alt+V — крепление)", ModConfig.EnableGunCamera.Value, b => ModConfig.EnableGunCamera.Value = b);
            y = AddSwitchRow(content, y, "Боковая камера у плеча в цикле клавиши V (Alt+V — справа/слева)", ModConfig.EnableSideCamera.Value, b => ModConfig.EnableSideCamera.Value = b);
            y = AddSelectRow(content, y, "Сторона боковой камеры", new[] { "Справа", "Слева" }, ModConfig.SideCameraSide.Value < 0 ? 1 : 0,
                i => ModConfig.SideCameraSide.Value = i == 1 ? -1 : 1);
            y = AddSwitchRow(content, y, "Эффект экшн-камеры / REC для боковой камеры (по умолч. чистая)", ModConfig.SideCameraBodycamEffect.Value, b => ModConfig.SideCameraBodycamEffect.Value = b);
            y = AddSwitchRow(content, y, "Выбросить оружие (M) и подобрать ЛЮБОЕ оружие с земли (E)", ModConfig.EnableWeaponDropPickup.Value, b => ModConfig.EnableWeaponDropPickup.Value = b);
            y = AddSelectRow(content, y, "Перегрев ствола и задержки (R — расчистить клин)", new[] { "Выкл", "Редко (Реком.)", "Реализм" }, ModConfig.WeaponJamMode.Value,
                i => ModConfig.WeaponJamMode.Value = i);

            y = AddSection(content, y, "НАКЛОНЫ (Q/E) И РАДИАЛЬНОЕ МЕНЮ [Y]");
            y = AddSwitchRow(content, y, "Улучшенные наклоны (Q/E: быстрый и глубокий вынос + 3-е лицо)", ModConfig.EnableEnhancedLean.Value, b => ModConfig.EnableEnhancedLean.Value = b);
            y = AddSwitchRow(content, y, "Режим наклона: Переключение (Toggle Q/E вместо удержания)", ModConfig.LeanToggleMode.Value, b => ModConfig.LeanToggleMode.Value = b);
            y = AddSliderRow(content, y, "Скорость наклона (Q/E)", 0.5f, 2.0f, ModConfig.LeanSpeedMultiplier.Value,
                v => $"{Mathf.RoundToInt(v * 100f)}%", v => ModConfig.LeanSpeedMultiplier.Value = Mathf.Round(v * 20f) / 20f);
            y = AddSliderRow(content, y, "Глубина выглядывания (Q/E)", 0.5f, 1.4f, ModConfig.LeanDepthMultiplier.Value,
                v => $"{Mathf.RoundToInt(v * 100f)}%", v => ModConfig.LeanDepthMultiplier.Value = Mathf.Round(v * 20f) / 20f);
            y = AddSwitchRow(content, y, "Мини-подсказка цели [Y] под прицелом", ModConfig.ShowRadialTargetHint.Value, b => ModConfig.ShowRadialTargetHint.Value = b);

            if (TacticalCombatManager.Instance != null)
            {
                var tm = TacticalCombatManager.Instance;
                Image statCard = TacticalTheme.CreatePanel(content, "LiveStatsCard", TacticalTheme.BgCard, TacticalTheme.BorderHairline, raycast: false);
                Place(statCard.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(696f, 64f));
                Text liveStats = TacticalTheme.CreateText(statCard.transform,
                    $"Мораль Alpha: {tm.TeamAverageMorale[0]:0}% (Паника:{tm.TeamPanickedCount[0]}, Плен:{tm.TeamSurrenderedCount[0]})  |  " +
                    $"Bravo: {tm.TeamAverageMorale[1]:0}% (Паника:{tm.TeamPanickedCount[1]}, Плен:{tm.TeamSurrenderedCount[1]})\n" +
                    $"Органы:{TacticalTelemetry.OrganHitsRecorded} (Спина:{TacticalTelemetry.SpinalParalysisEvents}) | Деформ:{TacticalTelemetry.BodyDeformationsApplied} | Голоса:{TacticalTelemetry.VoiceLinesPlayed} (отсев:{TacticalTelemetry.VoiceLinesThrottled})\n" +
                    $"Гран.стоп:{TacticalTelemetry.EarlyGrenadesBlocked} | Расчл:{TacticalTelemetry.LimbsDismembered} | Освоб.плен:{TacticalTelemetry.PrisonersLiberated} | Дезерт:{TacticalTelemetry.FriendlyDesertersShot}",
                    12, TacticalTheme.TextSecondary, TextAnchor.UpperLeft, false, wrap: true);
                Place(liveStats.rectTransform, new Vector2(0f, 1f), new Vector2(10f, -6f), new Vector2(676f, 54f));
                y -= 72f;
            }

            y = AddSection(content, y, "ОЧИСТКА ПОЛЯ БОЯ (1 КЛИК — БЕЗ ПЕРЕЗАГРУЗКИ КАРТЫ)");
            Button clDebris = TacticalTheme.CreateButton(content, "Убрать оружие, гранаты, гильзы, дым", TacticalButtonStyle.Secondary, () =>
            {
                BattlefieldCleanupSystem.CleanupBattlefield(includeDeadBodies: false, includeBlood: false, removeAllDrones: false, showNotice: true);
            }, 13, bold: true, customTextColor: TacticalTheme.AccentBrass);
            Place((RectTransform)clDebris.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(342f, 36f));

            Button clFull = TacticalTheme.CreateButton(content, "Полная очистка (+ трупы и кровь)", TacticalButtonStyle.Danger, () =>
            {
                BattlefieldCleanupSystem.CleanupBattlefield(includeDeadBodies: true, includeBlood: true, removeAllDrones: false, showNotice: true);
            }, 13, bold: true);
            Place((RectTransform)clFull.transform, new Vector2(0f, 1f), new Vector2(358f, y), new Vector2(344f, 36f));
            y -= 46f;

            y = AddSection(content, y, "РЕЖИМ AI_TEST_LAB — АВТОСЦЕНАРИИ (1 КЛИК)");
            (string id, string label)[] scenarios =
            {
                ("10v10", "10 vs 10 (Бой)"),
                ("50v50", "50 vs 50 (Масштаб)"),
                ("100v100", "100 vs 100 (Стресс)"),
                ("trenches", "Солдаты в окопах"),
                ("hills", "Солдаты на холмах"),
                ("buildings", "Бой в зданиях"),
                ("wounded", "Раненые / Эвакуация"),
                ("cover", "Поиск укрытий / Плен"),
                ("stability", "Длительный бой (Точки)"),
                ("civilians", "Гражданские (Эвакуация)"),
                ("perfidy", "Ложная сдача (Обман)"),
                ("realism_audit", "Аудит: СВД/Бинт/Дым")
            };
            for (int i = 0; i < scenarios.Length; i++)
            {
                string scId = scenarios[i].id;
                int col = i % 3;
                int row = i / 3;
                Button sb = TacticalTheme.CreateButton(content, scenarios[i].label, TacticalButtonStyle.Secondary, () =>
                {
                    SetWindows(false, false);
                    TestLabRunner.Instance?.LaunchInteractiveScenario(scId);
                }, 12);
                Place((RectTransform)sb.transform, new Vector2(0f, 1f), new Vector2(8f + col * 234f, y - row * 40f), new Vector2(226f, 34f));
            }
            y -= 170f;

            Button roomBtn = TacticalTheme.CreateButton(content, "Открыть тестовую карту «Комната CQB (Тест)»", TacticalButtonStyle.Secondary, () =>
            {
                SetWindows(false, false);
                TestRoomBuilder.LaunchTestRoom();
            }, 13, bold: true, customTextColor: TacticalTheme.AccentBrass);
            Place((RectTransform)roomBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(452f, 38f));

            Button cqbTestBtn = TacticalTheme.CreateButton(content, "Тест cqb_room", TacticalButtonStyle.Selected, () =>
            {
                SetWindows(false, false);
                TestLabRunner.Instance?.LaunchInteractiveScenario("cqb_room");
            }, 13, bold: true);
            Place((RectTransform)cqbTestBtn.transform, new Vector2(0f, 1f), new Vector2(468f, y), new Vector2(234f, 38f));
            y -= 44f;

            Button trenchBtn = TacticalTheme.CreateButton(content, "Открыть карту «Окопный редут 56×36 м» (ультралёгкая)", TacticalButtonStyle.Secondary, () =>
            {
                SetWindows(false, false);
                TestRoomBuilder.LaunchTrenchRedoubt();
            }, 13, bold: true, customTextColor: TacticalTheme.AccentBrass);
            Place((RectTransform)trenchBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(452f, 38f));

            Button trenchTestBtn = TacticalTheme.CreateButton(content, "Тест trench_lab", TacticalButtonStyle.Selected, () =>
            {
                SetWindows(false, false);
                TestLabRunner.Instance?.LaunchInteractiveScenario("trench_lab");
            }, 13, bold: true);
            Place((RectTransform)trenchTestBtn.transform, new Vector2(0f, 1f), new Vector2(468f, y), new Vector2(234f, 38f));
            y -= 48f;

            Text cliInfo = TacticalTheme.CreateText(content,
                "Headless CLI-тестирование из терминала: run_tests.ps1 или DummyWar.exe -batchmode -nographics --test-lab --headless --scenario=all --seed=1337 --timescale=2.5",
                11, TacticalTheme.TextMuted, TextAnchor.UpperLeft, false, wrap: true);
            Place(cliInfo.rectTransform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(692f, 36f));
            y -= 42f;

            return y;
        }

        private float BuildMissionsMenuContent(RectTransform content, float y)
        {
            MissionDirector md = MissionDirector.Instance;
            if (md != null && md.IsMissionActive && md.ActiveDef != null && !md.ActiveDef.IsCampaign)
            {
                y = AddSection(content, y, $"АКТИВНАЯ МИССИЯ: {md.ActiveDef.TitleRu}");
                Text activeLbl = TacticalTheme.CreateText(content,
                    string.IsNullOrEmpty(md.State.ProgressLineRu) ? md.ActiveDef.ObjectiveShortRu : md.State.ProgressLineRu,
                    13, TacticalTheme.AccentPositive, TextAnchor.UpperLeft, false, wrap: true);
                Place(activeLbl.rectTransform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(420f, 38f));

                Button repBtn = TacticalTheme.CreateButton(content, "Повторить", TacticalButtonStyle.Secondary, () =>
                {
                    SetWindows(false, false);
                    md.ReplayCurrentMission();
                }, 13, bold: true);
                Place((RectTransform)repBtn.transform, new Vector2(0f, 1f), new Vector2(442f, y), new Vector2(124f, 36f));

                Button stopBtn = TacticalTheme.CreateButton(content, "Завершить", TacticalButtonStyle.Danger, () =>
                {
                    MissionDirector.StopActiveMission();
                    DestroyMissionResultCard();
                    RebuildMenu();
                }, 13);
                Place((RectTransform)stopBtn.transform, new Vector2(0f, 1f), new Vector2(574f, y), new Vector2(128f, 36f));
                y -= 48f;
            }

            y = AddSection(content, y, "ПУСТАЯ ПЕСОЧНИЦА (0 БОТОВ — ВЫБЕРИ КАРТУ И ТВОРИ НА [O])");
            Text sbIntro = TacticalTheme.CreateText(content,
                "Запуск абсолютно пустой карты без ботов: только вы. Откройте [O], чтобы замораживать всех кроме себя, отключать ИИ ботов («куклы»), спавнить мишени, менять оружие и погоду.",
                12, TacticalTheme.TextSecondary, TextAnchor.UpperLeft, false, wrap: true);
            Place(sbIntro.rectTransform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(690f, 34f));
            y -= 40f;

            (MissionMapKind mk, string lbl)[] emptyMaps =
            {
                (MissionMapKind.Labyrinth, "Песочница: Лабиринт"),
                (MissionMapKind.AssaultHouse, "Песочница: Особняк (2 эт.)"),
                (MissionMapKind.HighwayCheckpoint, "Песочница: Блокпост на шоссе"),
                (MissionMapKind.UrbanCrossroads, "Песочница: Городской перекрёсток"),
                (MissionMapKind.WarehouseDepot, "Песочница: Склад / Промзона"),
                (MissionMapKind.TrenchRedoubt, "Песочница: Окопный редут"),
                (MissionMapKind.CqbRoom, "Песочница: Комплекс CQB")
            };
            for (int i = 0; i < emptyMaps.Length; i++)
            {
                MissionMapKind mk = emptyMaps[i].mk;
                int col = i % 2;
                int row = i / 2;
                Button eb = TacticalTheme.CreateButton(content, emptyMaps[i].lbl, TacticalButtonStyle.Secondary, () =>
                {
                    SetWindows(false, false);
                    MissionDirector.LaunchEmptySandbox(mk);
                }, 13, bold: true);
                Place((RectTransform)eb.transform, new Vector2(0f, 1f), new Vector2(8f + col * 350f, y - row * 40f), new Vector2(342f, 34f));
            }
            y -= ((emptyMaps.Length + 1) / 2) * 40f + 10f;
            y = AddSwitchRow(content, y, "Подвижные предметы на картах (ящики, канистры, бочки)", ModConfig.EnableLooseProps.Value, b => ModConfig.EnableLooseProps.Value = b);

            y = AddSection(content, y, $"МИССИИ С ЦЕЛЯМИ ({MissionCatalog.All.Length})");
            Text intro = TacticalTheme.CreateText(content,
                "Каждая миссия запускается на оптимизированной карте с живой целью, маяками, авто-выдачей бойца и учётом победы/поражения. Нажми [U] для команд отряду, [E] для закладки C4.",
                12, TacticalTheme.TextSecondary, TextAnchor.UpperLeft, false, wrap: true);
            Place(intro.rectTransform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(690f, 34f));
            y -= 40f;

            for (int i = 0; i < MissionCatalog.All.Length; i++)
            {
                MissionDefinition m = MissionCatalog.All[i];
                string mId = m.Id;
                bool isCur = md != null && md.IsMissionActive && md.ActiveDef != null && !md.ActiveDef.IsCampaign && md.ActiveDef.Id == m.Id;

                Image card = TacticalTheme.CreatePanel(content, "MissionRow_" + i,
                    isCur ? TacticalTheme.BgSelected : TacticalTheme.BgCard,
                    isCur ? TacticalTheme.BorderFocus : TacticalTheme.BorderHairline, raycast: false);
                Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(694f, 76f));

                Image stripe = TacticalTheme.CreateHairline(card.transform, "Stripe", isCur ? TacticalTheme.AccentPositive : TacticalTheme.AccentOrange);
                stripe.rectTransform.anchorMin = new Vector2(0f, 0f);
                stripe.rectTransform.anchorMax = new Vector2(0f, 1f);
                stripe.rectTransform.pivot = new Vector2(0f, 0.5f);
                stripe.rectTransform.anchoredPosition = Vector2.zero;
                stripe.rectTransform.sizeDelta = new Vector2(3f, -16f);

                string mapRu = m.MapNameRu;
                string lightRu = MissionCatalog.LightingLabelRu(m.RecommendedLighting);
                string forceStr = m.TotalWaves > 1
                    ? $"{m.AllyCount} союзн. vs {m.EnemyCount} ({m.TotalWaves} волны)"
                    : $"{m.AllyCount} союзн. vs {m.EnemyCount} врагов";

                Text title = TacticalTheme.CreateText(card.transform, m.TitleRu, 14, isCur ? TacticalTheme.AccentPositive : TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
                Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -6f), new Vector2(540f, 22f));

                Text meta = TacticalTheme.CreateText(card.transform, $"Карта: {mapRu}  ·  {lightRu}  ·  {forceStr}", 11, TacticalTheme.AccentBrass, TextAnchor.MiddleLeft);
                Place(meta.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -29f), new Vector2(540f, 18f));

                Text obj = TacticalTheme.CreateText(card.transform, m.ObjectiveShortRu, 12, TacticalTheme.TextSecondary, TextAnchor.UpperLeft, false, wrap: true);
                Place(obj.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -49f), new Vector2(540f, 22f));

                Button playBtn = TacticalTheme.CreateButton(card.transform, isCur ? "ПОВТОРИТЬ" : "ИГРАТЬ",
                    isCur ? TacticalButtonStyle.Secondary : TacticalButtonStyle.PrimaryOrange, () =>
                {
                    SetWindows(false, false);
                    MissionDirector.LaunchMission(mId);
                }, 13, bold: true);
                Place((RectTransform)playBtn.transform, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(118f, 40f));

                y -= 82f;
            }

            y -= 6f;
            y = AddSection(content, y, "КАРТЫ ДЛЯ СВОБОДНОЙ СХВАТКИ");
            (PendingArenaKind kind, string label)[] arenas =
            {
                (PendingArenaKind.Labyrinth, "Лабиринт (новый каждый раз, 60×36м)"),
                (PendingArenaKind.AssaultHouse, "Штурмовой дом (2 эт., 54×40м)"),
                (PendingArenaKind.HighwayCheckpoint, "Блокпост на шоссе (64×36м)"),
                (PendingArenaKind.UrbanCrossroads, "Городской перекрёсток (62×44м)"),
                (PendingArenaKind.WarehouseDepot, "Склад / Промзона (58×40м)"),
                (PendingArenaKind.TrenchRedoubt, "Окопный редут (56×36м)"),
                (PendingArenaKind.CqbRoom, "Комната CQB (44×32м)")
            };
            for (int i = 0; i < arenas.Length; i++)
            {
                PendingArenaKind ak = arenas[i].kind;
                int col = i % 2;
                int row = i / 2;
                Button ab = TacticalTheme.CreateButton(content, arenas[i].label, TacticalButtonStyle.Secondary, () =>
                {
                    SetWindows(false, false);
                    MissionDirector.StopActiveMission();
                    TestRoomBuilder.LaunchArena(ak, suppressDefaultSquads: false);
                }, 13, bold: true, customTextColor: TacticalTheme.AccentBrass);
                Place((RectTransform)ab.transform, new Vector2(0f, 1f), new Vector2(8f + col * 350f, y - row * 42f), new Vector2(342f, 36f));
            }
            y -= ((arenas.Length + 1) / 2) * 42f + 10f;

            return y;
        }

        private float BuildAutopilotMenuContent(RectTransform content, float y)
        {
            string botKey = ModConfig.AutopilotKey.Value.ToString();
            y = AddSection(content, y, $"УМНЫЙ АВТОПИЛОТ-БОТ (КЛАВИША {botKey})");
            Text info = TacticalTheme.CreateText(content,
                $"Нажмите {botKey} во время игры за солдата: умный бот полностью заберёт управление (ваша мышь и клавиатура блокируются до повторного нажатия {botKey}) и будет сам двигаться по укрытиям, фланговать, сбивать дроны, лечиться, кидать гранаты и вести точный огонь с упреждением.",
                13, TacticalTheme.TextSecondary, TextAnchor.UpperLeft, false, wrap: true);
            Place(info.rectTransform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(690f, 60f));
            y -= 68f;

            bool on = AutopilotManager.IsActive;
            Button toggleBtn = TacticalTheme.CreateButton(content,
                on ? $"● АВТОПИЛОТ АКТИВЕН — ВЫКЛЮЧИТЬ ({botKey})" : $"○ ВКЛЮЧИТЬ АВТОПИЛОТ-БОТА ({botKey})",
                on ? TacticalButtonStyle.Danger : TacticalButtonStyle.PrimaryOrange, () =>
            {
                AutopilotManager.Instance?.Toggle();
                RebuildMenu();
            }, 15, bold: true);
            Place((RectTransform)toggleBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(694f, 44f));
            y -= 56f;

            y = AddSelectRow(content, y, "Уровень интеллекта и стрельбы", new[] { "Тактик", "Профи (Реком.)", "Ас (Максимум)" }, ModConfig.BotSkillPreset.Value,
                i => ModConfig.BotSkillPreset.Value = i);
            y = AddSwitchRow(content, y, "Авто-лечение (бинты, жгуты, обезбол в укрытии)", ModConfig.BotAutoHeal.Value, b => ModConfig.BotAutoHeal.Value = b);
            y = AddSwitchRow(content, y, "Умные гранаты по врагам за укрытием", ModConfig.BotAutoGrenades.Value, b => ModConfig.BotAutoGrenades.Value = b);
            y = AddSwitchRow(content, y, "ПВО: приоритетно сбивать FPV и бомбер-дроны", ModConfig.BotAntiDrone.Value, b => ModConfig.BotAntiDrone.Value = b);
            y = AddSwitchRow(content, y, "Играть на цели (захват и оборона точек)", ModConfig.BotPlayObjectives.Value, b => ModConfig.BotPlayObjectives.Value = b);
            y = AddSwitchRow(content, y, "Показывать статус-баннер бота сверху", ModConfig.BotShowStatusHud.Value, b => ModConfig.BotShowStatusHud.Value = b);
            return y;
        }

        private float BuildKeysMenuContent(RectTransform content, float y)
        {
            string kMenu = ModConfig.MenuKey.Value.ToString();
            string kWb = ModConfig.WorkbenchKey.Value.ToString();
            string kBot = ModConfig.AutopilotKey.Value.ToString();
            string kDrop = ModConfig.DropWeaponKey.Value.ToString();
            string kPick = DummyWarMod.Weapons.WeaponDropPickupSystem.GetEffectivePickupKeyLabel();
            string kPow = ModConfig.PrisonerCommandKey.Value.ToString();
            string kSq = ModConfig.SquadCommandKey.Value.ToString();
            string kLight = ModConfig.FlashlightKey.Value.ToString();
            string kLaser = ModConfig.LaserKey.Value.ToString();
            string kTherm = ModConfig.ThermalModeKey.Value.ToString();

            y = AddSection(content, y, "ГОРЯЧИЕ КЛАВИШИ МОДА (ENGLISH / БЕЗ КОНФЛИКТОВ)");
            string[] lines =
            {
                $"Shift+F10 —  Полная 3D Оружейная (Gunsmith), Склад, Боец и Сборки",
                $"{kMenu,-6} —  Меню мода: оптимизация, физика, ИИ, арены и настройки (+ «Оптимизация+» в Настройках)",
                $"{kWb,-6} —  Полевой арсенал: выбор оружия, быстрые обвесы, лечение, гранаты, God Mode и спавн",
                $"{kBot,-6} —  Включить / Выключить Умного Автопилот-Бота (блокировка ввода до повторного нажатия)",
                $"V      —  Переключить вид камеры: 3-е лицо → 1-е лицо → Шлем → КАМЕРА ОТ АВТОМАТА (Alt+V — крепление)",
                $"{kDrop} / {kPick}  —  Выбросить оружие ({kDrop}) / Подобрать с земли ({kPick}, не конфликтует с наклоном E/Q) / Alt+{kPick} — патроны",
                $"Alt+G  —  Бросить светошумовую гранату «Заря-2» (нелетальна, стена защищает, ослепляет ИИ)",
                $"R      —  Перезарядка оружия / Устранить механический клин (при перегреве и заклинивании)",
                $"{kPow,-6} —  Радиальное меню / приказы пленному ([1-6], [4] обыск от ложной сдачи)",
                $"{kSq,-6} —  Тактические команды отряду игрока (<24м): [1] За мной [2] Держать [3] Подавить [4] Фланг [5] Вольно",
                $"{kLight,-6} —  Включить / Выключить тактический фонарик на оружии",
                $"{kLaser,-6} —  Включить / Выключить лазерный целеуказатель (ЛЦУ / ИК-ЛЦУ с ПНВ)",
                $"{kTherm,-6} —  Переключить палитру тепловизора (Белый горячий / Чёрный горячий / Янтарный)"
            };
            foreach (string l in lines)
            {
                Text t = TacticalTheme.CreateText(content, "•  " + l, 13, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, false, wrap: true);
                Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(688f, 34f));
                y -= 36f;
            }

            y = AddSection(content, y, "КЛАВИША ПОДБОРА ОРУЖИЯ (ЗАЩИТА НАКЛОНА Q/E)");
            KeyCode[] pickChoices = { KeyCode.T, KeyCode.F, KeyCode.G, KeyCode.None };
            int pickIdx = System.Array.IndexOf(pickChoices, ModConfig.PickupWeaponKey.Value);
            if (pickIdx < 0) pickIdx = 0;
            y = AddSelectRow(content, y, "Подобрать оружие / ящик снабжения",
                new[] { "T (Реком., без E)", "F", "G", "Авто (Keys.Use, кроме E/Q)" },
                pickIdx,
                i =>
                {
                    ModConfig.PickupWeaponKey.Value = pickChoices[i];
                    RebuildMenu();
                });

            y -= 8f;
            Button gunsmithBtn = TacticalTheme.CreateButton(content, "ОТКРЫТЬ 3D ОРУЖЕЙНУЮ (GUNSMITH / БОЕЦ)", TacticalButtonStyle.PrimaryOrange, () =>
            {
                SetWindows(false, false);
                OperatorLoadoutUI.Open(2);
            }, 14, bold: true);
            Place((RectTransform)gunsmithBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(342f, 42f));

            Button wbBtn = TacticalTheme.CreateButton(content, $"Открыть Полевой Арсенал ({kWb})", TacticalButtonStyle.Secondary, () =>
            {
                SetWindows(false, true);
            }, 14, bold: true);
            Place((RectTransform)wbBtn.transform, new Vector2(0f, 1f), new Vector2(358f, y), new Vector2(344f, 42f));
            y -= 56f;

            y = AddSection(content, y, "ПОДДЕРЖКА СВОИХ 3D-МОДЕЛЕЙ (.OBJ)");
            Text objInfo = TacticalTheme.CreateText(content,
                $"Можно добавлять любые .obj 3D-модели прицелов/глушителей в папку:\n{ObjMeshLoader.ModelsDir}\nСмотрите список имён в файле README.txt внутри этой папки.",
                12, TacticalTheme.TextSecondary, TextAnchor.UpperLeft, false, wrap: true);
            Place(objInfo.rectTransform, new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(688f, 70f));
            y -= 76f;

            return y;
        }

        // =========================================================================
        //  [O] FIELD ARSENAL, QUICK MODS & SANDBOX MENU (Unified TacticalTheme)
        // =========================================================================
        private string GetWorkbenchScrollKey()
        {
            if (arsenalTab == 0) return $"wb_0_{(int)activeWeaponFilter}";
            if (arsenalTab == 1) return $"wb_1_{(int)activeModCategory}";
            return "wb_2";
        }

        private void RebuildWorkbench()
        {
            if (workbenchPanelObj != null)
            {
                if (!string.IsNullOrEmpty(lastWorkbenchScrollKey))
                    savedScrollY[lastWorkbenchScrollKey] = TacticalTheme.CaptureScrollY(workbenchPanelObj.transform, "ScrollFrame");
                Destroy(workbenchPanelObj);
            }
            string wbScrollKey = GetWorkbenchScrollKey();
            lastWorkbenchScrollKey = wbScrollKey;
            string kWb = ModConfig.WorkbenchKey.Value.ToString();

            TacticalTheme.NavItem[] nav =
            {
                new TacticalTheme.NavItem { Title = "Оружие", Hint = "Стволы и гранаты" },
                new TacticalTheme.NavItem { Title = "Обвесы", Hint = "Прицелы, глушители, цевьё" },
                new TacticalTheme.NavItem { Title = "Песочница", Hint = "Боец, спавн, техника" }
            };
            float workWidth = TacticalTheme.NavWidth + 652f;
            FitFieldWindow(workWidth, 800f, 610f, out float workScale, out float workHeight);
            // Workbench is top-right anchored with a taller reserved margin.
            workHeight = Mathf.Min(workHeight, Mathf.Max(540f, (root.rect.height - 66f) / workScale));
            Image panel = TacticalTheme.CreateNavWindow(root, "ModWorkbenchPanel", "ПОЛЕВОЙ АРСЕНАЛ", nav, arsenalTab,
                t => { arsenalTab = t; RebuildWorkbench(); }, () => SetWindows(false, false), kWb,
                new Vector2(1f, 1f), new Vector2(-24f, -42f), new Vector2(workWidth, workHeight));
            panel.rectTransform.localScale = new Vector3(workScale, workScale, 1f);
            workbenchPanelObj = panel.gameObject;

            CarriedRifle modRifle = arsenalTab == 1 ? GetPlayerRifle() : null;
            bool hasStickyModHeader = arsenalTab == 1 && modRifle != null && !modRifle.Launcher && WeaponModSystem.Instance != null;
            if (hasStickyModHeader)
            {
                BuildStickyModsHeader(panel.transform, modRifle);
            }

            Vector2 scrollPos = hasStickyModHeader
                ? new Vector2(TacticalTheme.NavWidth + 20f, -242f)
                : new Vector2(TacticalTheme.NavWidth + 20f, -84f);
            Vector2 scrollSize = hasStickyModHeader
                ? new Vector2(612f, Mathf.Max(100f, workHeight - 326f))
                : new Vector2(612f, Mathf.Max(100f, workHeight - 168f));

            RectTransform content = CreateScrollArea(panel.transform, scrollPos, scrollSize);
            float y = -6f;

            if (arsenalTab == 0)
            {
                y = BuildArsenalWeaponsTab(content, y);
            }
            else if (arsenalTab == 1)
            {
                y = BuildWeaponModsTab(content, y, hasStickyModHeader);
            }
            else
            {
                y = BuildPlayerSandboxTab(content, y);
            }

            content.sizeDelta = new Vector2(0f, Mathf.Abs(y) + 24f);

            // Bottom action bar
            Image botSep = TacticalTheme.CreateHairline(panel.transform, "BotSep", TacticalTheme.BorderHairline);
            Place(botSep.rectTransform, new Vector2(0f, 0f), new Vector2(TacticalTheme.NavWidth + 20f, 66f), new Vector2(612f, 1f));

            Button healBtn = TacticalTheme.CreateButton(panel.transform, "Вылечить 100%", TacticalButtonStyle.Secondary, () =>
            {
                if (!PlayerSandboxController.FullHealPlayer())
                    BattleDirector.Instance?.Notice?.Invoke("Сначала вселитесь в солдата (F)!");
                RebuildWorkbench();
            }, 13, bold: true, customTextColor: TacticalTheme.AccentPositive);
            Place((RectTransform)healBtn.transform, new Vector2(0f, 0f), new Vector2(TacticalTheme.NavWidth + 20f, 14f), new Vector2(174f, 40f));

            Button godBtn = TacticalTheme.CreateButton(panel.transform,
                PlayerSandboxController.GodModeEnabled ? "● НЕУБИВАЕМЫЙ: ВКЛ" : "○ Неубиваемый: ВЫКЛ",
                PlayerSandboxController.GodModeEnabled ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
            {
                PlayerSandboxController.GodModeEnabled = !PlayerSandboxController.GodModeEnabled;
                if (PlayerSandboxController.GodModeEnabled) PlayerSandboxController.FullHealPlayer();
                RebuildWorkbench();
            }, 13, bold: PlayerSandboxController.GodModeEnabled);
            Place((RectTransform)godBtn.transform, new Vector2(0f, 0f), new Vector2(TacticalTheme.NavWidth + 204f, 14f), new Vector2(226f, 40f));

            Button doneBtn = TacticalTheme.CreateButton(panel.transform, $"ГОТОВО ({kWb})", TacticalButtonStyle.PrimaryOrange, () => SetWindows(false, false), 13, bold: true);
            Place((RectTransform)doneBtn.transform, new Vector2(1f, 0f), new Vector2(-20f, 14f), new Vector2(182f, 40f));

            TacticalTheme.ApplyTypography(panel.transform);
            if (savedScrollY.TryGetValue(wbScrollKey, out float savedWbY) && savedWbY > 0.5f)
            {
                TacticalTheme.RestoreScrollY(content, savedWbY);
            }
        }

        private float BuildArsenalWeaponsTab(RectTransform content, float y)
        {
            CombatBrain player = PlayerSandboxController.GetPlayer();
            if (player == null)
            {
                Button posBtn = TacticalTheme.CreateButton(content, "Вы в режиме Наблюдателя — ВСЕЛИТЬСЯ В СОЛДАТА", TacticalButtonStyle.PrimaryOrange, () =>
                {
                    PlayerSandboxController.PossessNearestAlly();
                    RebuildWorkbench();
                }, 13, bold: true);
                Place((RectTransform)posBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(584f, 40f));
                y -= 48f;
            }

            // Quick supply actions
            y = AddSection(content, y, "БЫСТРОЕ СНАБЖЕНИЕ И БОЕПРИПАСЫ");
            Button ammoBtn = TacticalTheme.CreateButton(content, "Полные патроны + Гранаты + Аптечка", TacticalButtonStyle.Secondary, () =>
            {
                PlayerSandboxController.RefillAmmoAndMeds();
                RebuildWorkbench();
            }, 13, bold: true, customTextColor: TacticalTheme.AccentPositive);
            Place((RectTransform)ammoBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(342f, 36f));

            Button infBtn = TacticalTheme.CreateButton(content,
                PlayerSandboxController.InfiniteAmmoEnabled ? "● ∞ Патроны: ВКЛ" : "○ ∞ Патроны: ВЫКЛ",
                PlayerSandboxController.InfiniteAmmoEnabled ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
            {
                PlayerSandboxController.InfiniteAmmoEnabled = !PlayerSandboxController.InfiniteAmmoEnabled;
                RebuildWorkbench();
            }, 13, bold: PlayerSandboxController.InfiniteAmmoEnabled);
            Place((RectTransform)infBtn.transform, new Vector2(0f, 1f), new Vector2(358f, y), new Vector2(234f, 36f));
            y -= 46f;

            // Loadout Presets + 1-click Squad Arming
            y = AddSection(content, y, "КОМПЛЕКТЫ СНАРЯЖЕНИЯ (1 КЛИК СЕБЕ ИЛИ ОТРЯДУ <20 М)");
            string[] pIds = { "cqb", "night", "sniper", "custom" };
            string[] pLabels = { "Штурм CQB", "Ночной ПНВ/ИК", "Снайпер", WeaponLoadoutStore.HasSavedCustomPreset ? "Свой ★" : "Свой" };
            for (int i = 0; i < pIds.Length; i++)
            {
                string pid = pIds[i];
                bool sel = string.Equals(PlayerSandboxController.SelectedPresetId, pid, StringComparison.OrdinalIgnoreCase);
                Button pb = TacticalTheme.CreateButton(content, pLabels[i], sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    PlayerSandboxController.SelectedPresetId = pid;
                    SquadLoadoutPreset preset = WeaponLoadoutStore.GetPresetById(pid);
                    if (!PlayerSandboxController.ApplyPresetToPlayer(preset))
                        BattleDirector.Instance?.Notice?.Invoke("Сначала вселитесь в солдата (F)!");
                    RebuildWorkbench();
                }, 12, bold: sel);
                Place((RectTransform)pb.transform, new Vector2(0f, 1f), new Vector2(8f + i * 147f, y), new Vector2(141f, 34f));
            }
            y -= 40f;

            SquadLoadoutPreset activePreset = WeaponLoadoutStore.GetPresetById(PlayerSandboxController.SelectedPresetId);
            Button sqBtn = TacticalTheme.CreateButton(content, $"Вооружить отряд (<20 м, макс. 6): «{activePreset.NameRu}»", TacticalButtonStyle.Secondary, () =>
            {
                SquadLoadoutPreset p = WeaponLoadoutStore.GetPresetById(PlayerSandboxController.SelectedPresetId);
                PlayerSandboxController.ApplyPresetToNearbySquad(p, 20f);
                RebuildWorkbench();
            }, 12, bold: true, customTextColor: TacticalTheme.AccentBrass);
            Place((RectTransform)sqBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(364f, 34f));

            Button saveCustomBtn = TacticalTheme.CreateButton(content, "Сохранить мой как «Свой»", TacticalButtonStyle.Ghost, () =>
            {
                CarriedRifle r = GetPlayerRifle();
                if (r == null || r.Launcher || WeaponModSystem.Instance == null)
                {
                    BattleDirector.Instance?.Notice?.Invoke("Возьмите стрелковое оружие в руки, чтобы сохранить «Свой» комплект");
                }
                else
                {
                    string baseId = WeaponModSystem.Instance.GetBaseWeaponId(r);
                    WeaponAttachmentConfig curCfg = WeaponModSystem.Instance.GetConfig(r);
                    WeaponLoadoutStore.SaveCustomPreset(baseId, curCfg);
                    PlayerSandboxController.SelectedPresetId = "custom";
                    BattleDirector.Instance?.Notice?.Invoke($"Сохранён комплект «Свой» ({r.Def?.Name ?? baseId})");
                }
                RebuildWorkbench();
            }, 12);
            Place((RectTransform)saveCustomBtn.transform, new Vector2(0f, 1f), new Vector2(378f, y), new Vector2(214f, 34f));
            y -= 44f;

            // Grenades selector
            y = AddSection(content, y, "ГРАНАТЫ (ВЫДАТЬ ×5 ОСКОЛ. ИЛИ СВЕТОШУМОВУЮ «ЗАРЯ-2»)");
            string[] gIds = { "f1", "rgd5", "rgo", "mk2" };
            string[] gNames = { "Ф-1 (оскол.)", "РГД-5 (наступ.)", "РГО (ударная)", "MK2 (США)" };
            for (int i = 0; i < gIds.Length; i++)
            {
                string gid = gIds[i];
                bool sel = PlayerSandboxController.SelectedGrenadeId == gid;
                Button gb = TacticalTheme.CreateButton(content, gNames[i], sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    PlayerSandboxController.GiveGrenadesToPlayer(gid, 5);
                    RebuildWorkbench();
                }, 12, bold: sel);
                Place((RectTransform)gb.transform, new Vector2(0f, 1f), new Vector2(8f + i * 147f, y), new Vector2(141f, 34f));
            }
            y -= 40f;

            string fbCnt = PlayerSandboxController.InfiniteAmmoEnabled ? "∞" : FlashbangSystem.PlayerFlashbangs.ToString();
            Button fbBtn = TacticalTheme.CreateButton(content, $"+3 Светошумовые «Заря-2» (сейчас ×{fbCnt})  —  бросок [Alt+G]", TacticalButtonStyle.Secondary, () =>
            {
                FlashbangSystem.SetPlayerFlashbangs(Mathf.Min(6, FlashbangSystem.PlayerFlashbangs + 3));
                BattleDirector.Instance?.Notice?.Invoke($"Выданы светошумовые «Заря-2»: ×{FlashbangSystem.PlayerFlashbangs} (бросок: Alt+G)");
                RebuildWorkbench();
            }, 12, bold: true, customTextColor: TacticalTheme.AccentBrass);
            Place((RectTransform)fbBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(584f, 34f));
            y -= 44f;

            // All weapons from WeaponCatalog.All with class filter pills
            WeaponDef[] all = WeaponCatalog.All;
            y = AddSection(content, y, $"ВЫБОР ОРУЖИЯ ({all.Length} ШТ. · 1 КЛИК — В РУКИ)");

            ArsenalWeaponFilter[] wFilters =
            {
                ArsenalWeaponFilter.All, ArsenalWeaponFilter.Assault, ArsenalWeaponFilter.Smg, ArsenalWeaponFilter.Marksman,
                ArsenalWeaponFilter.MachineGun, ArsenalWeaponFilter.Shotgun, ArsenalWeaponFilter.Pistol, ArsenalWeaponFilter.Launcher
            };
            string[] wFilterNames = { "Все", "Автоматы", "ПП", "Снайп.", "Пулем.", "Дроб.", "Пист.", "РПГ" };
            for (int fi = 0; fi < wFilters.Length; fi++)
            {
                ArsenalWeaponFilter wf = wFilters[fi];
                int cnt = 0;
                for (int wi = 0; wi < all.Length; wi++)
                {
                    WeaponDef wd = all[wi];
                    if (ArsenalUiModel.MatchesWeaponFilter(wf, wd.Id, wd.Class == WeaponClass.Launcher, wd.Class == WeaponClass.MachineGun,
                        wd.Class == WeaponClass.Marksman, wd.Class == WeaponClass.Shotgun, wd.Pistol))
                    {
                        cnt++;
                    }
                }
                int fCol = fi % 4;
                int fRow = fi / 4;
                bool fSel = activeWeaponFilter == wf;
                Button fb = TacticalTheme.CreateButton(content, $"{wFilterNames[fi]} ({cnt})", fSel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    activeWeaponFilter = wf;
                    RebuildWorkbench();
                }, 11, bold: fSel);
                Place((RectTransform)fb.transform, new Vector2(0f, 1f), new Vector2(8f + fCol * 147f, y - fRow * 32f), new Vector2(142f, 28f));
            }
            y -= 68f;

            string currentId = (player != null && player.Body != null && player.Body.Rifle != null && player.Body.Rifle.Def != null)
                ? player.Body.Rifle.Def.Id : "";

            int wCol = 0;
            for (int i = 0; i < all.Length; i++)
            {
                WeaponDef w = all[i];
                bool isSmg = ArsenalUiModel.IsSmgWeaponId(w.Id);
                if (!ArsenalUiModel.MatchesWeaponFilter(activeWeaponFilter, w.Id, w.Class == WeaponClass.Launcher, w.Class == WeaponClass.MachineGun,
                    w.Class == WeaponClass.Marksman, w.Class == WeaponClass.Shotgun, w.Pistol))
                {
                    continue;
                }
                string wid = w.Id;
                bool equipped = currentId == wid;
                string tag = w.Class == WeaponClass.Launcher ? " [РПГ]"
                    : (w.Class == WeaponClass.MachineGun ? " [ПУЛ]"
                    : (w.Class == WeaponClass.Marksman ? " [СНАЙП]"
                    : (w.Class == WeaponClass.Shotgun ? " [ДРОБ]"
                    : (w.Pistol ? " [ПИСТ]"
                    : (isSmg ? " [ПП]" : "")))));
                Button wb = TacticalTheme.CreateButton(content, $"{w.Name}{tag}", equipped ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    PlayerSandboxController.GiveWeaponToPlayer(wid);
                    RebuildWorkbench();
                }, 12, bold: equipped, align: TextAnchor.MiddleLeft);
                Place((RectTransform)wb.transform, new Vector2(0f, 1f), new Vector2(8f + wCol * 294f, y), new Vector2(288f, 34f));
                wCol++;
                if (wCol >= 2) { wCol = 0; y -= 40f; }
            }
            if (wCol != 0) y -= 40f;

            return y;
        }

        private float BuildPlayerSandboxTab(RectTransform content, float y)
        {
            CombatBrain player = PlayerSandboxController.GetPlayer();

            y = AddSection(content, y, "СОСТОЯНИЕ ИГРОКА И РЕЖИМ БОГА");
            if (player == null)
            {
                Button posBtn = TacticalTheme.CreateButton(content, "Вселиться в ближайшего союзника (или заспавнить себя)", TacticalButtonStyle.PrimaryOrange, () =>
                {
                    PlayerSandboxController.PossessNearestAlly();
                    RebuildWorkbench();
                }, 14, bold: true);
                Place((RectTransform)posBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(584f, 40f));
                y -= 48f;
            }
            else if (player.Body != null && player.Body.Vitals != null)
            {
                float hp = player.Body.Health;
                float blood = Mathf.Max(0f, 5000f - player.Body.Vitals.BloodLost);
                Image stCard = TacticalTheme.CreatePanel(content, "PlayerStatusCard", TacticalTheme.BgCard, TacticalTheme.BorderHairline, raycast: false);
                Place(stCard.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(584f, 30f));
                Text stText = TacticalTheme.CreateText(stCard.transform,
                    $"Боец: {player.name}  |  Здоровье: {hp:0}%  |  Кровь: {blood:0} мл  |  Гранаты: {player.Grenades}  |  Бинты: {player.Bandages}",
                    12, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
                Place(stText.rectTransform, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(564f, 24f));
                y -= 36f;
            }

            y = AddSwitchRow(content, y, "НЕУБИВАЕМЫЙ (God Mode — иммунитет к пулям, крови, взрывам)", PlayerSandboxController.GodModeEnabled, b =>
            {
                PlayerSandboxController.GodModeEnabled = b;
                if (b) PlayerSandboxController.FullHealPlayer();
                RebuildWorkbench();
            }, 584f);

            y = AddSwitchRow(content, y, "Бесконечные патроны и гранаты (авто-пополнение)", PlayerSandboxController.InfiniteAmmoEnabled, b =>
            {
                PlayerSandboxController.InfiniteAmmoEnabled = b;
            }, 584f);

            y = AddSwitchRow(content, y, "ЗАМОРОЗИТЬ ВСЕХ КРОМЕ МЕНЯ (стоп-кадр для ботов и гражданских)", PlayerSandboxController.FreezeAllExceptPlayer, b =>
            {
                PlayerSandboxController.SetFreezeAllExceptPlayer(b);
                RebuildWorkbench();
            }, 584f);

            y = AddSwitchRow(content, y, "ВЫКЛЮЧИТЬ ИИ БОТОВ («Тупо куклы» — живые физические манекены)", PlayerSandboxController.DisableBotAI, b =>
            {
                PlayerSandboxController.SetDisableBotAI(b);
                RebuildWorkbench();
            }, 584f);

            bool xrayEnabled = DeepAnatomyVisualSystem.Instance != null && DeepAnatomyVisualSystem.Instance.XRayEnabled;
            y = AddSwitchRow(content, y, $"РЕНТГЕН АНАТОМИИ [{ModConfig.XRayToggleKey.Value}] — ближайшие бойцы (до 25 м)", xrayEnabled, b =>
            {
                DeepAnatomyVisualSystem.Instance?.SetXRayEnabled(b);
                int cnt = DeepAnatomyVisualSystem.Instance != null ? DeepAnatomyVisualSystem.Instance.ActiveRigCount : 0;
                BattleDirector.Instance?.Notice?.Invoke(b
                    ? (cnt > 0 ? $"Рентген включён: бойцов {cnt}/8 [{ModConfig.XRayToggleKey.Value}]" : $"Рентген включён: нет бойцов в радиусе 25 м [{ModConfig.XRayToggleKey.Value}]")
                    : "Рентген анатомии выключен");
                RebuildWorkbench();
            }, 584f);

            // Field Trauma Medicine quick controls
            Button tqBtn = TacticalTheme.CreateButton(content, "Жгут", TacticalButtonStyle.Secondary, () =>
            {
                DeepPhysiologyRuntime.Instance?.ApplyPlayerTreatment(FieldTreatmentKind.Tourniquet, AnatomicalRegion.Thigh);
                RebuildWorkbench();
            }, 12, bold: true);
            Place((RectTransform)tqBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(111f, 34f));

            Button packBtn = TacticalTheme.CreateButton(content, "Тампонада", TacticalButtonStyle.Secondary, () =>
            {
                DeepPhysiologyRuntime.Instance?.ApplyPlayerTreatment(FieldTreatmentKind.HemostaticPacking, AnatomicalRegion.Chest);
                RebuildWorkbench();
            }, 12, bold: true);
            Place((RectTransform)packBtn.transform, new Vector2(0f, 1f), new Vector2(124f, y), new Vector2(113f, 34f));

            Button sealBtn = TacticalTheme.CreateButton(content, "Chest Seal", TacticalButtonStyle.Secondary, () =>
            {
                DeepPhysiologyRuntime.Instance?.ApplyPlayerTreatment(FieldTreatmentKind.ChestSeal, AnatomicalRegion.Chest);
                RebuildWorkbench();
            }, 12, bold: true);
            Place((RectTransform)sealBtn.transform, new Vector2(0f, 1f), new Vector2(242f, y), new Vector2(113f, 34f));

            Button splintBtn = TacticalTheme.CreateButton(content, "Шина", TacticalButtonStyle.Secondary, () =>
            {
                DeepPhysiologyRuntime.Instance?.ApplyPlayerTreatment(FieldTreatmentKind.Splint, AnatomicalRegion.Thigh);
                RebuildWorkbench();
            }, 12, bold: true);
            Place((RectTransform)splintBtn.transform, new Vector2(0f, 1f), new Vector2(360f, y), new Vector2(107f, 34f));

            Button ivBtn = TacticalTheme.CreateButton(content, "IV + Обезбол", TacticalButtonStyle.Secondary, () =>
            {
                DeepPhysiologyRuntime.Instance?.ApplyPlayerTreatment(FieldTreatmentKind.SalineInfusion, AnatomicalRegion.Chest);
                DeepPhysiologyRuntime.Instance?.ApplyPlayerTreatment(FieldTreatmentKind.Analgesic, AnatomicalRegion.Chest);
                RebuildWorkbench();
            }, 12, bold: true, customTextColor: TacticalTheme.AccentPositive);
            Place((RectTransform)ivBtn.transform, new Vector2(0f, 1f), new Vector2(472f, y), new Vector2(120f, 34f));
            y -= 40f;

            // Time scale controls
            float[] tsVals = { 1.0f, 0.5f, 0.2f, 0.1f, 0.05f };
            string[] tsLbls = { "Время 1.0×", "0.5×", "0.2×", "0.1×", "0.05×" };
            for (int i = 0; i < tsVals.Length; i++)
            {
                float tv = tsVals[i];
                bool curTs = Mathf.Abs(Time.timeScale - tv) < 0.02f;
                Button tb = TacticalTheme.CreateButton(content, tsLbls[i], curTs ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    PlayerSandboxController.SetSandboxTimeScale(tv);
                    RebuildWorkbench();
                }, 12, bold: curTs);
                Place((RectTransform)tb.transform, new Vector2(0f, 1f), new Vector2(8f + i * 118f, y), new Vector2(112f, 32f));
            }
            y -= 38f;

            Button killAllBtn = TacticalTheme.CreateButton(content, "Убить всех ботов", TacticalButtonStyle.Danger, () =>
            {
                PlayerSandboxController.KillAllBotsExceptPlayer();
            }, 12, bold: true);
            Place((RectTransform)killAllBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(190f, 34f));

            Button healAllBtn = TacticalTheme.CreateButton(content, "Оживить всех", TacticalButtonStyle.Secondary, () =>
            {
                PlayerSandboxController.HealAllBots();
            }, 12, bold: true, customTextColor: TacticalTheme.AccentPositive);
            Place((RectTransform)healAllBtn.transform, new Vector2(0f, 1f), new Vector2(204f, y), new Vector2(190f, 34f));

            Button weatherBtn = TacticalTheme.CreateButton(content, "Сменить погоду (F8)", TacticalButtonStyle.Secondary, () =>
            {
                DynamicWeatherAndAcousticsSystem.Instance?.CycleWeather();
            }, 12, bold: true, customTextColor: TacticalTheme.AccentSteel);
            Place((RectTransform)weatherBtn.transform, new Vector2(0f, 1f), new Vector2(400f, y), new Vector2(192f, 34f));
            y -= 40f;

            Button fullHealBtn = TacticalTheme.CreateButton(content, "ПОЛНОСТЬЮ ВЫЛЕЧИТЬ (100% кровь, снять раны, переломы, боль, шок)", TacticalButtonStyle.Secondary, () =>
            {
                PlayerSandboxController.FullHealPlayer();
                RebuildWorkbench();
            }, 13, bold: true, customTextColor: TacticalTheme.AccentPositive);
            Place((RectTransform)fullHealBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(584f, 38f));
            y -= 44f;

            Button refillBtn = TacticalTheme.CreateButton(content, "Выдать полные патроны, гранаты ×5 и аптечку (×10 бинтов, ×5 жгутов)", TacticalButtonStyle.Secondary, () =>
            {
                PlayerSandboxController.RefillAmmoAndMeds();
                RebuildWorkbench();
            }, 13);
            Place((RectTransform)refillBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(584f, 36f));
            y -= 42f;

            Button clDebrisWb = TacticalTheme.CreateButton(content, "Убрать стволы / гранаты / мусор", TacticalButtonStyle.Secondary, () =>
            {
                BattlefieldCleanupSystem.CleanupBattlefield(includeDeadBodies: false, includeBlood: false, removeAllDrones: false, showNotice: true);
            }, 12, bold: true, customTextColor: TacticalTheme.AccentBrass);
            Place((RectTransform)clDebrisWb.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(288f, 34f));

            Button clFullWb = TacticalTheme.CreateButton(content, "Очистить ВСЁ (+ трупы / кровь)", TacticalButtonStyle.Danger, () =>
            {
                BattlefieldCleanupSystem.CleanupBattlefield(includeDeadBodies: true, includeBlood: true, removeAllDrones: false, showNotice: true);
            }, 12, bold: true);
            Place((RectTransform)clFullWb.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(290f, 34f));
            y -= 44f;

            // Weapon inspect & Military Vehicles
            y = AddSection(content, y, "ОСМОТР ОРУЖИЯ И ВОЕННАЯ ТЕХНИКА [F — СЕСТЬ/ВЫЙТИ]");
            Button inspectBtn = TacticalTheme.CreateButton(content, "Осмотреть оружие [H / Alt+V]", TacticalButtonStyle.Secondary, () =>
            {
                TacticalWeaponFeelSystem.Instance?.TriggerWeaponInspect();
                SetWindows(false, false);
            }, 12, bold: true, customTextColor: TacticalTheme.AccentSteel);
            Place((RectTransform)inspectBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(584f, 34f));
            y -= 40f;

            string[] vModeLbls = { "Режим: СВОБОДНАЯ (себе)", "Режим: СОЮЗНИК (ИИ)", "Режим: ВРАГ (ИИ)" };
            for (int m = 0; m < 3; m++)
            {
                int modeIdx = m;
                bool sel = vehicleSpawnMode == modeIdx;
                Button mb = TacticalTheme.CreateButton(content, sel ? "● " + vModeLbls[m] : vModeLbls[m],
                    sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    vehicleSpawnMode = modeIdx;
                    RebuildWorkbench();
                }, 11, bold: sel);
                Place((RectTransform)mb.transform, new Vector2(0f, 1f), new Vector2(8f + m * 196f, y), new Vector2(191f, 30f));
            }
            y -= 36f;

            (VehicleTypeId vt, string vLbl)[] vehSpawns =
            {
                (VehicleTypeId.Tank_T72B3, "Т-72Б3 (125мм)"),
                (VehicleTypeId.APC_BTR82A, "БТР-82А (30мм)"),
                (VehicleTypeId.IFV_BMP2M, "БМП-2М (30мм)"),
                (VehicleTypeId.ArmoredCar_TigrM, "Тигр-М (12.7)"),
                (VehicleTypeId.Guntruck_UralZU23, "Урал ЗУ-23")
            };
            for (int i = 0; i < vehSpawns.Length; i++)
            {
                VehicleTypeId vt = vehSpawns[i].vt;
                int row = i / 3;
                int colIdx = i % 3;
                Button vb = TacticalTheme.CreateButton(content, vehSpawns[i].vLbl, TacticalButtonStyle.Secondary, () =>
                {
                    VehicleFaction fac = vehicleSpawnMode == 1 ? VehicleFaction.Alpha : (vehicleSpawnMode == 2 ? VehicleFaction.Bravo : VehicleFaction.Neutral);
                    bool aiOn = vehicleSpawnMode != 0;
                    TacticalVehicleSystem.Instance?.SpawnVehicleInFrontOfPlayer(vt, fac, aiOn);
                    SetWindows(false, false);
                }, 12, bold: true);
                Place((RectTransform)vb.transform, new Vector2(0f, 1f), new Vector2(8f + colIdx * 196f, y - row * 38f), new Vector2(191f, 34f));
            }
            Button clearVehBtn = TacticalTheme.CreateButton(content, "Убрать технику", TacticalButtonStyle.Danger, () =>
            {
                TacticalVehicleSystem.Instance?.ClearAll();
            }, 12, bold: true);
            Place((RectTransform)clearVehBtn.transform, new Vector2(0f, 1f), new Vector2(8f + 2 * 196f, y - 38f), new Vector2(191f, 34f));
            y -= 82f;

            // Engineering mines & tactical smoke concealment
            y = AddSection(content, y, "ИНЖЕНЕРНЫЕ МИНЫ И ДЫМОВАЯ ЗАВЕСА [Alt+P — ДЫМ, G — РАЗМИНИРОВАТЬ]");
            Button pmnBtn = TacticalTheme.CreateButton(content, "Мина ПМН-2 (пехота)", TacticalButtonStyle.Secondary, () =>
            {
                TacticalMinefieldSystem.Instance?.PlantMineAhead(MineKind.PMN2_AntiPersonnel, 0);
                SetWindows(false, false);
            }, 12);
            Place((RectTransform)pmnBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(191f, 32f));

            Button monBtn = TacticalTheme.CreateButton(content, "МОН-50 (растяжка)", TacticalButtonStyle.Secondary, () =>
            {
                TacticalMinefieldSystem.Instance?.PlantMineAhead(MineKind.MON50_Directional, 0);
                SetWindows(false, false);
            }, 12);
            Place((RectTransform)monBtn.transform, new Vector2(0f, 1f), new Vector2(204f, y), new Vector2(191f, 32f));

            Button tmBtn = TacticalTheme.CreateButton(content, "ТМ-62М (против танков)", TacticalButtonStyle.Secondary, () =>
            {
                TacticalMinefieldSystem.Instance?.PlantMineAhead(MineKind.TM62M_AntiTank, 0);
                SetWindows(false, false);
            }, 12);
            Place((RectTransform)tmBtn.transform, new Vector2(0f, 1f), new Vector2(400f, y), new Vector2(192f, 32f));
            y -= 38f;

            Button smokeBtn = TacticalTheme.CreateButton(content, "Поставить дым [Alt+P]", TacticalButtonStyle.Secondary, () =>
            {
                SmokeConcealmentSystem.Instance?.DeployTacticalSmokeAhead();
                SetWindows(false, false);
            }, 12, bold: true);
            Place((RectTransform)smokeBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(288f, 32f));

            Button defuseBtn = TacticalTheme.CreateButton(content, "Разминировать рядом [G]", TacticalButtonStyle.Secondary, () =>
            {
                TacticalMinefieldSystem.Instance?.TryDefuseNearestMine();
                SetWindows(false, false);
            }, 12, bold: true, customTextColor: TacticalTheme.AccentPositive);
            Place((RectTransform)defuseBtn.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(290f, 32f));
            y -= 42f;

            // Field Engineering, Ballistics, Squad Tactics & Special Support
            y = AddSection(content, y, "ПОЛЕВАЯ ИНЖЕНЕРИЯ, ПОДДЕРЖКА И СПЕЦСРЕДСТВА [B, F3-F7]");
            (string lbl, Action act)[] fieldGrid =
            {
                ("Мешки [Alt+U]", () => { TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.SandbagBarricade); SetWindows(false, false); }),
                ("Колючка", () => { TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.BarbedWire); SetWindows(false, false); }),
                ("Ящик БК", () => { TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.AmmoCrate); SetWindows(false, false); }),
                ("Медпункт", () => { TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.MedkitStation); SetWindows(false, false); }),
                ("Прожектор", () => { TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.Floodlight); SetWindows(false, false); }),
                ("РЭБ (БПЛА)", () => { TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.EwDroneJammer); SetWindows(false, false); }),
                ("Радар СБР-3", () => { TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.MotionRadar); SetWindows(false, false); }),
                ("Турель 7.62", () => { TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.SentryTurret); SetWindows(false, false); }),
                ("Бинокль/ЛЦУ [B]", () => { TacticalEquipmentSystem.Instance?.ToggleBinoculars(); SetWindows(false, false); }),
                ("Тип БК [Alt+T]", () => { AdvancedWeaponRealismSystem.Instance?.CycleAmmoKind(); }),
                ("Строй отряда", () => { SquadTacticsExtSystem.Instance?.CycleFormation(); }),
                ("Огонь по сект.", () => { SquadTacticsExtSystem.Instance?.OrderSuppressingFireAtAim(); SetWindows(false, false); })
            };
            for (int i = 0; i < fieldGrid.Length; i++)
            {
                int col = i % 4;
                int row = i / 4;
                Button fb = TacticalTheme.CreateButton(content, fieldGrid[i].lbl, TacticalButtonStyle.Secondary, fieldGrid[i].act, 11);
                Place((RectTransform)fb.transform, new Vector2(0f, 1f), new Vector2(8f + col * 147f, y - row * 36f), new Vector2(142f, 32f));
            }
            y -= 112f;

            Button repairVehBtn = TacticalTheme.CreateButton(content, "Ремонт техн. [R]", TacticalButtonStyle.Secondary, () =>
            {
                TacticalVehicleSystem.Instance?.TryFieldRepairNearestVehicle(); SetWindows(false, false);
            }, 11, bold: true, customTextColor: TacticalTheme.AccentPositive);
            Place((RectTransform)repairVehBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(191f, 32f));

            Button perfHudBtn = TacticalTheme.CreateButton(content, "Телеметрия [F7]", TacticalButtonStyle.Secondary, () =>
            {
                if (PerformanceGovernorSystem.Instance != null) PerformanceGovernorSystem.Instance.ShowPerfHud = !PerformanceGovernorSystem.Instance.ShowPerfHud;
            }, 11);
            Place((RectTransform)perfHudBtn.transform, new Vector2(0f, 1f), new Vector2(204f, y), new Vector2(191f, 32f));

            Button resetAllBtn = TacticalTheme.CreateButton(content, "Сброс пресетов", TacticalButtonStyle.Ghost, () =>
            {
                AdvancedWeaponRealismSystem.Instance?.ResetDefaults();
                SquadTacticsExtSystem.Instance?.SetFormation(SquadFormationKind.Wedge);
            }, 11);
            Place((RectTransform)resetAllBtn.transform, new Vector2(0f, 1f), new Vector2(400f, y), new Vector2(192f, 32f));
            y -= 38f;

            // Air Support (Mi-24P CAS + Igla-S MANPADS)
            Button heliAllyBtn = TacticalTheme.CreateButton(content, "Ми-24П Союз [Alt+H]", TacticalButtonStyle.Secondary, () =>
            {
                AirSupportSystem.Instance?.SpawnGunship(0); SetWindows(false, false);
            }, 11, bold: true, customTextColor: TacticalTheme.AccentPositive);
            Place((RectTransform)heliAllyBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(191f, 32f));

            Button heliEnemyBtn = TacticalTheme.CreateButton(content, "Ми-24П Враг (ПВО)", TacticalButtonStyle.Danger, () =>
            {
                AirSupportSystem.Instance?.SpawnGunship(1); SetWindows(false, false);
            }, 11, bold: true);
            Place((RectTransform)heliEnemyBtn.transform, new Vector2(0f, 1f), new Vector2(204f, y), new Vector2(191f, 32f));

            Button iglaBtn = TacticalTheme.CreateButton(content, "ПЗРК Игла-С [Alt+J]", TacticalButtonStyle.Secondary, () =>
            {
                AirSupportSystem.Instance?.ToggleManpads(); SetWindows(false, false);
            }, 11, bold: true, customTextColor: TacticalTheme.AccentBrass);
            Place((RectTransform)iglaBtn.transform, new Vector2(0f, 1f), new Vector2(400f, y), new Vector2(192f, 32f));
            y -= 38f;

            Button fpvBtn = TacticalTheme.CreateButton(content, "FPV-Дрон Камикадзе [Alt+K]", TacticalButtonStyle.Secondary, () =>
            {
                FpvDroneSystem.Instance?.ToggleLaunchOrAbortFpv(); SetWindows(false, false);
            }, 12, bold: true, customTextColor: TacticalTheme.AccentSteel);
            Place((RectTransform)fpvBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(288f, 32f));

            Button fireBtn = TacticalTheme.CreateButton(content, "Зажигательная / Термит [Alt+I]", TacticalButtonStyle.Secondary, () =>
            {
                FireSpreadSystem.Instance?.ThrowIncendiaryAhead(); SetWindows(false, false);
            }, 12, bold: true, customTextColor: TacticalTheme.AccentOrange);
            Place((RectTransform)fireBtn.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(290f, 32f));
            y -= 38f;

            Button atgmBtn = TacticalTheme.CreateButton(content, "ПТРК Корнет-М / Javelin [Alt+L]", TacticalButtonStyle.Secondary, () =>
            {
                AtgmSystem.Instance?.ToggleAtgm(); SetWindows(false, false);
            }, 12, bold: true);
            Place((RectTransform)atgmBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(358f, 32f));

            Button atgmRefillBtn = TacticalTheme.CreateButton(content, "Пополнить ПТРК (3)", TacticalButtonStyle.Ghost, () =>
            {
                AtgmSystem.Instance?.RestockMissiles();
            }, 11);
            Place((RectTransform)atgmRefillBtn.transform, new Vector2(0f, 1f), new Vector2(372f, y), new Vector2(220f, 32f));
            y -= 38f;

            Button minimapBtn = TacticalTheme.CreateButton(content, "Планшет ATAK / Радар [F6]", TacticalButtonStyle.Secondary, () =>
            {
                TacticalMinimapSystem.Instance?.CycleMinimapMode(); SetWindows(false, false);
            }, 12);
            Place((RectTransform)minimapBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(288f, 32f));

            Button airdropBtn = TacticalTheme.CreateButton(content, "Сброс снабжения [Alt+Z]", TacticalButtonStyle.Secondary, () =>
            {
                AirdropSupplySystem.Instance?.CallSupplyAirdropAhead(); SetWindows(false, false);
            }, 12);
            Place((RectTransform)airdropBtn.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(290f, 32f));
            y -= 38f;

            Button pingBtn = TacticalTheme.CreateButton(content, "3D-метка отряда [F5 / СКМ]", TacticalButtonStyle.Secondary, () =>
            {
                TacticalPingSystem.Instance?.PlacePingAtAim(); SetWindows(false, false);
            }, 12);
            Place((RectTransform)pingBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(288f, 32f));

            Button nvgBtn = TacticalTheme.CreateButton(content, "Шлемный ПНВ Gen-3 [F4]", TacticalButtonStyle.Secondary, () =>
            {
                NightVisionSystem.Instance?.CycleNvgMode(); SetWindows(false, false);
            }, 12, customTextColor: TacticalTheme.AccentPositive);
            Place((RectTransform)nvgBtn.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(290f, 32f));
            y -= 38f;

            Button uglBtn = TacticalTheme.CreateButton(content, "Подствольник ГП-25 [Alt+C]", TacticalButtonStyle.Secondary, () =>
            {
                UnderbarrelLauncherSystem.Instance?.ToggleUglMode(); SetWindows(false, false);
            }, 12);
            Place((RectTransform)uglBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(288f, 32f));

            Button shieldBtn = TacticalTheme.CreateButton(content, "Штурмовой щит Вант-ВМ [F3]", TacticalButtonStyle.Secondary, () =>
            {
                BallisticShieldSystem.Instance?.ToggleShield(); SetWindows(false, false);
            }, 12);
            Place((RectTransform)shieldBtn.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(290f, 32f));
            y -= 42f;

            // Quick test spawners right in front of player
            y = AddSection(content, y, "БЫСТРЫЙ СПАВН БОЙЦОВ И КУКОЛ ПЕРЕД ПРИЦЕЛОМ");
            Button dummyUnarmedBtn = TacticalTheme.CreateButton(content, "КУКЛА-МИШЕНЬ (без оружия, 4м)", TacticalButtonStyle.Secondary, () =>
            {
                PlayerSandboxController.SpawnTestDummyInFront(armored: false);
            }, 12, bold: true);
            Place((RectTransform)dummyUnarmedBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(288f, 34f));

            Button dummyArmoredBtn = TacticalTheme.CreateButton(content, "БРОНИРОВАННАЯ КУКЛА (5м)", TacticalButtonStyle.Secondary, () =>
            {
                PlayerSandboxController.SpawnTestDummyInFront(armored: true);
            }, 12, bold: true, customTextColor: TacticalTheme.AccentBrass);
            Place((RectTransform)dummyArmoredBtn.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(290f, 34f));
            y -= 40f;

            (string lbl, int mode, TacticalButtonStyle st, Color? txtCol)[] spawns =
            {
                ("Заспавнить СОЮЗНИКА (6м)", 0, TacticalButtonStyle.Secondary, TacticalTheme.AccentPositive),
                ("Заспавнить ВРАГА (6м)", 1, TacticalButtonStyle.Danger, null),
                ("Заспавнить ПЛЕННОГО (4м, приказы Y)", 2, TacticalButtonStyle.Secondary, TacticalTheme.AccentBrass),
                ("Враг-СВИДЕТЕЛЬ КАЗНИ (НИКОГДА не сдастся)", 3, TacticalButtonStyle.Secondary, TacticalTheme.AccentOrange),
                ("Враг-ОБМАНЩИК (Ложная сдача — прячет пистолет)", 4, TacticalButtonStyle.Secondary, TacticalTheme.AccentSteel)
            };
            for (int i = 0; i < spawns.Length; i++)
            {
                int m = spawns[i].mode;
                Button sb = TacticalTheme.CreateButton(content, spawns[i].lbl, spawns[i].st, () =>
                {
                    PlayerSandboxController.SpawnTestSoldierInFront(m);
                }, 13, customTextColor: spawns[i].txtCol);
                Place((RectTransform)sb.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(584f, 34f));
                y -= 39f;
            }

            y -= 6f;
            y = AddSection(content, y, "ГРАЖДАНСКИЕ (МОДЕЛЬКИ, ХАРАКТЕРЫ, ЭВАКУАЦИЯ)");
            (string lbl, int kind)[] civBtns =
            {
                ("Мужчина", 0),
                ("Женщина", 1),
                ("Ребёнок", 2),
                ("Старик", 3)
            };
            for (int i = 0; i < civBtns.Length; i++)
            {
                int k = civBtns[i].kind;
                Button cb = TacticalTheme.CreateButton(content, civBtns[i].lbl, TacticalButtonStyle.Secondary, () =>
                {
                    PlayerSandboxController.SpawnCivilianInFront(k);
                }, 12);
                Place((RectTransform)cb.transform, new Vector2(0f, 1f), new Vector2(8f + i * 147f, y), new Vector2(141f, 34f));
            }
            y -= 40f;

            Button famBtn = TacticalTheme.CreateButton(content, "Заспавнить СЕМЬЮ ГРАЖДАНСКИХ (Мужчина + Женщина + Ребёнок + Старик)", TacticalButtonStyle.Secondary, () =>
            {
                PlayerSandboxController.SpawnCivilianInFront(4);
            }, 12, bold: true, customTextColor: TacticalTheme.AccentPositive);
            Place((RectTransform)famBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(584f, 36f));
            y -= 44f;

            y -= 6f;
            y = AddSection(content, y, "10 ТАКТИЧЕСКИХ МИССИЙ И 6 ОПТИМИЗИРОВАННЫХ КАРТ");
            Button misBtn = TacticalTheme.CreateButton(content, $"Открыть миссии с целями ({MissionCatalog.All.Length})", TacticalButtonStyle.PrimaryOrange, () =>
            {
                menuTab = 2;
                SetWindows(true, false);
            }, 13, bold: true);
            Place((RectTransform)misBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(584f, 40f));
            y -= 46f;

            (PendingArenaKind kind, string lbl)[] quickArenas =
            {
                (PendingArenaKind.Labyrinth, "Лабиринт"),
                (PendingArenaKind.AssaultHouse, "Штурмовой дом (2 эт.)"),
                (PendingArenaKind.HighwayCheckpoint, "Блокпост на шоссе"),
                (PendingArenaKind.UrbanCrossroads, "Городской перекрёсток"),
                (PendingArenaKind.WarehouseDepot, "Склад / Промзона"),
                (PendingArenaKind.TrenchRedoubt, "Окопный редут"),
                (PendingArenaKind.CqbRoom, "Комната CQB (дом)")
            };
            for (int i = 0; i < quickArenas.Length; i++)
            {
                PendingArenaKind ak = quickArenas[i].kind;
                int col = i % 2;
                int row = i / 2;
                Button ab = TacticalTheme.CreateButton(content, quickArenas[i].lbl, TacticalButtonStyle.Secondary, () =>
                {
                    SetWindows(false, false);
                    MissionDirector.StopActiveMission();
                    TestRoomBuilder.LaunchArena(ak, suppressDefaultSquads: false);
                }, 12, bold: true);
                Place((RectTransform)ab.transform, new Vector2(0f, 1f), new Vector2(8f + col * 294f, y - row * 40f), new Vector2(288f, 34f));
            }
            y -= ((quickArenas.Length + 1) / 2) * 40f + 10f;

            return y;
        }

        private static string FormatDeltaRich(string label, string curText, StatDeltaResult delta)
        {
            if (string.IsNullOrEmpty(delta.Text))
                return $"{label}: <color=#E4E9EE>{curText}</color>";
            string hex = delta.Sentiment > 0 ? "#46B87A" : "#E86320";
            return $"{label}: <color=#E4E9EE>{curText}</color> <color={hex}>({delta.Text})</color>";
        }

        private void BuildStickyModsHeader(Transform panelParent, CarriedRifle rifle)
        {
            WeaponDef orig = WeaponModSystem.Instance.GetOriginalDef(rifle);
            WeaponDef cur = rifle.Def;
            WeaponAttachmentConfig cfg = WeaponModSystem.Instance.GetConfig(rifle);
            int installed = ArsenalUiModel.CountInstalledMods(
                cfg.Optic, cfg.Muzzle, cfg.Barrel, cfg.Stock, cfg.Handguard, cfg.Grip,
                cfg.Laser, cfg.Flashlight, cfg.MagAmmo, cfg.Accessory);

            Image hdr = TacticalTheme.CreatePanel(panelParent, "StickyModsHeader", TacticalTheme.BgCard, TacticalTheme.BorderHairline, raycast: true);
            Place(hdr.rectTransform, new Vector2(0f, 1f), new Vector2(TacticalTheme.NavWidth + 20f, -84f), new Vector2(612f, 152f));

            // Row 1: Weapon Name + Caliber + [3D Оружейная] + [Сток (N)]
            Text titleTxt = TacticalTheme.CreateText(hdr.transform, $"{orig.Name}   ·   {orig.Caliber}", 15, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
            Place(titleTxt.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -8f), new Vector2(336f, 28f));

            Button open3dBtn = TacticalTheme.CreateButton(hdr.transform, "3D ОРУЖЕЙНАЯ", TacticalButtonStyle.PrimaryOrange, () =>
            {
                SetWindows(false, false);
                OperatorLoadoutUI.Open(2);
            }, 11, bold: true);
            Place((RectTransform)open3dBtn.transform, new Vector2(1f, 1f), new Vector2(-118f, -7f), new Vector2(138f, 30f));

            Button resetTopBtn = TacticalTheme.CreateButton(hdr.transform,
                installed > 0 ? $"Сток ({installed})" : "Сток",
                installed > 0 ? TacticalButtonStyle.Danger : TacticalButtonStyle.Ghost, () =>
            {
                WeaponModSystem.Instance.ApplyAttachments(rifle, new WeaponAttachmentConfig { WeaponId = orig.Id }, savePreset: true);
                RebuildWorkbench();
            }, 11, bold: installed > 0);
            Place((RectTransform)resetTopBtn.transform, new Vector2(1f, 1f), new Vector2(-10f, -7f), new Vector2(102f, 30f));

            // Row 2: Color-coded live stat delta strip
            StatDeltaResult dRec = ArsenalUiModel.FormatStatDelta(cur.Recoil, orig.Recoil, lowerIsBetter: true, asPercent: true);
            StatDeltaResult dDisp = ArsenalUiModel.FormatStatDelta(cur.Dispersion, orig.Dispersion, lowerIsBetter: true, asPercent: true);
            StatDeltaResult dMag = ArsenalUiModel.FormatStatDelta(cur.Magazine, orig.Magazine, lowerIsBetter: false, asPercent: false);
            StatDeltaResult dLoud = ArsenalUiModel.FormatStatDelta(cur.Loudness, orig.Loudness, lowerIsBetter: true, asPercent: true);

            string statsLine = string.Join("   |   ", new[]
            {
                FormatDeltaRich("Отдача", $"{cur.Recoil:0.00}", dRec),
                FormatDeltaRich("Кучность", $"{cur.Dispersion:0.0} MOA", dDisp),
                FormatDeltaRich("Маг.", $"{cur.Magazine}", dMag),
                FormatDeltaRich("Шум", $"{Mathf.RoundToInt(cur.Loudness * 100f)}%", dLoud)
            });
            Text statsTxt = TacticalTheme.CreateText(hdr.transform, statsLine, 11, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, false);
            statsTxt.supportRichText = true;
            Place(statsTxt.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -43f), new Vector2(588f, 22f));

            Image sep = TacticalTheme.CreateHairline(hdr.transform, "StickyHdrSep", TacticalTheme.BorderHairline);
            Place(sep.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -69f), new Vector2(588f, 1f));

            // Rows 3-4: 2 rows x 5 compact category filter pills with active-mod dot badge
            ArsenalModCategory[] cats =
            {
                ArsenalModCategory.All, ArsenalModCategory.Optic, ArsenalModCategory.Muzzle, ArsenalModCategory.Barrel, ArsenalModCategory.Stock,
                ArsenalModCategory.Handguard, ArsenalModCategory.Grip, ArsenalModCategory.Tactical, ArsenalModCategory.MagAmmo, ArsenalModCategory.Accessory
            };
            string[] catNames =
            {
                "Все", "Прицел", "Дуло", "Ствол", "Приклад",
                "Цевьё", "Рукоятка", "ЛЦУ/Фон.", "Маг.", "Доп."
            };

            bool isPistol = orig.Pistol;
            bool hasAccSlot = AttachmentCatalog.IsAccessoryCompatible(orig, AccessoryType.Rangefinder);
            if (isPistol && (activeModCategory == ArsenalModCategory.Stock || activeModCategory == ArsenalModCategory.Handguard || activeModCategory == ArsenalModCategory.Grip))
            {
                activeModCategory = ArsenalModCategory.All;
            }
            if (!hasAccSlot && activeModCategory == ArsenalModCategory.Accessory)
            {
                activeModCategory = ArsenalModCategory.All;
            }

            for (int i = 0; i < cats.Length; i++)
            {
                ArsenalModCategory c = cats[i];
                bool disabled = (isPistol && (c == ArsenalModCategory.Stock || c == ArsenalModCategory.Handguard || c == ArsenalModCategory.Grip))
                    || (c == ArsenalModCategory.Accessory && !hasAccSlot);
                bool sel = activeModCategory == c;
                bool modded = c != ArsenalModCategory.All && ArsenalUiModel.IsCategoryModded(
                    c, cfg.Optic, cfg.Muzzle, cfg.Barrel, cfg.Stock, cfg.Handguard, cfg.Grip,
                    cfg.Laser, cfg.Flashlight, cfg.MagAmmo, cfg.Accessory);
                string lbl = modded ? $"● {catNames[i]}" : catNames[i];
                TacticalButtonStyle st = sel ? TacticalButtonStyle.Selected : (disabled ? TacticalButtonStyle.Ghost : TacticalButtonStyle.Secondary);
                Color? dotCol = !sel && modded ? TacticalTheme.AccentPositive : (disabled ? TacticalTheme.TextMuted : (Color?)null);
                Button cb = TacticalTheme.CreateButton(hdr.transform, lbl, st, () =>
                {
                    if (disabled) return;
                    activeModCategory = c;
                    RebuildWorkbench();
                }, 11, bold: sel || modded, customTextColor: dotCol);
                if (disabled) cb.interactable = false;
                int row = i / 5;
                int col = i % 5;
                Place((RectTransform)cb.transform, new Vector2(0f, 1f), new Vector2(12f + col * 118f, -77f - row * 34f), new Vector2(113f, 29f));
            }
        }

        private float BuildWeaponModsTab(RectTransform content, float y, bool hasStickyModHeader)
        {
            if (!hasStickyModHeader)
            {
                // Direct 1-click launch into full-screen 3D Tarkov/ABI Gunsmith!
                Button open3dBtn = TacticalTheme.CreateButton(content, "ОТКРЫТЬ 3D ОРУЖЕЙНУЮ (GUNSMITH — 3D ПРЕВЬЮ И ХАРАКТЕРИСТИКИ)", TacticalButtonStyle.PrimaryOrange, () =>
                {
                    SetWindows(false, false);
                    OperatorLoadoutUI.Open(2);
                }, 13, bold: true);
                Place((RectTransform)open3dBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(584f, 40f));
                y -= 50f;
            }

            CarriedRifle rifle = GetPlayerRifle();
            if (rifle == null || rifle.Launcher || WeaponModSystem.Instance == null)
            {
                Text warn = TacticalTheme.CreateText(content, "Возьмите в руки стрелковое оружие на вкладке «Оружие и Гранаты», чтобы быстро менять модули прямо в бою, или откройте полную 3D Оружейную выше.", 13, TacticalTheme.TextSecondary, TextAnchor.UpperLeft, false, wrap: true);
                Place(warn.rectTransform, new Vector2(0f, 1f), new Vector2(12f, y - 6f), new Vector2(572f, 64f));
                return y - 82f;
            }

            WeaponDef orig = WeaponModSystem.Instance.GetOriginalDef(rifle);
            WeaponAttachmentConfig cfg = WeaponModSystem.Instance.GetConfig(rifle);

            void ApplyCfg(WeaponAttachmentConfig next)
            {
                WeaponModSystem.Instance.ApplyAttachments(rifle, next, savePreset: true);
                RebuildWorkbench();
            }

            bool ShowCat(ArsenalModCategory cat) => activeModCategory == ArsenalModCategory.All || activeModCategory == cat;

            // 1. OPTICS (compatibility-filtered)
            if (ShowCat(ArsenalModCategory.Optic))
            {
                string curOptName = AttachmentCatalog.GetOptic(cfg.OpticEnum).NameRu;
                y = AddSection(content, y, $"ПРИЦЕЛ / ОПТИКА · {curOptName}");
                int optCol = 0;
                for (int i = 0; i < AttachmentCatalog.Optics.Length; i++)
                {
                    int idx = i;
                    OpticSpec spec = AttachmentCatalog.Optics[idx];
                    if (!AttachmentCatalog.IsOpticCompatible(orig, spec.Type)) continue;
                    bool sel = cfg.Optic == idx;
                    Color? specialCol = !sel && spec.IsThermal ? TacticalTheme.AccentBrass : (!sel && spec.IsNvg ? TacticalTheme.AccentPositive : (Color?)null);
                    Button b = TacticalTheme.CreateButton(content, spec.NameRu, sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                    {
                        var c = cfg.Clone();
                        c.Optic = idx;
                        ApplyCfg(c);
                    }, 12, bold: sel, align: TextAnchor.MiddleLeft, customTextColor: specialCol);
                    Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f + optCol * 294f, y), new Vector2(288f, 34f));
                    optCol++;
                    if (optCol >= 2) { optCol = 0; y -= 39f; }
                }
                if (optCol != 0) y -= 39f;

                if (AttachmentCatalog.GetOptic(cfg.OpticEnum).IsThermal)
                {
                    y = AddSection(content, y, $"ПАЛИТРА ТЕПЛОВИЗОРА (КЛАВИША {ModConfig.ThermalModeKey.Value})");
                    string[] pals = { "Белый горячий", "Чёрный горячий", "Янтарный (Iron)" };
                    for (int i = 0; i < 3; i++)
                    {
                        int idx = i;
                        bool sel = cfg.ThermalPalette == i;
                        Button b = TacticalTheme.CreateButton(content, pals[i], sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                        {
                            var c = cfg.Clone();
                            c.ThermalPalette = idx;
                            ApplyCfg(c);
                        }, 12, bold: sel);
                        Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f + i * 196f, y), new Vector2(190f, 32f));
                    }
                    y -= 39f;
                }
            }

            // 2. MUZZLE (compatibility-filtered)
            if (ShowCat(ArsenalModCategory.Muzzle))
            {
                string curMuz = cfg.Muzzle >= 0 && cfg.Muzzle < AttachmentCatalog.MuzzleNamesRu.Length ? AttachmentCatalog.MuzzleNamesRu[cfg.Muzzle] : "";
                y = AddSection(content, y, $"ДУЛЬНОЕ УСТРОЙСТВО · {curMuz}");
                int muzCol = 0;
                for (int i = 0; i < AttachmentCatalog.MuzzleNamesRu.Length; i++)
                {
                    int idx = i;
                    if (!AttachmentCatalog.IsMuzzleCompatible(orig, (MuzzleType)idx)) continue;
                    bool sel = cfg.Muzzle == idx;
                    Button b = TacticalTheme.CreateButton(content, AttachmentCatalog.MuzzleNamesRu[idx], sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                    {
                        var c = cfg.Clone();
                        c.Muzzle = idx;
                        ApplyCfg(c);
                    }, 12, bold: sel, align: TextAnchor.MiddleLeft);
                    Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f + muzCol * 294f, y), new Vector2(288f, 32f));
                    muzCol++;
                    if (muzCol >= 2) { muzCol = 0; y -= 37f; }
                }
                if (muzCol != 0) y -= 37f;
            }

            // 3. BARREL (compatibility-filtered)
            if (ShowCat(ArsenalModCategory.Barrel))
            {
                string curBar = cfg.Barrel >= 0 && cfg.Barrel < AttachmentCatalog.BarrelNamesRu.Length ? AttachmentCatalog.BarrelNamesRu[cfg.Barrel] : "";
                y = AddSection(content, y, $"СТВОЛ · {curBar}");
                int barCol = 0;
                for (int i = 0; i < AttachmentCatalog.BarrelNamesRu.Length; i++)
                {
                    int idx = i;
                    if (!AttachmentCatalog.IsBarrelCompatible(orig, (BarrelType)idx)) continue;
                    bool sel = cfg.Barrel == idx;
                    Button b = TacticalTheme.CreateButton(content, AttachmentCatalog.BarrelNamesRu[idx], sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                    {
                        var c = cfg.Clone();
                        c.Barrel = idx;
                        ApplyCfg(c);
                    }, 12, bold: sel, align: TextAnchor.MiddleLeft);
                    Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f + barCol * 294f, y), new Vector2(288f, 32f));
                    barCol++;
                    if (barCol >= 2) { barCol = 0; y -= 37f; }
                }
                if (barCol != 0) y -= 37f;
            }

            // 4-6. STOCK, HANDGUARD, GRIP (rifles/non-pistols)
            if (!orig.Pistol)
            {
                if (ShowCat(ArsenalModCategory.Stock))
                {
                    string curStk = cfg.Stock >= 0 && cfg.Stock < AttachmentCatalog.StockNamesRu.Length ? AttachmentCatalog.StockNamesRu[cfg.Stock] : "";
                    y = AddSection(content, y, $"ПРИКЛАД · {curStk}");
                    for (int i = 0; i < AttachmentCatalog.StockNamesRu.Length; i += 2)
                    {
                        for (int k = 0; k < 2 && i + k < AttachmentCatalog.StockNamesRu.Length; k++)
                        {
                            int idx = i + k;
                            bool sel = cfg.Stock == idx;
                            Button b = TacticalTheme.CreateButton(content, AttachmentCatalog.StockNamesRu[idx], sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                            {
                                var c = cfg.Clone();
                                c.Stock = idx;
                                ApplyCfg(c);
                            }, 12, bold: sel, align: TextAnchor.MiddleLeft);
                            Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f + k * 294f, y), new Vector2(288f, 32f));
                        }
                        y -= 37f;
                    }
                }

                if (ShowCat(ArsenalModCategory.Handguard))
                {
                    string curHg = cfg.Handguard >= 0 && cfg.Handguard < AttachmentCatalog.HandguardNamesRu.Length ? AttachmentCatalog.HandguardNamesRu[cfg.Handguard] : "";
                    y = AddSection(content, y, $"ЦЕВЬЁ И НАПРАВЛЯЮЩИЕ · {curHg}");
                    for (int i = 0; i < AttachmentCatalog.HandguardNamesRu.Length; i += 2)
                    {
                        for (int k = 0; k < 2 && i + k < AttachmentCatalog.HandguardNamesRu.Length; k++)
                        {
                            int idx = i + k;
                            bool sel = cfg.Handguard == idx;
                            Button b = TacticalTheme.CreateButton(content, AttachmentCatalog.HandguardNamesRu[idx], sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                            {
                                var c = cfg.Clone();
                                c.Handguard = idx;
                                ApplyCfg(c);
                            }, 12, bold: sel, align: TextAnchor.MiddleLeft);
                            Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f + k * 294f, y), new Vector2(288f, 32f));
                        }
                        y -= 37f;
                    }
                }

                if (ShowCat(ArsenalModCategory.Grip))
                {
                    string curGr = cfg.Grip >= 0 && cfg.Grip < AttachmentCatalog.GripNamesRu.Length ? AttachmentCatalog.GripNamesRu[cfg.Grip] : "";
                    y = AddSection(content, y, $"РУКОЯТКА / СОШКИ · {curGr}");
                    for (int i = 0; i < AttachmentCatalog.GripNamesRu.Length; i += 2)
                    {
                        for (int k = 0; k < 2 && i + k < AttachmentCatalog.GripNamesRu.Length; k++)
                        {
                            int idx = i + k;
                            bool sel = cfg.Grip == idx;
                            Button b = TacticalTheme.CreateButton(content, AttachmentCatalog.GripNamesRu[idx], sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                            {
                                var c = cfg.Clone();
                                c.Grip = idx;
                                ApplyCfg(c);
                            }, 12, bold: sel, align: TextAnchor.MiddleLeft);
                            Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f + k * 294f, y), new Vector2(288f, 32f));
                        }
                        y -= 37f;
                    }
                }
            }

            // 7-8. LASER & FLASHLIGHT
            if (ShowCat(ArsenalModCategory.Tactical))
            {
                string curLas = cfg.Laser >= 0 && cfg.Laser < AttachmentCatalog.LaserNamesRu.Length ? AttachmentCatalog.LaserNamesRu[cfg.Laser] : "";
                y = AddSection(content, y, $"ЛЦУ ({ModConfig.LaserKey.Value}) · {curLas}");
                for (int i = 0; i < AttachmentCatalog.LaserNamesRu.Length; i += 2)
                {
                    for (int k = 0; k < 2 && i + k < AttachmentCatalog.LaserNamesRu.Length; k++)
                    {
                        int idx = i + k;
                        bool sel = cfg.Laser == idx;
                        Button b = TacticalTheme.CreateButton(content, AttachmentCatalog.LaserNamesRu[idx], sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                        {
                            var c = cfg.Clone();
                            c.Laser = idx;
                            if (idx != 0) c.LaserOn = true;
                            ApplyCfg(c);
                        }, 12, bold: sel, align: TextAnchor.MiddleLeft);
                        Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f + k * 294f, y), new Vector2(288f, 32f));
                    }
                    y -= 37f;
                }
                if (cfg.Laser != 0)
                {
                    y = AddSwitchRow(content, y, "Лазер сейчас включён (ЛЦУ)", cfg.LaserOn, b =>
                    {
                        var c = cfg.Clone(); c.LaserOn = b; ApplyCfg(c);
                    }, 584f);
                }

                string curFl = cfg.Flashlight >= 0 && cfg.Flashlight < AttachmentCatalog.FlashlightNamesRu.Length ? AttachmentCatalog.FlashlightNamesRu[cfg.Flashlight] : "";
                y = AddSection(content, y, $"ТАКТИЧЕСКИЙ ФОНАРИК ({ModConfig.FlashlightKey.Value}) · {curFl}");
                for (int i = 0; i < AttachmentCatalog.FlashlightNamesRu.Length; i++)
                {
                    int idx = i;
                    bool sel = cfg.Flashlight == i;
                    Button b = TacticalTheme.CreateButton(content, AttachmentCatalog.FlashlightNamesRu[i], sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                    {
                        var c = cfg.Clone();
                        c.Flashlight = idx;
                        if (idx != 0) c.FlashlightOn = true;
                        ApplyCfg(c);
                    }, 12, bold: sel);
                    Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f + (i % 3) * 196f, y - (i / 3) * 37f), new Vector2(190f, 32f));
                }
                y -= 2f + 37f * ((AttachmentCatalog.FlashlightNamesRu.Length + 2) / 3);
                if (cfg.Flashlight != 0)
                {
                    y = AddSwitchRow(content, y, "Фонарик сейчас включён", cfg.FlashlightOn, b =>
                    {
                        var c = cfg.Clone(); c.FlashlightOn = b; ApplyCfg(c);
                    }, 584f);
                }
            }

            // 9. MAG & AMMO
            if (ShowCat(ArsenalModCategory.MagAmmo))
            {
                string curMag = cfg.MagAmmo >= 0 && cfg.MagAmmo < AttachmentCatalog.MagAmmoNamesRu.Length ? AttachmentCatalog.MagAmmoNamesRu[cfg.MagAmmo] : "";
                y = AddSection(content, y, $"МАГАЗИН И БОЕПРИПАСЫ · {curMag}");
                for (int i = 0; i < AttachmentCatalog.MagAmmoNamesRu.Length; i += 2)
                {
                    for (int k = 0; k < 2 && i + k < AttachmentCatalog.MagAmmoNamesRu.Length; k++)
                    {
                        int idx = i + k;
                        bool sel = cfg.MagAmmo == idx;
                        Button b = TacticalTheme.CreateButton(content, AttachmentCatalog.MagAmmoNamesRu[idx], sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                        {
                            var c = cfg.Clone();
                            c.MagAmmo = idx;
                            ApplyCfg(c);
                        }, 12, bold: sel, align: TextAnchor.MiddleLeft);
                        Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f + k * 294f, y), new Vector2(288f, 32f));
                    }
                    y -= 37f;
                }
            }

            // 10. ACCESSORY
            if (ShowCat(ArsenalModCategory.Accessory) && AttachmentCatalog.IsAccessoryCompatible(orig, AccessoryType.Rangefinder))
            {
                string curAcc = cfg.Accessory >= 0 && cfg.Accessory < AttachmentCatalog.AccessoryNamesRu.Length ? AttachmentCatalog.AccessoryNamesRu[cfg.Accessory] : "";
                y = AddSection(content, y, $"АКСЕССУАР · {curAcc}");
                for (int i = 0; i < AttachmentCatalog.AccessoryNamesRu.Length; i++)
                {
                    int idx = i;
                    bool sel = cfg.Accessory == idx;
                    Button b = TacticalTheme.CreateButton(content, AttachmentCatalog.AccessoryNamesRu[idx], sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                    {
                        var c = cfg.Clone();
                        c.Accessory = idx;
                        ApplyCfg(c);
                    }, 12, bold: sel, align: TextAnchor.MiddleLeft);
                    Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f + (i % 2) * 294f, y), new Vector2(288f, 32f));
                    if (i % 2 == 1) y -= 37f;
                }
                if (AttachmentCatalog.AccessoryNamesRu.Length % 2 == 1) y -= 37f;
            }

            if (activeModCategory == ArsenalModCategory.All)
            {
                y -= 8f;
                Button resetBtn = TacticalTheme.CreateButton(content, "Сбросить обвесы оружия в сток", TacticalButtonStyle.Danger, () =>
                {
                    ApplyCfg(new WeaponAttachmentConfig { WeaponId = orig.Id });
                }, 13, bold: true);
                Place((RectTransform)resetBtn.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(288f, 36f));
                y -= 44f;
            }

            return y;
        }

        // =========================================================================
        //  TACTICAL THEME ROW HELPERS
        // =========================================================================
        private static RectTransform CreateScrollArea(Transform parent, Vector2 pos, Vector2 size)
        {
            return TacticalTheme.CreateScrollView(
                parent,
                "ScrollFrame",
                new Vector2(0f, 1f),
                pos,
                size,
                TacticalTheme.BgPanelOpaque);
        }

        private static float AddSection(RectTransform parent, float y, string title)
        {
            return TacticalTheme.CreateSectionHeader(parent, y - 4f, 692f, title, 8f);
        }

        private static float AddSliderRow(RectTransform parent, float y, string label, float min, float max, float val, Func<float, string> fmt, Action<float> setter, float rowW = 700f)
        {
            Image row = TacticalTheme.CreatePanel(parent, "Row_" + label, TacticalTheme.BgCard, TacticalTheme.BorderHairline, raycast: false);
            Place(row.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(rowW, 42f));
            Place(TacticalTheme.CreateText(row.transform, label, 13, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft).rectTransform, new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(316f, 26f));
            Text vt = TacticalTheme.CreateText(row.transform, fmt(val), 13, TacticalTheme.AccentOrange, TextAnchor.MiddleRight, true);
            Place(vt.rectTransform, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(115f, 24f));
            Slider s = UIKit.MakeSlider(row.transform, min, max, val, f =>
            {
                setter(f);
                vt.text = fmt(f);
            }, TacticalTheme.AccentOrange);
            Place((RectTransform)s.transform, new Vector2(1f, 0.5f), new Vector2(-134f, 0f), new Vector2(210f, 24f));
            return y - 46f;
        }

        private static float AddSwitchRow(RectTransform parent, float y, string label, bool val, Action<bool> setter, float rowW = 700f)
        {
            Image row = TacticalTheme.CreatePanel(parent, "Row_" + label, TacticalTheme.BgCard, TacticalTheme.BorderHairline, raycast: false);
            Place(row.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(rowW, 40f));
            Place(TacticalTheme.CreateText(row.transform, label, 13, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft).rectTransform, new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(rowW - 88f, 26f));
            var sw = UIKit.MakeSwitch(row.transform, val, setter, TacticalTheme.AccentPositive);
            Place((RectTransform)sw.transform, new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(54f, 24f));
            return y - 44f;
        }

        private static float AddSelectRow(RectTransform parent, float y, string label, string[] opts, int idx, Action<int> setter, float rowW = 700f)
        {
            Image row = TacticalTheme.CreatePanel(parent, "Row_" + label, TacticalTheme.BgCard, TacticalTheme.BorderHairline, raycast: false);
            Place(row.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(rowW, 42f));
            Place(TacticalTheme.CreateText(row.transform, label, 13, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft).rectTransform, new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(360f, 26f));
            var sel = UIKit.MakeSelector(row.transform, opts, Mathf.Clamp(idx, 0, opts.Length - 1), setter);
            Place((RectTransform)sel.transform.parent, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(280f, 30f));
            return y - 46f;
        }

        private static void Place(RectTransform r, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            r.anchorMin = anchor;
            r.anchorMax = anchor;
            r.pivot = anchor;
            r.anchoredPosition = pos;
            r.sizeDelta = size;
        }
    }
}
