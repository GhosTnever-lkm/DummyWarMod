using System;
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
    public sealed class ModUI : MonoBehaviour
    {
        public static ModUI Instance { get; private set; }
        public static bool IsAnyWindowOpen => Instance != null && (Instance.showMenu || Instance.showWorkbench || Instance.IsMissionResultVisible);
        public static int LastEscConsumedFrame { get; private set; } = -1;
        public static void ConsumeEscapeThisFrame() { LastEscConsumedFrame = Time.frameCount; }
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
        private int menuTab;      // 0 = Optimization, 1 = Combat/TestLab, 2 = Missions (10), 3 = Autopilot, 4 = Keys
        private int arsenalTab;   // 0 = Weapons/Grenades, 1 = Attachments/Mods, 2 = Player/Cheats/Spawn
        private int vehicleSpawnMode; // 0 = Free (Player), 1 = Alpha AI, 2 = Bravo AI

        private bool cursorOverridden;
        private float nextHudRefresh;
        private CarriedRifle lastWorkbenchRifle;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            BuildBaseCanvas();
        }

        private void OnDestroy()
        {
            RestoreCursor();
            if (canvas != null) Destroy(canvas.gameObject);
            if (Instance == this) Instance = null;
        }

        private void BuildBaseCanvas()
        {
            canvas = UIKit.Canvas(transform, "DummyWarMod_OverlayCanvas", 95);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            root = (RectTransform)canvas.transform;

            // 1. Live FPS / Resolution HUD (Top-Right, cleanly below the vanilla Pause/Editor bar — fixed crisp font, NO BestFit shrinking!)
            Image hudBox = UIKit.Box(root, "PerfHud", new Color(0.03f, 0.04f, 0.055f, 0.84f));
            hudBox.raycastTarget = false;
            Place(hudBox.rectTransform, new Vector2(1f, 1f), new Vector2(-14f, -74f), new Vector2(680f, 32f));
            perfHudText = UIKit.Label(hudBox.transform, "FPS: -- | 3D: --  UI: --", 15, UIKit.Good, TextAnchor.MiddleRight, true);
            perfHudText.raycastTarget = false;
            perfHudText.resizeTextForBestFit = false;
            perfHudText.horizontalOverflow = HorizontalWrapMode.Overflow;
            Place(perfHudText.rectTransform, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(656f, 28f));
            perfHudObj = hudBox.gameObject;

            // 1b. Dedicated AI_TEST_LAB status pill (only visible while test runs, never crowds PerfHud!)
            Image labBox = UIKit.Box(root, "TestLabHud", new Color(0.04f, 0.07f, 0.12f, 0.86f));
            labBox.raycastTarget = false;
            Place(labBox.rectTransform, new Vector2(1f, 1f), new Vector2(-14f, -110f), new Vector2(560f, 28f));
            labHudText = UIKit.Label(labBox.transform, "", 14, UIKit.Accent, TextAnchor.MiddleRight, true);
            labHudText.raycastTarget = false;
            labHudText.resizeTextForBestFit = false;
            Place(labHudText.rectTransform, new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(540f, 24f));
            labHudObj = labBox.gameObject;
            labHudObj.SetActive(false);

            // 1c. Compact Clinical Physiology HUD pill (visible when player is injured or X-Ray mode is active)
            Image physBox = UIKit.Box(root, "PhysHud", new Color(0.08f, 0.03f, 0.04f, 0.88f));
            physBox.raycastTarget = false;
            Place(physBox.rectTransform, new Vector2(1f, 1f), new Vector2(-14f, -110f), new Vector2(680f, 28f));
            physHudText = UIKit.Label(physBox.transform, "", 14, UIKit.Text, TextAnchor.MiddleRight, true);
            physHudText.raycastTarget = false;
            physHudText.resizeTextForBestFit = false;
            physHudText.horizontalOverflow = HorizontalWrapMode.Overflow;
            Place(physHudText.rectTransform, new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(660f, 24f));
            physHudObj = physBox.gameObject;
            physHudObj.SetActive(false);

            // 2. Autopilot Tactical Status Banner (Top-Center)
            Image banBox = UIKit.Box(root, "BotBanner", new Color(0.04f, 0.15f, 0.09f, 0.90f));
            Place(banBox.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -50f), new Vector2(780f, 38f));
            botBannerText = UIKit.Label(banBox.transform, "АВТОПИЛОТ-БОТ АКТИВЕН (L — ВЫКЛ)", 16, UIKit.Good, TextAnchor.MiddleCenter, true);
            Place(botBannerText.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(760f, 34f));
            botBannerObj = banBox.gameObject;
            botBannerObj.SetActive(false);

            // 3. Interactive Prisoner Command HUD (Key Y -> 1..6 quick commands without pausing battle!)
            Image powBox = UIKit.Box(root, "PowCommandHud", new Color(0.05f, 0.06f, 0.08f, 0.90f));
            powBox.raycastTarget = false;
            Place(powBox.rectTransform, new Vector2(1f, 0.5f), new Vector2(-22f, -40f), new Vector2(360f, 246f));
            powHudTitle = UIKit.Label(powBox.transform, "ПЛЕННЫЙ — ПРИКАЗЫ [Y]", 16, UIKit.Accent, TextAnchor.MiddleLeft, true);
            powHudTitle.raycastTarget = false;
            Place(powHudTitle.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -12f), new Vector2(332f, 26f));
            powHudBody = UIKit.Label(powBox.transform, "", 14, UIKit.Text, TextAnchor.UpperLeft);
            powHudBody.raycastTarget = false;
            powHudBody.horizontalOverflow = HorizontalWrapMode.Wrap;
            Place(powHudBody.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -44f), new Vector2(332f, 194f));
            powHudObj = powBox.gameObject;
            powHudObj.SetActive(false);

            // 3b. Interactive Player Squad Tactical Command HUD (Key U -> 1..5, mutually exclusive with POW HUD)
            Image sqBox = UIKit.Box(root, "SquadCommandHud", new Color(0.04f, 0.07f, 0.09f, 0.90f));
            sqBox.raycastTarget = false;
            Place(sqBox.rectTransform, new Vector2(1f, 0.5f), new Vector2(-22f, -40f), new Vector2(360f, 224f));
            squadHudTitle = UIKit.Label(sqBox.transform, "ОТРЯД — ПРИКАЗЫ [U]", 16, UIKit.Good, TextAnchor.MiddleLeft, true);
            squadHudTitle.raycastTarget = false;
            Place(squadHudTitle.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -12f), new Vector2(332f, 26f));
            squadHudBody = UIKit.Label(sqBox.transform, "", 14, UIKit.Text, TextAnchor.UpperLeft);
            squadHudBody.raycastTarget = false;
            squadHudBody.horizontalOverflow = HorizontalWrapMode.Wrap;
            Place(squadHudBody.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -44f), new Vector2(332f, 172f));
            squadHudObj = sqBox.gameObject;
            squadHudObj.SetActive(false);

            // 4. Dropped Weapon Pickup Prompt (Bottom-Center)
            Image pickBox = UIKit.Box(root, "WeaponPickupHud", new Color(0.04f, 0.06f, 0.08f, 0.88f));
            pickBox.raycastTarget = false;
            Place(pickBox.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 112f), new Vector2(540f, 34f));
            pickupHudText = UIKit.Label(pickBox.transform, "", 15, UIKit.Accent, TextAnchor.MiddleCenter, true);
            pickupHudText.raycastTarget = false;
            Place(pickupHudText.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(520f, 30f));
            pickupHudObj = pickBox.gameObject;
            pickupHudObj.SetActive(false);

            // 5. Weapon-Mounted Gun Cam REC Badge (Top-Left)
            Image gcBox = UIKit.Box(root, "GunCamHud", new Color(0.14f, 0.03f, 0.03f, 0.82f));
            gcBox.raycastTarget = false;
            Place(gcBox.rectTransform, new Vector2(0f, 1f), new Vector2(16f, -74f), new Vector2(520f, 30f));
            gunCamHudText = UIKit.Label(gcBox.transform, "", 14, new Color(1f, 0.42f, 0.36f), TextAnchor.MiddleLeft, true);
            gunCamHudText.raycastTarget = false;
            Place(gunCamHudText.rectTransform, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(500f, 26f));
            gunCamHudObj = gcBox.gameObject;
            gunCamHudObj.SetActive(false);

            // 6. Tactical Mission Objective HUD (Top-Left, below GunCam bar)
            Image misBox = UIKit.Box(root, "MissionHud", new Color(0.04f, 0.06f, 0.09f, 0.86f));
            misBox.raycastTarget = false;
            Place(misBox.rectTransform, new Vector2(0f, 1f), new Vector2(16f, -110f), new Vector2(560f, 64f));
            missionHudTitle = UIKit.Label(misBox.transform, "", 15, UIKit.Accent, TextAnchor.MiddleLeft, true);
            missionHudTitle.raycastTarget = false;
            Place(missionHudTitle.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -6f), new Vector2(536f, 24f));
            missionHudBody = UIKit.Label(misBox.transform, "", 13, UIKit.Text, TextAnchor.UpperLeft);
            missionHudBody.raycastTarget = false;
            missionHudBody.horizontalOverflow = HorizontalWrapMode.Wrap;
            Place(missionHudBody.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -30f), new Vector2(536f, 30f));
            missionHudObj = misBox.gameObject;
            missionHudObj.SetActive(false);

            // 7. Fullscreen non-blocking Flashbang ("Zarya-2") white blind overlay (works even at pixelLightCount=0)
            flashOverlayImg = UIKit.Box(root, "FlashbangOverlay", new Color(1f, 0.99f, 0.95f, 0f));
            flashOverlayImg.raycastTarget = false;
            RectTransform frt = flashOverlayImg.rectTransform;
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.offsetMin = Vector2.zero;
            frt.offsetMax = Vector2.zero;
            flashOverlayImg.transform.SetAsFirstSibling();
            flashOverlayImg.gameObject.SetActive(false);

            UIKit.ApplyFont(root);
        }

        private void Update()
        {
            if (canvas == null) BuildBaseCanvas();

            if (flashOverlayImg != null)
            {
                float fa = FlashbangSystem.CurrentPlayerFlashAlpha;
                bool activeFlash = fa > 0.002f;
                if (flashOverlayImg.gameObject.activeSelf != activeFlash)
                    flashOverlayImg.gameObject.SetActive(activeFlash);
                if (activeFlash)
                    flashOverlayImg.color = new Color(1f, 0.99f, 0.95f, Mathf.Clamp01(fa));
            }

            if (SandboxEditor.Typing) return;

            if (Input.GetKeyDown(ModConfig.MenuKey.Value))
            {
                SetWindows(!showMenu, false);
            }

            if (Input.GetKeyDown(ModConfig.WorkbenchKey.Value))
            {
                if (!GameMenu.Blocking && !AutopilotManager.IsActive)
                {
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

            // Update HUDs cleanly (4x/sec for text to save zero GC!)
            if (Time.unscaledTime >= nextHudRefresh)
            {
                nextHudRefresh = Time.unscaledTime + 0.20f;
                RefreshHuds();
            }
        }

        private void RefreshHuds()
        {
            if (perfHudObj != null)
            {
                bool showPerf = ModConfig.ShowPerfHud.Value && !OperatorLoadoutUI.IsOpen;
                if (perfHudObj.activeSelf != showPerf) perfHudObj.SetActive(showPerf);
                if (showPerf && OptimizationManager.Instance != null)
                {
                    float fps = OptimizationManager.Instance.CurrentFps;
                    float ms = OptimizationManager.Instance.FrameMs;
                    int w3d = RenderScaleSystem.Instance != null ? RenderScaleSystem.Instance.Current3DWidth : Screen.width;
                    int h3d = RenderScaleSystem.Instance != null ? RenderScaleSystem.Instance.Current3DHeight : Screen.height;
                    float ramMb = OptimizationManager.Instance.CurrentRamMb;
                    string god = PlayerSandboxController.GodModeEnabled ? " | GOD" : "";
                    string inf = PlayerSandboxController.InfiniteAmmoEnabled ? " | ∞" : "";
                    string vehStr = "";
                    TacticalVehicleSystem vs = TacticalVehicleSystem.Instance;
                    if (vs != null && vs.IsPlayerInVehicle && vs.DrivenVehicle != null)
                    {
                        TacticalVehicle dv = vs.DrivenVehicle;
                        int hpPct = Mathf.Clamp(Mathf.RoundToInt((dv.CurrentHp / Mathf.Max(1f, dv.Spec.MaxHp)) * 100f), 0, 100);
                        int kmh = Mathf.RoundToInt(Mathf.Abs(dv.CurrentSpeedMps) * 3.6f);
                        string fireTag = dv.EngineOnFire ? " [ОГОНЬ!]" : "";
                        vehStr = $" | [{dv.Spec.DisplayNameRu}: {hpPct}% | {kmh} км/ч | {dv.Spec.CannonCaliberMm:0.#}мм | WASD+ЛКМ+ПКМ | F выход]{fireTag}";
                    }
                    perfHudText.text = $"FPS: {Mathf.RoundToInt(fps)} ({ms:0.0}ms) | RAM:{ramMb:0}MB | 3D:{w3d}×{h3d} UI:{Screen.width}×{Screen.height}{god}{inf}{vehStr} | {ModConfig.AutopilotKey.Value} {ModConfig.WorkbenchKey.Value} {ModConfig.MenuKey.Value} | H Осмотр | F Техника";
                }
            }

            if (labHudObj != null)
            {
                bool showLab = TestLabRunner.Instance != null && TestLabRunner.Instance.IsRunning && !string.IsNullOrEmpty(TestLabRunner.Instance.LiveStatusLine);
                if (labHudObj.activeSelf != showLab) labHudObj.SetActive(showLab);
                if (showLab) labHudText.text = TestLabRunner.Instance.LiveStatusLine;
            }

            if (physHudObj != null)
            {
                bool xrayOn = DeepAnatomyVisualSystem.Instance != null && DeepAnatomyVisualSystem.Instance.XRayEnabled;
                HemodynamicsState ps = HemodynamicsState.CreateHealthy();
                bool hasPhys = DeepPhysiologyRuntime.Instance != null
                    && DeepPhysiologyRuntime.Instance.TryGetPlayerState(out ps, out _);
                bool injured = hasPhys && (ps.BloodVolumeMl < 4950f || ps.Shock != ShockStage.None
                    || ps.PneumothoraxSeverity01 > 0.05f || ps.SpinalLevel != SpinalInjuryLevel.None
                    || ps.LimbBleedMlPerSec > 0.1f || ps.TorsoBleedMlPerSec > 0.1f);
                bool showPhys = (xrayOn || injured) && (labHudObj == null || !labHudObj.activeSelf);
                if (physHudObj.activeSelf != showPhys) physHudObj.SetActive(showPhys);
                if (showPhys)
                {
                    string shockLbl = ps.Shock == ShockStage.None ? "Норма"
                        : (ps.Shock == ShockStage.Stage1_Compensated ? "Шок I"
                        : (ps.Shock == ShockStage.Stage2_Decompensated ? "Шок II"
                        : (ps.Shock == ShockStage.Stage3_Critical ? "Шок III!" : "ТЕРМИН. IV!")));
                    string extra = ps.PneumothoraxSeverity01 > 0.05f && !ps.ChestSealApplied ? " | ПНЕВМОТОРАКС" : "";
                    if (xrayOn) extra += " | [X-RAY ON]";
                    physHudText.text = $"Кровь: {ps.BloodVolumeMl:0}мл | АД: {ps.SystolicBp:0}/{ps.DiastolicBp:0} | ЧСС: {ps.HeartRateBpm:0} | SpO2: {ps.SpO2Percent:0}% | {shockLbl}{extra}";
                    physHudText.color = ps.Shock >= ShockStage.Stage3_Critical ? UIKit.Bad : (ps.Shock >= ShockStage.Stage1_Compensated ? UIKit.Accent : UIKit.Good);
                }
            }

            if (powHudObj != null)
            {
                TacticalCombatManager tac = TacticalCombatManager.Instance;
                bool showPow = tac != null && tac.IsPowMenuOpen && !IsAnyWindowOpen;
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
                bool showSquad = tac != null && tac.IsSquadMenuOpen && !tac.IsPowMenuOpen && !IsAnyWindowOpen;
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
                bool showBot = AutopilotManager.IsActive && ModConfig.BotShowStatusHud.Value && AutopilotManager.Instance != null;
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
                bool showPick = !string.IsNullOrEmpty(prompt) && !IsAnyWindowOpen;
                if (pickupHudObj.activeSelf != showPick) pickupHudObj.SetActive(showPick);
                if (showPick) pickupHudText.text = prompt;
            }

            if (gunCamHudObj != null)
            {
                string gcLabel = WeaponCameraController.ActiveHudLabel();
                bool showGc = !string.IsNullOrEmpty(gcLabel) && !IsAnyWindowOpen;
                if (gunCamHudObj.activeSelf != showGc) gunCamHudObj.SetActive(showGc);
                if (showGc) gunCamHudText.text = gcLabel;
            }

            RefreshMissionHudAndResultCard();
        }

        private void RefreshMissionHudAndResultCard()
        {
            MissionDirector md = MissionDirector.Instance;
            bool active = md != null && md.IsMissionActive && md.ActiveDef != null;

            if (missionHudObj != null)
            {
                bool showHud = active && !md.IsAwaitingStart && !showMenu && !showWorkbench;
                if (missionHudObj.activeSelf != showHud) missionHudObj.SetActive(showHud);
                if (showHud)
                {
                    MissionDefinition def = md.ActiveDef;
                    MissionRuntimeState st = md.State;
                    int mins = Mathf.FloorToInt(st.ElapsedSec / 60f);
                    int secs = Mathf.FloorToInt(st.ElapsedSec % 60f);
                    string badge = st.Status == MissionStatus.Victory ? " [ПОБЕДА]"
                        : (st.Status == MissionStatus.Defeat ? " [ПОРАЖЕНИЕ]" : "");
                    missionHudTitle.color = st.Status == MissionStatus.Victory ? UIKit.Good
                        : (st.Status == MissionStatus.Defeat ? UIKit.Bad : UIKit.Accent);
                    string banner = string.IsNullOrEmpty(st.StatusBannerRu) ? $"{def.TitleRu}{badge}" : st.StatusBannerRu;
                    missionHudTitle.text = $"{banner}  •  {mins:00}:{secs:00}  (F2 — сброс)";
                    missionHudBody.text = string.IsNullOrEmpty(st.ProgressLineRu) ? def.ObjectiveShortRu : st.ProgressLineRu;
                }
            }

            bool wantStartBar = active && md.IsAwaitingStart && !showMenu && !showWorkbench && !GameMenu.Blocking;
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

            bool wantResult = md != null && md.IsResultCardVisible;
            if (wantResult)
            {
                string curId = md.ActiveDef.Id;
                MissionStatus curSt = md.State.Status;
                if (missionResultObj == null || lastResultMissionId != curId || lastResultStatus != curSt)
                {
                    RebuildMissionResultCard(md.ActiveDef, md.State);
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
            if (missionStartBarObj != null) Destroy(missionStartBarObj);

            Image bar = UIKit.Box(root, "MissionStartBar", new Color(0.04f, 0.06f, 0.085f, 0.94f));
            bar.raycastTarget = true;
            Place(bar.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -86f), new Vector2(780f, 108f));
            missionStartBarObj = bar.gameObject;

            Place(UIKit.Label(bar.transform, $"{def.TitleRu}   •   ПОДГОТОВКА (МОЖНО ДОБАВИТЬ БОЙЦОВ И НАЖАТЬ СТАРТ)", 15, UIKit.Accent, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(16f, -8f), new Vector2(748f, 22f));

            Text goal = UIKit.Label(bar.transform, $"Цель: {def.ObjectiveShortRu}   |   Карта: {def.MapNameRu}", 13, UIKit.Text, TextAnchor.MiddleLeft);
            Place(goal.rectTransform, new Vector2(0f, 1f), new Vector2(16f, -32f), new Vector2(748f, 20f));

            var startPlayBtn = UIKit.MakeButton(bar.transform, "СТАРТ БОЯ (За бойца) [F2]", "play", UIKit.Good, () =>
            {
                UISound.Click();
                MissionDirector.Instance?.BeginMissionCombat(possessLead: true);
            }, 15, true);
            Place((RectTransform)startPlayBtn.Button.transform, new Vector2(0f, 0f), new Vector2(16f, 12f), new Vector2(310f, 40f));

            var startSpecBtn = UIKit.MakeButton(bar.transform, "СТАРТ (Наблюдатель)", "play", UIKit.Accent, () =>
            {
                UISound.Click();
                MissionDirector.Instance?.BeginMissionCombat(possessLead: false);
            }, 14, true);
            Place((RectTransform)startSpecBtn.Button.transform, new Vector2(0f, 0f), new Vector2(336f, 12f), new Vector2(236f, 40f));

            var resetBtn = UIKit.MakeButton(bar.transform, "Сброс расстановки", "restart", UIKit.Muted, () =>
            {
                UISound.Click();
                MissionDirector.Instance?.ResetCurrentMissionToSetup();
            }, 13);
            Place((RectTransform)resetBtn.Button.transform, new Vector2(1f, 0f), new Vector2(-16f, 12f), new Vector2(182f, 40f));

            UIKit.ApplyFont(bar.transform);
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
            DestroyMissionResultCard();

            bool win = st.Status == MissionStatus.Victory;
            Color headerCol = win ? UIKit.Good : UIKit.Bad;
            Image card = UIKit.Box(root, "MissionResultCard", new Color(0.04f, 0.055f, 0.075f, 0.96f));
            card.raycastTarget = true;
            Place(card.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(540f, 250f));
            missionResultObj = card.gameObject;

            Place(UIKit.Label(card.transform, win ? "МИССИЯ ВЫПОЛНЕНА!" : "МИССИЯ ПРОВАЛЕНА", 26, headerCol, TextAnchor.MiddleCenter, true).rectTransform,
                new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(500f, 36f));

            Place(UIKit.Label(card.transform, def.TitleRu, 18, UIKit.Accent, TextAnchor.MiddleCenter, true).rectTransform,
                new Vector2(0.5f, 1f), new Vector2(0f, -60f), new Vector2(500f, 26f));

            int mins = Mathf.FloorToInt(st.ElapsedSec / 60f);
            int secs = Mathf.FloorToInt(st.ElapsedSec % 60f);
            string summary = $"{st.ResultReasonRu}\nВремя: {mins:00}:{secs:00}  •  Карта: {def.MapNameRu}";
            Text body = UIKit.Label(card.transform, summary, 14, UIKit.Text, TextAnchor.UpperCenter);
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            Place(body.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -94f), new Vector2(490f, 76f));

            var replayBtn = UIKit.MakeButton(card.transform, "Повторить", "", UIKit.Accent, () =>
            {
                UISound.Click();
                DestroyMissionResultCard();
                SyncCursor();
                MissionDirector.Instance?.ReplayCurrentMission();
            }, 15, true);
            Place((RectTransform)replayBtn.Button.transform, new Vector2(0f, 0f), new Vector2(22f, 22f), new Vector2(154f, 44f));

            var nextBtn = UIKit.MakeButton(card.transform, "Следующая →", "", UIKit.Good, () =>
            {
                UISound.Click();
                DestroyMissionResultCard();
                SyncCursor();
                MissionDirector.Instance?.LaunchNextMission();
            }, 15, true);
            Place((RectTransform)nextBtn.Button.transform, new Vector2(0.5f, 0f), new Vector2(0f, 22f), new Vector2(168f, 44f));

            var closeBtn = UIKit.MakeButton(card.transform, "Закрыть", "", UIKit.Muted, () =>
            {
                UISound.Click();
                MissionDirector.Instance?.DismissResultCard();
                DestroyMissionResultCard();
                SyncCursor();
            }, 15);
            Place((RectTransform)closeBtn.Button.transform, new Vector2(1f, 0f), new Vector2(-22f, 22f), new Vector2(142f, 44f));

            UIKit.ApplyFont(card.transform);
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
        //  F8 QUICK MOD & OPTIMIZATION MENU (Native UIKit!)
        // =========================================================================
        private void RebuildMenu()
        {
            if (menuPanelObj != null) Destroy(menuPanelObj);

            Image panel = UIKit.Box(root, "ModMenuPanel", new Color(0.05f, 0.058f, 0.07f, 0.96f));
            panel.raycastTarget = true;
            Place(panel.rectTransform, new Vector2(0f, 0.5f), new Vector2(36f, 0f), new Vector2(760f, 820f));
            menuPanelObj = panel.gameObject;

            Place(UIKit.Label(panel.transform, "DUMMYWAR ULTIMATE MOD", 26, UIKit.Accent, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(22f, -16f), new Vector2(520f, 34f));

            var closeBtn = UIKit.MakeButton(panel.transform, "Закрыть", "close", UIKit.Bad, () => SetWindows(false, false), 15);
            Place((RectTransform)closeBtn.Button.transform, new Vector2(1f, 1f), new Vector2(-16f, -14f), new Vector2(130f, 36f));

            // Tab buttons (5 tabs!)
            string[] tabNames = { "Оптимизация+LOD", "Бой / Test Lab", "Миссии (10)", $"Автопилот ({ModConfig.AutopilotKey.Value})", "Оружие / Клавиши" };
            for (int t = 0; t < 5; t++)
            {
                int idx = t;
                Color tabCol = menuTab == t ? UIKit.Good : (t == 2 ? UIKit.Accent : UIKit.Muted);
                var tb = UIKit.MakeButton(panel.transform, tabNames[t], "", tabCol, () =>
                {
                    menuTab = idx;
                    RebuildMenu();
                }, 13);
                Place((RectTransform)tb.Button.transform, new Vector2(0f, 1f), new Vector2(18f + t * 146f, -62f), new Vector2(140f, 40f));
            }

            // Scroll viewport
            RectTransform content = CreateScrollArea(panel.transform, new Vector2(18f, -114f), new Vector2(724f, 688f));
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
            else if (menuTab == 3)
            {
                y = BuildAutopilotMenuContent(content, y);
            }
            else
            {
                y = BuildKeysMenuContent(content, y);
            }

            content.sizeDelta = new Vector2(0f, Mathf.Abs(y) + 24f);
            UIKit.ApplyFont(panel.transform);
        }

        private float BuildOptimizationMenuContent(RectTransform content, float y)
        {
            y = AddSection(content, y, "БЫСТРЫЕ ПРЕСЕТЫ (1 КЛИК)");
            string[] pNames = { "Ваниль", "Баланс (Красиво+FPS)", "480p Чёткий UI", "Ультра FPS" };
            Color[] pCols = { UIKit.Muted, UIKit.Accent, UIKit.Good, new Color(0.35f, 0.85f, 1f) };
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                var pb = UIKit.MakeButton(content, pNames[i], "", pCols[i], () =>
                {
                    ModConfig.ApplyPreset(idx);
                    RebuildMenu();
                }, 14);
                Place((RectTransform)pb.Button.transform, new Vector2(0f, 1f), new Vector2(6f + i * 176f, y), new Vector2(170f, 38f));
            }
            y -= 48f;

            y = AddSection(content, y, "3D РАЗРЕШЕНИЕ — ТЕКСТ И ИНТЕРФЕЙС НЕ МУТНЕЮТ!");
            int curH = ModConfig.RenderTargetHeight.Value;
            int[] heights = { 360, 480, 540, 720, 900, 0 };
            string[] hLbls = { "360p", "480p", "540p", "720p", "900p", "По %" };
            for (int i = 0; i < heights.Length; i++)
            {
                int hv = heights[i];
                var hb = UIKit.MakeButton(content, hLbls[i], "", curH == hv ? UIKit.Good : UIKit.Muted, () =>
                {
                    ModConfig.RenderTargetHeight.Value = hv;
                    if (hv == 0) ModConfig.RenderScale.Value = 1.0f;
                    ModConfig.NotifyOptimizationChanged();
                    RebuildMenu();
                }, 15);
                Place((RectTransform)hb.Button.transform, new Vector2(0f, 1f), new Vector2(6f + i * 117f, y), new Vector2(111f, 36f));
            }
            y -= 46f;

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

            y = AddSelectRow(content, y, "UltraLook (Bloom/SSAO)", new[] { "Ваниль", "Быстро (Без Bloom/AO)", "Выкл" }, ModConfig.UltraLookMode.Value,
                i => { ModConfig.UltraLookMode.Value = i; ModConfig.NotifyOptimizationChanged(); });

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
                Text mapOptInfo = UIKit.Label(content,
                    $"Оптимизатор карты: убрано дальнего дыма: {mo.CulledSmokeCount} | дальн. декора: {mo.CulledSceneryCount} | мелочи: {mo.CulledClutterCount} | теней мелких объектов: {mo.StrippedShadowCount}",
                    12, UIKit.Good, TextAnchor.MiddleLeft);
                Place(mapOptInfo.rectTransform, new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(690f, 24f));
                y -= 28f;
            }

            y = AddSwitchRow(content, y, "Монитор FPS и 3D/UI разрешения в углу", ModConfig.ShowPerfHud.Value,
                b => ModConfig.ShowPerfHud.Value = b);

            return y;
        }

        private float BuildTacticsAndTestLabMenuContent(RectTransform content, float y)
        {
            y = AddSection(content, y, "РЕАЛИСТИЧНЫЕ БОЕВЫЕ СИСТЕМЫ И ИСПРАВЛЕНИЯ ИИ");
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
            y = AddSwitchRow(content, y, "Выбросить оружие (M) и подобрать ЛЮБОЕ оружие с земли (E)", ModConfig.EnableWeaponDropPickup.Value, b => ModConfig.EnableWeaponDropPickup.Value = b);
            y = AddSelectRow(content, y, "Перегрев ствола и задержки (R — расчистить клин)", new[] { "Выкл", "Редко (Реком.)", "Реализм" }, ModConfig.WeaponJamMode.Value,
                i => ModConfig.WeaponJamMode.Value = i);

            if (TacticalCombatManager.Instance != null)
            {
                var tm = TacticalCombatManager.Instance;
                Text liveStats = UIKit.Label(content,
                    $"Мораль Alpha: {tm.TeamAverageMorale[0]:0}% (Паника:{tm.TeamPanickedCount[0]}, Плен:{tm.TeamSurrenderedCount[0]})  |  " +
                    $"Bravo: {tm.TeamAverageMorale[1]:0}% (Паника:{tm.TeamPanickedCount[1]}, Плен:{tm.TeamSurrenderedCount[1]})\n" +
                    $"Органы:{TacticalTelemetry.OrganHitsRecorded} (Спина:{TacticalTelemetry.SpinalParalysisEvents}) | Деформ:{TacticalTelemetry.BodyDeformationsApplied} | Голоса:{TacticalTelemetry.VoiceLinesPlayed} (отсев:{TacticalTelemetry.VoiceLinesThrottled})\n" +
                    $"Гран.стоп:{TacticalTelemetry.EarlyGrenadesBlocked} | Расчл:{TacticalTelemetry.LimbsDismembered} | Освоб.плен:{TacticalTelemetry.PrisonersLiberated} | Дезерт:{TacticalTelemetry.FriendlyDesertersShot}",
                    13, UIKit.Accent, TextAnchor.UpperLeft);
                liveStats.horizontalOverflow = HorizontalWrapMode.Wrap;
                Place(liveStats.rectTransform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(690f, 62f));
                y -= 68f;
            }

            y = AddSection(content, y, "ОЧИСТКА ПОЛЯ БОЯ (1 КЛИК — БЕЗ ПЕРЕЗАГРУЗКИ КАРТЫ)");
            var clDebris = UIKit.MakeButton(content, "Убрать оружие, гранаты, гильзы, дым", "trash", UIKit.Accent, () =>
            {
                UISound.Click();
                BattlefieldCleanupSystem.CleanupBattlefield(includeDeadBodies: false, includeBlood: false, removeAllDrones: false, showNotice: true);
            }, 13, true);
            Place((RectTransform)clDebris.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(342f, 38f));

            var clFull = UIKit.MakeButton(content, "Полная очистка (+ трупы и кровь)", "trash", UIKit.Bad, () =>
            {
                UISound.Click();
                BattlefieldCleanupSystem.CleanupBattlefield(includeDeadBodies: true, includeBlood: true, removeAllDrones: false, showNotice: true);
            }, 13, true);
            Place((RectTransform)clFull.Button.transform, new Vector2(0f, 1f), new Vector2(358f, y), new Vector2(340f, 38f));
            y -= 48f;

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
                var sb = UIKit.MakeButton(content, scenarios[i].label, "", UIKit.Good, () =>
                {
                    SetWindows(false, false);
                    TestLabRunner.Instance?.LaunchInteractiveScenario(scId);
                }, 13);
                Place((RectTransform)sb.Button.transform, new Vector2(0f, 1f), new Vector2(8f + col * 234f, y - row * 44f), new Vector2(226f, 36f));
            }
            y -= 184f;

            var roomBtn = UIKit.MakeButton(content, "Открыть тестовую карту «Комната CQB (Тест)»", "", UIKit.Accent, () =>
            {
                SetWindows(false, false);
                TestRoomBuilder.LaunchTestRoom();
            }, 15, true);
            Place((RectTransform)roomBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(450f, 40f));

            var cqbTestBtn = UIKit.MakeButton(content, "Тест cqb_room", "", UIKit.Good, () =>
            {
                SetWindows(false, false);
                TestLabRunner.Instance?.LaunchInteractiveScenario("cqb_room");
            }, 14);
            Place((RectTransform)cqbTestBtn.Button.transform, new Vector2(0f, 1f), new Vector2(468f, y), new Vector2(230f, 40f));
            y -= 48f;

            var trenchBtn = UIKit.MakeButton(content, "Открыть карту «Окопный редут 56×36 м» (ультралёгкая)", "", UIKit.Accent, () =>
            {
                SetWindows(false, false);
                TestRoomBuilder.LaunchTrenchRedoubt();
            }, 15, true);
            Place((RectTransform)trenchBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(450f, 40f));

            var trenchTestBtn = UIKit.MakeButton(content, "Тест trench_lab", "", UIKit.Good, () =>
            {
                SetWindows(false, false);
                TestLabRunner.Instance?.LaunchInteractiveScenario("trench_lab");
            }, 14);
            Place((RectTransform)trenchTestBtn.Button.transform, new Vector2(0f, 1f), new Vector2(468f, y), new Vector2(230f, 40f));
            y -= 50f;

            Text cliInfo = UIKit.Label(content,
                "Headless CLI-тестирование из терминала: run_tests.ps1 (в корне игры) или DummyWar.exe -batchmode -nographics --test-lab --headless --scenario=all --seed=1337 --timescale=2.5",
                12, UIKit.Muted, TextAnchor.UpperLeft);
            cliInfo.horizontalOverflow = HorizontalWrapMode.Wrap;
            Place(cliInfo.rectTransform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(690f, 38f));
            y -= 44f;

            return y;
        }

        private float BuildMissionsMenuContent(RectTransform content, float y)
        {
            MissionDirector md = MissionDirector.Instance;
            if (md != null && md.IsMissionActive && md.ActiveDef != null)
            {
                y = AddSection(content, y, $"АКТИВНАЯ МИССИЯ: {md.ActiveDef.TitleRu}");
                Text activeLbl = UIKit.Label(content,
                    string.IsNullOrEmpty(md.State.ProgressLineRu) ? md.ActiveDef.ObjectiveShortRu : md.State.ProgressLineRu,
                    13, UIKit.Good, TextAnchor.UpperLeft);
                activeLbl.horizontalOverflow = HorizontalWrapMode.Wrap;
                Place(activeLbl.rectTransform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(420f, 38f));

                var repBtn = UIKit.MakeButton(content, "Повторить", "", UIKit.Accent, () =>
                {
                    SetWindows(false, false);
                    md.ReplayCurrentMission();
                }, 13, true);
                Place((RectTransform)repBtn.Button.transform, new Vector2(0f, 1f), new Vector2(442f, y), new Vector2(124f, 36f));

                var stopBtn = UIKit.MakeButton(content, "Завершить", "", UIKit.Bad, () =>
                {
                    MissionDirector.StopActiveMission();
                    DestroyMissionResultCard();
                    RebuildMenu();
                }, 13);
                Place((RectTransform)stopBtn.Button.transform, new Vector2(0f, 1f), new Vector2(574f, y), new Vector2(124f, 36f));
                y -= 48f;
            }

            y = AddSection(content, y, "ПУСТАЯ ПЕСОЧНИЦА (0 БОТОВ — ВЫБЕРИ КАРТУ И ТВОРИ НА [O])");
            Text sbIntro = UIKit.Label(content,
                "Запуск абсолютно пустой карты без ботов: только вы. Откройте [O], чтобы замораживать всех кроме себя, отключать ИИ ботов («куклы»), спавнить мишени, менять оружие и погоду.",
                12, UIKit.Muted, TextAnchor.UpperLeft);
            sbIntro.horizontalOverflow = HorizontalWrapMode.Wrap;
            Place(sbIntro.rectTransform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(688f, 34f));
            y -= 40f;

            (MissionMapKind mk, string lbl)[] emptyMaps =
            {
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
                var eb = UIKit.MakeButton(content, emptyMaps[i].lbl, "", UIKit.Good, () =>
                {
                    SetWindows(false, false);
                    MissionDirector.LaunchEmptySandbox(mk);
                }, 13, true);
                Place((RectTransform)eb.Button.transform, new Vector2(0f, 1f), new Vector2(8f + col * 350f, y - row * 42f), new Vector2(340f, 36f));
            }
            y -= 136f;

            y = AddSection(content, y, "10 ТАКТИЧЕСКИХ МИССИЙ С ЦЕЛЯМИ (1 КЛИК — БОЙ)");
            Text intro = UIKit.Label(content,
                "Каждая миссия запускается на оптимизированной карте с живой целью, маяками, авто-выдачей бойца и учётом победы/поражения. Нажми [U] для команд отряду, [E] для закладки C4.",
                12, UIKit.Muted, TextAnchor.UpperLeft);
            intro.horizontalOverflow = HorizontalWrapMode.Wrap;
            Place(intro.rectTransform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(688f, 34f));
            y -= 40f;

            for (int i = 0; i < MissionCatalog.All.Length; i++)
            {
                MissionDefinition m = MissionCatalog.All[i];
                string mId = m.Id;
                bool isCur = md != null && md.IsMissionActive && md.ActiveDef != null && md.ActiveDef.Id == m.Id;

                Image card = UIKit.Box(content, "MissionRow_" + i,
                    isCur ? new Color(0.08f, 0.14f, 0.10f, 0.90f) : new Color(0.08f, 0.095f, 0.12f, 0.84f));
                card.raycastTarget = false;
                Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(692f, 76f));

                string mapRu = m.MapNameRu;
                string lightRu = MissionCatalog.LightingLabelRu(m.RecommendedLighting);
                string forceStr = m.TotalWaves > 1
                    ? $"{m.AllyCount} союзн. vs {m.EnemyCount} ({m.TotalWaves} волны)"
                    : $"{m.AllyCount} союзн. vs {m.EnemyCount} врагов";

                Text title = UIKit.Label(card.transform, m.TitleRu, 15, isCur ? UIKit.Good : UIKit.Accent, TextAnchor.MiddleLeft, true);
                title.raycastTarget = false;
                Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -6f), new Vector2(540f, 22f));

                Text meta = UIKit.Label(card.transform, $"Карта: {mapRu}  •  {lightRu}  •  {forceStr}", 12, UIKit.Muted, TextAnchor.MiddleLeft);
                meta.raycastTarget = false;
                Place(meta.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -29f), new Vector2(540f, 18f));

                Text obj = UIKit.Label(card.transform, m.ObjectiveShortRu, 12, UIKit.Text, TextAnchor.UpperLeft);
                obj.raycastTarget = false;
                obj.horizontalOverflow = HorizontalWrapMode.Wrap;
                Place(obj.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -49f), new Vector2(540f, 22f));

                var playBtn = UIKit.MakeButton(card.transform, isCur ? "ПОВТОРИТЬ" : "ИГРАТЬ", "", isCur ? UIKit.Accent : UIKit.Good, () =>
                {
                    SetWindows(false, false);
                    MissionDirector.LaunchMission(mId);
                }, 14, true);
                Place((RectTransform)playBtn.Button.transform, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(118f, 44f));

                y -= 84f;
            }

            y -= 6f;
            y = AddSection(content, y, "ВСЕ 6 ОПТИМИЗИРОВАННЫХ КАРТ (СВОБОДНАЯ СХВАТКА)");
            (PendingArenaKind kind, string label)[] arenas =
            {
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
                var ab = UIKit.MakeButton(content, arenas[i].label, "", UIKit.Accent, () =>
                {
                    SetWindows(false, false);
                    MissionDirector.StopActiveMission();
                    TestRoomBuilder.LaunchArena(ak, suppressDefaultSquads: false);
                }, 13, true);
                Place((RectTransform)ab.Button.transform, new Vector2(0f, 1f), new Vector2(8f + col * 350f, y - row * 44f), new Vector2(340f, 38f));
            }
            y -= 142f;

            return y;
        }

        private float BuildAutopilotMenuContent(RectTransform content, float y)
        {
            string botKey = ModConfig.AutopilotKey.Value.ToString();
            y = AddSection(content, y, $"УМНЫЙ АВТОПИЛОТ-БОТ (КЛАВИША {botKey})");
            Text info = UIKit.Label(content,
                $"Нажмите {botKey} во время игры за солдата: умный бот полностью заберёт управление (ваша мышь и клавиатура блокируются до повторного нажатия {botKey}) и будет сам двигаться по укрытиям, фланговать, сбивать дроны, лечиться, кидать гранаты и вести точный огонь с упреждением.",
                14, UIKit.Muted, TextAnchor.UpperLeft);
            info.horizontalOverflow = HorizontalWrapMode.Wrap;
            Place(info.rectTransform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(690f, 64f));
            y -= 72f;

            bool on = AutopilotManager.IsActive;
            var toggleBtn = UIKit.MakeButton(content, on ? $"● АВТОПИЛОТ АКТИВЕН — ВЫКЛЮЧИТЬ ({botKey})" : $"○ ВКЛЮЧИТЬ АВТОПИЛОТ-БОТА ({botKey})", "", on ? UIKit.Bad : UIKit.Good, () =>
            {
                AutopilotManager.Instance?.Toggle();
                RebuildMenu();
            }, 17, true);
            Place((RectTransform)toggleBtn.Button.transform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(690f, 48f));
            y -= 62f;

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
            string kPow = ModConfig.PrisonerCommandKey.Value.ToString();
            string kSq = ModConfig.SquadCommandKey.Value.ToString();
            string kLight = ModConfig.FlashlightKey.Value.ToString();
            string kLaser = ModConfig.LaserKey.Value.ToString();
            string kTherm = ModConfig.ThermalModeKey.Value.ToString();

            y = AddSection(content, y, "ГОРЯЧИЕ КЛАВИШИ МОДА (ENGLISH / БЕЗ КОНФЛИКТОВ)");
            string[] lines =
            {
                $"{kMenu,-6} —  Меню мода: оптимизация, физика, ИИ, арены и настройки (+ «Оптимизация+» в Настройках)",
                $"{kWb,-6} —  Арсенал, выбор любого оружия, обвесы/тепловизор, лечение, гранаты, God Mode и спавн",
                $"{kBot,-6} —  Включить / Выключить Умного Автопилот-Бота (блокировка ввода до повторного нажатия)",
                $"V      —  Переключить вид камеры: 3-е лицо → 1-е лицо → Шлем → КАМЕРА ОТ АВТОМАТА (Alt+V — крепление)",
                $"{kDrop} / E  —  Выбросить текущее оружие ({kDrop}) / Подобрать с земли (E) / Alt+E — забрать патроны совместимого калибра",
                $"Alt+G  —  Бросить светошумовую гранату «Заря-2» (нелетальна, стена защищает, ослепляет ИИ)",
                $"R      —  Перезарядка оружия / Устранить механический клин (при перегреве и заклинивании)",
                $"{kPow,-6} —  Сдаться врагу (<24м) / Меню приказов пленному ([1-6], [4] обыск от ложной сдачи)",
                $"{kSq,-6} —  Тактические команды отряду игрока (<24м): [1] За мной [2] Держать [3] Подавить [4] Фланг [5] Вольно",
                $"{kLight,-6} —  Включить / Выключить тактический фонарик на оружии",
                $"{kLaser,-6} —  Включить / Выключить лазерный целеуказатель (ЛЦУ / ИК-ЛЦУ с ПНВ)",
                $"{kTherm,-6} —  Переключить палитру тепловизора (Белый горячий / Чёрный горячий / Янтарный)"
            };
            foreach (string l in lines)
            {
                Text t = UIKit.Label(content, "•  " + l, 15, UIKit.Text, TextAnchor.MiddleLeft);
                t.horizontalOverflow = HorizontalWrapMode.Wrap;
                Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(685f, 38f));
                y -= 42f;
            }

            y -= 10f;
            var wbBtn = UIKit.MakeButton(content, $"Открыть Меню Арсенала, Оружия и Читов прямо сейчас ({kWb})", "", UIKit.Accent, () =>
            {
                SetWindows(false, true);
            }, 16, true);
            Place((RectTransform)wbBtn.Button.transform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(690f, 48f));
            y -= 66f;

            y = AddSection(content, y, "ПОДДЕРЖКА СВОИХ 3D-МОДЕЛЕЙ (.OBJ)");
            Text objInfo = UIKit.Label(content,
                $"Можно добавлять любые .obj 3D-модели прицелов/глушителей в папку:\n{ObjMeshLoader.ModelsDir}\nСмотрите список имён в файле README.txt внутри этой папки.",
                14, UIKit.Muted, TextAnchor.UpperLeft);
            objInfo.horizontalOverflow = HorizontalWrapMode.Wrap;
            Place(objInfo.rectTransform, new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(685f, 80f));
            y -= 86f;

            return y;
        }

        // =========================================================================
        //  F7 ARSENAL, WEAPON CUSTOMIZATION & PLAYER SANDBOX MENU (Native UIKit!)
        // =========================================================================
        private void RebuildWorkbench()
        {
            if (workbenchPanelObj != null) Destroy(workbenchPanelObj);
            string kWb = ModConfig.WorkbenchKey.Value.ToString();

            Image panel = UIKit.Box(root, "ModWorkbenchPanel", new Color(0.05f, 0.058f, 0.07f, 0.95f));
            panel.raycastTarget = true;
            Place(panel.rectTransform, new Vector2(1f, 0.5f), new Vector2(-24f, 0f), new Vector2(640f, 900f));
            workbenchPanelObj = panel.gameObject;

            Place(UIKit.Label(panel.transform, $"АРСЕНАЛ / МОДЕРНИЗАЦИЯ / ИГРОК ({kWb})", 22, UIKit.Accent, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(20f, -14f), new Vector2(460f, 32f));

            var closeBtn = UIKit.MakeButton(panel.transform, $"Закрыть ({kWb})", "close", UIKit.Good, () => SetWindows(false, false), 14);
            Place((RectTransform)closeBtn.Button.transform, new Vector2(1f, 1f), new Vector2(-14f, -12f), new Vector2(142f, 34f));

            // 3 top tabs!
            string[] tabLabels = { "Оружие и Гранаты", "Модернизация", "Игрок и Тесты" };
            for (int t = 0; t < 3; t++)
            {
                int idx = t;
                var tb = UIKit.MakeButton(panel.transform, tabLabels[t], "", arsenalTab == t ? UIKit.Good : UIKit.Muted, () =>
                {
                    arsenalTab = idx;
                    RebuildWorkbench();
                }, 14, true);
                Place((RectTransform)tb.Button.transform, new Vector2(0f, 1f), new Vector2(16f + t * 204f, -56f), new Vector2(198f, 38f));
            }

            RectTransform content = CreateScrollArea(panel.transform, new Vector2(14f, -104f), new Vector2(612f, 720f));
            float y = -6f;

            if (arsenalTab == 0)
            {
                y = BuildArsenalWeaponsTab(content, y);
            }
            else if (arsenalTab == 1)
            {
                y = BuildWeaponModsTab(content, y);
            }
            else
            {
                y = BuildPlayerSandboxTab(content, y);
            }

            content.sizeDelta = new Vector2(0f, Mathf.Abs(y) + 24f);

            // Quick bottom bar (always available on all 3 tabs!)
            var healBtn = UIKit.MakeButton(panel.transform, "Вылечить 100%", "plus", UIKit.Good, () =>
            {
                UISound.Click();
                if (!PlayerSandboxController.FullHealPlayer())
                    BattleDirector.Instance?.Notice?.Invoke("Сначала вселитесь в солдата (F)!");
                RebuildWorkbench();
            }, 14, true);
            Place((RectTransform)healBtn.Button.transform, new Vector2(0f, 0f), new Vector2(16f, 16f), new Vector2(180f, 42f));

            var godBtn = UIKit.MakeButton(panel.transform, PlayerSandboxController.GodModeEnabled ? "● НЕУБИВАЕМЫЙ: ВКЛ" : "○ Неубиваемый: ВЫКЛ", "",
                PlayerSandboxController.GodModeEnabled ? UIKit.Accent : UIKit.Muted, () =>
            {
                UISound.Click();
                PlayerSandboxController.GodModeEnabled = !PlayerSandboxController.GodModeEnabled;
                if (PlayerSandboxController.GodModeEnabled) PlayerSandboxController.FullHealPlayer();
                RebuildWorkbench();
            }, 14, true);
            Place((RectTransform)godBtn.Button.transform, new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(226f, 42f));

            var doneBtn = UIKit.MakeButton(panel.transform, $"Готово ({kWb})", "check", UIKit.Good, () => SetWindows(false, false), 14, true);
            Place((RectTransform)doneBtn.Button.transform, new Vector2(1f, 0f), new Vector2(-16f, 16f), new Vector2(170f, 42f));

            UIKit.ApplyFont(panel.transform);
        }

        private float BuildArsenalWeaponsTab(RectTransform content, float y)
        {
            CombatBrain player = PlayerSandboxController.GetPlayer();
            if (player == null)
            {
                var posBtn = UIKit.MakeButton(content, "Вы в режиме Наблюдателя — ВСЕЛИТЬСЯ В СОЛДАТА прямо сейчас", "", UIKit.Accent, () =>
                {
                    PlayerSandboxController.PossessNearestAlly();
                    RebuildWorkbench();
                }, 14, true);
                Place((RectTransform)posBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(582f, 42f));
                y -= 52f;
            }

            // Quick supply actions
            y = AddSection(content, y, "БЫСТРОЕ СНАБЖЕНИЕ И БОЕПРИПАСЫ");
            var ammoBtn = UIKit.MakeButton(content, "Полные патроны + Гранаты + Аптечка", "", UIKit.Good, () =>
            {
                UISound.Click();
                PlayerSandboxController.RefillAmmoAndMeds();
                RebuildWorkbench();
            }, 14, true);
            Place((RectTransform)ammoBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(340f, 38f));

            var infBtn = UIKit.MakeButton(content, PlayerSandboxController.InfiniteAmmoEnabled ? "∞ Патроны: ВКЛ" : "∞ Патроны: ВЫКЛ", "",
                PlayerSandboxController.InfiniteAmmoEnabled ? UIKit.Accent : UIKit.Muted, () =>
            {
                UISound.Click();
                PlayerSandboxController.InfiniteAmmoEnabled = !PlayerSandboxController.InfiniteAmmoEnabled;
                RebuildWorkbench();
            }, 14, true);
            Place((RectTransform)infBtn.Button.transform, new Vector2(0f, 1f), new Vector2(356f, y), new Vector2(232f, 38f));
            y -= 48f;

            // Loadout Presets + 1-click Squad Arming (IDEA-013)
            y = AddSection(content, y, "КОМПЛЕКТЫ СНАРЯЖЕНИЯ (1 КЛИК СЕБЕ ИЛИ ОТРЯДУ <20 М)");
            string[] pIds = { "cqb", "night", "sniper", "custom" };
            string[] pLabels = { "Штурм CQB", "Ночной ПНВ/ИК", "Снайпер", WeaponLoadoutStore.HasSavedCustomPreset ? "Свой ★" : "Свой" };
            for (int i = 0; i < pIds.Length; i++)
            {
                string pid = pIds[i];
                bool sel = string.Equals(PlayerSandboxController.SelectedPresetId, pid, StringComparison.OrdinalIgnoreCase);
                var pb = UIKit.MakeButton(content, pLabels[i], "", sel ? UIKit.Good : UIKit.Muted, () =>
                {
                    UISound.Click();
                    PlayerSandboxController.SelectedPresetId = pid;
                    SquadLoadoutPreset preset = WeaponLoadoutStore.GetPresetById(pid);
                    if (!PlayerSandboxController.ApplyPresetToPlayer(preset))
                        BattleDirector.Instance?.Notice?.Invoke("Сначала вселитесь в солдата (F)!");
                    RebuildWorkbench();
                }, 13, sel);
                Place((RectTransform)pb.Button.transform, new Vector2(0f, 1f), new Vector2(8f + i * 146f, y), new Vector2(140f, 36f));
            }
            y -= 42f;

            SquadLoadoutPreset activePreset = WeaponLoadoutStore.GetPresetById(PlayerSandboxController.SelectedPresetId);
            var sqBtn = UIKit.MakeButton(content, $"Вооружить отряд (<20 м, макс. 6): «{activePreset.NameRu}»", "", UIKit.Accent, () =>
            {
                UISound.Click();
                SquadLoadoutPreset p = WeaponLoadoutStore.GetPresetById(PlayerSandboxController.SelectedPresetId);
                PlayerSandboxController.ApplyPresetToNearbySquad(p, 20f);
                RebuildWorkbench();
            }, 13, true);
            Place((RectTransform)sqBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(364f, 36f));

            var saveCustomBtn = UIKit.MakeButton(content, "Сохранить мой как «Свой»", "", UIKit.Muted, () =>
            {
                UISound.Click();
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
            }, 13);
            Place((RectTransform)saveCustomBtn.Button.transform, new Vector2(0f, 1f), new Vector2(378f, y), new Vector2(210f, 36f));
            y -= 46f;

            // Grenades selector
            y = AddSection(content, y, "ГРАНАТЫ (ВЫДАТЬ ×5 ОСКОЛ. ИЛИ СВЕТОШУМОВУЮ «ЗАРЯ-2»)");
            string[] gIds = { "f1", "rgd5", "rgo", "mk2" };
            string[] gNames = { "Ф-1 (оскол.)", "РГД-5 (наступ.)", "РГО (ударная)", "MK2 (США)" };
            for (int i = 0; i < gIds.Length; i++)
            {
                string gid = gIds[i];
                bool sel = PlayerSandboxController.SelectedGrenadeId == gid;
                var gb = UIKit.MakeButton(content, gNames[i], "", sel ? UIKit.Good : UIKit.Muted, () =>
                {
                    UISound.Click();
                    PlayerSandboxController.GiveGrenadesToPlayer(gid, 5);
                    RebuildWorkbench();
                }, 13);
                Place((RectTransform)gb.Button.transform, new Vector2(0f, 1f), new Vector2(8f + i * 146f, y), new Vector2(140f, 36f));
            }
            y -= 42f;

            string fbCnt = PlayerSandboxController.InfiniteAmmoEnabled ? "∞" : FlashbangSystem.PlayerFlashbangs.ToString();
            var fbBtn = UIKit.MakeButton(content, $"+3 Светошумовые «Заря-2» (сейчас ×{fbCnt})  —  бросок на [Alt+G]", "", UIKit.Accent, () =>
            {
                UISound.Click();
                FlashbangSystem.SetPlayerFlashbangs(Mathf.Min(6, FlashbangSystem.PlayerFlashbangs + 3));
                BattleDirector.Instance?.Notice?.Invoke($"Выданы светошумовые «Заря-2»: ×{FlashbangSystem.PlayerFlashbangs} (бросок: Alt+G)");
                RebuildWorkbench();
            }, 13, true);
            Place((RectTransform)fbBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(580f, 36f));
            y -= 46f;

            // All 31 weapons from WeaponCatalog.All (16 vanilla + 15 modded)!
            WeaponDef[] all = WeaponCatalog.All;
            y = AddSection(content, y, $"ВЫБОР ЛЮБОГО ИЗ {all.Length} ОРУЖИЙ (1 КЛИК — СРАЗУ В РУКИ)");
            string currentId = (player != null && player.Body != null && player.Body.Rifle != null && player.Body.Rifle.Def != null)
                ? player.Body.Rifle.Def.Id : "";

            for (int i = 0; i < all.Length; i += 2)
            {
                for (int k = 0; k < 2 && i + k < all.Length; k++)
                {
                    WeaponDef w = all[i + k];
                    string wid = w.Id;
                    bool equipped = currentId == wid;
                    bool isSmg = wid == "mp5sd" || wid == "vityaz" || wid == "vector";
                    string tag = w.Class == WeaponClass.Launcher ? " [РПГ]"
                        : (w.Class == WeaponClass.MachineGun ? " [ПУЛ]"
                        : (w.Class == WeaponClass.Marksman ? " [СНАЙП]"
                        : (w.Class == WeaponClass.Shotgun ? " [ДРОБ]"
                        : (w.Pistol ? " [ПИСТ]"
                        : (isSmg ? " [ПП]" : "")))));
                    var wb = UIKit.MakeButton(content, $"{w.Name}{tag}", "", equipped ? UIKit.Good : UIKit.Muted, () =>
                    {
                        UISound.Click();
                        PlayerSandboxController.GiveWeaponToPlayer(wid);
                        RebuildWorkbench();
                    }, 13);
                    Place((RectTransform)wb.Button.transform, new Vector2(0f, 1f), new Vector2(8f + k * 294f, y), new Vector2(286f, 36f));
                }
                y -= 42f;
            }

            return y;
        }

        private float BuildPlayerSandboxTab(RectTransform content, float y)
        {
            CombatBrain player = PlayerSandboxController.GetPlayer();

            y = AddSection(content, y, "СОСТОЯНИЕ ИГРОКА И РЕЖИМ БОГА");
            if (player == null)
            {
                var posBtn = UIKit.MakeButton(content, "Вселиться в ближайшего союзника (или заспавнить себя)", "", UIKit.Accent, () =>
                {
                    PlayerSandboxController.PossessNearestAlly();
                    RebuildWorkbench();
                }, 15, true);
                Place((RectTransform)posBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(582f, 42f));
                y -= 50f;
            }
            else if (player.Body != null && player.Body.Vitals != null)
            {
                float hp = player.Body.Health;
                float blood = Mathf.Max(0f, 5000f - player.Body.Vitals.BloodLost);
                Text stText = UIKit.Label(content,
                    $"Боец: {player.name}  |  Здоровье: {hp:0}%  |  Кровь: {blood:0} мл  |  Гранаты: {player.Grenades}  |  Бинты: {player.Bandages}",
                    14, UIKit.Text, TextAnchor.MiddleLeft);
                Place(stText.rectTransform, new Vector2(0f, 1f), new Vector2(10f, y), new Vector2(580f, 26f));
                y -= 32f;
            }

            y = AddSwitchRow(content, y, "НЕУБИВАЕМЫЙ (God Mode — иммунитет к пулям, крови, взрывам)", PlayerSandboxController.GodModeEnabled, b =>
            {
                PlayerSandboxController.GodModeEnabled = b;
                if (b) PlayerSandboxController.FullHealPlayer();
                RebuildWorkbench();
            }, 582f);

            y = AddSwitchRow(content, y, "Бесконечные патроны и гранаты (авто-пополнение)", PlayerSandboxController.InfiniteAmmoEnabled, b =>
            {
                PlayerSandboxController.InfiniteAmmoEnabled = b;
            }, 582f);

            y = AddSwitchRow(content, y, "ЗАМОРОЗИТЬ ВСЕХ КРОМЕ МЕНЯ (стоп-кадр для ботов и гражданских)", PlayerSandboxController.FreezeAllExceptPlayer, b =>
            {
                PlayerSandboxController.SetFreezeAllExceptPlayer(b);
                RebuildWorkbench();
            }, 582f);

            y = AddSwitchRow(content, y, "ВЫКЛЮЧИТЬ ИИ БОТОВ («Тупо куклы» — живые физические манекены)", PlayerSandboxController.DisableBotAI, b =>
            {
                PlayerSandboxController.SetDisableBotAI(b);
                RebuildWorkbench();
            }, 582f);

            bool xrayEnabled = DeepAnatomyVisualSystem.Instance != null && DeepAnatomyVisualSystem.Instance.XRayEnabled;
            y = AddSwitchRow(content, y, "РЕНТГЕН АНАТОМИИ (X-Ray — скелет, 27 органов, сосуды и 3D-треки пуль)", xrayEnabled, b =>
            {
                DeepAnatomyVisualSystem.Instance?.SetXRayEnabled(b);
                BattleDirector.Instance?.Notice?.Invoke(b
                    ? "РЕНТГЕН АНАТОМИИ ВКЛЮЧЕН — видны скелет, органы, сосуды и 3D-треки пуль!"
                    : "Рентген анатомии выключен");
                RebuildWorkbench();
            }, 582f);

            // Field Trauma Medicine quick controls
            var tqBtn = UIKit.MakeButton(content, "Жгут", "", UIKit.Accent, () =>
            {
                UISound.Click();
                DeepPhysiologyRuntime.Instance?.ApplyPlayerTreatment(FieldTreatmentKind.Tourniquet, AnatomicalRegion.Thigh);
                RebuildWorkbench();
            }, 12, true);
            Place((RectTransform)tqBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(110f, 34f));

            var packBtn = UIKit.MakeButton(content, "Тампонада", "", UIKit.Accent, () =>
            {
                UISound.Click();
                DeepPhysiologyRuntime.Instance?.ApplyPlayerTreatment(FieldTreatmentKind.HemostaticPacking, AnatomicalRegion.Chest);
                RebuildWorkbench();
            }, 12, true);
            Place((RectTransform)packBtn.Button.transform, new Vector2(0f, 1f), new Vector2(124f, y), new Vector2(112f, 34f));

            var sealBtn = UIKit.MakeButton(content, "Chest Seal", "", UIKit.Accent, () =>
            {
                UISound.Click();
                DeepPhysiologyRuntime.Instance?.ApplyPlayerTreatment(FieldTreatmentKind.ChestSeal, AnatomicalRegion.Chest);
                RebuildWorkbench();
            }, 12, true);
            Place((RectTransform)sealBtn.Button.transform, new Vector2(0f, 1f), new Vector2(242f, y), new Vector2(112f, 34f));

            var splintBtn = UIKit.MakeButton(content, "Шина", "", UIKit.Accent, () =>
            {
                UISound.Click();
                DeepPhysiologyRuntime.Instance?.ApplyPlayerTreatment(FieldTreatmentKind.Splint, AnatomicalRegion.Thigh);
                RebuildWorkbench();
            }, 12, true);
            Place((RectTransform)splintBtn.Button.transform, new Vector2(0f, 1f), new Vector2(360f, y), new Vector2(106f, 34f));

            var ivBtn = UIKit.MakeButton(content, "IV + Обезбол", "", UIKit.Good, () =>
            {
                UISound.Click();
                DeepPhysiologyRuntime.Instance?.ApplyPlayerTreatment(FieldTreatmentKind.SalineInfusion, AnatomicalRegion.Chest);
                DeepPhysiologyRuntime.Instance?.ApplyPlayerTreatment(FieldTreatmentKind.Analgesic, AnatomicalRegion.Chest);
                RebuildWorkbench();
            }, 12, true);
            Place((RectTransform)ivBtn.Button.transform, new Vector2(0f, 1f), new Vector2(472f, y), new Vector2(118f, 34f));
            y -= 42f;

            // Time scale & weather quick controls
            float[] tsVals = { 1.0f, 0.5f, 0.2f, 0.1f, 0.05f };
            string[] tsLbls = { "Время 1.0×", "0.5×", "0.2×", "0.1×", "0.05×" };
            for (int i = 0; i < tsVals.Length; i++)
            {
                float tv = tsVals[i];
                bool curTs = Mathf.Abs(Time.timeScale - tv) < 0.02f;
                var tb = UIKit.MakeButton(content, tsLbls[i], "", curTs ? UIKit.Good : UIKit.Accent, () =>
                {
                    UISound.Click();
                    PlayerSandboxController.SetSandboxTimeScale(tv);
                    RebuildWorkbench();
                }, 13, curTs);
                Place((RectTransform)tb.Button.transform, new Vector2(0f, 1f), new Vector2(8f + i * 118f, y), new Vector2(112f, 34f));
            }
            y -= 42f;

            var killAllBtn = UIKit.MakeButton(content, "Убить всех ботов", "", UIKit.Bad, () =>
            {
                UISound.Click();
                PlayerSandboxController.KillAllBotsExceptPlayer();
            }, 13, true);
            Place((RectTransform)killAllBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(190f, 36f));

            var healAllBtn = UIKit.MakeButton(content, "Оживить всех", "", UIKit.Good, () =>
            {
                UISound.Click();
                PlayerSandboxController.HealAllBots();
            }, 13, true);
            Place((RectTransform)healAllBtn.Button.transform, new Vector2(0f, 1f), new Vector2(204f, y), new Vector2(188f, 36f));

            var weatherBtn = UIKit.MakeButton(content, "Сменить погоду (F8)", "", UIKit.Accent, () =>
            {
                UISound.Click();
                DynamicWeatherAndAcousticsSystem.Instance?.CycleWeather();
            }, 13, true);
            Place((RectTransform)weatherBtn.Button.transform, new Vector2(0f, 1f), new Vector2(398f, y), new Vector2(192f, 36f));
            y -= 44f;

            var fullHealBtn = UIKit.MakeButton(content, "ПОЛНОСТЬЮ ВЫЛЕЧИТЬ (100% кровь, снять раны, переломы, боль, шок)", "plus", UIKit.Good, () =>
            {
                UISound.Click();
                PlayerSandboxController.FullHealPlayer();
                RebuildWorkbench();
            }, 14, true);
            Place((RectTransform)fullHealBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(582f, 42f));
            y -= 52f;

            var refillBtn = UIKit.MakeButton(content, "Выдать полные патроны, гранаты ×5 и аптечку (×10 бинтов, ×5 жгутов)", "", UIKit.Good, () =>
            {
                UISound.Click();
                PlayerSandboxController.RefillAmmoAndMeds();
                RebuildWorkbench();
            }, 14);
            Place((RectTransform)refillBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(582f, 38f));
            y -= 48f;

            var clDebrisWb = UIKit.MakeButton(content, "Убрать стволы/гранаты/мусор", "trash", UIKit.Accent, () =>
            {
                UISound.Click();
                BattlefieldCleanupSystem.CleanupBattlefield(includeDeadBodies: false, includeBlood: false, removeAllDrones: false, showNotice: true);
            }, 13, true);
            Place((RectTransform)clDebrisWb.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(286f, 38f));

            var clFullWb = UIKit.MakeButton(content, "Очистить ВСЁ (+ трупы/кровь)", "trash", UIKit.Bad, () =>
            {
                UISound.Click();
                BattlefieldCleanupSystem.CleanupBattlefield(includeDeadBodies: true, includeBlood: true, removeAllDrones: false, showNotice: true);
            }, 13, true);
            Place((RectTransform)clFullWb.Button.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(288f, 38f));
            y -= 50f;

            // Weapon inspect & Military Vehicles (3D OBJ + Turrets + AI Crews)
            y = AddSection(content, y, "ОСМОТР ОРУЖИЯ И ВОЕННАЯ ТЕХНИКА [F — СЕСТЬ/ВЫЙТИ]");
            var inspectBtn = UIKit.MakeButton(content, "Осмотреть оружие [H / Alt+V]", "", new Color(0.35f, 0.80f, 0.95f), () =>
            {
                UISound.Click();
                TacticalWeaponFeelSystem.Instance?.TriggerWeaponInspect();
                SetWindows(false, false);
            }, 13, true);
            Place((RectTransform)inspectBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(582f, 36f));
            y -= 42f;

            string[] vModeLbls = { "Режим: СВОБОДНАЯ (себе)", "Режим: СОЮЗНИК (ИИ)", "Режим: ВРАГ (ИИ)" };
            Color[] vModeCols = { UIKit.Accent, UIKit.Good, UIKit.Bad };
            for (int m = 0; m < 3; m++)
            {
                int modeIdx = m;
                bool sel = vehicleSpawnMode == modeIdx;
                var mb = UIKit.MakeButton(content, sel ? "● " + vModeLbls[m] : vModeLbls[m], "", sel ? vModeCols[m] : UIKit.Muted, () =>
                {
                    UISound.Click();
                    vehicleSpawnMode = modeIdx;
                    RebuildWorkbench();
                }, 12, sel);
                Place((RectTransform)mb.Button.transform, new Vector2(0f, 1f), new Vector2(8f + m * 196f, y), new Vector2(190f, 32f));
            }
            y -= 38f;

            (VehicleTypeId vt, string vLbl, Color vCol)[] vehSpawns =
            {
                (VehicleTypeId.Tank_T72B3, "Т-72Б3 (125мм)", new Color(0.45f, 0.65f, 0.35f)),
                (VehicleTypeId.APC_BTR82A, "БТР-82А (30мм)", new Color(0.38f, 0.62f, 0.48f)),
                (VehicleTypeId.IFV_BMP2M, "БМП-2М (30мм)", new Color(0.48f, 0.60f, 0.32f)),
                (VehicleTypeId.ArmoredCar_TigrM, "Тигр-М (12.7)", new Color(0.55f, 0.58f, 0.40f)),
                (VehicleTypeId.Guntruck_UralZU23, "Урал ЗУ-23", new Color(0.65f, 0.52f, 0.32f))
            };
            for (int i = 0; i < vehSpawns.Length; i++)
            {
                VehicleTypeId vt = vehSpawns[i].vt;
                int row = i / 3;
                int colIdx = i % 3;
                var vb = UIKit.MakeButton(content, vehSpawns[i].vLbl, "", vehSpawns[i].vCol, () =>
                {
                    UISound.Click();
                    VehicleFaction fac = vehicleSpawnMode == 1 ? VehicleFaction.Alpha : (vehicleSpawnMode == 2 ? VehicleFaction.Bravo : VehicleFaction.Neutral);
                    bool aiOn = vehicleSpawnMode != 0;
                    TacticalVehicleSystem.Instance?.SpawnVehicleInFrontOfPlayer(vt, fac, aiOn);
                    SetWindows(false, false);
                }, 13, true);
                Place((RectTransform)vb.Button.transform, new Vector2(0f, 1f), new Vector2(8f + colIdx * 196f, y - row * 40f), new Vector2(190f, 35f));
            }
            var clearVehBtn = UIKit.MakeButton(content, "Убрать технику", "trash", UIKit.Bad, () =>
            {
                UISound.Click();
                TacticalVehicleSystem.Instance?.ClearAll();
            }, 13, true);
            Place((RectTransform)clearVehBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f + 2 * 196f, y - 40f), new Vector2(190f, 35f));
            y -= 86f;

            // Engineering mines & tactical smoke concealment
            y = AddSection(content, y, "ИНЖЕНЕРНЫЕ МИНЫ И ДЫМОВАЯ ЗАВЕСА [Alt+P — ДЫМ, G — РАЗМИНИРОВАТЬ]");
            var pmnBtn = UIKit.MakeButton(content, "Мина ПМН-2 (пехота)", "", new Color(0.55f, 0.65f, 0.30f), () =>
            {
                UISound.Click();
                TacticalMinefieldSystem.Instance?.PlantMineAhead(MineKind.PMN2_AntiPersonnel, 0);
                SetWindows(false, false);
            }, 12, true);
            Place((RectTransform)pmnBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(190f, 34f));

            var monBtn = UIKit.MakeButton(content, "МОН-50 (растяжка)", "", new Color(0.72f, 0.58f, 0.24f), () =>
            {
                UISound.Click();
                TacticalMinefieldSystem.Instance?.PlantMineAhead(MineKind.MON50_Directional, 0);
                SetWindows(false, false);
            }, 12, true);
            Place((RectTransform)monBtn.Button.transform, new Vector2(0f, 1f), new Vector2(204f, y), new Vector2(190f, 34f));

            var tmBtn = UIKit.MakeButton(content, "ТМ-62М (против танков)", "", new Color(0.85f, 0.38f, 0.22f), () =>
            {
                UISound.Click();
                TacticalMinefieldSystem.Instance?.PlantMineAhead(MineKind.TM62M_AntiTank, 0);
                SetWindows(false, false);
            }, 12, true);
            Place((RectTransform)tmBtn.Button.transform, new Vector2(0f, 1f), new Vector2(400f, y), new Vector2(190f, 34f));
            y -= 40f;

            var smokeBtn = UIKit.MakeButton(content, "Поставить дым [Alt+P]", "", new Color(0.58f, 0.66f, 0.74f), () =>
            {
                UISound.Click();
                SmokeConcealmentSystem.Instance?.DeployTacticalSmokeAhead();
                SetWindows(false, false);
            }, 13, true);
            Place((RectTransform)smokeBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(286f, 34f));

            var defuseBtn = UIKit.MakeButton(content, "Разминировать рядом [G]", "", UIKit.Good, () =>
            {
                UISound.Click();
                TacticalMinefieldSystem.Instance?.TryDefuseNearestMine();
                SetWindows(false, false);
            }, 13, true);
            Place((RectTransform)defuseBtn.Button.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(288f, 34f));
            y -= 44f;

            // Field Engineering, Ballistics, Squad Tactics & Perf Governor (50-Feature Wave)
            y = AddSection(content, y, "ПОЛЕВАЯ ИНЖЕНЕРИЯ, БАЛЛИСТИКА И ТАКТИКА [B — БИНОКЛЬ/ЛЦУ, Alt+T — БК, F7 — PERF]");
            var sandBtn = UIKit.MakeButton(content, "Мешки [Alt+U]", "", new Color(0.62f, 0.54f, 0.36f), () =>
            {
                UISound.Click(); TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.SandbagBarricade); SetWindows(false, false);
            }, 11, true);
            Place((RectTransform)sandBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(142f, 32f));

            var wireBtn = UIKit.MakeButton(content, "Колючка", "", new Color(0.42f, 0.45f, 0.48f), () =>
            {
                UISound.Click(); TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.BarbedWire); SetWindows(false, false);
            }, 11, true);
            Place((RectTransform)wireBtn.Button.transform, new Vector2(0f, 1f), new Vector2(155f, y), new Vector2(142f, 32f));

            var ammoCrateBtn = UIKit.MakeButton(content, "Ящик БК", "", new Color(0.32f, 0.56f, 0.30f), () =>
            {
                UISound.Click(); TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.AmmoCrate); SetWindows(false, false);
            }, 11, true);
            Place((RectTransform)ammoCrateBtn.Button.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(142f, 32f));

            var medStatBtn = UIKit.MakeButton(content, "Медпункт", "", new Color(0.76f, 0.28f, 0.30f), () =>
            {
                UISound.Click(); TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.MedkitStation); SetWindows(false, false);
            }, 11, true);
            Place((RectTransform)medStatBtn.Button.transform, new Vector2(0f, 1f), new Vector2(449f, y), new Vector2(142f, 32f));
            y -= 36f;

            var floodBtn = UIKit.MakeButton(content, "Прожектор", "", new Color(0.84f, 0.78f, 0.38f), () =>
            {
                UISound.Click(); TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.Floodlight); SetWindows(false, false);
            }, 11, true);
            Place((RectTransform)floodBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(142f, 32f));

            var ewBtn = UIKit.MakeButton(content, "РЭБ (БПЛА)", "", new Color(0.24f, 0.55f, 0.85f), () =>
            {
                UISound.Click(); TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.EwDroneJammer); SetWindows(false, false);
            }, 11, true);
            Place((RectTransform)ewBtn.Button.transform, new Vector2(0f, 1f), new Vector2(155f, y), new Vector2(142f, 32f));

            var radarBtn = UIKit.MakeButton(content, "Радар СБР-3", "", new Color(0.28f, 0.68f, 0.64f), () =>
            {
                UISound.Click(); TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.MotionRadar); SetWindows(false, false);
            }, 11, true);
            Place((RectTransform)radarBtn.Button.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(142f, 32f));

            var sentryBtn = UIKit.MakeButton(content, "Турель 7.62", "", new Color(0.78f, 0.42f, 0.24f), () =>
            {
                UISound.Click(); TacticalEquipmentSystem.Instance?.DeployEquipmentAhead(FieldEquipmentKind.SentryTurret); SetWindows(false, false);
            }, 11, true);
            Place((RectTransform)sentryBtn.Button.transform, new Vector2(0f, 1f), new Vector2(449f, y), new Vector2(142f, 32f));
            y -= 36f;

            var binocBtn = UIKit.MakeButton(content, "Бинокль/ЛЦУ [B]", "", new Color(0.32f, 0.72f, 0.48f), () =>
            {
                UISound.Click(); TacticalEquipmentSystem.Instance?.ToggleBinoculars(); SetWindows(false, false);
            }, 11, true);
            Place((RectTransform)binocBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(142f, 32f));

            var ammoTypeBtn = UIKit.MakeButton(content, "Тип БК [Alt+T]", "", new Color(0.68f, 0.58f, 0.28f), () =>
            {
                UISound.Click(); AdvancedWeaponRealismSystem.Instance?.CycleAmmoKind();
            }, 11, true);
            Place((RectTransform)ammoTypeBtn.Button.transform, new Vector2(0f, 1f), new Vector2(155f, y), new Vector2(142f, 32f));

            var formBtn = UIKit.MakeButton(content, "Строй отряда", "", new Color(0.36f, 0.54f, 0.78f), () =>
            {
                UISound.Click(); SquadTacticsExtSystem.Instance?.CycleFormation();
            }, 11, true);
            Place((RectTransform)formBtn.Button.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(142f, 32f));

            var suppBtn = UIKit.MakeButton(content, "Огонь по сект.", "", new Color(0.86f, 0.34f, 0.26f), () =>
            {
                UISound.Click(); SquadTacticsExtSystem.Instance?.OrderSuppressingFireAtAim(); SetWindows(false, false);
            }, 11, true);
            Place((RectTransform)suppBtn.Button.transform, new Vector2(0f, 1f), new Vector2(449f, y), new Vector2(142f, 32f));
            y -= 36f;

            var repairVehBtn = UIKit.MakeButton(content, "Ремонт техн. [R]", "", UIKit.Good, () =>
            {
                UISound.Click(); TacticalVehicleSystem.Instance?.TryFieldRepairNearestVehicle(); SetWindows(false, false);
            }, 11, true);
            Place((RectTransform)repairVehBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(190f, 32f));

            var perfHudBtn = UIKit.MakeButton(content, "Телеметрия [F7]", "", new Color(0.34f, 0.62f, 0.52f), () =>
            {
                UISound.Click();
                if (PerformanceGovernorSystem.Instance != null) PerformanceGovernorSystem.Instance.ShowPerfHud = !PerformanceGovernorSystem.Instance.ShowPerfHud;
            }, 11, true);
            Place((RectTransform)perfHudBtn.Button.transform, new Vector2(0f, 1f), new Vector2(204f, y), new Vector2(190f, 32f));

            var resetAllBtn = UIKit.MakeButton(content, "Сброс пресетов", "", new Color(0.52f, 0.44f, 0.44f), () =>
            {
                UISound.Click();
                AdvancedWeaponRealismSystem.Instance?.ResetDefaults();
                SquadTacticsExtSystem.Instance?.SetFormation(SquadFormationKind.Wedge);
            }, 11, true);
            Place((RectTransform)resetAllBtn.Button.transform, new Vector2(0f, 1f), new Vector2(400f, y), new Vector2(190f, 32f));
            y -= 38f;

            // Air Support (Mi-24P CAS + Igla-S MANPADS)
            var heliAllyBtn = UIKit.MakeButton(content, "Ми-24П Союз [Alt+H]", "", new Color(0.28f, 0.62f, 0.36f), () =>
            {
                UISound.Click(); AirSupportSystem.Instance?.SpawnGunship(0); SetWindows(false, false);
            }, 11, true);
            Place((RectTransform)heliAllyBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(190f, 32f));

            var heliEnemyBtn = UIKit.MakeButton(content, "Ми-24П Враг (ПВО)", "", new Color(0.78f, 0.30f, 0.26f), () =>
            {
                UISound.Click(); AirSupportSystem.Instance?.SpawnGunship(1); SetWindows(false, false);
            }, 11, true);
            Place((RectTransform)heliEnemyBtn.Button.transform, new Vector2(0f, 1f), new Vector2(204f, y), new Vector2(190f, 32f));

            var iglaBtn = UIKit.MakeButton(content, "ПЗРК Игла-С [Alt+J]", "", new Color(0.84f, 0.62f, 0.22f), () =>
            {
                UISound.Click(); AirSupportSystem.Instance?.ToggleManpads(); SetWindows(false, false);
            }, 11, true);
            Place((RectTransform)iglaBtn.Button.transform, new Vector2(0f, 1f), new Vector2(400f, y), new Vector2(190f, 32f));
            y -= 38f;

            var fpvBtn = UIKit.MakeButton(content, "FPV-Дрон Камикадзе [Alt+K]", "", new Color(0.26f, 0.56f, 0.84f), () =>
            {
                UISound.Click(); FpvDroneSystem.Instance?.ToggleLaunchOrAbortFpv(); SetWindows(false, false);
            }, 12, true);
            Place((RectTransform)fpvBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(286f, 34f));

            var fireBtn = UIKit.MakeButton(content, "Зажигательная / Термит [Alt+I]", "", new Color(0.92f, 0.44f, 0.16f), () =>
            {
                UISound.Click(); FireSpreadSystem.Instance?.ThrowIncendiaryAhead(); SetWindows(false, false);
            }, 12, true);
            Place((RectTransform)fireBtn.Button.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(288f, 34f));
            y -= 40f;

            var atgmBtn = UIKit.MakeButton(content, "ПТРК Корнет-М / Javelin [Alt+L]", "", new Color(0.24f, 0.66f, 0.34f), () =>
            {
                UISound.Click(); AtgmSystem.Instance?.ToggleAtgm(); SetWindows(false, false);
            }, 12, true);
            Place((RectTransform)atgmBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(356f, 34f));

            var atgmRefillBtn = UIKit.MakeButton(content, "Пополнить ПТРК (3)", "", new Color(0.36f, 0.54f, 0.38f), () =>
            {
                UISound.Click(); AtgmSystem.Instance?.RestockMissiles();
            }, 11, true);
            Place((RectTransform)atgmRefillBtn.Button.transform, new Vector2(0f, 1f), new Vector2(372f, y), new Vector2(218f, 34f));
            y -= 40f;

            var minimapBtn = UIKit.MakeButton(content, "Планшет ATAK / Радар [F6]", "", new Color(0.20f, 0.58f, 0.52f), () =>
            {
                UISound.Click(); TacticalMinimapSystem.Instance?.CycleMinimapMode(); SetWindows(false, false);
            }, 12, true);
            Place((RectTransform)minimapBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(286f, 34f));

            var airdropBtn = UIKit.MakeButton(content, "Сброс снабжения [Alt+Z]", "", new Color(0.34f, 0.62f, 0.28f), () =>
            {
                UISound.Click(); AirdropSupplySystem.Instance?.CallSupplyAirdropAhead(); SetWindows(false, false);
            }, 12, true);
            Place((RectTransform)airdropBtn.Button.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(288f, 34f));
            y -= 40f;

            var pingBtn = UIKit.MakeButton(content, "3D-метка отряда [F5 / СКМ]", "", new Color(0.24f, 0.66f, 0.86f), () =>
            {
                UISound.Click(); TacticalPingSystem.Instance?.PlacePingAtAim(); SetWindows(false, false);
            }, 12, true);
            Place((RectTransform)pingBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(286f, 34f));

            var nvgBtn = UIKit.MakeButton(content, "Шлемный ПНВ Gen-3 [F4]", "", new Color(0.22f, 0.72f, 0.42f), () =>
            {
                UISound.Click(); NightVisionSystem.Instance?.CycleNvgMode(); SetWindows(false, false);
            }, 12, true);
            Place((RectTransform)nvgBtn.Button.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(288f, 34f));
            y -= 40f;

            var uglBtn = UIKit.MakeButton(content, "Подствольник ГП-25 [Alt+C]", "", new Color(0.76f, 0.56f, 0.22f), () =>
            {
                UISound.Click(); UnderbarrelLauncherSystem.Instance?.ToggleUglMode(); SetWindows(false, false);
            }, 12, true);
            Place((RectTransform)uglBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(286f, 34f));

            var shieldBtn = UIKit.MakeButton(content, "Штурмовой щит Вант-ВМ [F3]", "", new Color(0.32f, 0.44f, 0.58f), () =>
            {
                UISound.Click(); BallisticShieldSystem.Instance?.ToggleShield(); SetWindows(false, false);
            }, 12, true);
            Place((RectTransform)shieldBtn.Button.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(288f, 34f));
            y -= 42f;

            // Quick test spawners right in front of player!
            y = AddSection(content, y, "БЫСТРЫЙ СПАВН БОЙЦОВ И КУКОЛ ПЕРЕД ПРИЦЕЛОМ");
            var dummyUnarmedBtn = UIKit.MakeButton(content, "КУКЛА-МИШЕНЬ (без оружия, 4м)", "", new Color(0.35f, 0.85f, 0.95f), () =>
            {
                UISound.Click();
                PlayerSandboxController.SpawnTestDummyInFront(armored: false);
            }, 13, true);
            Place((RectTransform)dummyUnarmedBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(286f, 36f));

            var dummyArmoredBtn = UIKit.MakeButton(content, "БРОНИРОВАННАЯ КУКЛА (5м)", "", new Color(0.95f, 0.72f, 0.25f), () =>
            {
                UISound.Click();
                PlayerSandboxController.SpawnTestDummyInFront(armored: true);
            }, 13, true);
            Place((RectTransform)dummyArmoredBtn.Button.transform, new Vector2(0f, 1f), new Vector2(302f, y), new Vector2(288f, 36f));
            y -= 42f;
            (string lbl, int mode, Color col)[] spawns =
            {
                ("Заспавнить СОЮЗНИКА (6м)", 0, UIKit.Good),
                ("Заспавнить ВРАГА (6м)", 1, UIKit.Bad),
                ("Заспавнить ПЛЕННОГО (4м, приказы Y)", 2, UIKit.Accent),
                ("Враг-СВИДЕТЕЛЬ КАЗНИ (НИКОГДА не сдастся!)", 3, new Color(0.95f, 0.42f, 0.25f)),
                ("Враг-ОБМАНЩИК (Ложная сдача — прячет пистолет!)", 4, new Color(0.85f, 0.35f, 0.85f))
            };
            for (int i = 0; i < spawns.Length; i++)
            {
                int m = spawns[i].mode;
                var sb = UIKit.MakeButton(content, spawns[i].lbl, "", spawns[i].col, () =>
                {
                    UISound.Click();
                    PlayerSandboxController.SpawnTestSoldierInFront(m);
                }, 14);
                Place((RectTransform)sb.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(582f, 36f));
                y -= 42f;
            }

            y -= 6f;
            y = AddSection(content, y, "ГРАЖДАНСКИЕ (МОДЕЛЬКИ, ХАРАКТЕРЫ, ЭВАКУАЦИЯ)");
            (string lbl, int kind, Color col)[] civBtns =
            {
                ("Мужчина", 0, new Color(0.35f, 0.65f, 0.95f)),
                ("Женщина", 1, new Color(0.95f, 0.50f, 0.65f)),
                ("Ребёнок", 2, new Color(0.95f, 0.80f, 0.30f)),
                ("Старик", 3, new Color(0.75f, 0.75f, 0.80f))
            };
            for (int i = 0; i < civBtns.Length; i++)
            {
                int k = civBtns[i].kind;
                var cb = UIKit.MakeButton(content, civBtns[i].lbl, "", civBtns[i].col, () =>
                {
                    UISound.Click();
                    PlayerSandboxController.SpawnCivilianInFront(k);
                }, 13);
                Place((RectTransform)cb.Button.transform, new Vector2(0f, 1f), new Vector2(8f + i * 146f, y), new Vector2(140f, 36f));
            }
            y -= 44f;

            var famBtn = UIKit.MakeButton(content, "Заспавнить СЕМЬЮ ГРАЖДАНСКИХ (Мужчина + Женщина + Ребёнок + Старик)", "", UIKit.Good, () =>
            {
                UISound.Click();
                PlayerSandboxController.SpawnCivilianInFront(4);
            }, 14, true);
            Place((RectTransform)famBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(582f, 38f));
            y -= 46f;

            y -= 8f;
            y = AddSection(content, y, "10 ТАКТИЧЕСКИХ МИССИЙ И 6 ОПТИМИЗИРОВАННЫХ КАРТ");
            var misBtn = UIKit.MakeButton(content, "Открыть 10 Тактических Миссий с целями (Штурм дома, Оборона, Заложники, HVT, C4...)", "", UIKit.Good, () =>
            {
                menuTab = 2;
                SetWindows(true, false);
            }, 14, true);
            Place((RectTransform)misBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(582f, 44f));
            y -= 50f;

            (PendingArenaKind kind, string lbl)[] quickArenas =
            {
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
                var ab = UIKit.MakeButton(content, quickArenas[i].lbl, "", UIKit.Accent, () =>
                {
                    SetWindows(false, false);
                    MissionDirector.StopActiveMission();
                    TestRoomBuilder.LaunchArena(ak, suppressDefaultSquads: false);
                }, 13, true);
                Place((RectTransform)ab.Button.transform, new Vector2(0f, 1f), new Vector2(8f + col * 294f, y - row * 42f), new Vector2(286f, 36f));
            }
            y -= 136f;

            return y;
        }

        private float BuildWeaponModsTab(RectTransform content, float y)
        {
            CarriedRifle rifle = GetPlayerRifle();
            if (rifle == null || rifle.Launcher || WeaponModSystem.Instance == null)
            {
                Text warn = UIKit.Label(content, "Возьмите в руки стрелковое оружие (автомат, винтовку, дробовик, пулемёт или пистолет) на вкладке «Оружие и Гранаты», чтобы ставить прицелы, тепловизоры и обвесы.", 15, UIKit.Muted, TextAnchor.UpperLeft);
                warn.horizontalOverflow = HorizontalWrapMode.Wrap;
                Place(warn.rectTransform, new Vector2(0f, 1f), new Vector2(12f, y - 10f), new Vector2(570f, 70f));
                return y - 90f;
            }

            WeaponDef orig = WeaponModSystem.Instance.GetOriginalDef(rifle);
            WeaponDef cur = rifle.Def;
            WeaponAttachmentConfig cfg = WeaponModSystem.Instance.GetConfig(rifle);

            Place(UIKit.Label(content, $"{orig.Name}   •   {orig.Caliber}", 18, UIKit.Text, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(580f, 26f));
            y -= 28f;

            Place(UIKit.Label(content,
                $"Отдача: {cur.Recoil:0.00} (сток {orig.Recoil:0.00})   |   Кучность: {cur.Dispersion:0.0} MOA   |   Маг.: {cur.Magazine}   |   Шум: {Mathf.RoundToInt(cur.Loudness * 100f)}%",
                13, UIKit.Muted, TextAnchor.MiddleLeft).rectTransform,
                new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(580f, 22f));
            y -= 30f;

            void ApplyCfg(WeaponAttachmentConfig next)
            {
                UISound.Click();
                WeaponModSystem.Instance.ApplyAttachments(rifle, next, savePreset: true);
                RebuildWorkbench();
            }

            // 1. OPTICS (13!)
            y = AddSection(content, y, "ПРИЦЕЛ / КОЛЛИМАТОР / ОПТИКА / ТЕПЛОВИЗОР / ПНВ");
            for (int i = 0; i < AttachmentCatalog.Optics.Length; i += 2)
            {
                for (int k = 0; k < 2 && i + k < AttachmentCatalog.Optics.Length; k++)
                {
                    int idx = i + k;
                    OpticSpec spec = AttachmentCatalog.Optics[idx];
                    bool sel = cfg.Optic == idx;
                    Color col = sel ? UIKit.Good : (spec.IsThermal ? UIKit.Accent : (spec.IsNvg ? new Color(0.35f, 0.9f, 0.55f) : UIKit.Muted));
                    var b = UIKit.MakeButton(content, spec.NameRu, "", col, () =>
                    {
                        var c = cfg.Clone();
                        c.Optic = idx;
                        ApplyCfg(c);
                    }, 13);
                    Place((RectTransform)b.Button.transform, new Vector2(0f, 1f), new Vector2(6f + k * 292f, y), new Vector2(284f, 36f));
                }
                y -= 42f;
            }

            if (AttachmentCatalog.GetOptic(cfg.OpticEnum).IsThermal)
            {
                y = AddSection(content, y, $"ПАЛИТРА ТЕПЛОВИЗОРА (КЛАВИША {ModConfig.ThermalModeKey.Value})");
                string[] pals = { "Белый горячий", "Чёрный горячий", "Янтарный (Iron)" };
                for (int i = 0; i < 3; i++)
                {
                    int idx = i;
                    var b = UIKit.MakeButton(content, pals[i], "", cfg.ThermalPalette == i ? UIKit.Accent : UIKit.Muted, () =>
                    {
                        var c = cfg.Clone();
                        c.ThermalPalette = idx;
                        ApplyCfg(c);
                    }, 13);
                    Place((RectTransform)b.Button.transform, new Vector2(0f, 1f), new Vector2(6f + i * 194f, y), new Vector2(188f, 34f));
                }
                y -= 42f;
            }

            // 2. MUZZLE
            y = AddSection(content, y, "НАДУЛЬНИК / ГЛУШИТЕЛЬ / ДТК");
            for (int i = 0; i < AttachmentCatalog.MuzzleNamesRu.Length; i += 2)
            {
                for (int k = 0; k < 2 && i + k < AttachmentCatalog.MuzzleNamesRu.Length; k++)
                {
                    int idx = i + k;
                    var b = UIKit.MakeButton(content, AttachmentCatalog.MuzzleNamesRu[idx], "", cfg.Muzzle == idx ? UIKit.Good : UIKit.Muted, () =>
                    {
                        var c = cfg.Clone();
                        c.Muzzle = idx;
                        ApplyCfg(c);
                    }, 13);
                    Place((RectTransform)b.Button.transform, new Vector2(0f, 1f), new Vector2(6f + k * 292f, y), new Vector2(284f, 34f));
                }
                y -= 40f;
            }

            // 3. LASER
            y = AddSection(content, y, $"ЛАЗЕРНЫЙ ЦЕЛЕУКАЗАТЕЛЬ — ЛЦУ (КЛАВИША {ModConfig.LaserKey.Value})");
            for (int i = 0; i < AttachmentCatalog.LaserNamesRu.Length; i += 2)
            {
                for (int k = 0; k < 2 && i + k < AttachmentCatalog.LaserNamesRu.Length; k++)
                {
                    int idx = i + k;
                    var b = UIKit.MakeButton(content, AttachmentCatalog.LaserNamesRu[idx], "", cfg.Laser == idx ? UIKit.Good : UIKit.Muted, () =>
                    {
                        var c = cfg.Clone();
                        c.Laser = idx;
                        if (idx != 0) c.LaserOn = true;
                        ApplyCfg(c);
                    }, 13);
                    Place((RectTransform)b.Button.transform, new Vector2(0f, 1f), new Vector2(6f + k * 292f, y), new Vector2(284f, 34f));
                }
                y -= 40f;
            }
            if (cfg.Laser != 0)
            {
                y = AddSwitchRow(content, y, "Лазер сейчас включён (ЛЦУ)", cfg.LaserOn, b =>
                {
                    var c = cfg.Clone(); c.LaserOn = b; ApplyCfg(c);
                }, 574f);
            }

            // 4. FLASHLIGHT
            y = AddSection(content, y, $"ТАКТИЧЕСКИЙ ФОНАРИК (КЛАВИША {ModConfig.FlashlightKey.Value})");
            for (int i = 0; i < AttachmentCatalog.FlashlightNamesRu.Length; i++)
            {
                int idx = i;
                var b = UIKit.MakeButton(content, AttachmentCatalog.FlashlightNamesRu[i], "", cfg.Flashlight == i ? UIKit.Good : UIKit.Muted, () =>
                {
                    var c = cfg.Clone();
                    c.Flashlight = idx;
                    if (idx != 0) c.FlashlightOn = true;
                    ApplyCfg(c);
                }, 13);
                Place((RectTransform)b.Button.transform, new Vector2(0f, 1f), new Vector2(6f + i * 194f, y), new Vector2(188f, 34f));
            }
            y -= 42f;
            if (cfg.Flashlight != 0)
            {
                y = AddSwitchRow(content, y, "Фонарик сейчас включён", cfg.FlashlightOn, b =>
                {
                    var c = cfg.Clone(); c.FlashlightOn = b; ApplyCfg(c);
                }, 574f);
            }

            // 5. GRIP / BIPOD
            if (!orig.Pistol)
            {
                y = AddSection(content, y, "РУКОЯТКА / СОШКИ");
                for (int i = 0; i < AttachmentCatalog.GripNamesRu.Length; i += 2)
                {
                    for (int k = 0; k < 2 && i + k < AttachmentCatalog.GripNamesRu.Length; k++)
                    {
                        int idx = i + k;
                        var b = UIKit.MakeButton(content, AttachmentCatalog.GripNamesRu[idx], "", cfg.Grip == idx ? UIKit.Good : UIKit.Muted, () =>
                        {
                            var c = cfg.Clone();
                            c.Grip = idx;
                            ApplyCfg(c);
                        }, 13);
                        Place((RectTransform)b.Button.transform, new Vector2(0f, 1f), new Vector2(6f + k * 292f, y), new Vector2(284f, 34f));
                    }
                    y -= 40f;
                }
            }

            // 6. MAG & AMMO
            y = AddSection(content, y, "МАГАЗИН И БОЕПРИПАСЫ");
            for (int i = 0; i < AttachmentCatalog.MagAmmoNamesRu.Length; i += 2)
            {
                for (int k = 0; k < 2 && i + k < AttachmentCatalog.MagAmmoNamesRu.Length; k++)
                {
                    int idx = i + k;
                    var b = UIKit.MakeButton(content, AttachmentCatalog.MagAmmoNamesRu[idx], "", cfg.MagAmmo == idx ? UIKit.Good : UIKit.Muted, () =>
                    {
                        var c = cfg.Clone();
                        c.MagAmmo = idx;
                        ApplyCfg(c);
                    }, 13);
                    Place((RectTransform)b.Button.transform, new Vector2(0f, 1f), new Vector2(6f + k * 292f, y), new Vector2(284f, 34f));
                }
                y -= 40f;
            }

            y -= 8f;
            var resetBtn = UIKit.MakeButton(content, "Сбросить обвесы оружия в сток", "restart", UIKit.Bad, () =>
            {
                ApplyCfg(new WeaponAttachmentConfig { WeaponId = orig.Id });
            }, 14);
            Place((RectTransform)resetBtn.Button.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(280f, 38f));
            y -= 46f;

            return y;
        }

        // =========================================================================
        //  UIKIT ROW HELPERS
        // =========================================================================
        private static RectTransform CreateScrollArea(Transform parent, Vector2 pos, Vector2 size)
        {
            Image frame = UIKit.Box(parent, "ScrollFrame", new Color(0f, 0f, 0f, 0.22f));
            Place(frame.rectTransform, new Vector2(0f, 1f), pos, size);
            frame.raycastTarget = true;
            frame.gameObject.AddComponent<RectMask2D>();

            RectTransform content = UIKit.Node(frame.transform, "ScrollContent");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;

            ScrollRect sr = frame.gameObject.AddComponent<ScrollRect>();
            sr.content = content;
            sr.viewport = frame.rectTransform;
            sr.horizontal = false;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 46f;
            sr.inertia = true;

            Image bg = content.gameObject.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0f);
            bg.raycastTarget = true;
            return content;
        }

        private static float AddSection(RectTransform parent, float y, string title)
        {
            Place(UIKit.Label(parent, title, 14, UIKit.Accent, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(8f, y - 4f), new Vector2(680f, 24f));
            return y - 32f;
        }

        private static float AddSliderRow(RectTransform parent, float y, string label, float min, float max, float val, Func<float, string> fmt, Action<float> setter, float rowW = 700f)
        {
            Image row = UIKit.Box(parent, "Row_" + label, new Color(1f, 1f, 1f, 0.04f));
            Place(row.rectTransform, new Vector2(0f, 1f), new Vector2(6f, y), new Vector2(rowW, 44f));
            Place(UIKit.Label(row.transform, label, 15, UIKit.Text).rectTransform, new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(310f, 28f));
            Text vt = UIKit.Label(row.transform, fmt(val), 14, UIKit.Good, TextAnchor.MiddleRight, true);
            Place(vt.rectTransform, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(115f, 26f));
            Slider s = UIKit.MakeSlider(row.transform, min, max, val, f =>
            {
                setter(f);
                vt.text = fmt(f);
            }, UIKit.Good);
            Place((RectTransform)s.transform, new Vector2(1f, 0.5f), new Vector2(-132f, 0f), new Vector2(210f, 24f));
            return y - 48f;
        }

        private static float AddSwitchRow(RectTransform parent, float y, string label, bool val, Action<bool> setter, float rowW = 700f)
        {
            Image row = UIKit.Box(parent, "Row_" + label, new Color(1f, 1f, 1f, 0.04f));
            Place(row.rectTransform, new Vector2(0f, 1f), new Vector2(6f, y), new Vector2(rowW, 42f));
            Place(UIKit.Label(row.transform, label, 15, UIKit.Text).rectTransform, new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(rowW - 90f, 28f));
            var sw = UIKit.MakeSwitch(row.transform, val, setter, UIKit.Good);
            Place((RectTransform)sw.transform, new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(54f, 26f));
            return y - 46f;
        }

        private static float AddSelectRow(RectTransform parent, float y, string label, string[] opts, int idx, Action<int> setter, float rowW = 700f)
        {
            Image row = UIKit.Box(parent, "Row_" + label, new Color(1f, 1f, 1f, 0.04f));
            Place(row.rectTransform, new Vector2(0f, 1f), new Vector2(6f, y), new Vector2(rowW, 44f));
            Place(UIKit.Label(row.transform, label, 15, UIKit.Text).rectTransform, new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(360f, 28f));
            var sel = UIKit.MakeSelector(row.transform, opts, Mathf.Clamp(idx, 0, opts.Length - 1), setter);
            Place((RectTransform)sel.transform.parent, new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(280f, 32f));
            return y - 48f;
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
