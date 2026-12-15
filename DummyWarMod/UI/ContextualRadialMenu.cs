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
    public sealed class ContextualRadialMenu : MonoBehaviour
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
            GroundWeapon = 3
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
                keyHeld = false;
                return;
            }

            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive
                || dir.Possessed.Captive != CombatBrain.Captivity.None)
            {
                if (isOpen) ForceClose(execute: false);
                CancelTimedPowAction();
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
            else if (keyHeld && !held)
            {
                keyHeld = false;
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

        private void ApplySelectedCandidate(BattleDirector dir, CombatBrain player)
        {
            targetBrain = null;
            targetVehicle = null;
            targetDoor = null;
            targetWeapon = null;
            targetDistance = 0f;

            if (player.Body != null && player.Body.Vehicle != null)
            {
                targetVehicle = player.Body.Vehicle;
                activeContext = RadialContextKind.Vehicle;
            }
            else if (candidates.Count > 0 && candidateIndex >= 0 && candidateIndex < candidates.Count)
            {
                TargetCandidate c = candidates[candidateIndex];
                targetDistance = c.Distance;
                switch (c.Type)
                {
                    case CandidateType.Actor:
                        targetBrain = c.Brain;
                        if (c.Brain.Captive != CombatBrain.Captivity.None) activeContext = RadialContextKind.Prisoner;
                        else if (c.Brain.Team != player.Team) activeContext = RadialContextKind.ArmedEnemy;
                        else activeContext = RadialContextKind.Ally;
                        break;
                    case CandidateType.Vehicle:
                        targetVehicle = c.Vehicle;
                        activeContext = RadialContextKind.Vehicle;
                        break;
                    case CandidateType.Door:
                        targetDoor = c.DoorObj;
                        activeContext = RadialContextKind.Door;
                        break;
                    case CandidateType.GroundWeapon:
                        targetWeapon = c.Weapon;
                        activeContext = RadialContextKind.GroundWeapon;
                        break;
                }
            }
            else
            {
                activeContext = RadialContextKind.Environment;
            }

            RefreshWheelFromCurrentState(dir, player);
        }

        private void RefreshWheelFromCurrentState(BattleDirector dir, CombatBrain player)
        {
            RadialContextState ctxState = BuildCurrentContextState(player, out string targetTitle, out string targetSub);
            activeSectors = RadialInteractionModel.BuildSectors(in ctxState);

            centerBadgeText.text = RadialInteractionModel.ContextBadge(activeContext, ctxState.Language, activeSubmenu);
            centerBadgeText.color = AccentColor(ContextAccent(activeContext));
            centerTargetText.text = targetTitle;
            centerHintText.text = targetSub;

            int pages = RadialInteractionModel.GetPageCount(activeContext, activeSubmenu);
            string footer = "";
            if (activeSubmenu == RadialSubmenuKind.SurrenderDialogue)
            {
                footer = Loc("1-4 выбор • ПКМ назад", "1-4 pick • RMB back");
            }
            else
            {
                if (candidates.Count >= 2)
                    footer = Loc($"Цель {candidateIndex + 1}/{candidates.Count} [Колесо]", $"Target {candidateIndex + 1}/{candidates.Count} [Scroll]");
                if (pages > 1)
                {
                    string pg = Loc($"Стр.{activePage + 1}/{pages} [Tab]", $"P.{activePage + 1}/{pages} [Tab]");
                    footer = footer.Length > 0 ? (footer + " · " + pg) : (pg + Loc(" / Колесо", " / Scroll"));
                }
                if (footer.Length == 0)
                    footer = Loc("1-6 · Флик · ПКМ отмена", "1-6 · Flick · RMB cancel");
            }
            if (centerFooterText != null) centerFooterText.text = footer;

            int count = Math.Min(activeSectors.Count, MaxSectorSlots);
            for (int i = 0; i < MaxSectorSlots; i++)
            {
                SectorSlotView view = slotViews[i];
                if (i >= count)
                {
                    view.Root.gameObject.SetActive(false);
                    continue;
                }

                RadialSectorDef sec = activeSectors[i];
                view.Root.gameObject.SetActive(true);
                RadialInteractionModel.ComputeSectorPosition(i, count, WheelRadiusPx, out float sx, out float sy);
                view.Root.anchoredPosition = new Vector2(sx, sy);
                view.CurrentScale = 1f;
                view.Root.localScale = Vector3.one;

                if (view.KeyBadge != null) view.KeyBadge.text = (i + 1).ToString();
                view.IconText.text = sec.Icon;
                view.LabelText.text = sec.Label;
                view.HintText.text = sec.Hint;
                if (view.HoldFill != null) view.HoldFill.fillAmount = 0f;

                Color acc = AccentColor(sec.Accent);
                view.AccentBar.color = sec.Enabled ? acc : TacticalTheme.BorderHairline;
                view.IconText.color = sec.Enabled ? acc : TacticalTheme.TextMuted;
                view.LabelText.color = sec.Enabled ? TacticalTheme.TextPrimary : TacticalTheme.TextMuted;
                view.HintText.color = sec.Enabled ? TacticalTheme.TextSecondary : TacticalTheme.TextMuted;
                view.Bg.color = sec.Enabled ? TacticalTheme.BgPanel : TacticalTheme.BgPanelSoft;
                if (view.Border != null) view.Border.color = sec.Enabled ? TacticalTheme.BorderSubtle : TacticalTheme.BorderHairline;
            }
        }

        private RadialContextState BuildCurrentContextState(CombatBrain player, out string title, out string subtitle)
        {
            RadialLanguage lang = ActiveLang;
            bool playerArmed = player.Body != null && player.Body.Armed && player.Body.Rifle != null;
            bool playerHasAmmo = playerArmed && !player.Body.Rifle.Empty;
            bool playerInVeh = player.Body != null && player.Body.Vehicle != null;
            bool playerWounded = player.Severity > 0.08f;
            bool hasFlash = FlashbangSystem.Instance != null
                && (FlashbangSystem.PlayerFlashbangs > 0 || PlayerSandboxController.InfiniteAmmoEnabled);

            var st = new RadialContextState
            {
                Kind = activeContext,
                Submenu = activeSubmenu,
                Language = lang,
                PageIndex = activePage,
                PlayerArmed = playerArmed,
                PlayerHasAmmo = playerHasAmmo,
                PlayerInVehicle = playerInVeh,
                PlayerWounded = playerWounded,
                HasFlashbang = hasFlash
            };

            switch (activeContext)
            {
                case RadialContextKind.Prisoner:
                {
                    SoldierTacticalState tst = targetBrain != null ? TacticalCombatManager.Instance?.GetState(targetBrain) : null;
                    st.TargetWounded = targetBrain != null && targetBrain.Severity > 0.10f;
                    st.TargetDisarmed = tst != null && tst.CompletelyDisarmed;
                    st.TargetBound = tst != null && tst.HandsBound;
                    st.TargetInterrogated = tst != null && tst.Interrogated;
                    st.TargetTreated = tst != null && tst.TreatedByCaptor;
                    st.NearbyPrisonerCount = CountNearbyPrisoners(player, 16f);
                    title = targetBrain != null ? $"{targetBrain.name} ({targetDistance:0.0} м)" : Loc("Пленный", "Prisoner");
                    string tags = (st.TargetDisarmed ? Loc("Обыскан", "Searched") : Loc("⚠ Не обыскан", "⚠ Unsearched"))
                        + (st.TargetBound ? Loc(" · Связан", " · Bound") : "")
                        + (st.TargetWounded ? Loc(" · Ранен", " · Wounded") : "");
                    subtitle = tags;
                    break;
                }
                case RadialContextKind.ArmedEnemy:
                {
                    st.TargetArmed = targetBrain != null && targetBrain.Body != null && targetBrain.Body.Armed;
                    title = targetBrain != null ? $"{targetBrain.name} ({targetDistance:0.0} м)" : Loc("Противник", "Hostile");
                    subtitle = activeSubmenu == RadialSubmenuKind.SurrenderDialogue
                        ? Loc("Выберите реплику требования сдачи", "Choose surrender callout")
                        : Loc("Противник в прицеле • [1] Диалог сдачи", "Hostile in sight • [1] Surrender dialogue");
                    break;
                }
                case RadialContextKind.Ally:
                {
                    st.TargetWounded = targetBrain != null && targetBrain.Severity > 0.10f;
                    title = targetBrain != null ? $"{targetBrain.name} ({targetDistance:0.0} м)" : Loc("Союзник", "Ally");
                    subtitle = activePage == 0
                        ? Loc("Личный приказ бойцу • [Tab] Весь отряд", "Direct order to unit • [Tab] Whole squad")
                        : Loc("Команды всему отряду • [Tab] Личный приказ", "Squad-wide orders • [Tab] Single unit");
                    break;
                }
                case RadialContextKind.Door:
                {
                    st.DoorIsOpen = targetDoor != null && openedDoorIds.Contains(targetDoor.GetInstanceID());
                    title = Loc($"Дверь ({targetDistance:0.0} м)", $"Door ({targetDistance:0.0} m)");
                    subtitle = st.DoorIsOpen ? Loc("Открыта • Выберите действие", "Open • Choose action") : Loc("Закрыта • Проверить / Выбить / Флешка", "Closed • Check / Breach / Flash");
                    break;
                }
                case RadialContextKind.Vehicle:
                {
                    st.VehicleFlipped = targetVehicle != null && !targetVehicle.Upright;
                    title = targetVehicle != null && !string.IsNullOrEmpty(targetVehicle.Kind) ? targetVehicle.Kind : Loc("Техника", "Vehicle");
                    subtitle = playerInVeh ? Loc("Вы внутри техники", "Inside vehicle") : $"{targetDistance:0.0} м";
                    break;
                }
                case RadialContextKind.GroundWeapon:
                {
                    st.CanScavengeAmmo = CanScavengeFrom(player, targetWeapon);
                    title = targetWeapon != null && targetWeapon.Def != null ? targetWeapon.Def.Name : Loc("Оружие", "Weapon");
                    subtitle = targetWeapon != null && targetWeapon.Def != null ? $"{targetWeapon.Def.Caliber} • {targetDistance:0.0} м" : "";
                    break;
                }
                default:
                {
                    title = Loc("Тактика и отряд", "Squad & Tactics");
                    subtitle = activePage == 0
                        ? Loc("Быстрые приказы · Крик за укрытие · [Tab] Ещё", "Quick tactics · Blind shout · [Tab] More")
                        : Loc("Стр. 2: Медик · Ракета · Патроны · Погода", "Page 2: Medic · Flare · Ammo · Weather");
                    break;
                }
            }
            return st;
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

        private void TickVisualAnimation()
        {
            if (wheelContainer == null || group == null) return;

            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            float targetAnim = isOpen ? 1f : 0f;
            float speed = isOpen ? 16f : 18f;
            openAnim = Mathf.MoveTowards(openAnim, targetAnim, dt * speed);

            if (openAnim <= 0.001f && !isOpen)
            {
                if (wheelContainer.gameObject.activeSelf)
                    wheelContainer.gameObject.SetActive(false);
                return;
            }

            float inv = 1f - openAnim;
            float eased = 1f - inv * inv * inv;
            group.alpha = eased;
            float s = 0.86f + 0.14f * eased;
            wheelContainer.localScale = new Vector3(s, s, 1f);

            if (cursorDotImage != null)
            {
                cursorDotImage.rectTransform.anchoredPosition = virtualCursor;
                cursorDotImage.color = hoveredIndex >= 0 && hoveredIndex < activeSectors.Count
                    ? AccentColor(activeSectors[hoveredIndex].Accent)
                    : new Color(0.85f, 0.90f, 0.96f, 0.72f);
            }

            if (pointerImage != null)
            {
                float mag = virtualCursor.magnitude;
                bool showPtr = mag > 14f;
                pointerImage.enabled = showPtr;
                if (showPtr)
                {
                    float angDeg = Mathf.Atan2(virtualCursor.y, virtualCursor.x) * (180f / 3.14159265f) - 90f;
                    pointerImage.rectTransform.localEulerAngles = new Vector3(0f, 0f, angDeg);
                    Vector2 dir = virtualCursor / mag;
                    pointerImage.rectTransform.anchoredPosition = dir * 94f;
                    pointerImage.color = hoveredIndex >= 0 && hoveredIndex < activeSectors.Count
                        ? AccentColor(activeSectors[hoveredIndex].Accent)
                        : new Color(0.75f, 0.82f, 0.90f, 0.65f);
                }
            }

            int count = Math.Min(activeSectors.Count, MaxSectorSlots);
            for (int i = 0; i < count; i++)
            {
                SectorSlotView view = slotViews[i];
                bool hot = i == hoveredIndex && activeSectors[i].Enabled;
                float wantScale = hot ? 1.09f : 1.0f;
                view.CurrentScale = Mathf.Lerp(view.CurrentScale, wantScale, Mathf.Clamp01(dt * 18f));
                view.Root.localScale = new Vector3(view.CurrentScale, view.CurrentScale, 1f);

                Color wantBg = hot
                    ? TacticalTheme.BgSelected
                    : (activeSectors[i].Enabled ? TacticalTheme.BgPanel : TacticalTheme.BgPanelSoft);
                view.Bg.color = Color.Lerp(view.Bg.color, wantBg, Mathf.Clamp01(dt * 18f));
                if (view.Border != null)
                {
                    Color wantBorder = hot ? AccentColor(activeSectors[i].Accent) : TacticalTheme.BorderSubtle;
                    view.Border.color = Color.Lerp(view.Border.color, wantBorder, Mathf.Clamp01(dt * 18f));
                }
            }
        }

        private RadialActionId GetConfiguredQuickTap(RadialContextKind kind)
        {
            RadialActionId def = RadialInteractionModel.GetQuickTapAction(kind);
            switch (kind)
            {
                case RadialContextKind.ArmedEnemy:
                    return RadialInteractionModel.ParseActionIdOrDefault(ModConfig.RadialQuickTapEnemy?.Value, def);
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

        // =========================================================================
        //  TIMED CLOSE-RANGE PRISONER INTERACTIONS (Bind Hands 2.4s / Interrogate 1.6s)
        // =========================================================================
        private void BeginTimedPowAction(TimedPowActionKind kind, CombatBrain target, float durationSec)
        {
            if (target == null || !target.Alive || target.Captive == CombatBrain.Captivity.None) return;
            timedKind = kind;
            timedTarget = target;
            timedElapsed = 0f;
            timedDuration = Mathf.Max(0.4f, durationSec);
        }

        private void CancelTimedPowAction()
        {
            timedKind = TimedPowActionKind.None;
            timedTarget = null;
            timedElapsed = 0f;
            timedDuration = 0f;
        }

        private void TickTimedPowAction(CombatBrain player)
        {
            if (timedKind == TimedPowActionKind.None) return;
            if (timedTarget == null || !timedTarget.Alive || timedTarget.Captive == CombatBrain.Captivity.None)
            {
                CancelTimedPowAction();
                return;
            }
            float dist = Vector3.Distance(TacticalCombatManager.SafePos(player), TacticalCombatManager.SafePos(timedTarget));
            if (dist > 3.8f || Input.GetKeyDown(KeyCode.Escape))
            {
                BattleDirector.Instance?.Notice?.Invoke(Loc("Действие прервано (слишком далеко от пленного)", "Action cancelled (too far from prisoner)"));
                CancelTimedPowAction();
                return;
            }

            timedElapsed += Time.deltaTime;
            if (timedElapsed >= timedDuration)
            {
                CombatBrain doneTarget = timedTarget;
                TimedPowActionKind doneKind = timedKind;
                CancelTimedPowAction();
                if (doneKind == TimedPowActionKind.BindHands)
                    TacticalCombatManager.Instance?.ExecutePowAction(doneTarget, PowAction.BindHands);
                else if (doneKind == TimedPowActionKind.Interrogate)
                    TacticalCombatManager.Instance?.ExecutePowAction(doneTarget, PowAction.Interrogate);
            }
        }

        // =========================================================================
        //  LOS-VERIFIED MULTI-TARGET CONTEXT DETECTION
        // =========================================================================
        private static bool HasClearLineOfSight(Vector3 eye, Vector3 targetPos)
        {
            Vector3 diff = targetPos - eye;
            float dist = diff.magnitude;
            if (dist <= 0.65f) return true;
            return !Physics.Raycast(eye + (diff / dist) * 0.25f, diff / dist, dist - 0.45f, LosObstacleMask, QueryTriggerInteraction.Ignore);
        }

        private static bool LooksLikeDoor(GameObject go)
        {
            if (go == null) return false;
            string low = go.name.ToLowerInvariant();
            return low.Contains("door") || low.Contains("двер") || low.Contains("gate") || low.Contains("plank");
        }

        private void ScanVisibleCandidates(BattleDirector dir, CombatBrain player)
        {
            candidates.Clear();

            Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
            Vector3 camPos = cam != null ? cam.transform.position : TacticalCombatManager.SafePos(player) + Vector3.up * 1.5f;
            Vector3 camFwd = cam != null ? cam.transform.forward : player.transform.forward;
            Vector3 playerPos = TacticalCombatManager.SafePos(player);

            // Compute aimed world point & check for Door directly ahead (<= 3.2m)
            if (Physics.Raycast(camPos + camFwd * 0.35f, camFwd, out RaycastHit aimHit, 95f, LosObstacleMask, QueryTriggerInteraction.Ignore))
            {
                targetAimPoint = aimHit.point;
                if (aimHit.distance <= 3.2f && aimHit.collider != null && LooksLikeDoor(aimHit.collider.gameObject))
                {
                    candidates.Add(new TargetCandidate
                    {
                        Type = CandidateType.Door,
                        DoorObj = aimHit.collider.gameObject,
                        Distance = aimHit.distance,
                        Score = RadialInteractionModel.ScoreTargetCandidate(0f, aimHit.distance, isPrisoner: false, isDoor: true),
                        WorldPos = aimHit.point
                    });
                }
            }
            else
            {
                targetAimPoint = playerPos + new Vector3(camFwd.x, 0f, camFwd.z).normalized * 18f;
            }

            // 1. Visible actors (Prisoner / ArmedEnemy / Ally) — STRICT LOS check so walls NEVER leak targets!
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain c = all[i];
                if (c == null || c == player || !c.Alive) continue;
                Vector3 basePos = TacticalCombatManager.SafePos(c);
                Vector3 chestPos = basePos + Vector3.up * 1.05f;
                Vector3 headPos = basePos + Vector3.up * 1.52f;
                Vector3 toC = chestPos - camPos;
                float dist = toC.magnitude;
                if (dist < 0.4f || dist > 24f) continue;

                float ang = Vector3.Angle(camFwd, toC / dist);
                float maxAng = c.Team != player.Team ? 24f : 22f;
                if (ang > maxAng) continue;

                // Two-ray LOS check (chest or head must be genuinely visible!)
                if (!HasClearLineOfSight(camPos, chestPos) && !HasClearLineOfSight(camPos, headPos))
                    continue;

                bool isPow = c.Captive != CombatBrain.Captivity.None;
                float score = RadialInteractionModel.ScoreTargetCandidate(ang, dist, isPow);
                candidates.Add(new TargetCandidate
                {
                    Type = CandidateType.Actor,
                    Brain = c,
                    Distance = dist,
                    Score = score,
                    WorldPos = headPos
                });
            }

            // 2. Ground weapon (only if very close <= 3.4m)
            CarriedRifle hoveredWpn = WeaponDropPickupSystem.Instance != null ? WeaponDropPickupSystem.Instance.HoveredWeapon : null;
            if (hoveredWpn != null && hoveredWpn.Def != null && !hoveredWpn.Held)
            {
                float wDist = Vector3.Distance(playerPos, hoveredWpn.transform.position);
                if (wDist <= 3.4f)
                {
                    Vector3 toW = hoveredWpn.transform.position - camPos;
                    float wAng = toW.sqrMagnitude > 0.01f ? Vector3.Angle(camFwd, toW.normalized) : 0f;
                    candidates.Add(new TargetCandidate
                    {
                        Type = CandidateType.GroundWeapon,
                        Weapon = hoveredWpn,
                        Distance = wDist,
                        Score = RadialInteractionModel.ScoreTargetCandidate(wAng, wDist, isPrisoner: false) - 1.5f,
                        WorldPos = hoveredWpn.transform.position
                    });
                }
            }

            // 3. Nearby visible Vehicle (<= 9.5m)
            var vehicles = Vehicle.All;
            if (vehicles != null)
            {
                for (int i = 0; i < vehicles.Count; i++)
                {
                    Vehicle v = vehicles[i];
                    if (v == null) continue;
                    Vector3 vPos = v.Body != null ? v.Body.position : v.transform.position;
                    Vector3 toV = vPos - camPos;
                    float dist = toV.magnitude;
                    if (dist > 9.5f || dist < 0.5f) continue;
                    float ang = Vector3.Angle(camFwd, toV / dist);
                    if (ang > 30f) continue;
                    if (!HasClearLineOfSight(camPos, vPos + Vector3.up * 1.1f)) continue;
                    candidates.Add(new TargetCandidate
                    {
                        Type = CandidateType.Vehicle,
                        Vehicle = v,
                        Distance = dist,
                        Score = RadialInteractionModel.ScoreTargetCandidate(ang, dist, isPrisoner: false),
                        WorldPos = vPos + Vector3.up * 1.5f
                    });
                }
            }

            candidates.Sort((a, b) => a.Score.CompareTo(b.Score));
            if (candidates.Count > 6) candidates.RemoveRange(6, candidates.Count - 6);
        }

        private static int CountNearbyPrisoners(CombatBrain player, float radius)
        {
            if (player == null) return 0;
            Vector3 pPos = TacticalCombatManager.SafePos(player);
            int n = 0;
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain c = all[i];
                if (c == null || !c.Alive || c.Team == player.Team || c.Captive == CombatBrain.Captivity.None) continue;
                if (Vector3.Distance(pPos, TacticalCombatManager.SafePos(c)) <= radius) n++;
            }
            return n;
        }

        private static bool CanScavengeFrom(CombatBrain player, CarriedRifle groundGun)
        {
            if (player == null || groundGun == null || groundGun.Def == null) return false;
            if (groundGun.Rounds <= 0) return false;
            CarriedRifle held = player.Body != null ? player.Body.Rifle : null;
            if (held == null || held.Def == null) return false;
            return string.Equals(held.Def.Caliber, groundGun.Def.Caliber, StringComparison.OrdinalIgnoreCase);
        }

        // =========================================================================
        //  ACTION EXECUTION
        // =========================================================================
        private void ExecuteAction(RadialActionId action)
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Possessed == null || !dir.Possessed.Alive) return;
            CombatBrain player = dir.Possessed;
            TacticalCombatManager tac = TacticalCombatManager.Instance;

            switch (action)
            {
                // --- Prisoner (strongly typed PowAction enum!) ---
                case RadialActionId.PowFollow:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.Follow);
                    break;
                case RadialActionId.PowKneel:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.Kneel);
                    break;
                case RadialActionId.PowProne:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.Prone);
                    break;
                case RadialActionId.PowDisarm:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.Disarm);
                    break;
                case RadialActionId.PowToRear:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.ToRear);
                    break;
                case RadialActionId.PowRelease:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.Release);
                    break;
                case RadialActionId.PowInterrogate:
                    if (targetBrain != null)
                    {
                        float d = Vector3.Distance(TacticalCombatManager.SafePos(player), TacticalCombatManager.SafePos(targetBrain));
                        if (d <= 3.6f) BeginTimedPowAction(TimedPowActionKind.Interrogate, targetBrain, 1.6f);
                        else dir.Notice?.Invoke(Loc("Подойдите ближе (<3.5м) для допроса пленного!", "Move closer (<3.5m) to interrogate prisoner!"));
                    }
                    break;
                case RadialActionId.PowBindHands:
                    if (targetBrain != null)
                    {
                        float d = Vector3.Distance(TacticalCombatManager.SafePos(player), TacticalCombatManager.SafePos(targetBrain));
                        if (d <= 3.6f) BeginTimedPowAction(TimedPowActionKind.BindHands, targetBrain, 2.4f);
                        else dir.Notice?.Invoke(Loc("Подойдите ближе (<3.5м), чтобы связать руки!", "Move closer (<3.5m) to bind hands!"));
                    }
                    break;
                case RadialActionId.PowBandage:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.BandagePrisoner);
                    break;
                case RadialActionId.PowGroupAllKneel:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.GroupAllKneel);
                    break;
                case RadialActionId.PowGroupAllFollow:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, PowAction.GroupAllFollow);
                    break;

                // --- Armed Enemy & Surrender Dialogue ---
                case RadialActionId.EnemyDemandSurrender:
                    if (tac != null && targetBrain != null) tac.TryDemandSurrenderFromPlayer(targetBrain, SurrenderDemandKind.Standard);
                    break;
                case RadialActionId.SurrenderDropWeapon:
                    if (tac != null && targetBrain != null) tac.TryDemandSurrenderFromPlayer(targetBrain, SurrenderDemandKind.DropWeapon);
                    break;
                case RadialActionId.SurrenderWarningShot:
                    if (tac != null && targetBrain != null) tac.TryDemandSurrenderFromPlayer(targetBrain, SurrenderDemandKind.WarningShot);
                    break;
                case RadialActionId.SurrenderPromiseMercy:
                    if (tac != null && targetBrain != null) tac.TryDemandSurrenderFromPlayer(targetBrain, SurrenderDemandKind.PromiseMercy);
                    break;
                case RadialActionId.EnvBlindShoutSurrender:
                    tac?.TryBlindShoutSurrenderFromPlayer();
                    break;
                case RadialActionId.EnemySuppressOrder:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.SuppressPoint);
                    break;
                case RadialActionId.EnemyFlankOrder:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.FlankPoint);
                    break;
                case RadialActionId.EnemyThrowFlash:
                    FlashbangSystem.TryThrowPlayerFlashbang();
                    break;
                case RadialActionId.EnemyMortarStrike:
                    TacticalSupportSystem.Instance?.RequestSupportAtAim(RadioSupportKind.MortarStrike);
                    break;

                // --- Direct Unit Orders (single ally / fireteam) & Squad Orders ---
                case RadialActionId.AllyUnitFollow:
                    if (tac != null && targetBrain != null) tac.IssuePlayerUnitOrder(targetBrain, PlayerSquadOrderKind.FollowMe);
                    break;
                case RadialActionId.AllyUnitHold:
                    if (tac != null && targetBrain != null) tac.IssuePlayerUnitOrder(targetBrain, PlayerSquadOrderKind.HoldSector, targetAimPoint);
                    break;
                case RadialActionId.AllyUnitSuppress:
                    if (tac != null && targetBrain != null) tac.IssuePlayerUnitOrder(targetBrain, PlayerSquadOrderKind.SuppressPoint, targetAimPoint);
                    break;
                case RadialActionId.AllyFollow:
                case RadialActionId.EnvSquadFollow:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.FollowMe);
                    break;
                case RadialActionId.AllyHold:
                case RadialActionId.EnvSquadHold:
                case RadialActionId.VehSquadHold:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.HoldSector);
                    break;
                case RadialActionId.AllyTreat:
                {
                    PlayerInput inp = player.Input;
                    inp.MedicAt = Time.time;
                    player.Input = inp;
                    dir.Notice?.Invoke(Loc("Оказание помощи союзнику...", "Treating wounded ally..."));
                    break;
                }
                case RadialActionId.AllyDragBody:
                    if (PhysicalDragAndCrawlSystem.Instance != null)
                    {
                        ArenaTarget dragTgt = targetBrain != null ? targetBrain.Body : null;
                        PhysicalDragAndCrawlSystem.Instance.ToggleDrag(dragTgt);
                    }
                    break;
                case RadialActionId.AllySuppress:
                case RadialActionId.EnvSquadSuppress:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.SuppressPoint);
                    break;
                case RadialActionId.AllyFlank:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.FlankPoint);
                    break;
                case RadialActionId.AllyFreeRoam:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.FreeRoam);
                    break;

                // --- Door Context ---
                case RadialActionId.DoorOpenToggle:
                    ExecuteDoorOpenToggle(dir);
                    break;
                case RadialActionId.DoorBreachKick:
                case RadialActionId.EnvBreachDoor:
                    TacticalWeaponFeelSystem.Instance?.TryBreachDoorAhead();
                    break;
                case RadialActionId.DoorPeekCheck:
                    ExecuteDoorPeekCheck(dir, player);
                    break;
                case RadialActionId.DoorOrderBreach:
                    tac?.IssuePlayerSquadOrder(PlayerSquadOrderKind.HoldSector);
                    TacticalPingSystem.Instance?.PlacePingAtWorld(targetAimPoint + Vector3.up * 0.8f, TacticalPingKind.MoveRally, "ШТУРМ ДВЕРИ", 14f, true);
                    break;

                // --- Tactical Ping (IDEA-009) ---
                case RadialActionId.CommonPingTarget:
                    ExecuteContextPing();
                    break;

                // --- Vehicle ---
                case RadialActionId.VehEnterOrExit:
                {
                    PlayerInput inp = player.Input;
                    inp.UseAt = Time.time;
                    player.Input = inp;
                    break;
                }
                case RadialActionId.VehEnterDriver:
                {
                    PlayerInput inp = player.Input;
                    if (player.Body != null && player.Body.Vehicle != null)
                    {
                        inp.SeatTo = 0;
                        inp.SeatAt = Time.time;
                    }
                    else
                    {
                        inp.UseAt = Time.time;
                    }
                    player.Input = inp;
                    break;
                }
                case RadialActionId.VehUnstick:
                {
                    if (targetVehicle != null)
                    {
                        Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
                        Vector3 pushDir = cam != null ? cam.transform.forward : player.transform.forward;
                        pushDir.y = 0f;
                        if (pushDir.sqrMagnitude < 0.01f) pushDir = Vector3.forward;
                        targetVehicle.Unstick(pushDir.normalized);
                        dir.Notice?.Invoke(Loc("Техника вытолкнута!", "Vehicle unstuck!"));
                    }
                    break;
                }

                // --- Ground Weapon ---
                case RadialActionId.WpnPickup:
                    if (targetWeapon != null) WeaponDropPickupSystem.PickupWorldWeapon(player, targetWeapon);
                    break;
                case RadialActionId.WpnScavengeAmmo:
                    if (targetWeapon != null && WeaponDropPickupSystem.TryScavengeAmmo(player, targetWeapon, out int taken))
                    {
                        string cal = targetWeapon.Def != null ? targetWeapon.Def.Caliber : "";
                        dir.Notice?.Invoke(Loc($"Забрано боеприпасов ({cal}): +{taken} патр.", $"Scavenged ammo ({cal}): +{taken}"));
                    }
                    break;
                case RadialActionId.WpnDropHeld:
                case RadialActionId.EnvDropWeapon:
                    if (player.Body != null && player.Body.Armed && player.Body.Rifle != null)
                    {
                        CarriedRifle held = player.Body.Rifle;
                        Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
                        Vector3 fwd = cam != null ? cam.transform.forward : player.transform.forward;
                        string wName = held.Def != null ? held.Def.Name : Loc("Оружие", "Weapon");
                        if (WeaponDropPickupSystem.DropWeaponToWorld(player, held, fwd * 2.6f + Vector3.up * 0.9f, autoSwitchNext: true))
                            dir.Notice?.Invoke(Loc($"Выброшено: {wName}", $"Dropped: {wName}"));
                    }
                    break;
                case RadialActionId.WpnWorkbench:
                    ModUI.Instance?.OpenWorkbenchFromRadial();
                    break;

                // --- Self & Tactical Page 2 ---
                case RadialActionId.EnvSelfBandage:
                {
                    PlayerInput inp = player.Input;
                    inp.BandageAt = Time.time;
                    player.Input = inp;
                    dir.Notice?.Invoke(Loc("Самопомощь: перевязка...", "Self-aid: bandaging..."));
                    break;
                }
                case RadialActionId.EnvCallMedic:
                    player.CallMedic();
                    dir.Notice?.Invoke(Loc("Вызван медик!", "Medic called!"));
                    break;
                case RadialActionId.EnvCycleAmmo:
                    WeaponAmmoSystem.Instance?.CyclePlayerAmmoVariant();
                    break;
                case RadialActionId.EnvRadioFlare:
                    TacticalSupportSystem.Instance?.RequestSupportAtAim(RadioSupportKind.IlluminationFlare);
                    break;
                case RadialActionId.EnvCycleWeather:
                    DynamicWeatherAndAcousticsSystem.Instance?.CycleWeather();
                    break;
            }
        }

        private void ExecuteDoorOpenToggle(BattleDirector dir)
        {
            if (targetDoor == null) return;
            int id = targetDoor.GetInstanceID();
            bool wasOpen = openedDoorIds.Contains(id);
            float yaw = wasOpen ? -78f : 78f;
            targetDoor.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * targetDoor.transform.rotation;
            if (wasOpen) openedDoorIds.Remove(id);
            else openedDoorIds.Add(id);
            dir.Notice?.Invoke(wasOpen ? Loc("Дверь тихо закрыта", "Door closed quietly") : Loc("Дверь тихо приоткрыта", "Door opened quietly"));
        }

        private void ExecuteDoorPeekCheck(BattleDirector dir, CombatBrain player)
        {
            Vector3 probePos = targetDoor != null ? targetDoor.transform.position : targetAimPoint;
            int hostiles = 0;
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || !b.Alive || b.Team == player.Team || b.Captive != CombatBrain.Captivity.None) continue;
                if (Vector3.Distance(TacticalCombatManager.SafePos(b), probePos) <= 8.5f) hostiles++;
            }
            if (hostiles > 0)
            {
                dir.Notice?.Invoke(Loc($"Проверка двери: за дверью слышно движение ({hostiles} пр.)!", $"Door check: movement heard behind door ({hostiles} hostile)!"));
                TacticalPingSystem.Instance?.PlacePingAtWorld(probePos + Vector3.up * 1.1f, TacticalPingKind.EnemyContact, "ЗА ДВЕРЬЮ", 10f, true);
            }
            else
            {
                dir.Notice?.Invoke(Loc("Проверка двери: за дверью тихо.", "Door check: quiet behind door."));
            }
        }

        private void ExecuteContextPing()
        {
            var ping = TacticalPingSystem.Instance;
            if (ping == null) return;
            if (targetBrain != null && targetBrain.Alive)
            {
                Vector3 p = TacticalCombatManager.SafePos(targetBrain) + Vector3.up * 1.4f;
                TacticalPingKind k = targetBrain.Captive != CombatBrain.Captivity.None
                    ? TacticalPingKind.MoveRally
                    : (activeContext == RadialContextKind.ArmedEnemy ? TacticalPingKind.EnemyContact : TacticalPingKind.MedicNeeded);
                ping.PlacePingAtWorld(p, k, activeContext == RadialContextKind.Prisoner ? "ПЛЕННЫЙ" : null, 18f, true);
                return;
            }
            if (targetVehicle != null)
            {
                Vector3 vp = (targetVehicle.Body != null ? targetVehicle.Body.position : targetVehicle.transform.position) + Vector3.up * 2.0f;
                ping.PlacePingAtWorld(vp, TacticalPingKind.ArmorThreat, "ТЕХНИКА", 18f, true);
                return;
            }
            ping.PlacePingAtAim();
        }

        // =========================================================================
        //  WORLD OVERHEAD HIGHLIGHTS, STATUS ICONS, SURRENDER FEEDBACK & TIMED BAR
        // =========================================================================
        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLab.TestLabConfig.IsHeadless) return;
            if (GameMenu.Blocking || ModUI.IsAnyWindowOpen || OperatorLoadoutUI.IsOpen) return;

            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
                return;

            Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            CombatBrain player = dir.Possessed;
            Vector3 camPos = cam.transform.position;

            // 1. Highlight currently focused interaction target while Y wheel is open!
            if (isOpen)
            {
                Vector3 markerWorld = Vector3.zero;
                string markerLabel = null;
                Color markerCol = AccentColor(ContextAccent(activeContext));

                if (targetBrain != null && targetBrain.Alive)
                {
                    markerWorld = TacticalCombatManager.SafePos(targetBrain) + Vector3.up * 1.88f;
                    string mult = candidates.Count >= 2 ? $" [{candidateIndex + 1}/{candidates.Count}]" : "";
                    markerLabel = $"[Y] {Loc("ВЗАИМОДЕЙСТВИЕ", "INTERACT")} · {targetBrain.name}{mult}";
                }
                else if (targetDoor != null)
                {
                    markerWorld = targetDoor.transform.position + Vector3.up * 1.25f;
                    markerLabel = $"[Y] {Loc("ДВЕРЬ", "DOOR")}";
                }
                else if (targetVehicle != null && player.Body != null && player.Body.Vehicle == null)
                {
                    markerWorld = (targetVehicle.Body != null ? targetVehicle.Body.position : targetVehicle.transform.position) + Vector3.up * 2.2f;
                    markerLabel = $"[Y] {(string.IsNullOrEmpty(targetVehicle.Kind) ? Loc("ТЕХНИКА", "VEHICLE") : targetVehicle.Kind)}";
                }

                if (!string.IsNullOrEmpty(markerLabel))
                {
                    DrawWorldOverheadBadge(cam, markerWorld, markerLabel, markerCol, drawBrackets: true);
                }
            }

            // 2. Overhead status badges on nearby Prisoners (disarmed/bound/wounded/interrogated) & recent Surrender feedback!
            TacticalCombatManager tac = TacticalCombatManager.Instance;
            if (tac != null)
            {
                float now = Time.time;
                var all = CombatBrain.All;
                for (int i = 0; i < all.Count; i++)
                {
                    CombatBrain b = all[i];
                    if (b == null || b == player || !b.Alive) continue;
                    Vector3 bPos = TacticalCombatManager.SafePos(b);
                    float distSq = (bPos - camPos).sqrMagnitude;
                    if (distSq > 22f * 22f) continue;

                    SoldierTacticalState st = tac.GetState(b);
                    if (st == null) continue;

                    // Recent surrender demand visual feedback over enemies!
                    if (st.LastSurrenderFeedback != SurrenderFeedbackKind.None && now < st.SurrenderFeedbackUntil)
                    {
                        string fbTxt;
                        Color fbCol;
                        if (st.LastSurrenderFeedback == SurrenderFeedbackKind.RaisingHands)
                        {
                            fbTxt = Loc("ПОДНИМАЕТ РУКИ!", "RAISING HANDS!");
                            fbCol = TacticalTheme.AccentPositive;
                        }
                        else if (st.LastSurrenderFeedback == SurrenderFeedbackKind.Hesitating)
                        {
                            fbTxt = Loc("КОЛЕБЛЕТСЯ...", "HESITATING...");
                            fbCol = TacticalTheme.AccentBrass;
                        }
                        else
                        {
                            fbTxt = Loc("ОТКАЗЫВАЕТСЯ!", "REFUSES!");
                            fbCol = TacticalTheme.AccentNegative;
                        }
                        DrawWorldOverheadBadge(cam, bPos + Vector3.up * 2.08f, fbTxt, fbCol, drawBrackets: false);
                    }

                    // Prisoner overhead status icons (within 15m, visible)
                    if (b.Captive != CombatBrain.Captivity.None && b.Team != player.Team && distSq <= 15f * 15f)
                    {
                        string icons = (st.CompletelyDisarmed ? Loc("✓ОБЫСК", "✓CLEAN") : Loc("!НЕ ОБЫСКАН", "!UNSEARCHED"))
                            + (st.HandsBound ? Loc(" · СВЯЗАН", " · BOUND") : "")
                            + (b.Severity > 0.12f ? (st.TreatedByCaptor ? Loc(" · ПЕРЕВЯЗАН", " · TREATED") : Loc(" · РАНЕН", " · WOUNDED")) : "")
                            + (st.Interrogated ? Loc(" · ДОПРОШЕН", " · INTEL") : "");
                        Color icCol = st.HandsBound || st.CompletelyDisarmed ? TacticalTheme.AccentPositive : TacticalTheme.AccentBrass;
                        DrawWorldOverheadBadge(cam, bPos + Vector3.up * 1.82f, icons, icCol, drawBrackets: false);
                    }
                }
            }

            // 3. Active timed prisoner progress bar (Binding hands / Interrogation)
            if (timedKind != TimedPowActionKind.None && timedDuration > 0.05f)
            {
                float p01 = Mathf.Clamp01(timedElapsed / timedDuration);
                float bw = 320f;
                float bh = 38f;
                float bx = (Screen.width - bw) * 0.5f;
                float by = Screen.height * 0.68f;
                TacticalTheme.DrawHudPanel(new Rect(bx, by, bw, bh), TacticalTheme.AccentOrange, 0.90f);
                string tLbl = timedKind == TimedPowActionKind.BindHands
                    ? Loc($"СВЯЗЫВАНИЕ РУК... {Mathf.RoundToInt(p01 * 100f)}%", $"BINDING HANDS... {Mathf.RoundToInt(p01 * 100f)}%")
                    : Loc($"ДОПРОС ПЛЕННОГО... {Mathf.RoundToInt(p01 * 100f)}%", $"INTERROGATING... {Mathf.RoundToInt(p01 * 100f)}%");
                TacticalTheme.DrawHudChip(new Rect(bx + 6f, by + 4f, bw - 12f, 18f), tLbl, TacticalTheme.TextPrimary, TacticalTheme.AccentOrange, TextAnchor.MiddleCenter, 11);
                GUI.color = TacticalTheme.BarTrack;
                GUI.DrawTexture(new Rect(bx + 12f, by + 26f, bw - 24f, 6f), TacticalTheme.ImGuiPixel);
                GUI.color = TacticalTheme.AccentOrange;
                GUI.DrawTexture(new Rect(bx + 12f, by + 26f, (bw - 24f) * p01, 6f), TacticalTheme.ImGuiPixel);
                GUI.color = Color.white;
            }
        }

        private static void DrawWorldOverheadBadge(Camera cam, Vector3 worldPos, string text, Color accent, bool drawBrackets)
        {
            Vector3 sp = cam.WorldToScreenPoint(worldPos);
            if (sp.z <= 0.4f) return;
            float sx = sp.x;
            float sy = Screen.height - sp.y;
            if (sx < 24f || sx > Screen.width - 24f || sy < 20f || sy > Screen.height - 20f) return;

            float w = Mathf.Clamp(text.Length * 7.2f + 22f, 96f, 290f);
            TacticalTheme.DrawHudChip(new Rect(sx - w * 0.5f, sy - 11f, w, 20f), text, TacticalTheme.TextPrimary, accent, TextAnchor.MiddleCenter, 10);

            if (drawBrackets)
            {
                Texture2D px = TacticalTheme.ImGuiPixel;
                GUI.color = accent;
                float r = 18f;
                GUI.DrawTexture(new Rect(sx - r, sy + 14f, 8f, 2f), px);
                GUI.DrawTexture(new Rect(sx + r - 8f, sy + 14f, 8f, 2f), px);
                GUI.DrawTexture(new Rect(sx - r, sy + 14f, 2f, 10f), px);
                GUI.DrawTexture(new Rect(sx + r - 2f, sy + 14f, 2f, 10f), px);
                GUI.color = Color.white;
            }
        }

        // =========================================================================
        //  UI CONSTRUCTION (Native UIKit + Procedural Anti-Aliased Textures)
        // =========================================================================
        private void BuildUi()
        {
            canvas = UIKit.Canvas(transform, "DummyWarMod_RadialCanvas", 98);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            root = (RectTransform)canvas.transform;

            GameObject containerGo = new GameObject("RadialWheelContainer", typeof(RectTransform), typeof(CanvasGroup));
            containerGo.transform.SetParent(root, false);
            wheelContainer = (RectTransform)containerGo.transform;
            wheelContainer.anchorMin = new Vector2(0.5f, 0.5f);
            wheelContainer.anchorMax = new Vector2(0.5f, 0.5f);
            wheelContainer.pivot = new Vector2(0.5f, 0.5f);
            wheelContainer.anchoredPosition = Vector2.zero;
            wheelContainer.sizeDelta = new Vector2(580f, 580f);

            group = containerGo.GetComponent<CanvasGroup>();
            group.alpha = 0f;
            group.blocksRaycasts = false;
            group.interactable = false;

            ringTex = BuildRingTexture(256);
            pointerTex = BuildPointerTexture(64);
            dotTex = BuildDotTexture(32);

            GameObject ringGo = new GameObject("RingBackdrop", typeof(RectTransform), typeof(RawImage));
            ringGo.transform.SetParent(wheelContainer, false);
            ringImage = ringGo.GetComponent<RawImage>();
            ringImage.texture = ringTex;
            ringImage.raycastTarget = false;
            RectTransform ringRt = ringImage.rectTransform;
            ringRt.anchorMin = ringRt.anchorMax = ringRt.pivot = new Vector2(0.5f, 0.5f);
            ringRt.sizeDelta = new Vector2(276f, 276f);

            GameObject ptrGo = new GameObject("PointerChevron", typeof(RectTransform), typeof(RawImage));
            ptrGo.transform.SetParent(wheelContainer, false);
            pointerImage = ptrGo.GetComponent<RawImage>();
            pointerImage.texture = pointerTex;
            pointerImage.raycastTarget = false;
            pointerImage.enabled = false;
            RectTransform ptrRt = pointerImage.rectTransform;
            ptrRt.anchorMin = ptrRt.anchorMax = ptrRt.pivot = new Vector2(0.5f, 0.5f);
            ptrRt.sizeDelta = new Vector2(28f, 28f);

            centerBadgeText = TacticalTheme.CreateText(wheelContainer, "ВЗАИМОДЕЙСТВИЕ", 12, TacticalTheme.AccentOrange, TextAnchor.MiddleCenter, true);
            SetCenterRect(centerBadgeText.rectTransform, new Vector2(0f, 44f), new Vector2(220f, 20f));

            centerTargetText = TacticalTheme.CreateText(wheelContainer, "", 14, TacticalTheme.TextPrimary, TextAnchor.MiddleCenter, true);
            SetCenterRect(centerTargetText.rectTransform, new Vector2(0f, 18f), new Vector2(228f, 24f));

            centerHintText = TacticalTheme.CreateText(wheelContainer, "", 11, TacticalTheme.TextSecondary, TextAnchor.MiddleCenter, false, wrap: true);
            SetCenterRect(centerHintText.rectTransform, new Vector2(0f, -14f), new Vector2(224f, 36f));

            centerFooterText = TacticalTheme.CreateText(wheelContainer, "", 10, TacticalTheme.AccentBrass, TextAnchor.MiddleCenter, true);
            SetCenterRect(centerFooterText.rectTransform, new Vector2(0f, -46f), new Vector2(224f, 18f));

            for (int i = 0; i < MaxSectorSlots; i++)
            {
                Image bg = TacticalTheme.CreatePanel(wheelContainer, $"Sector_{i}", TacticalTheme.BgPanel, null, raycast: false);
                RectTransform rt = bg.rectTransform;
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(182f, 64f);

                // Hold-confirm progress fill overlay
                Image holdFill = TacticalTheme.CreateHairline(bg.transform, "HoldFill", new Color(0.855f, 0.314f, 0.290f, 0.34f));
                holdFill.type = Image.Type.Filled;
                holdFill.fillMethod = Image.FillMethod.Horizontal;
                holdFill.fillAmount = 0f;
                TacticalTheme.Fill(holdFill.rectTransform);

                Image border = TacticalTheme.AddBorder(bg.transform, TacticalTheme.BorderSubtle);

                Image bar = TacticalTheme.CreateHairline(bg.transform, "AccentBar", TacticalTheme.AccentOrange);
                RectTransform barRt = bar.rectTransform;
                barRt.anchorMin = new Vector2(0f, 0f);
                barRt.anchorMax = new Vector2(0f, 1f);
                barRt.pivot = new Vector2(0f, 0.5f);
                barRt.anchoredPosition = Vector2.zero;
                barRt.sizeDelta = new Vector2(2.5f, 0f);

                Text keyBadge = TacticalTheme.CreateText(bg.transform, (i + 1).ToString(), 10, TacticalTheme.TextMuted, TextAnchor.UpperRight, true);
                RectTransform kbRt = keyBadge.rectTransform;
                kbRt.anchorMin = kbRt.anchorMax = new Vector2(1f, 1f);
                kbRt.pivot = new Vector2(1f, 1f);
                kbRt.anchoredPosition = new Vector2(-6f, -4f);
                kbRt.sizeDelta = new Vector2(18f, 16f);

                Text icon = TacticalTheme.CreateText(bg.transform, ">", 15, TacticalTheme.AccentOrange, TextAnchor.MiddleCenter, true);
                RectTransform iconRt = icon.rectTransform;
                iconRt.anchorMin = iconRt.anchorMax = new Vector2(0f, 0.5f);
                iconRt.pivot = new Vector2(0f, 0.5f);
                iconRt.anchoredPosition = new Vector2(7f, 0f);
                iconRt.sizeDelta = new Vector2(28f, 44f);

                Text lbl = TacticalTheme.CreateText(bg.transform, "Действие", 13, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
                RectTransform lblRt = lbl.rectTransform;
                lblRt.anchorMin = lblRt.anchorMax = new Vector2(0f, 1f);
                lblRt.pivot = new Vector2(0f, 1f);
                lblRt.anchoredPosition = new Vector2(38f, -6f);
                lblRt.sizeDelta = new Vector2(124f, 22f);

                Text hnt = TacticalTheme.CreateText(bg.transform, "", 10, TacticalTheme.TextSecondary, TextAnchor.UpperLeft, false, wrap: true);
                RectTransform hntRt = hnt.rectTransform;
                hntRt.anchorMin = hntRt.anchorMax = new Vector2(0f, 1f);
                hntRt.pivot = new Vector2(0f, 1f);
                hntRt.anchoredPosition = new Vector2(38f, -28f);
                hntRt.sizeDelta = new Vector2(136f, 30f);

                slotViews[i] = new SectorSlotView
                {
                    Root = rt,
                    Bg = bg,
                    Border = border,
                    AccentBar = bar,
                    HoldFill = holdFill,
                    KeyBadge = keyBadge,
                    IconText = icon,
                    LabelText = lbl,
                    HintText = hnt
                };
            }

            GameObject dotGo = new GameObject("VirtualCursorDot", typeof(RectTransform), typeof(RawImage));
            dotGo.transform.SetParent(wheelContainer, false);
            cursorDotImage = dotGo.GetComponent<RawImage>();
            cursorDotImage.texture = dotTex;
            cursorDotImage.raycastTarget = false;
            RectTransform dotRt = cursorDotImage.rectTransform;
            dotRt.anchorMin = dotRt.anchorMax = dotRt.pivot = new Vector2(0.5f, 0.5f);
            dotRt.sizeDelta = new Vector2(14f, 14f);

            UIKit.ApplyFont(wheelContainer);
            wheelContainer.gameObject.SetActive(false);
        }

        private static void SetCenterRect(RectTransform rt, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        private static RadialAccentKind ContextAccent(RadialContextKind kind)
        {
            switch (kind)
            {
                case RadialContextKind.Prisoner: return RadialAccentKind.Warn;
                case RadialContextKind.ArmedEnemy: return RadialAccentKind.Danger;
                case RadialContextKind.Ally: return RadialAccentKind.Good;
                case RadialContextKind.Door: return RadialAccentKind.Warn;
                case RadialContextKind.Vehicle: return RadialAccentKind.Info;
                case RadialContextKind.GroundWeapon: return RadialAccentKind.Info;
                default: return RadialAccentKind.Neutral;
            }
        }

        private static Color AccentColor(RadialAccentKind kind)
        {
            switch (kind)
            {
                case RadialAccentKind.Good: return TacticalTheme.AccentPositive;
                case RadialAccentKind.Warn: return TacticalTheme.AccentBrass;
                case RadialAccentKind.Danger: return TacticalTheme.AccentNegative;
                case RadialAccentKind.Info: return TacticalTheme.AccentOrange;
                default: return TacticalTheme.AccentSteel;
            }
        }

        private static Texture2D BuildRingTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color32[] px = new Color32[size * size];
            float half = size * 0.5f;
            float outerR = half - 2f;
            float borderInner = outerR - 3.2f;
            float deadzoneR = half * 0.28f;

            for (int y = 0; y < size; y++)
            {
                float dy = y + 0.5f - half;
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    Color c = new Color(0f, 0f, 0f, 0f);

                    if (r <= outerR + 1f)
                    {
                        float edgeAlpha = Mathf.Clamp01(outerR + 0.8f - r);
                        if (r >= borderInner)
                        {
                            bool outerThread = r >= outerR - 1.1f;
                            c = outerThread
                                ? new Color(0.91f, 0.39f, 0.13f, 0.68f * edgeAlpha)
                                : new Color(0.24f, 0.27f, 0.32f, 0.82f * edgeAlpha);
                        }
                        else
                        {
                            float vignette = Mathf.Lerp(0.92f, 0.82f, r / outerR);
                            c = new Color(0.055f, 0.063f, 0.075f, vignette * edgeAlpha);
                            if (Mathf.Abs(r - deadzoneR) < 1.0f)
                                c = Color.Lerp(c, new Color(0.32f, 0.36f, 0.42f, 0.55f), 0.55f);
                        }
                    }
                    px[y * size + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildPointerTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (float)y / (size - 1);
                for (int x = 0; x < size; x++)
                {
                    float nx = Mathf.Abs(((float)x / (size - 1)) - 0.5f) * 2f;
                    float halfWidth = (1f - ny) * 0.85f;
                    float alpha = 0f;
                    if (ny >= 0.12f && ny <= 0.94f && nx <= halfWidth)
                    {
                        float innerCut = (0.48f - ny) * 1.1f;
                        if (nx > innerCut || ny > 0.48f)
                            alpha = Mathf.Clamp01((halfWidth - nx) * 10f);
                    }
                    px[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildDotTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color32[] px = new Color32[size * size];
            float half = size * 0.5f;
            float outerR = half - 1.5f;
            float innerR = outerR - 3f;
            for (int y = 0; y < size; y++)
            {
                float dy = y + 0.5f - half;
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = 0f;
                    if (r <= outerR + 0.8f && r >= innerR - 0.8f)
                        a = Mathf.Clamp01(outerR + 0.8f - r) * Mathf.Clamp01(r - (innerR - 0.8f));
                    else if (r < 2.6f)
                        a = Mathf.Clamp01(2.6f - r);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }
    }
}
