using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DummyWarMod.UI
{
    /// <summary>
    /// Contextual Radial Interaction System (Hold / Tap / Flick Y):
    /// - Angle-prioritized LOS target selection (NEVER selects enemies through walls; blind shout in Environment instead!)
    /// - Mouse wheel switches between multiple visible targets in cone (or flips Page 1/2); Tab always flips Page 1/2
    /// - Surrender Dialogue Submenu (4 tactical lines) with overhead visual feedback (Hesitating / Raising Hands / Refused)
    /// - Valuable Prisoner loop: Interrogate -> ATAK minimap intel, Bind Hands (2.4s timed), Bandage POW, Group commands,
    ///   Hold-to-confirm Release (0.85s), and overhead status icons ([ОБЫСКАН] / [! НЕ ОБЫСКАН] / [СВЯЗАН] / [РАНЕН])
    /// - Dedicated Door context (Open/Close, Kick Breach, Check behind door, Squad Breach, Flashbang) + 3D Ping (IDEA-009)
    /// - Fast controls: Flick gesture (<=0.24s swipe), Keys 1..6, configurable quick-tap per context, optional slow-mo,
    ///   gamepad stick support, and RU/EN localization via ModConfig.UiLanguage!
    /// </summary>
    public sealed partial class ContextualRadialMenu : MonoBehaviour
    {
        public static ContextualRadialMenu Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.isOpen;
        public static int LastActionFrame { get; private set; } = -1;

        private const int MaxSectorSlots = 6;
        private const float WheelRadiusPx = 196f;
        private const float MouseSensitivityPx = 22f;
        private const int LosObstacleMask = ~((1 << 2) | (1 << 8) | (1 << 29));

        private enum CandidateType : byte
        {
            Actor = 0,
            Vehicle = 1,
            Door = 2,
            GroundWeapon = 3,
            HostileVehicle = 4
        }

        private struct TargetCandidate
        {
            public CandidateType Type;
            public CombatBrain Brain;
            public Vehicle Vehicle;
            public GameObject DoorObj;
            public CarriedRifle Weapon;
            public float Distance;
            public float Score;
            public Vector3 WorldPos;
            public bool IsDirectHit;
        }

        private enum TimedPowActionKind : byte
        {
            None = 0,
            BindHands = 1,
            Interrogate = 2
        }

        private Canvas canvas;
        private RectTransform root;
        private CanvasGroup group;
        private RectTransform wheelContainer;
        private RawImage ringImage;
        private RawImage pointerImage;
        private RawImage cursorDotImage;
        private Text centerBadgeText;
        private Text centerTargetText;
        private Text centerHintText;
        private Text centerFooterText;

        private Texture2D ringTex;
        private Texture2D pointerTex;
        private Texture2D dotTex;

        private sealed class SectorSlotView
        {
            public RectTransform Root;
            public Image Bg;
            public Image Border;
            public Image AccentBar;
            public Image HoldFill;
            public Text KeyBadge;
            public Text IconText;
            public Text LabelText;
            public Text HintText;
            public float CurrentScale = 1f;
        }

        private readonly SectorSlotView[] slotViews = new SectorSlotView[MaxSectorSlots];
        private readonly List<TargetCandidate> candidates = new List<TargetCandidate>(8);
        private readonly HashSet<int> openedDoorIds = new HashSet<int>();
        private List<RadialSectorDef> activeSectors = new List<RadialSectorDef>(MaxSectorSlots);

        // Runtime wheel state
        private bool isOpen;
        private bool keyHeld;
        private bool cancelledThisHold;
        private float holdStartUnscaled;
        private float openAnim;
        private Vector2 virtualCursor;
        private float totalCursorMove;
        private int hoveredIndex = -1;
        private float holdConfirmElapsed;
        private int holdConfirmSector = -1;

        // Context / page / submenu / candidate selection
        private RadialContextKind activeContext;
        private RadialSubmenuKind activeSubmenu;
        private int activePage;
        private int candidateIndex;
        private CombatBrain targetBrain;
        private Vehicle targetVehicle;
        private GameObject targetDoor;
        private CarriedRifle targetWeapon;
        private Vector3 targetAimPoint;
        private float targetDistance;

        // Timed close-range POW interaction (Bind Hands 2.4s / Interrogate 1.6s)
        private TimedPowActionKind timedKind = TimedPowActionKind.None;
        private CombatBrain timedTarget;
        private float timedElapsed;
        private float timedDuration;

        // Smart slow-motion state
        private bool slowMoActive;
        private float savedTimeScale = 1f;
        private float savedFixedDelta = 0.02f;

        // Safe cached gamepad axis probe (0 exceptions per frame!)
        private bool gamepadProbed;
        private string gamepadAxisX;
        private string gamepadAxisY;

        // Passive [Y] target hint cache (~10 Hz while wheel is closed)
        private float nextPassiveScanAt;
        private string passiveHintText;
        private RadialAccentKind passiveHintAccent;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            BuildUi();
        }

        private void OnDestroy()
        {
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            RestoreTimeScaleImmediate();
            if (ringTex != null) Destroy(ringTex);
            if (pointerTex != null) Destroy(pointerTex);
            if (dotTex != null) Destroy(dotTex);
            if (canvas != null) Destroy(canvas.gameObject);
            if (Instance == this) Instance = null;
        }

        private void OnSceneUnloaded(Scene scene)
        {
            openedDoorIds.Clear();
            CancelTimedPowAction();
            ForceClose(execute: false);
        }

        private static RadialLanguage ActiveLang =>
            RadialInteractionModel.ParseLanguage(ModConfig.UiLanguage != null ? ModConfig.UiLanguage.Value : "ru");

        private static string Loc(string ru, string en) => ActiveLang == RadialLanguage.En ? en : ru;

        private void Update()
        {
            if (ModConfig.EnableContextualRadialMenu == null || !ModConfig.EnableContextualRadialMenu.Value)
            {
                if (isOpen) ForceClose(execute: false);
                CancelTimedPowAction();
                return;
            }

            if (GameMenu.Blocking || SandboxEditor.Typing || SandboxEditor.Editing || TreatmentScreen.Active
                || ModUI.IsAnyWindowOpen || OperatorLoadoutUI.IsOpen || Autopilot.AutopilotManager.IsActive)
            {
                if (isOpen) ForceClose(execute: false);
                CancelTimedPowAction();
                passiveHintText = null;
                keyHeld = false;
                return;
            }

            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive
                || dir.Possessed.Captive != CombatBrain.Captivity.None)
            {
                if (isOpen) ForceClose(execute: false);
                CancelTimedPowAction();
                passiveHintText = null;
                keyHeld = false;
                return;
            }

            CombatBrain player = dir.Possessed;
            TickTimedPowAction(player);

            KeyCode key = ModConfig.PrisonerCommandKey.Value;
            bool down = Input.GetKeyDown(key);
            bool held = Input.GetKey(key);
            bool up = keyHeld && !held;

            if (down)
            {
                CancelTimedPowAction();
                keyHeld = true;
                cancelledThisHold = false;
                holdStartUnscaled = Time.unscaledTime;
                activeSubmenu = RadialSubmenuKind.None;
                activePage = 0;
                holdConfirmElapsed = 0f;
                holdConfirmSector = -1;
                OpenForCurrentContext(dir, player);
            }
            else if (isOpen)
            {
                // Cancel with RMB or Escape
                if (Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape))
                {
                    if (Input.GetKeyDown(KeyCode.Escape))
                        ModUI.ConsumeEscapeThisFrame();
                    if (activeSubmenu != RadialSubmenuKind.None)
                    {
                        // RMB / Esc inside submenu returns cleanly to main wheel!
                        activeSubmenu = RadialSubmenuKind.None;
                        virtualCursor = Vector2.zero;
                        hoveredIndex = -1;
                        RefreshWheelFromCurrentState(dir, player);
                        return;
                    }
                    cancelledThisHold = true;
                    ForceClose(execute: false);
                    return;
                }

                // Direct 1..6 numeric hotkeys while wheel is open!
                if (TryHandleNumericHotkey(dir, player))
                    return;

                // Tab flips Page 1 <-> Page 2
                if (Input.GetKeyDown(KeyCode.Tab))
                {
                    FlipPage(dir, player, +1);
                }

                // Mouse ScrollWheel: switches visible target if >=2 targets in cone, otherwise flips Page 1 <-> Page 2!
                float scroll = Input.GetAxisRaw("Mouse ScrollWheel");
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    int delta = scroll > 0f ? 1 : -1;
                    if (activeSubmenu == RadialSubmenuKind.None && candidates.Count >= 2)
                    {
                        candidateIndex = (candidateIndex + delta + candidates.Count) % candidates.Count;
                        activePage = 0;
                        ApplySelectedCandidate(dir, player);
                        try { UISound.Click(); } catch (Exception ex) { ModDiagnostics.LogCaught("ContextualRadialMenu.ScrollTarget", ex); }
                    }
                    else
                    {
                        FlipPage(dir, player, delta);
                    }
                }

                // LMB inside open wheel enters submenu / flips page without releasing Y!
                if (Input.GetMouseButtonDown(0) && hoveredIndex >= 0 && hoveredIndex < activeSectors.Count && activeSectors[hoveredIndex].Enabled)
                {
                    RadialActionId aid = activeSectors[hoveredIndex].ActionId;
                    if (aid == RadialActionId.EnemyOpenSurrenderSubmenu)
                    {
                        activeSubmenu = RadialSubmenuKind.SurrenderDialogue;
                        virtualCursor = Vector2.zero;
                        hoveredIndex = -1;
                        RefreshWheelFromCurrentState(dir, player);
                        return;
                    }
                    if (aid == RadialActionId.SubmenuBack)
                    {
                        activeSubmenu = RadialSubmenuKind.None;
                        virtualCursor = Vector2.zero;
                        hoveredIndex = -1;
                        RefreshWheelFromCurrentState(dir, player);
                        return;
                    }
                    if (aid == RadialActionId.ToggleNextPage)
                    {
                        FlipPage(dir, player, +1);
                        return;
                    }
                    if (aid == RadialActionId.SwitchToEnvironment)
                    {
                        SwitchToEnvironmentContext(dir, player);
                        return;
                    }
                }

                if (up || !held)
                {
                    keyHeld = false;
                    if (!cancelledThisHold)
                    {
                        float holdDur = Time.unscaledTime - holdStartUnscaled;
                        ForceClose(execute: true, holdDuration: holdDur);
                    }
                    else
                    {
                        ForceClose(execute: false);
                    }
                    return;
                }

                TickOpenMenu(dir, player);
            }
            else
            {
                if (keyHeld && !held) keyHeld = false;
                TickPassiveTargetHint(dir, player);
            }

            TickVisualAnimation();
        }

        private bool TryHandleNumericHotkey(BattleDirector dir, CombatBrain player)
        {
            int idx = -1;
            if (Input.GetKeyDown(KeyCode.Alpha1)) idx = 0;
            else if (Input.GetKeyDown(KeyCode.Alpha2)) idx = 1;
            else if (Input.GetKeyDown(KeyCode.Alpha3)) idx = 2;
            else if (Input.GetKeyDown(KeyCode.Alpha4)) idx = 3;
            else if (Input.GetKeyDown(KeyCode.Alpha5)) idx = 4;
            else if (Input.GetKeyDown(KeyCode.Alpha6)) idx = 5;

            if (idx < 0 || idx >= activeSectors.Count) return false;
            RadialSectorDef sec = activeSectors[idx];
            if (!sec.Enabled) return true;

            if (sec.ActionId == RadialActionId.EnemyOpenSurrenderSubmenu)
            {
                activeSubmenu = RadialSubmenuKind.SurrenderDialogue;
                virtualCursor = Vector2.zero;
                hoveredIndex = -1;
                RefreshWheelFromCurrentState(dir, player);
                return true;
            }
            if (sec.ActionId == RadialActionId.SubmenuBack)
            {
                activeSubmenu = RadialSubmenuKind.None;
                virtualCursor = Vector2.zero;
                hoveredIndex = -1;
                RefreshWheelFromCurrentState(dir, player);
                return true;
            }
            if (sec.ActionId == RadialActionId.ToggleNextPage)
            {
                FlipPage(dir, player, +1);
                return true;
            }
            if (sec.ActionId == RadialActionId.SwitchToEnvironment)
            {
                SwitchToEnvironmentContext(dir, player);
                return true;
            }
            if (sec.RequiresHoldConfirm)
            {
                // Require 2nd press on numeric hotkey or hovering + holding for dangerous actions like Release!
                if (holdConfirmSector == idx && holdConfirmElapsed >= 0.05f)
                {
                    cancelledThisHold = true;
                    ExecuteResolvedAction(sec.ActionId);
                    ForceClose(execute: false);
                    return true;
                }
                holdConfirmSector = idx;
                holdConfirmElapsed = 0.25f;
                centerHintText.text = Loc("Нажмите ещё раз или удерживайте на секторе для подтверждения!", "Press again or hold on sector to confirm!");
                return true;
            }

            cancelledThisHold = true;
            ExecuteResolvedAction(sec.ActionId);
            ForceClose(execute: false);
            return true;
        }

        private void FlipPage(BattleDirector dir, CombatBrain player, int delta)
        {
            int pages = RadialInteractionModel.GetPageCount(activeContext, activeSubmenu);
            if (pages <= 1) return;
            activePage = (activePage + delta + pages) % pages;
            holdConfirmElapsed = 0f;
            holdConfirmSector = -1;
            RefreshWheelFromCurrentState(dir, player);
            try { UISound.Click(); } catch (Exception ex) { ModDiagnostics.LogCaught("ContextualRadialMenu.FlipPage", ex); }
        }

        private void OpenForCurrentContext(BattleDirector dir, CombatBrain player)
        {
            TacticalCombatManager.Instance?.ClosePowMenu();
            TacticalCombatManager.Instance?.CloseSquadMenu();

            ScanVisibleCandidates(dir, player);
            candidateIndex = 0;
            virtualCursor = Vector2.zero;
            totalCursorMove = 0f;
            hoveredIndex = -1;
            isOpen = true;

            ApplySelectedCandidate(dir, player);

            if (wheelContainer != null) wheelContainer.gameObject.SetActive(true);
            BeginSlowMoIfAllowed();
        }


        private void TickOpenMenu(BattleDirector dir, CombatBrain player)
        {
            float dx = Input.GetAxisRaw("Mouse X") * MouseSensitivityPx;
            float dy = Input.GetAxisRaw("Mouse Y") * MouseSensitivityPx;

            // Optional Gamepad stick input (cached axis probe -> zero exceptions!)
            ReadGamepadStick(out float gx, out float gy);
            if (Mathf.Abs(gx) > 0.22f || Mathf.Abs(gy) > 0.22f)
            {
                virtualCursor.x = gx * 115f;
                virtualCursor.y = gy * 115f;
                totalCursorMove += 40f;
            }
            else if (Mathf.Abs(dx) > 0.001f || Mathf.Abs(dy) > 0.001f)
            {
                virtualCursor.x += dx;
                virtualCursor.y += dy;
                totalCursorMove += Mathf.Sqrt(dx * dx + dy * dy);
                float vx = virtualCursor.x;
                float vy = virtualCursor.y;
                RadialInteractionModel.ClampCursor(ref vx, ref vy);
                virtualCursor.x = vx;
                virtualCursor.y = vy;
            }

            int count = Math.Min(activeSectors.Count, MaxSectorSlots);
            int newHover = RadialInteractionModel.SelectSectorIndex(virtualCursor.x, virtualCursor.y, count);
            if (newHover != hoveredIndex)
            {
                hoveredIndex = newHover;
                holdConfirmElapsed = 0f;
                holdConfirmSector = -1;
                if (hoveredIndex >= 0 && hoveredIndex < activeSectors.Count)
                {
                    RadialSectorDef s = activeSectors[hoveredIndex];
                    centerHintText.text = s.Enabled ? s.Hint : $"{s.Hint} ({Loc("недоступно", "unavailable")})";
                    try { UISound.Click(); } catch (Exception ex) { ModDiagnostics.LogCaught("ContextualRadialMenu.HoverClick", ex); }
                }
                else
                {
                    centerHintText.text = Loc("Двигайте мышь • Отпустите Y • ПКМ отмена", "Move mouse • Release Y • RMB cancel");
                }
            }

            // Hold-confirmation progress for dangerous actions (e.g. PowRelease: hover for 0.85s to execute safely!)
            if (hoveredIndex >= 0 && hoveredIndex < activeSectors.Count && activeSectors[hoveredIndex].Enabled && activeSectors[hoveredIndex].RequiresHoldConfirm)
            {
                float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                holdConfirmSector = hoveredIndex;
                holdConfirmElapsed += dt;
                float req = Mathf.Max(0.25f, activeSectors[hoveredIndex].HoldDurationSec);
                float p01 = Mathf.Clamp01(holdConfirmElapsed / req);
                if (slotViews[hoveredIndex].HoldFill != null) slotViews[hoveredIndex].HoldFill.fillAmount = p01;
                centerHintText.text = Loc($"Удерживайте для подтверждения... {Mathf.RoundToInt(p01 * 100f)}%", $"Hold to confirm... {Mathf.RoundToInt(p01 * 100f)}%");
                if (holdConfirmElapsed >= req)
                {
                    RadialActionId confirmed = activeSectors[hoveredIndex].ActionId;
                    cancelledThisHold = true;
                    ExecuteResolvedAction(confirmed);
                    ForceClose(execute: false);
                    return;
                }
            }
            else if (holdConfirmSector >= 0 && holdConfirmSector < MaxSectorSlots)
            {
                if (slotViews[holdConfirmSector].HoldFill != null) slotViews[holdConfirmSector].HoldFill.fillAmount = 0f;
                holdConfirmElapsed = 0f;
                holdConfirmSector = -1;
            }

            // Optional smooth slow-mo lerp while open
            bool slowMoEnabled = ModConfig.EnableRadialSlowMo == null || ModConfig.EnableRadialSlowMo.Value;
            if (slowMoActive && slowMoEnabled && !GameMenu.Blocking && Time.timeScale > 0.01f)
            {
                float targetScale = RadialInteractionModel.ComputeSlowMoScale(
                    ModConfig.RadialSlowMoScale != null ? ModConfig.RadialSlowMoScale.Value : 0.10f,
                    savedTimeScale,
                    false);
                float next = Mathf.Lerp(Time.timeScale, targetScale, Mathf.Clamp01(ModCameraUtil.SafeClampDt(Time.unscaledDeltaTime) * 14f));
                Time.timeScale = next;
                Time.fixedDeltaTime = savedFixedDelta * Mathf.Max(0.15f, next);
            }
        }

        private void ReadGamepadStick(out float gx, out float gy)
        {
            gx = 0f;
            gy = 0f;
            if (!gamepadProbed)
            {
                gamepadProbed = true;
                string[] candX = { "RightStickX", "JoyX", "Axis4" };
                string[] candY = { "RightStickY", "JoyY", "Axis5" };
                for (int i = 0; i < candX.Length; i++)
                {
                    try
                    {
                        Input.GetAxisRaw(candX[i]);
                        Input.GetAxisRaw(candY[i]);
                        gamepadAxisX = candX[i];
                        gamepadAxisY = candY[i];
                        break;
                    }
                    catch (ArgumentException)
                    {
                        gamepadAxisX = null;
                        gamepadAxisY = null;
                    }
                }
            }
            if (!string.IsNullOrEmpty(gamepadAxisX))
            {
                gx = Input.GetAxisRaw(gamepadAxisX);
                gy = -Input.GetAxisRaw(gamepadAxisY);
            }
        }

        private void SwitchToEnvironmentContext(BattleDirector dir, CombatBrain player)
        {
            activeContext = RadialContextKind.Environment;
            activeSubmenu = RadialSubmenuKind.None;
            activePage = 0;
            targetBrain = null;
            targetVehicle = null;
            targetDoor = null;
            targetWeapon = null;
            targetDistance = 0f;
            virtualCursor = Vector2.zero;
            hoveredIndex = -1;
            holdConfirmElapsed = 0f;
            holdConfirmSector = -1;
            RefreshWheelFromCurrentState(dir, player);
            try { UISound.Click(); } catch (Exception ex) { ModDiagnostics.LogCaught("ContextualRadialMenu.SwitchEnv", ex); }
        }

        private RadialActionId GetConfiguredQuickTap(RadialContextKind kind)
        {
            RadialActionId def = RadialInteractionModel.GetQuickTapAction(kind);
            switch (kind)
            {
                case RadialContextKind.ArmedEnemy:
                {
                    RadialActionId ovr = RadialInteractionModel.ParseActionIdOrDefault(ModConfig.RadialQuickTapEnemy?.Value, RadialActionId.None);
                    return RadialInteractionModel.GetEffectiveQuickTapAction(kind, targetDistance, ovr);
                }
                case RadialContextKind.Prisoner:
                    return RadialInteractionModel.ParseActionIdOrDefault(ModConfig.RadialQuickTapPrisoner?.Value, def);
                case RadialContextKind.Ally:
                    return RadialInteractionModel.ParseActionIdOrDefault(ModConfig.RadialQuickTapAlly?.Value, def);
                case RadialContextKind.Door:
                    return RadialInteractionModel.ParseActionIdOrDefault(ModConfig.RadialQuickTapDoor?.Value, def);
                case RadialContextKind.Environment:
                    return RadialInteractionModel.ParseActionIdOrDefault(ModConfig.RadialQuickTapEnvironment?.Value, def);
                default:
                    return def;
            }
        }

        private void ForceClose(bool execute, float holdDuration = 0f)
        {
            if (!isOpen)
            {
                RestoreTimeScaleImmediate();
                return;
            }

            RadialActionId actionToRun = RadialActionId.None;
            if (execute)
            {
                RadialReleaseResult rel = RadialInteractionModel.EvaluateReleaseAction(
                    holdDuration,
                    virtualCursor.x,
                    virtualCursor.y,
                    totalCursorMove,
                    activeSectors,
                    activeContext,
                    GetConfiguredQuickTap(activeContext));
                actionToRun = rel.ActionId;

                // Releasing on "Surrender..." opens the surrender dialogue (or runs standard demand on fast flick!)
                if (actionToRun == RadialActionId.EnemyOpenSurrenderSubmenu)
                {
                    if (rel.WasFlick)
                    {
                        actionToRun = RadialActionId.EnemyDemandSurrender;
                    }
                    else
                    {
                        BattleDirector dir = BattleDirector.Instance;
                        if (dir != null && dir.Possessed != null)
                        {
                            // Keep wheel open on the 4-option surrender submenu until user picks a line or presses RMB!
                            activeSubmenu = RadialSubmenuKind.SurrenderDialogue;
                            virtualCursor = Vector2.zero;
                            hoveredIndex = -1;
                            RefreshWheelFromCurrentState(dir, dir.Possessed);
                            return;
                        }
                    }
                }
                else if (actionToRun == RadialActionId.SwitchToEnvironment)
                {
                    BattleDirector dir = BattleDirector.Instance;
                    if (dir != null && dir.Possessed != null)
                    {
                        SwitchToEnvironmentContext(dir, dir.Possessed);
                        return;
                    }
                    actionToRun = RadialActionId.None;
                }
                else if (actionToRun == RadialActionId.ToggleNextPage || actionToRun == RadialActionId.SubmenuBack)
                {
                    actionToRun = RadialActionId.None;
                }
            }

            isOpen = false;
            hoveredIndex = -1;
            holdConfirmElapsed = 0f;
            holdConfirmSector = -1;
            activeSubmenu = RadialSubmenuKind.None;
            RestoreTimeScaleImmediate();

            if (actionToRun != RadialActionId.None)
            {
                ExecuteResolvedAction(actionToRun);
            }
        }

        private void ExecuteResolvedAction(RadialActionId actionToRun)
        {
            LastActionFrame = Time.frameCount;
            try { ExecuteAction(actionToRun); }
            catch (Exception ex) { ModDiagnostics.LogCaught("ContextualRadialMenu.ExecuteAction", ex); }
        }

        private void BeginSlowMoIfAllowed()
        {
            if (slowMoActive) return;
            if (ModConfig.EnableRadialSlowMo != null && !ModConfig.EnableRadialSlowMo.Value) return;
            if (GameMenu.Blocking || Time.timeScale <= 0.05f) return;
            float desired = ModConfig.RadialSlowMoScale != null ? ModConfig.RadialSlowMoScale.Value : 0.10f;
            if (desired >= 0.98f) return;

            savedTimeScale = Time.timeScale;
            savedFixedDelta = Time.fixedDeltaTime > 0.001f ? Time.fixedDeltaTime : 0.02f;
            slowMoActive = true;
        }

        private void RestoreTimeScaleImmediate()
        {
            if (!slowMoActive) return;
            slowMoActive = false;
            if (!GameMenu.Blocking)
            {
                Time.timeScale = savedTimeScale > 0.05f ? savedTimeScale : 1f;
                Time.fixedDeltaTime = savedFixedDelta > 0.001f ? savedFixedDelta : 0.02f;
            }
        }
    }
}
