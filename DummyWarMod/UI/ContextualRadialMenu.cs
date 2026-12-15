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
    /// Contextual Radial Interaction System (Hold Y):
    /// - Dynamically detects what the player is looking at (Prisoner, Armed Enemy, Ally, Vehicle, Ground Weapon, Environment)
    /// - Smooth animated uGUI radial wheel with icons, labels, hints, directional pointer & virtual reticle
    /// - Locks camera rotation and suppresses accidental firing while open (WASD movement stays responsive)
    /// - Smart tactical slow-motion (Time.timeScale = 0.25f) with guaranteed safe restoration
    /// - Quick-tap Y (< 0.19s) executes the primary reflex action immediately; RMB / Esc cancels cleanly
    /// </summary>
    public sealed class ContextualRadialMenu : MonoBehaviour
    {
        public static ContextualRadialMenu Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.isOpen;
        public static int LastActionFrame { get; private set; } = -1;

        private const int MaxSectorSlots = 6;
        private const float WheelRadiusPx = 192f;
        private const float MouseSensitivityPx = 22f;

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

        private Texture2D ringTex;
        private Texture2D pointerTex;
        private Texture2D dotTex;

        private sealed class SectorSlotView
        {
            public RectTransform Root;
            public Image Bg;
            public Image Border;
            public Image AccentBar;
            public Text IconText;
            public Text LabelText;
            public Text HintText;
            public float CurrentScale = 1f;
        }

        private readonly SectorSlotView[] slotViews = new SectorSlotView[MaxSectorSlots];
        private List<RadialSectorDef> activeSectors = new List<RadialSectorDef>(MaxSectorSlots);

        // Runtime state
        private bool isOpen;
        private bool keyHeld;
        private bool cancelledThisHold;
        private float holdStartUnscaled;
        private float openAnim;
        private Vector2 virtualCursor;
        private float totalCursorMove;
        private int hoveredIndex = -1;

        // Smart slow-motion state
        private bool slowMoActive;
        private float savedTimeScale = 1f;
        private float savedFixedDelta = 0.02f;

        // Captured target context at open
        private RadialContextKind activeContext;
        private CombatBrain targetBrain;
        private Vehicle targetVehicle;
        private CarriedRifle targetWeapon;
        private Vector3 targetAimPoint;
        private float targetDistance;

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
            ForceClose(execute: false);
        }

        private void Update()
        {
            if (ModConfig.EnableContextualRadialMenu == null || !ModConfig.EnableContextualRadialMenu.Value)
            {
                if (isOpen) ForceClose(execute: false);
                return;
            }

            if (GameMenu.Blocking || SandboxEditor.Typing || SandboxEditor.Editing || TreatmentScreen.Active
                || ModUI.IsAnyWindowOpen || OperatorLoadoutUI.IsOpen || Autopilot.AutopilotManager.IsActive)
            {
                if (isOpen) ForceClose(execute: false);
                keyHeld = false;
                return;
            }

            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive
                || dir.Possessed.Captive != CombatBrain.Captivity.None)
            {
                if (isOpen) ForceClose(execute: false);
                keyHeld = false;
                return;
            }

            KeyCode key = ModConfig.PrisonerCommandKey.Value;
            bool down = Input.GetKeyDown(key);
            bool held = Input.GetKey(key);
            bool up = keyHeld && !held;

            if (down)
            {
                keyHeld = true;
                cancelledThisHold = false;
                holdStartUnscaled = Time.unscaledTime;
                OpenForCurrentContext(dir, dir.Possessed);
            }
            else if (isOpen)
            {
                // Cancel with RMB or Escape
                if (Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape))
                {
                    if (Input.GetKeyDown(KeyCode.Escape))
                        ModUI.ConsumeEscapeThisFrame();
                    cancelledThisHold = true;
                    ForceClose(execute: false);
                    return;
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

                TickOpenMenu();
            }
            else if (keyHeld && !held)
            {
                keyHeld = false;
            }

            TickVisualAnimation();
        }

        private void OpenForCurrentContext(BattleDirector dir, CombatBrain player)
        {
            TacticalCombatManager.Instance?.ClosePowMenu();
            TacticalCombatManager.Instance?.CloseSquadMenu();

            DetectContext(dir, player, out RadialContextState ctxState, out string targetTitle, out string targetSub);
            activeContext = ctxState.Kind;
            activeSectors = RadialInteractionModel.BuildSectors(in ctxState);

            virtualCursor = Vector2.zero;
            totalCursorMove = 0f;
            hoveredIndex = -1;
            isOpen = true;

            // Populate UI slots
            centerBadgeText.text = RadialInteractionModel.ContextBadgeRu(activeContext);
            centerBadgeText.color = AccentColor(ContextAccent(activeContext));
            centerTargetText.text = targetTitle;
            centerHintText.text = targetSub;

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

                view.IconText.text = sec.Icon;
                view.LabelText.text = sec.Label;
                view.HintText.text = sec.Hint;

                Color acc = AccentColor(sec.Accent);
                view.AccentBar.color = sec.Enabled ? acc : TacticalTheme.BorderHairline;
                view.IconText.color = sec.Enabled ? acc : TacticalTheme.TextMuted;
                view.LabelText.color = sec.Enabled ? TacticalTheme.TextPrimary : TacticalTheme.TextMuted;
                view.HintText.color = sec.Enabled ? TacticalTheme.TextSecondary : TacticalTheme.TextMuted;
                view.Bg.color = sec.Enabled ? TacticalTheme.BgPanel : TacticalTheme.BgPanelSoft;
                if (view.Border != null) view.Border.color = sec.Enabled ? TacticalTheme.BorderSubtle : TacticalTheme.BorderHairline;
            }

            if (wheelContainer != null) wheelContainer.gameObject.SetActive(true);
            BeginSlowMoIfAllowed();
        }

        private void TickOpenMenu()
        {
            float dx = Input.GetAxisRaw("Mouse X") * MouseSensitivityPx;
            float dy = Input.GetAxisRaw("Mouse Y") * MouseSensitivityPx;

            if (Mathf.Abs(dx) > 0.001f || Mathf.Abs(dy) > 0.001f)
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
                if (hoveredIndex >= 0 && hoveredIndex < activeSectors.Count)
                {
                    RadialSectorDef s = activeSectors[hoveredIndex];
                    centerHintText.text = s.Enabled ? s.Hint : $"{s.Hint} (недоступно)";
                    try { UISound.Click(); } catch (Exception ex) { DummyWarMod.Diagnostics.ModDiagnostics.LogCaught("ContextualRadialMenu.HoverClick", ex); }
                }
                else
                {
                    centerHintText.text = "Двигайте мышь • Отпустите Y • ПКМ отмена";
                }
            }

            // Smooth slow-mo lerp while open
            if (slowMoActive && !GameMenu.Blocking && Time.timeScale > 0.01f)
            {
                float targetScale = RadialInteractionModel.ComputeSlowMoScale(
                    ModConfig.RadialSlowMoScale != null ? ModConfig.RadialSlowMoScale.Value : 0.25f,
                    savedTimeScale,
                    false);
                float next = Mathf.Lerp(Time.timeScale, targetScale, Mathf.Clamp01(ModCameraUtil.SafeClampDt(Time.unscaledDeltaTime) * 14f));
                Time.timeScale = next;
                Time.fixedDeltaTime = savedFixedDelta * Mathf.Max(0.15f, next);
            }
        }

        private void TickVisualAnimation()
        {
            if (wheelContainer == null || group == null) return;

            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            float targetAnim = isOpen ? 1f : 0f;
            float speed = isOpen ? 15f : 18f;
            openAnim = Mathf.MoveTowards(openAnim, targetAnim, dt * speed);

            if (openAnim <= 0.001f && !isOpen)
            {
                if (wheelContainer.gameObject.activeSelf)
                    wheelContainer.gameObject.SetActive(false);
                return;
            }

            // Ease-out cubic scale + alpha
            float inv = 1f - openAnim;
            float eased = 1f - inv * inv * inv;
            group.alpha = eased;
            float s = 0.86f + 0.14f * eased;
            wheelContainer.localScale = new Vector3(s, s, 1f);

            // Virtual cursor dot & directional pointer
            if (cursorDotImage != null)
            {
                cursorDotImage.rectTransform.anchoredPosition = virtualCursor;
                cursorDotImage.color = hoveredIndex >= 0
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
                    pointerImage.rectTransform.anchoredPosition = dir * 92f;
                    pointerImage.color = hoveredIndex >= 0
                        ? AccentColor(activeSectors[hoveredIndex].Accent)
                        : new Color(0.75f, 0.82f, 0.90f, 0.65f);
                }
            }

            // Animate sector hover highlight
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
                if (hoveredIndex >= 0 && hoveredIndex < activeSectors.Count && activeSectors[hoveredIndex].Enabled)
                {
                    actionToRun = activeSectors[hoveredIndex].ActionId;
                }
                else if (RadialInteractionModel.ShouldTreatAsQuickTap(holdDuration, totalCursorMove))
                {
                    actionToRun = RadialInteractionModel.GetQuickTapAction(activeContext);
                }
            }

            isOpen = false;
            hoveredIndex = -1;
            RestoreTimeScaleImmediate();

            if (actionToRun != RadialActionId.None)
            {
                LastActionFrame = Time.frameCount;
                try { ExecuteAction(actionToRun); }
                catch (Exception ex) { ModDiagnostics.LogCaught("ContextualRadialMenu.ExecuteAction", ex); }
            }
        }

        private void BeginSlowMoIfAllowed()
        {
            if (slowMoActive) return;
            if (GameMenu.Blocking || Time.timeScale <= 0.05f) return;
            float desired = ModConfig.RadialSlowMoScale != null ? ModConfig.RadialSlowMoScale.Value : 0.25f;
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
        //  CONTEXT DETECTION
        // =========================================================================
        private void DetectContext(BattleDirector dir, CombatBrain player,
            out RadialContextState state, out string title, out string subtitle)
        {
            targetBrain = null;
            targetVehicle = null;
            targetWeapon = null;
            targetDistance = 0f;

            Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
            Vector3 camPos = cam != null ? cam.transform.position : TacticalCombatManager.SafePos(player) + Vector3.up * 1.5f;
            Vector3 camFwd = cam != null ? cam.transform.forward : player.transform.forward;
            Vector3 playerPos = TacticalCombatManager.SafePos(player);

            // Compute aimed world point for tactical orders
            if (Physics.Raycast(camPos + camFwd * 0.4f, camFwd, out RaycastHit aimHit, 95f, -5, QueryTriggerInteraction.Ignore))
                targetAimPoint = aimHit.point;
            else
                targetAimPoint = playerPos + new Vector3(camFwd.x, 0f, camFwd.z).normalized * 18f;

            bool playerArmed = player.Body != null && player.Body.Armed && player.Body.Rifle != null;
            bool playerInVeh = player.Body != null && player.Body.Vehicle != null;
            bool playerWounded = player.Severity > 0.08f;
            bool hasFlash = FlashbangSystem.Instance != null
                && (FlashbangSystem.PlayerFlashbangs > 0 || PlayerSandboxController.InfiniteAmmoEnabled);

            state = new RadialContextState
            {
                Kind = RadialContextKind.Environment,
                PlayerArmed = playerArmed,
                PlayerInVehicle = playerInVeh,
                PlayerWounded = playerWounded,
                HasFlashbang = hasFlash
            };

            // 1. If already inside a vehicle -> Vehicle context immediately
            if (playerInVeh)
            {
                targetVehicle = player.Body.Vehicle;
                state.Kind = RadialContextKind.Vehicle;
                state.VehicleFlipped = !targetVehicle.Upright;
                title = string.IsNullOrEmpty(targetVehicle.Kind) ? "Техника" : targetVehicle.Kind;
                subtitle = "Вы внутри • Отпустите Y для действия";
                return;
            }

            // 2. Check actors (Prisoner / Armed Enemy / Ally) in view cone
            CombatBrain bestActor = null;
            float bestActorScore = float.MaxValue;
            float bestActorDist = 0f;

            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain c = all[i];
                if (c == null || c == player || !c.Alive) continue;
                Vector3 cPos = TacticalCombatManager.SafePos(c) + Vector3.up * 0.65f;
                Vector3 toC = cPos - camPos;
                float dist = toC.magnitude;
                if (dist < 0.4f || dist > 24f) continue;

                float ang = Vector3.Angle(camFwd, toC / dist);
                float maxAng = c.Team != player.Team ? 26f : 22f;
                if (ang > maxAng) continue;

                float sc = ang * 0.55f + dist * 0.65f;
                // Slight priority to prisoners in close view
                if (c.Captive != CombatBrain.Captivity.None) sc -= 2.5f;
                if (sc < bestActorScore)
                {
                    bestActorScore = sc;
                    bestActor = c;
                    bestActorDist = dist;
                }
            }

            // 3. Check nearby ground weapon (high priority when looking closely at feet/ground <= 3.5m)
            CarriedRifle hoveredWpn = WeaponDropPickupSystem.Instance != null ? WeaponDropPickupSystem.Instance.HoveredWeapon : null;
            if (hoveredWpn != null && hoveredWpn.Def != null && !hoveredWpn.Held)
            {
                float wDist = Vector3.Distance(playerPos, hoveredWpn.transform.position);
                if (wDist <= 3.5f && (bestActor == null || bestActorDist > 4.0f))
                {
                    targetWeapon = hoveredWpn;
                    targetDistance = wDist;
                    state.Kind = RadialContextKind.GroundWeapon;
                    state.CanScavengeAmmo = CanScavengeFrom(player, hoveredWpn);
                    title = hoveredWpn.Def.Name;
                    subtitle = $"{hoveredWpn.Def.Caliber} • {wDist:0.0} м";
                    return;
                }
            }

            // 4. Check nearby Vehicle in view cone (within 9m)
            Vehicle bestVeh = null;
            float bestVehDist = float.MaxValue;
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
                    if (ang > 32f) continue;
                    if (dist < bestVehDist) { bestVehDist = dist; bestVeh = v; }
                }
            }
            if (bestVeh != null && (bestActor == null || bestVehDist < bestActorDist))
            {
                targetVehicle = bestVeh;
                targetDistance = bestVehDist;
                state.Kind = RadialContextKind.Vehicle;
                state.VehicleFlipped = !bestVeh.Upright;
                title = string.IsNullOrEmpty(bestVeh.Kind) ? "Техника" : bestVeh.Kind;
                subtitle = $"{bestVehDist:0.0} м • Отпустите Y для действия";
                return;
            }

            // 5. Actor context (Prisoner / ArmedEnemy / Ally)
            if (bestActor != null)
            {
                targetBrain = bestActor;
                targetDistance = bestActorDist;
                if (bestActor.Captive != CombatBrain.Captivity.None)
                {
                    state.Kind = RadialContextKind.Prisoner;
                    title = $"{bestActor.name} ({bestActorDist:0.0} м)";
                    subtitle = "Пленный • Выберите приказ";
                }
                else if (bestActor.Team != player.Team)
                {
                    state.Kind = RadialContextKind.ArmedEnemy;
                    title = $"{bestActor.name} ({bestActorDist:0.0} м)";
                    subtitle = "Противник • Выберите действие";
                }
                else
                {
                    state.Kind = RadialContextKind.Ally;
                    state.TargetWounded = bestActor.Severity > 0.10f;
                    title = $"{bestActor.name} ({bestActorDist:0.0} м)";
                    subtitle = state.TargetWounded ? "Союзник ранен • Выберите действие" : "Союзник • Приказы отряду";
                }
                return;
            }

            // 6. Fallback: Environment / General Tactical
            state.Kind = RadialContextKind.Environment;
            title = "Отряд и боец";
            subtitle = "Двигайте мышь • Отпустите Y • ПКМ отмена";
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
                // --- Prisoner ---
                case RadialActionId.PowFollow:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, 1);
                    break;
                case RadialActionId.PowKneel:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, 2);
                    break;
                case RadialActionId.PowProne:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, 3);
                    break;
                case RadialActionId.PowDisarm:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, 4);
                    break;
                case RadialActionId.PowToRear:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, 5);
                    break;
                case RadialActionId.PowRelease:
                    if (tac != null && targetBrain != null) tac.ExecutePowAction(targetBrain, 6);
                    break;

                // --- Armed Enemy ---
                case RadialActionId.EnemyDemandSurrender:
                    if (tac != null && targetBrain != null) tac.TryDemandSurrenderFromPlayer(targetBrain);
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

                // --- Ally ---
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
                    dir.Notice?.Invoke("Оказание помощи союзнику...");
                    break;
                }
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
                        dir.Notice?.Invoke("Техника вытолкнута!");
                    }
                    break;
                }

                // --- Ground Weapon ---
                case RadialActionId.WpnPickup:
                    if (targetWeapon != null)
                        WeaponDropPickupSystem.PickupWorldWeapon(player, targetWeapon);
                    break;
                case RadialActionId.WpnScavengeAmmo:
                    if (targetWeapon != null
                        && WeaponDropPickupSystem.TryScavengeAmmo(player, targetWeapon, out int taken))
                    {
                        string cal = targetWeapon.Def != null ? targetWeapon.Def.Caliber : "";
                        dir.Notice?.Invoke($"Забрано боеприпасов ({cal}): +{taken} патр.");
                    }
                    break;
                case RadialActionId.WpnDropHeld:
                case RadialActionId.EnvDropWeapon:
                    if (player.Body != null && player.Body.Armed && player.Body.Rifle != null)
                    {
                        CarriedRifle held = player.Body.Rifle;
                        Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
                        Vector3 fwd = cam != null ? cam.transform.forward : player.transform.forward;
                        string wName = held.Def != null ? held.Def.Name : "Оружие";
                        if (WeaponDropPickupSystem.DropWeaponToWorld(player, held, fwd * 2.6f + Vector3.up * 0.9f, autoSwitchNext: true))
                            dir.Notice?.Invoke($"Выброшено: {wName}");
                    }
                    break;
                case RadialActionId.WpnWorkbench:
                    ModUI.Instance?.OpenWorkbenchFromRadial();
                    break;

                // --- Self ---
                case RadialActionId.EnvSelfBandage:
                {
                    PlayerInput inp = player.Input;
                    inp.BandageAt = Time.time;
                    player.Input = inp;
                    dir.Notice?.Invoke("Самопомощь: перевязка...");
                    break;
                }
                case RadialActionId.EnvCallMedic:
                {
                    player.CallMedic();
                    dir.Notice?.Invoke("Вызван медик!");
                    break;
                }
                case RadialActionId.EnvCycleAmmo:
                    WeaponAmmoSystem.Instance?.CyclePlayerAmmoVariant();
                    break;
                case RadialActionId.EnemyMortarStrike:
                    TacticalSupportSystem.Instance?.RequestSupportAtAim(RadioSupportKind.MortarStrike);
                    break;
                case RadialActionId.AllyDragBody:
                    if (PhysicalDragAndCrawlSystem.Instance != null)
                    {
                        ArenaTarget dragTgt = targetBrain != null ? targetBrain.Body : null;
                        PhysicalDragAndCrawlSystem.Instance.ToggleDrag(dragTgt);
                    }
                    break;
                case RadialActionId.EnvRadioFlare:
                    TacticalSupportSystem.Instance?.RequestSupportAtAim(RadioSupportKind.IlluminationFlare);
                    break;
                case RadialActionId.EnvCycleWeather:
                    DynamicWeatherAndAcousticsSystem.Instance?.CycleWeather();
                    break;
                case RadialActionId.EnvBreachDoor:
                    TacticalWeaponFeelSystem.Instance?.TryBreachDoorAhead();
                    break;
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
            wheelContainer.sizeDelta = new Vector2(560f, 560f);

            group = containerGo.GetComponent<CanvasGroup>();
            group.alpha = 0f;
            group.blocksRaycasts = false;
            group.interactable = false;

            ringTex = BuildRingTexture(256);
            pointerTex = BuildPointerTexture(64);
            dotTex = BuildDotTexture(32);

            // Central frosted ring plate
            GameObject ringGo = new GameObject("RingBackdrop", typeof(RectTransform), typeof(RawImage));
            ringGo.transform.SetParent(wheelContainer, false);
            ringImage = ringGo.GetComponent<RawImage>();
            ringImage.texture = ringTex;
            ringImage.raycastTarget = false;
            RectTransform ringRt = ringImage.rectTransform;
            ringRt.anchorMin = ringRt.anchorMax = ringRt.pivot = new Vector2(0.5f, 0.5f);
            ringRt.sizeDelta = new Vector2(268f, 268f);

            // Directional pointer chevron
            GameObject ptrGo = new GameObject("PointerChevron", typeof(RectTransform), typeof(RawImage));
            ptrGo.transform.SetParent(wheelContainer, false);
            pointerImage = ptrGo.GetComponent<RawImage>();
            pointerImage.texture = pointerTex;
            pointerImage.raycastTarget = false;
            pointerImage.enabled = false;
            RectTransform ptrRt = pointerImage.rectTransform;
            ptrRt.anchorMin = ptrRt.anchorMax = ptrRt.pivot = new Vector2(0.5f, 0.5f);
            ptrRt.sizeDelta = new Vector2(28f, 28f);

            // Center texts
            centerBadgeText = TacticalTheme.CreateText(wheelContainer, "ВЗАИМОДЕЙСТВИЕ", 12, TacticalTheme.AccentOrange, TextAnchor.MiddleCenter, true);
            SetCenterRect(centerBadgeText.rectTransform, new Vector2(0f, 34f), new Vector2(210f, 22f));

            centerTargetText = TacticalTheme.CreateText(wheelContainer, "", 15, TacticalTheme.TextPrimary, TextAnchor.MiddleCenter, true);
            SetCenterRect(centerTargetText.rectTransform, new Vector2(0f, 6f), new Vector2(220f, 26f));

            centerHintText = TacticalTheme.CreateText(wheelContainer, "", 11, TacticalTheme.TextSecondary, TextAnchor.MiddleCenter, false, wrap: true);
            SetCenterRect(centerHintText.rectTransform, new Vector2(0f, -26f), new Vector2(216f, 38f));

            // 6 pooled sector cards (TacticalTheme matte graphite + 1px hairline border)
            for (int i = 0; i < MaxSectorSlots; i++)
            {
                Image bg = TacticalTheme.CreatePanel(wheelContainer, $"Sector_{i}", TacticalTheme.BgPanel, null, raycast: false);
                RectTransform rt = bg.rectTransform;
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(174f, 62f);

                Image border = TacticalTheme.AddBorder(bg.transform, TacticalTheme.BorderSubtle);

                Image bar = TacticalTheme.CreateHairline(bg.transform, "AccentBar", TacticalTheme.AccentOrange);
                RectTransform barRt = bar.rectTransform;
                barRt.anchorMin = new Vector2(0f, 0f);
                barRt.anchorMax = new Vector2(0f, 1f);
                barRt.pivot = new Vector2(0f, 0.5f);
                barRt.anchoredPosition = Vector2.zero;
                barRt.sizeDelta = new Vector2(2.5f, 0f);

                Text icon = TacticalTheme.CreateText(bg.transform, ">", 16, TacticalTheme.AccentOrange, TextAnchor.MiddleCenter, true);
                RectTransform iconRt = icon.rectTransform;
                iconRt.anchorMin = iconRt.anchorMax = new Vector2(0f, 0.5f);
                iconRt.pivot = new Vector2(0f, 0.5f);
                iconRt.anchoredPosition = new Vector2(8f, 0f);
                iconRt.sizeDelta = new Vector2(28f, 44f);

                Text lbl = TacticalTheme.CreateText(bg.transform, "Действие", 13, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
                RectTransform lblRt = lbl.rectTransform;
                lblRt.anchorMin = lblRt.anchorMax = new Vector2(0f, 1f);
                lblRt.pivot = new Vector2(0f, 1f);
                lblRt.anchoredPosition = new Vector2(38f, -7f);
                lblRt.sizeDelta = new Vector2(128f, 22f);

                Text hnt = TacticalTheme.CreateText(bg.transform, "", 11, TacticalTheme.TextSecondary, TextAnchor.UpperLeft, false, wrap: true);
                RectTransform hntRt = hnt.rectTransform;
                hntRt.anchorMin = hntRt.anchorMax = new Vector2(0f, 1f);
                hntRt.pivot = new Vector2(0f, 1f);
                hntRt.anchoredPosition = new Vector2(38f, -29f);
                hntRt.sizeDelta = new Vector2(128f, 28f);

                slotViews[i] = new SectorSlotView
                {
                    Root = rt,
                    Bg = bg,
                    Border = border,
                    AccentBar = bar,
                    IconText = icon,
                    LabelText = lbl,
                    HintText = hnt
                };
            }

            // Virtual cursor reticle on top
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
                            // Crisp matte graphite rim with restrained burnt-orange outer edge
                            bool outerThread = r >= outerR - 1.1f;
                            c = outerThread
                                ? new Color(0.91f, 0.39f, 0.13f, 0.68f * edgeAlpha)
                                : new Color(0.24f, 0.27f, 0.32f, 0.82f * edgeAlpha);
                        }
                        else
                        {
                            // Matte charcoal interior
                            float vignette = Mathf.Lerp(0.92f, 0.82f, r / outerR);
                            c = new Color(0.055f, 0.063f, 0.075f, vignette * edgeAlpha);
                            // Subtle tactical deadzone hairline
                            if (Mathf.Abs(r - deadzoneR) < 1.0f)
                            {
                                c = Color.Lerp(c, new Color(0.32f, 0.36f, 0.42f, 0.55f), 0.55f);
                            }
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
                float ny = (float)y / (size - 1); // 0 bottom -> 1 top tip
                for (int x = 0; x < size; x++)
                {
                    float nx = Mathf.Abs(((float)x / (size - 1)) - 0.5f) * 2f; // 0 center -> 1 edge
                    float halfWidth = (1f - ny) * 0.85f;
                    float alpha = 0f;
                    if (ny >= 0.12f && ny <= 0.94f && nx <= halfWidth)
                    {
                        // Hollow chevron cutout at bottom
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
