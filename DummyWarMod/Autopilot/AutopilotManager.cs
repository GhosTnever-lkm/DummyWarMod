using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Tactics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Autopilot
{
    /// <summary>
    /// Smart Tactical Autopilot Bot toggled via hotkey (default: L).
    /// Completely locks all player mouse/keyboard gameplay input while active (only L and Esc work),
    /// while driving the player's possessed soldier at higher tactical skill than vanilla AI:
    ///   - Threat scoring (FPV/Bomber drones > close threats > snipers > exposed enemies)
    ///   - Ballistic lead + drop + wind compensation + active recoil cancellation
    ///   - Smooth realistic human-like aiming & camera tracking in 1P/3P/HelmetCam
    ///   - Automatic scope magnification & semi/auto fire-mode selection by range
    ///   - NavMesh pathfinding, CoverPoint usage, corner leaning, flanking & anti-stuck vaulting
    ///   - Friendly-fire line-of-fire checks, tactical reloading, sidearm/shotgun switching
    ///   - Auto self-aid (bandages, tourniquets, painkillers, medic call) behind cover
    ///   - Smart grenades against enemies behind cover & objective play in Capture mode
    /// </summary>
    public sealed class AutopilotManager : MonoBehaviour
    {
        public static AutopilotManager Instance { get; private set; }
        public static bool IsActive => Instance != null && Instance.active;

        private bool active;
        public string StatusText { get; private set; } = "ОЖИДАНИЕ";
        public string TargetInfo { get; private set; } = "";

        // Tactical state
        private CombatBrain currentTarget;
        private AirDrone currentDrone;
        private AirDrone lastEngagedDrone;
        private CombatBrain cachedBestEnemy;
        private AirDrone cachedBestDrone;
        private float nextThreatScan;
        private Vector3 lastEnemyPos;
        private float lastEnemySeenTime = -100f;

        // Movement / NavMesh / Cover
        private readonly NavMeshPath navPath = new NavMeshPath();
        private readonly Vector3[] navCorners = new Vector3[64];
        private int navCornerCount;
        private readonly RaycastHit[] losHitsScratch = new RaycastHit[16];
        private readonly RaycastHit[] ffHitsScratch = new RaycastHit[16];
        private readonly List<CoverPoint> coverScratch = new List<CoverPoint>(32);
        private CombatBrain cachedBleedingFor;
        private WoundBleeding cachedBleeding;
        private CarriedRifle cachedScopeFor;
        private ScopeSight cachedScope;
        private Camera cachedHelmetCamFor;
        private HelmetCam cachedHelmetCam;
        private bool autopilotHidEyes;
        private Vector3 moveGoal;
        private bool hasMoveGoal;
        private float nextPathCalc;
        private float nextCoverSearch;
        private CoverPoint activeCover;
        private Vector3 stuckCheckPos;
        private float stuckTimer;
        private float detourUntil;
        private Vector3 detourDir;
        private float strafeSign = 1f;
        private float nextStrafeFlip;

        // Cached TargetInfo to avoid per-frame string allocations
        private int cachedTargetInfoKind; // 0=empty, 1=drone, 2=enemy, 3=grenade, 4=goal
        private int cachedTargetInfoMeters = -1;
        private CombatBrain cachedTargetInfoEnemy;
        private string cachedTargetInfoName;

        // Shooting / Burst / Grenade / Heal timers
        private float burstEndAt;
        private float burstCooldownUntil;
        private float nextGrenadeAt;
        private Vector3 grenadeThrowTarget;
        private float nextHealCheck;
        private float nextMedicCallAt;
        private CarriedRifle jamClearingFor;
        private float jamClearReadyAt;
        private float nextScanYaw;
        private float scanYawOffset;
        private float smoothLean;
        private bool wantAim;
        private bool wantCrouch;
        private bool wantProne;
        private bool wantRun;

        private delegate void DirectorShowHeadFn(BattleDirector instance, bool show, bool hideHelmet);
        private delegate Vector3 DirectorPocketFn(RagdollBody body, Vector3 fwd, bool prone);

        private static AccessTools.FieldRef<BattleDirector, T> BindFieldRef<T>(string fieldName)
        {
            try
            {
                FieldInfo fi = AccessTools.Field(typeof(BattleDirector), fieldName);
                if (fi == null || fi.FieldType != typeof(T)) return null;
                return AccessTools.FieldRefAccess<BattleDirector, T>(fi);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("Autopilot.BindFieldRef." + fieldName, ex);
                return null;
            }
        }

        private static TDel BindDelegate<TDel>(string methodName, Type[] argTypes) where TDel : Delegate
        {
            try
            {
                MethodInfo mi = AccessTools.Method(typeof(BattleDirector), methodName, argTypes);
                return mi != null ? (TDel)Delegate.CreateDelegate(typeof(TDel), mi, throwOnBindFailure: false) : null;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("Autopilot.BindDelegate." + methodName, ex);
                return null;
            }
        }

        // Reflected BattleDirector camera & state field refs / delegates (zero-alloc)
        private static readonly AccessTools.FieldRef<BattleDirector, Camera> refView = BindFieldRef<Camera>("view");
        private static readonly AccessTools.FieldRef<BattleDirector, float> refCamYaw = BindFieldRef<float>("camYaw");
        private static readonly AccessTools.FieldRef<BattleDirector, float> refCamPitch = BindFieldRef<float>("camPitch");
        private static readonly AccessTools.FieldRef<BattleDirector, float> refAimBlend = BindFieldRef<float>("aimBlend");
        private static readonly AccessTools.FieldRef<BattleDirector, bool> refAimOn = BindFieldRef<bool>("aimOn");
        private static readonly AccessTools.FieldRef<BattleDirector, bool> refCrouchOn = BindFieldRef<bool>("crouchOn");
        private static readonly AccessTools.FieldRef<BattleDirector, bool> refRunOn = BindFieldRef<bool>("runOn");
        private static readonly AccessTools.FieldRef<BattleDirector, bool> refProneOn = BindFieldRef<bool>("proneOn");
        private static readonly AccessTools.FieldRef<BattleDirector, float> refLeanNow = BindFieldRef<float>("leanNow");
        private static readonly AccessTools.FieldRef<BattleDirector, Vector3> refAimPoint = BindFieldRef<Vector3>("aimPoint");
        private static readonly AccessTools.FieldRef<BattleDirector, float> refLastOwnShot = BindFieldRef<float>("lastOwnShot");
        private static readonly AccessTools.FieldRef<BattleDirector, float> refShake = BindFieldRef<float>("shake");
        private static readonly AccessTools.FieldRef<BattleDirector, Vector3> refPunch = BindFieldRef<Vector3>("punch");
        private static readonly AccessTools.FieldRef<BattleDirector, Vector3> refPunchVel = BindFieldRef<Vector3>("punchVelocity");
        private static readonly AccessTools.FieldRef<BattleDirector, float> refClimbPending = BindFieldRef<float>("climbPending");
        private static readonly AccessTools.FieldRef<BattleDirector, float> refYawPending = BindFieldRef<float>("yawPending");
        private static readonly AccessTools.FieldRef<BattleDirector, Vector3> refCheek = BindFieldRef<Vector3>("cheek");
        private static readonly AccessTools.FieldRef<BattleDirector, bool> refCheekSet = BindFieldRef<bool>("cheekSet");
        private static readonly AccessTools.FieldRef<BattleDirector, float> refLastHealth = BindFieldRef<float>("lastHealth");
        private static readonly AccessTools.FieldRef<BattleDirector, float> refBandageAt = BindFieldRef<float>("bandagePressedAt");
        private static readonly AccessTools.FieldRef<BattleDirector, float> refInjectAt = BindFieldRef<float>("injectPressedAt");
        private static readonly AccessTools.FieldRef<BattleDirector, float> refMedicAt = BindFieldRef<float>("medicPressedAt");
        private static readonly DirectorShowHeadFn fnShowOwnHead = BindDelegate<DirectorShowHeadFn>("ShowOwnHead", new[] { typeof(bool), typeof(bool) });
        private static readonly DirectorPocketFn fnPocket = BindDelegate<DirectorPocketFn>("Pocket", new[] { typeof(RagdollBody), typeof(Vector3), typeof(bool) });

        private const int SolidMask = -261;
        private const int SightMask = -5;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                active = false;
                ResetState();
            }
        }

        private void Update()
        {
            // Auto-disable cleanly if player left soldier, died, or was taken captive (even if a menu/UI is open)
            if (active)
            {
                BattleDirector dir = BattleDirector.Instance;
                if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null
                    || !dir.Possessed.Alive || dir.Possessed.Captive != CombatBrain.Captivity.None)
                {
                    SetActive(false, silent: true);
                }
            }

            if (GameMenu.Blocking || SandboxEditor.Editing) return;
            if (UI.ModUI.IsAnyWindowOpen) return;

            if (Input.GetKeyDown(ModConfig.AutopilotKey.Value))
            {
                Toggle();
            }
        }

        public void Toggle()
        {
            BattleDirector dir = BattleDirector.Instance;
            if (!active)
            {
                if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
                {
                    dir?.Notice?.Invoke($"Сначала возьмите управление солдатом (F), затем нажмите {ModConfig.AutopilotKey.Value}");
                    return;
                }
            }
            SetActive(!active, silent: false);
        }

        public void SetActive(bool on, bool silent = false)
        {
            if (active == on) return;
            active = on;
            ResetState();

            BattleDirector dir = BattleDirector.Instance;
            if (!on && dir != null && dir.Possessed != null)
            {
                // Cleanly zero all held inputs without resetting timestamp fields to 0f (which would fire > -10f triggers!)
                PlayerInput cur = dir.Possessed.Input;
                Vector3 curAim = refAimPoint != null ? refAimPoint(dir) : cur.AimPoint;
                dir.Possessed.Input = BuildNeutralInput(curAim, dir.FirstPerson, cur);
                if (refAimOn != null) refAimOn(dir) = false;
                if (refCrouchOn != null) refCrouchOn(dir) = false;
                if (refRunOn != null) refRunOn(dir) = false;
                if (refProneOn != null) refProneOn(dir) = false;
                if (refLeanNow != null) refLeanNow(dir) = 0f;
                if (refCheekSet != null) refCheekSet(dir) = false;
            }

            if (!silent)
            {
                UISound.Toggle(on);
                dir?.Notice?.Invoke(on
                    ? $"АВТОПИЛОТ-БОТ ВКЛЮЧЁН (управление заблокировано • {ModConfig.AutopilotKey.Value} — выкл.)"
                    : "АВТОПИЛОТ-БОТ ВЫКЛЮЧЕН — управление возвращено вам");
            }
        }

        private void ResetState()
        {
            currentTarget = null;
            currentDrone = null;
            lastEngagedDrone = null;
            cachedBestEnemy = null;
            cachedBestDrone = null;
            nextThreatScan = 0f;
            activeCover = null;
            hasMoveGoal = false;
            navCornerCount = 0;
            cachedBleedingFor = null;
            cachedBleeding = null;
            cachedScopeFor = null;
            cachedScope = null;
            cachedHelmetCamFor = null;
            cachedHelmetCam = null;
            if (autopilotHidEyes)
            {
                Eyes.Unseen = null;
                autopilotHidEyes = false;
            }
            stuckTimer = 0f;
            detourUntil = 0f;
            detourDir = Vector3.zero;
            smoothLean = 0f;
            wantAim = wantCrouch = wantProne = wantRun = false;
            burstEndAt = 0f;
            burstCooldownUntil = 0f;
            grenadeThrowTarget = Vector3.zero;
            nextHealCheck = 0f;
            nextMedicCallAt = 0f;
            jamClearingFor = null;
            jamClearReadyAt = 0f;
            StatusText = "ПОИСК ЦЕЛЕЙ";
            ClearTargetInfo();
        }

        /// <summary>
        /// Replaces BattleDirector.Control() while Autopilot is active.
        /// Reads ZERO player mouse/keyboard input!
        /// </summary>
        internal void TickControl(BattleDirector dir)
        {
            CombatBrain me = dir.Possessed;
            if (me == null || !me.Alive || me.Captive != CombatBrain.Captivity.None || me.Body == null || me.Body.Body == null)
            {
                SetActive(false, silent: true);
                return;
            }

            Camera view = refView != null ? refView(dir) : null;
            if (view == null) return;

            // Pause bot actions cleanly while TreatmentScreen is open (matches vanilla BattleDirector.Control)
            if (TreatmentScreen.Active)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                Vector3 curAim = refAimPoint != null ? refAimPoint(dir) : me.Input.AimPoint;
                me.Input = BuildNeutralInput(curAim, dir.FirstPerson, me.Input);
                StatusText = "ЭКРАН ЛЕЧЕНИЯ";
                return;
            }

            // Keep cursor locked nicely during bot watch
            if (!UI.ModUI.IsAnyWindowOpen && Cursor.lockState != CursorLockMode.Locked)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }

            RagdollBody myBody = me.Body.Body;
            if (myBody.Pelvis == null || myBody.Head == null)
            {
                SetActive(false, silent: true);
                return;
            }
            Vector3 myPos = myBody.Pelvis.transform.position;
            Vector3 myEyePos = myBody.Head.transform.position + Vector3.up * 0.05f;
            CarriedRifle rifle = me.Body.Rifle;
            WeaponDef rifleDef = rifle != null ? rifle.Def : null;
            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.08f);
            float simDt = Mathf.Clamp(Time.deltaTime, 0f, 0.1f);

            // Skill parameters by preset (0 = Tactical, 1 = Pro, 2 = Ace)
            int skill = Mathf.Clamp(ModConfig.BotSkillPreset.Value, 0, 2);
            float aimSpeedDeg = skill == 2 ? 420f : (skill == 1 ? 300f : 210f);
            float fireAngleTol = skill == 2 ? 2.2f : (skill == 1 ? 3.2f : 4.5f);
            float recoilCompFactor = skill == 2 ? 0.90f : (skill == 1 ? 0.72f : 0.50f);
            float aimNoiseDeg = skill == 2 ? 0.12f : (skill == 1 ? 0.28f : 0.55f);

            // --- 1. SELF-PRESERVATION / HEALTH CHECK ---
            Physiology vitals = me.Body.Vitals;
            if (cachedBleedingFor != me)
            {
                cachedBleedingFor = me;
                cachedBleeding = me.Body.GetComponent<WoundBleeding>();
            }
            WoundBleeding bleeding = cachedBleeding;
            bool hasOpenWounds = bleeding != null && bleeding.OpenWounds > 0;
            bool injured = vitals != null && (vitals.BloodLost > 450f || vitals.Consciousness < 0.78f || me.Body.Health < 72f || hasOpenWounds);
            bool critical = vitals != null && (vitals.BloodLost > 1000f || vitals.Consciousness < 0.55f || me.Body.Health < 45f);
            bool unconsciousOrDown = (vitals != null && vitals.Consciousness < 0.35f)
                || me.Body.Phase == ActiveRagdollPhase.Collapsing
                || me.Body.Phase == ActiveRagdollPhase.Falling;
            bool reloading = rifle != null && rifle.ReloadProgress > 0f;
            bool isJammed = rifle != null && Weapons.WeaponModSystem.IsWeaponJammed(rifle);
            if (!isJammed || jamClearingFor != rifle)
            {
                jamClearingFor = null;
                jamClearReadyAt = 0f;
            }

            // --- 2. THREAT PERCEPTION (DRONES + HOSTILE SOLDIERS) ---
            FindBestThreats(me, myBody, myEyePos, out AirDrone bestDrone, out CombatBrain bestEnemy, out Vector3 bestHitPos, out Vector3 bestVel, out float bestDist, out bool hasDirectLos);

            currentDrone = bestDrone;
            if (bestDrone != null && bestDrone != lastEngagedDrone)
            {
                lastEngagedDrone = bestDrone;
                TacticalTelemetry.AutopilotDronesEngaged++;
            }
            else if (bestDrone == null)
            {
                lastEngagedDrone = null;
            }
            if (bestEnemy != null)
            {
                currentTarget = bestEnemy;
                lastEnemyPos = bestHitPos;
                lastEnemySeenTime = Time.time;
            }
            else if (currentTarget != null && (!currentTarget.Alive || Time.time - lastEnemySeenTime > 12f))
            {
                currentTarget = null;
            }

            // React immediately if we just got shot at by someone!
            if (bestEnemy == null && me.Body.LastAttacker != null && Time.time - me.Body.LastAttackTime < 3.5f)
            {
                CombatBrain attackerBrain = me.Body.LastAttacker.Brain;
                if (attackerBrain != null && attackerBrain.Alive && attackerBrain.Team != me.Team
                    && attackerBrain.Body != null && attackerBrain.Body.Body != null)
                {
                    RagdollBody ab = attackerBrain.Body.Body;
                    Transform tPart = ab.Chest != null ? ab.Chest.transform : (ab.Pelvis != null ? ab.Pelvis.transform : null);
                    if (tPart != null)
                    {
                        currentTarget = attackerBrain;
                        lastEnemyPos = tPart.position;
                        lastEnemySeenTime = Time.time - 0.5f;
                    }
                }
            }

            // --- 3. SMART WEAPON MANAGEMENT ---
            int desiredWeaponSlot = 0;
            bool wantReload = false;
            bool wantThrowGrenade = false;
            float bandageAt = refBandageAt != null ? refBandageAt(dir) : -10f;
            float injectAt = refInjectAt != null ? refInjectAt(dir) : -10f;
            float medicAt = refMedicAt != null ? refMedicAt(dir) : -10f;

            if (rifle == null || !me.Body.Armed)
            {
                // Draw any stowed loaded weapon if primary was dropped/disarmed
                if (me.Primary != null && !me.Primary.Empty && me.Primary.Stowed)
                    desiredWeaponSlot = 1;
                else if (me.Sidearm != null && !me.Sidearm.Empty && me.Sidearm.Stowed)
                    desiredWeaponSlot = 2;
                else if (me.Shotgun != null && me.Launcher == null && !me.Shotgun.Empty && me.Shotgun.Stowed)
                    desiredWeaponSlot = 3;
            }
            else if (isJammed)
            {
                // Weapon jammed (IDEA-006D): draw loaded unjammed sidearm if close threat, else take cover & clear jam!
                bool closeThreat = hasDirectLos && bestDist < 15f;
                if (closeThreat && me.Sidearm != null && rifle != me.Sidearm && me.Sidearm.Loaded > 0 && me.Sidearm.Stowed
                    && !Weapons.WeaponModSystem.IsWeaponJammed(me.Sidearm))
                {
                    desiredWeaponSlot = 2;
                    jamClearingFor = null;
                    jamClearReadyAt = 0f;
                }
                else
                {
                    if (jamClearingFor != rifle)
                    {
                        jamClearingFor = rifle;
                        float clearDelay = skill == 2 ? 0.85f : (skill == 1 ? 1.10f : 1.35f);
                        jamClearReadyAt = Time.time + clearDelay;
                    }
                    else if (Time.time >= jamClearReadyAt)
                    {
                        if (Weapons.WeaponModSystem.TryClearJam(rifle, showNotice: false))
                        {
                            TacticalTelemetry.AutopilotJamsCleared++;
                        }
                        jamClearingFor = null;
                        jamClearReadyAt = 0f;
                        isJammed = Weapons.WeaponModSystem.IsWeaponJammed(rifle);
                    }
                }
            }
            else
            {
                // Anti-drone shotgun switch if available (SwitchWeapon(2) picks Launcher before Shotgun!)
                if (bestDrone != null && me.Shotgun != null && me.Launcher == null && rifle != me.Shotgun && !me.Shotgun.Empty && me.Shotgun.Stowed && bestDist < 48f)
                {
                    desiredWeaponSlot = 3;
                }
                else if (bestDrone == null && rifle == me.Shotgun && me.Primary != null && !me.Primary.Empty && me.Primary.Stowed && (bestDist > 38f || bestEnemy == null))
                {
                    desiredWeaponSlot = 1;
                }
                // Return from sidearm to primary once sidearm is empty or threat is safely distant/absent (even to clear stowed jam behind cover)
                else if (rifle == me.Sidearm && me.Primary != null && !me.Primary.Empty && me.Primary.Stowed
                    && (rifle.Empty || !hasDirectLos || (bestDist > 22f && !Weapons.WeaponModSystem.IsWeaponJammed(me.Primary))))
                {
                    desiredWeaponSlot = 1;
                }
                // Switch to pistol if primary is empty mid-firefight!
                else if (rifle.Loaded == 0 && rifle.SpareRounds == 0 && me.Sidearm != null && rifle != me.Sidearm && !me.Sidearm.Empty && me.Sidearm.Stowed)
                {
                    desiredWeaponSlot = 2;
                }
                // Emergency sidearm switch if primary empty and enemy very close (<18m)
                else if (rifle.Loaded == 0 && hasDirectLos && bestDist < 18f && me.Sidearm != null && rifle != me.Sidearm && me.Sidearm.Loaded > 0 && me.Sidearm.Stowed)
                {
                    desiredWeaponSlot = 2;
                }
                // Tactical reload when magazine low & safe, or empty
                else if (!reloading && rifle.SpareRounds > 0)
                {
                    int mag = rifleDef != null ? Mathf.Max(1, rifleDef.Magazine) : 30;
                    if (rifle.Loaded == 0 || (!hasDirectLos && rifle.Loaded <= Mathf.Max(2, mag / 4)))
                    {
                        wantReload = true;
                    }
                }

                // Auto fire-mode selection: semi at long range (>58m), auto at close/mid range
                if (rifleDef != null && rifleDef.Auto && rifleDef.Semi)
                {
                    me.SemiAuto = hasDirectLos && bestDist > 58f && bestDrone == null;
                }

                // Auto scope magnification matching target distance!
                if (cachedScopeFor != rifle)
                {
                    cachedScopeFor = rifle;
                    cachedScope = rifle.GetComponentInChildren<ScopeSight>();
                }
                ScopeSight scope = cachedScope;
                if (scope != null && rifleDef != null && rifleDef.MaxZoom > rifleDef.MinZoom + 0.1f)
                {
                    float desiredZoom = bestDist < 35f ? rifleDef.MinZoom
                        : (bestDist < 85f ? Mathf.Lerp(rifleDef.MinZoom, rifleDef.MaxZoom, 0.45f)
                        : Mathf.Lerp(rifleDef.MinZoom, rifleDef.MaxZoom, 0.85f));
                    scope.Zoom = Mathf.MoveTowards(scope.Zoom, Mathf.Clamp(desiredZoom, rifleDef.MinZoom, rifleDef.MaxZoom), dt * 6f);
                }
            }

            // --- 4. AUTO SELF-HEAL ---
            bool canBandage = hasOpenWounds && (me.Bandages > 0 || me.Tourniquets > 0);
            bool canInject = me.Injectors > 0 && me.Body.Analgesia < 0.45f && (me.Body.Health < 70f || (vitals != null && vitals.Consciousness < 0.78f));
            bool canSelfTreat = canBandage || canInject;
            bool needCoverForHeal = ModConfig.BotAutoHeal.Value && (critical || (canSelfTreat && (!hasDirectLos || bestDist > 16f)));
            if (ModConfig.BotAutoHeal.Value && Time.time >= nextHealCheck && (canSelfTreat || critical) && (!hasDirectLos || critical))
            {
                nextHealCheck = Time.time + 1.4f;
                if (canBandage)
                {
                    bandageAt = Time.time;
                    if (refBandageAt != null) refBandageAt(dir) = bandageAt;
                    TacticalTelemetry.AutopilotSelfHeals++;
                }
                else if (canInject)
                {
                    injectAt = Time.time;
                    if (refInjectAt != null) refInjectAt(dir) = injectAt;
                    TacticalTelemetry.AutopilotSelfHeals++;
                }
                if (critical && Time.time >= nextMedicCallAt)
                {
                    nextMedicCallAt = Time.time + 10f;
                    medicAt = Time.time;
                    if (refMedicAt != null) refMedicAt(dir) = medicAt;
                }
            }

            // --- 5. TACTICAL MOVEMENT, COVER, FLANKING & OBJECTIVES ---
            Vector3 moveDir = Vector3.zero;
            bool wantJump = false;
            wantRun = false;
            wantCrouch = false;
            wantProne = false;
            float targetLean = 0f;

            // Emergency dodge from diving FPV drone (check wall clearance before committing strafe side!)
            if (bestDrone is FpvDrone && bestDist < 14f)
            {
                Vector3 toDroneFlat = Flat(bestHitPos - myPos);
                Vector3 side = toDroneFlat.sqrMagnitude > 0.01f
                    ? Vector3.Cross(Vector3.up, toDroneFlat.normalized)
                    : Vector3.Cross(Vector3.up, Flat(view.transform.forward)).normalized;
                if (side.sqrMagnitude > 0.01f
                    && Physics.Raycast(myEyePos, side * strafeSign, 2.2f, SolidMask, QueryTriggerInteraction.Ignore)
                    && !Physics.Raycast(myEyePos, -side * strafeSign, 2.2f, SolidMask, QueryTriggerInteraction.Ignore))
                {
                    strafeSign = -strafeSign;
                }
                moveDir = side * strafeSign;
                wantRun = true;
                StatusText = "УКЛОНЕНИЕ ОТ ДРОНА!";
                SetTargetInfo(1, bestDist);
            }
            else if (needCoverForHeal || reloading || isJammed || me.Suppression > 0.55f)
            {
                // Seek nearest protective CoverPoint!
                Vector3 threatPos = (Time.time - lastEnemySeenTime < 15f) ? lastEnemyPos : (myPos + view.transform.forward * 30f);
                CoverPoint cp = GetOrFindCover(me, myPos, threatPos);
                if (cp != null)
                {
                    float dCover = Flat(cp.Position - myPos).magnitude;
                    if (dCover > 1.35f)
                    {
                        moveDir = ComputeNavDirection(myPos, cp.Position);
                        wantRun = true;
                        StatusText = needCoverForHeal ? "ОТХОД НА ЛЕЧЕНИЕ" : (isJammed ? "УКРЫТИЕ (КЛИН)" : (reloading ? "УКРЫТИЕ (ПЕРЕЗАРЯДКА)" : "УХОД ОТ ОГНЯ"));
                    }
                    else
                    {
                        wantCrouch = true;
                        wantProne = critical;
                        StatusText = needCoverForHeal ? "ПЕРЕВЯЗКА В УКРЫТИИ" : (isJammed ? "УСТРАНЕНИЕ КЛИНА" : (reloading ? "ПЕРЕЗАРЯДКА" : "В УКРЫТИИ"));
                    }
                }
                else
                {
                    wantCrouch = true;
                    wantProne = critical;
                    StatusText = needCoverForHeal ? "САМОПОМОЩЬ" : (isJammed ? "УСТРАНЕНИЕ КЛИНА" : "ПЕРЕЗАРЯДКА");
                }
            }
            else if (bestDrone != null)
            {
                wantCrouch = bestDist > 16f;
                StatusText = "ПВО: СБИВАЮ ДРОН";
                SetTargetInfo(1, bestDist);
            }
            else if (hasDirectLos && bestEnemy != null)
            {
                StatusText = "ОГНЕВОЙ КОНТАКТ";
                SetEnemyTargetInfo(bestEnemy, bestDist);

                if (bestDist < 16f)
                {
                    // Close-quarters dynamic strafe!
                    if (Time.time >= nextStrafeFlip)
                    {
                        strafeSign = -strafeSign;
                        nextStrafeFlip = Time.time + UnityEngine.Random.Range(1.1f, 2.2f);
                    }
                    Vector3 right = Vector3.Cross(Vector3.up, Flat(bestHitPos - myPos)).normalized;
                    moveDir = right * strafeSign * 0.85f;
                    if (bestDist < 6f) moveDir -= Flat(bestHitPos - myPos).normalized * 0.6f;
                }
                else if (bestDist < 75f)
                {
                    // Check if cover is very close so we can fight from cover & lean!
                    CoverPoint cp = GetOrFindCover(me, myPos, bestHitPos, 9f);
                    if (cp != null && Flat(cp.Position - myPos).magnitude > 1.4f && Flat(cp.Position - myPos).magnitude < 8.5f)
                    {
                        moveDir = ComputeNavDirection(myPos, cp.Position);
                        wantCrouch = false;
                    }
                    else
                    {
                        wantCrouch = bestDist > 28f;
                        // Smart corner peeking lean!
                        targetLean = ComputeBestLean(myEyePos, bestHitPos);
                    }
                }
                else
                {
                    // Long range precision: crouch or prone for rock-solid stability
                    wantCrouch = true;
                    if (rifleDef != null && rifleDef.Sight == SightKind.Scope && bestDist > 110f && me.Body.ProneRoom())
                    {
                        wantProne = true;
                        wantCrouch = false;
                    }
                }
            }
            else
            {
                // No direct LOS right now -> Throw grenade if enemy hiding behind cover, else flank / capture!
                if (ModConfig.BotAutoGrenades.Value && bestEnemy == null && currentTarget != null && currentTarget.Alive
                    && Time.time - lastEnemySeenTime < 4.5f && Time.time >= nextGrenadeAt && me.Grenades > 0
                    && me.Body.Phase == ActiveRagdollPhase.Walking && !me.Body.Throwing && !me.Body.Prone)
                {
                    float gDist = Flat(lastEnemyPos - myPos).magnitude;
                    if (gDist >= 11f && gDist <= 30f
                        && !FriendlyNear(me, lastEnemyPos, 12f)
                        && !CivilianNear(lastEnemyPos, 14f))
                    {
                        Vector3 throwAim = lastEnemyPos + Vector3.up * Mathf.Clamp(gDist * 0.22f, 2f, 7f);
                        Vector3 toThrow = throwAim - myEyePos;
                        float tLen = toThrow.magnitude;
                        bool clearLaunch = tLen > 0.5f && !Physics.SphereCast(
                            myEyePos, 0.18f, toThrow / tLen, out _, Mathf.Min(3.5f, tLen - 0.3f), SolidMask, QueryTriggerInteraction.Ignore);
                        if (clearLaunch)
                        {
                            grenadeThrowTarget = throwAim;
                            wantThrowGrenade = true;
                            nextGrenadeAt = Time.time + 9f;
                            TacticalTelemetry.AutopilotGrenadesThrown++;
                            StatusText = "БРОСОК ГРАНАТЫ!";
                            SetTargetInfo(3, gDist);
                        }
                    }
                }

                // Choose strategic navigation goal (Capture Point or Flank enemy!)
                if (!wantThrowGrenade)
                {
                    Vector3 goal = ChooseStrategicGoal(me, myPos, out string goalLabel, out bool hasGoal);
                    if (hasGoal)
                    {
                        moveDir = ComputeNavDirection(myPos, goal);
                        float dGoal = Flat(goal - myPos).magnitude;
                        wantRun = dGoal > 14f && !injured;
                        StatusText = goalLabel;
                        SetTargetInfo(4, dGoal);
                    }
                    else
                    {
                        StatusText = "ПАТРУЛЬ / ОЖИДАНИЕ";
                        ClearTargetInfo();
                    }
                }
            }

            // Anti-stuck check (vault/jump + persistent 0.65s side detour if blocked while moving)
            if (moveDir.sqrMagnitude > 0.05f && !wantCrouch && !wantProne)
            {
                if (Time.time < detourUntil && detourDir.sqrMagnitude > 0.05f)
                {
                    moveDir = detourDir;
                }
                else if ((myPos - stuckCheckPos).sqrMagnitude < 0.12f)
                {
                    stuckTimer += simDt;
                    if (stuckTimer > 0.85f)
                    {
                        wantJump = true;
                        Vector3 perp = Vector3.Cross(Vector3.up, moveDir.normalized);
                        float flipped = -strafeSign;
                        bool flippedBlocked = Physics.Raycast(myEyePos, perp * flipped, 1.8f, SolidMask, QueryTriggerInteraction.Ignore);
                        bool currentBlocked = Physics.Raycast(myEyePos, perp * strafeSign, 1.8f, SolidMask, QueryTriggerInteraction.Ignore);
                        if (!flippedBlocked || currentBlocked)
                        {
                            strafeSign = flipped;
                        }
                        detourDir = (moveDir.normalized * 0.45f + perp * strafeSign * 0.9f).normalized;
                        detourUntil = Time.time + 0.65f;
                        moveDir = detourDir;
                        activeCover = null;
                        nextCoverSearch = Time.time + 0.8f;
                        stuckTimer = 0f;
                        nextPathCalc = 0f;
                        TacticalTelemetry.AutopilotStuckRecoveries++;
                    }
                }
                else
                {
                    stuckCheckPos = myPos;
                    stuckTimer = 0f;
                }
            }
            else
            {
                stuckCheckPos = myPos;
                stuckTimer = 0f;
            }

            // --- 6. BALLISTIC AIM SOLVER & SMOOTH CAMERA ROTATION ---
            float camYaw = refCamYaw != null ? refCamYaw(dir) : 0f;
            float camPitch = refCamPitch != null ? refCamPitch(dir) : 0f;

            Vector3 desiredLookPoint;
            bool engageTarget = !unconsciousOrDown && (bestDrone != null || (hasDirectLos && bestEnemy != null)) && !reloading && !isJammed && !needCoverForHeal;

            if (unconsciousOrDown)
            {
                desiredLookPoint = myEyePos + Quaternion.Euler(0f, camYaw, 0f) * Vector3.forward * 20f;
                wantAim = false;
                moveDir = Vector3.zero;
                wantRun = false;
                StatusText = (vitals != null && vitals.Consciousness < 0.35f) ? "БЕЗ СОЗНАНИЯ" : "ПАДЕНИЕ";
            }
            else if (wantThrowGrenade || me.Body.Throwing)
            {
                desiredLookPoint = grenadeThrowTarget != Vector3.zero
                    ? grenadeThrowTarget
                    : (lastEnemyPos + Vector3.up * Mathf.Clamp(Flat(lastEnemyPos - myPos).magnitude * 0.22f, 2f, 7f));
                wantAim = false;
            }
            else if (engageTarget)
            {
                Vector3 leadPos = ComputeBallisticAimPoint(myEyePos, bestHitPos, bestVel, rifle);
                desiredLookPoint = leadPos;
                wantAim = rifle != null && me.Body.Armed && !reloading && (bestDist > 9f || bestDrone != null || (rifleDef != null && rifleDef.Sight != SightKind.Iron));
            }
            else if (Time.time - lastEnemySeenTime < 6f)
            {
                // Pre-aim last known enemy corner!
                desiredLookPoint = lastEnemyPos;
                wantAim = !wantRun && Flat(lastEnemyPos - myPos).magnitude < 65f;
            }
            else
            {
                // Natural tactical sector scanning while advancing
                if (Time.time >= nextScanYaw)
                {
                    nextScanYaw = Time.time + UnityEngine.Random.Range(1.4f, 2.8f);
                    scanYawOffset = UnityEngine.Random.Range(-22f, 22f);
                }
                Vector3 fwd = moveDir.sqrMagnitude > 0.05f ? moveDir.normalized : Quaternion.Euler(0f, camYaw, 0f) * Vector3.forward;
                Vector3 scanDir = Quaternion.Euler(0f, scanYawOffset, 0f) * fwd;
                desiredLookPoint = myEyePos + scanDir * 35f;
                wantAim = false;
            }

            // Compute desired yaw/pitch from current eye/view position
            Vector3 lookOrigin = view.transform.position;
            Vector3 toTarget = desiredLookPoint - lookOrigin;
            float angleError = 90f;
            if (toTarget.sqrMagnitude > 0.04f)
            {
                Quaternion targetRot = ModCameraUtil.SafeLookRotation(toTarget.normalized, Vector3.up);
                Vector3 eul = targetRot.eulerAngles;
                float targetYaw = eul.y;
                float targetPitch = (eul.x > 180f) ? (eul.x - 360f) : eul.x;
                targetPitch = Mathf.Clamp(targetPitch, -65f, 70f);

                // Subtle human micro-sway so it looks genuinely alive
                if (engageTarget && aimNoiseDeg > 0.01f)
                {
                    targetYaw += (Mathf.PerlinNoise(Time.time * 2.7f, 1.3f) - 0.5f) * 2f * aimNoiseDeg;
                    targetPitch += (Mathf.PerlinNoise(Time.time * 2.3f, 7.9f) - 0.5f) * 2f * aimNoiseDeg;
                }

                float dYaw = Mathf.DeltaAngle(camYaw, targetYaw);
                float dPitch = targetPitch - camPitch;
                angleError = Mathf.Sqrt(dYaw * dYaw + dPitch * dPitch);

                // Smooth proportional + clamped angular velocity
                float turnStep = aimSpeedDeg * dt;
                float factor = 1f - Mathf.Exp(-dt * (engageTarget ? 14f : 7f));
                camYaw += Mathf.Clamp(dYaw * factor * 1.4f, -turnStep, turnStep);
                camPitch = Mathf.Clamp(camPitch + Mathf.Clamp(dPitch * factor * 1.4f, -turnStep, turnStep), -70f, 75f);
            }

            // --- 7. CONTROLLED TRIGGER DISCIPLINE & RECOIL COMPENSATION ---
            bool wantFire = false;
            if (!unconsciousOrDown && engageTarget && rifle != null && me.Body.Armed && !isJammed && rifle.Loaded > 0 && angleError <= fireAngleTol)
            {
                bool friendSafe = bestDrone != null || IsClearOfFriends(me, myBody, rifle.Muzzle, desiredLookPoint);
                if (friendSafe)
                {
                    if (bestDist < 16f || bestDrone != null)
                    {
                        wantFire = true; // Immediate full engagement at close range / drones!
                    }
                    else if (me.SemiAuto || rifleDef == null || !rifleDef.Auto)
                    {
                        // Precision rhythmic semi-auto taps
                        if (Time.time >= burstCooldownUntil)
                        {
                            wantFire = true;
                            float interval = rifleDef != null ? rifleDef.Interval : 0.12f;
                            burstCooldownUntil = Time.time + Mathf.Max(interval * 1.15f, bestDist > 90f ? 0.28f : 0.16f);
                        }
                    }
                    else
                    {
                        // Controlled 3-5 round tactical bursts
                        if (Time.time < burstEndAt)
                        {
                            wantFire = true;
                        }
                        else if (Time.time >= burstCooldownUntil)
                        {
                            float burstDur = rifleDef.Interval * UnityEngine.Random.Range(2.5f, 4.5f);
                            burstEndAt = Time.time + burstDur;
                            burstCooldownUntil = burstEndAt + UnityEngine.Random.Range(0.16f, 0.30f);
                            wantFire = true;
                        }
                    }
                }
            }

            if (wantFire)
            {
                me.TriggerPulled = Time.time;
            }

            // Active recoil & muzzle climb cancellation!
            float lastOwnShot = refLastOwnShot != null ? refLastOwnShot(dir) : -10f;
            float shake = refShake != null ? refShake(dir) : 0f;
            Vector3 punch = refPunch != null ? refPunch(dir) : Vector3.zero;
            Vector3 punchVel = refPunchVel != null ? refPunchVel(dir) : Vector3.zero;
            float climbPending = refClimbPending != null ? refClimbPending(dir) : 0f;
            float yawPending = refYawPending != null ? refYawPending(dir) : 0f;

            if (me.LastShotTime != lastOwnShot)
            {
                lastOwnShot = me.LastShotTime;
                TacticalTelemetry.AutopilotShotsFired++;
                shake = Mathf.Min(1f, shake + 0.22f);
                float rec = rifleDef != null ? rifleDef.Recoil : 1f;
                float mult = (1f - recoilCompFactor); // Smart bot actively controls muzzle rise!
                float climb = dir.MuzzleClimb * 1.1f * rec * mult;
                climbPending += climb;
                yawPending += climb * UnityEngine.Random.Range(-0.25f, 0.25f);
                punchVel += new Vector3(28f * rec * mult, UnityEngine.Random.Range(-6f, 6f) * rec * mult, 0f);
            }

            for (float rem = dt; rem > 0f; rem -= 0.004f)
            {
                float s = Mathf.Min(0.004f, rem);
                punchVel += (-punch * 24f * 24f - punchVel * 24f) * s;
                punch += punchVel * s;
            }
            float cStep = climbPending * (1f - Mathf.Exp(-dt * 28f));
            float yStep = yawPending * (1f - Mathf.Exp(-dt * 28f));
            camPitch = Mathf.Clamp(camPitch - cStep, -70f, 75f);
            climbPending -= cStep;
            camYaw += yStep;
            yawPending -= yStep;
            shake = Mathf.MoveTowards(shake, 0f, dt * 7f);

            // --- 8. UPDATE CAMERA & BATTLEDIRECTOR STATE CLEANLY ---
            bool adsActive = wantAim && me.Body.Armed && !reloading && !isJammed && !me.Body.Throwing;
            float aimBlend = refAimBlend != null ? refAimBlend(dir) : 0f;
            float adsSpeed = rifleDef != null ? Mathf.Clamp(9f / Mathf.Sqrt(Mathf.Max(0.5f, rifleDef.Mass)), 2.8f, 7.5f) : 5f;
            aimBlend = Mathf.MoveTowards(aimBlend, adsActive ? 1f : 0f, dt * adsSpeed);
            float smoothAim = Mathf.SmoothStep(0f, 1f, aimBlend);

            smoothLean = Mathf.MoveTowards(smoothLean, targetLean, dt * 4.5f);

            Quaternion baseRot = Quaternion.Euler(camPitch, camYaw, 0f);
            Quaternion kickedRot = baseRot * Quaternion.Euler(-punch.x, punch.y, punch.z);
            Quaternion camRot = kickedRot;
            if (Mathf.Abs(smoothLean) > 0.01f && dir.FirstPerson)
                camRot *= Quaternion.Euler(0f, 0f, -smoothLean * 7f);

            float fovZoom = (rifleDef != null && rifleDef.Sight == SightKind.Scope) ? 0.92f
                : ((rifleDef != null && rifleDef.Sight == SightKind.Reflex) ? (dir.SightZoom * 0.95f) : dir.SightZoom);
            view.fieldOfView = GameSettings.FieldOfView * Mathf.Lerp(1f, dir.FirstPerson ? fovZoom : dir.AimZoom, smoothAim);
            view.nearClipPlane = dir.FirstPerson ? Mathf.Lerp(0.025f, 0.014f, smoothAim) : 0.08f;

            Vector3 flatFwd = Vector3.ProjectOnPlane(baseRot * Vector3.forward, Vector3.up).normalized;
            Vector3 rightDir = Vector3.Cross(Vector3.up, flatFwd);
            bool useHelmetCam = dir.HelmetCam && !dir.InPeriscope && !dir.InGunSight;

            Vector3 camPos;
            bool closeThirdPerson = false;
            if (dir.FirstPerson)
            {
                Vector3 headEye = myBody.Head.transform.position + Vector3.up * 0.05f + baseRot * Vector3.forward * 0.1f;
                camPos = headEye;
                if (smoothAim > 0f && rifle != null && rifle.Held && fnPocket != null)
                {
                    Vector3 pocket = fnPocket(myBody, flatFwd, me.Body.Prone);
                    Vector3 cheekTarget = rifle.Pistol
                        ? (headEye - baseRot * Vector3.forward * 0.1f)
                        : (pocket + baseRot * rifle.EyeFromButt);
                    Vector3 prevCheek = refCheek != null ? refCheek(dir) : cheekTarget;
                    bool cheekSet = refCheekSet != null && refCheekSet(dir);
                    Vector3 cheek = cheekSet ? Vector3.Lerp(prevCheek, cheekTarget, 1f - Mathf.Exp(-dt * 40f)) : cheekTarget;
                    if (refCheek != null) refCheek(dir) = cheek;
                    if (refCheekSet != null) refCheekSet(dir) = true;

                    camPos = Vector3.Lerp(headEye, cheek, smoothAim);
                    rifle.DriveToEye(cheek, kickedRot);
                    if (!rifle.Pistol)
                    {
                        camPos += baseRot * Vector3.forward * (rifle.StockSlide * smoothAim);
                        camPos -= baseRot * Vector3.forward * (rifle.KickBack * smoothAim);
                    }
                    camRot = Quaternion.Slerp(Quaternion.identity, rifle.Lag, 0.35f * smoothAim) * camRot;
                }
                else
                {
                    if (refCheekSet != null) refCheekSet(dir) = false;
                }

                // Prevent clipping inside walls
                Vector3 headCenter = myBody.Head.transform.position;
                Vector3 delta = camPos - headCenter;
                float dLen = delta.magnitude;
                if (dLen > 0.01f && Physics.SphereCast(headCenter, 0.09f, delta / dLen, out RaycastHit ch, dLen, SolidMask, QueryTriggerInteraction.Ignore))
                {
                    camPos = headCenter + (delta / dLen) * Mathf.Max(0f, ch.distance - 0.02f);
                }
            }
            else
            {
                Vector3 off = Vector3.Lerp(dir.ShoulderOffset, dir.AimOffset + Vector3.up * dir.ShoulderOffset.y, smoothAim);
                Vector3 chestAnchor = (myBody.Chest != null && myBody.Chest.Body != null) ? myBody.Chest.Body.position : (myPos + Vector3.up * 0.45f);
                Vector3 pivot = chestAnchor + Vector3.up * off.y;
                Vector3 ideal = pivot + baseRot * new Vector3(off.x, 0f, off.z);
                Vector3 ray = ideal - pivot;
                camPos = Physics.SphereCast(pivot, 0.25f, ray.normalized, out RaycastHit h3, ray.magnitude, SolidMask, QueryTriggerInteraction.Ignore)
                    ? (pivot + ray.normalized * Mathf.Max(0.04f, h3.distance - 0.06f))
                    : ideal;
                closeThirdPerson = (camPos - pivot).magnitude < 0.7f;
            }

            fnShowOwnHead?.Invoke(dir, !dir.FirstPerson && !useHelmetCam && !closeThirdPerson, (smoothAim > 0.3f && GameSettings.HelmetMount != 3) || closeThirdPerson);
            view.transform.SetPositionAndRotation(Vector3.Lerp(view.transform.position, camPos, dir.FirstPerson ? 1f : (1f - Mathf.Exp(-dt * 18f))), camRot);

            // Handle HelmetCam if active
            if (cachedHelmetCamFor != view)
            {
                cachedHelmetCamFor = view;
                cachedHelmetCam = view.GetComponent<HelmetCam>();
            }
            HelmetCam hc = cachedHelmetCam;
            if (useHelmetCam)
            {
                if (hc == null)
                {
                    hc = view.gameObject.AddComponent<HelmetCam>();
                    cachedHelmetCam = hc;
                }
                Vector3 hPos = CombatSandbox.Demo.HelmetCam.Place(myBody);
                view.transform.SetPositionAndRotation(hPos, camRot);
                view.fieldOfView = GameSettings.HelmetFov * Mathf.Lerp(1f, 0.78f, smoothAim);
                view.nearClipPlane = 0.02f;
                hc.Wearer = me;
                hc.Placed = Time.frameCount;
                if (!hc.enabled) hc.enabled = true;
                Eyes.Unseen = me.Body;
                autopilotHidEyes = true;
            }
            else
            {
                if (hc != null && hc.enabled) hc.enabled = false;
                if (autopilotHidEyes)
                {
                    Eyes.Unseen = null;
                    autopilotHidEyes = false;
                }
            }

            // Compute exact aimPoint along view ray
            Vector3 aimOrigin = view.transform.position;
            Vector3 aimDir = baseRot * Vector3.forward;
            Vector3 computedAimPoint = engageTarget ? desiredLookPoint : (aimOrigin + aimDir * 150f);
            if (!engageTarget && Physics.Raycast(aimOrigin, aimDir, out RaycastHit aimHit, 250f, SightMask, QueryTriggerInteraction.Ignore))
            {
                HitZone hz = ShotQuery.ZoneOf(aimHit.collider);
                if (hz == null || hz.Owner != myBody) computedAimPoint = aimHit.point;
            }

            // Drive third-person rifle toward aim point cleanly
            if (!dir.FirstPerson && me.Body.Armed && !reloading && !isJammed && (adsActive || wantFire) && rifle != null && fnPocket != null)
            {
                Vector3 pocket = fnPocket(myBody, flatFwd, me.Body.Prone);
                bool isRifle = !rifle.Pistol && !rifle.Rocket;
                Vector3 aimVec = computedAimPoint - (pocket + Vector3.up * (isRifle ? (rifle.BoreHeight - 0.02f) : rifle.BoreHeight));
                if (aimVec.sqrMagnitude > 0.4f)
                {
                    Quaternion rRot = ModCameraUtil.SafeLookRotation(aimVec.normalized, Vector3.up);
                    rifle.Drive(isRifle ? rifle.GripForButt(pocket, rRot) : pocket, rRot);
                }
            }

            // Persist updated BattleDirector fields so BattleUI, ScopeSight, Recoil & HUD stay 100% synced!
            if (refCamYaw != null) refCamYaw(dir) = camYaw;
            if (refCamPitch != null) refCamPitch(dir) = camPitch;
            if (refAimBlend != null) refAimBlend(dir) = aimBlend;
            if (refAimOn != null) refAimOn(dir) = wantAim;
            if (refCrouchOn != null) refCrouchOn(dir) = wantCrouch;
            if (refRunOn != null) refRunOn(dir) = wantRun;
            if (refProneOn != null) refProneOn(dir) = wantProne;
            if (refLeanNow != null) refLeanNow(dir) = smoothLean;
            if (refAimPoint != null) refAimPoint(dir) = computedAimPoint;
            if (refLastOwnShot != null) refLastOwnShot(dir) = lastOwnShot;
            if (refShake != null) refShake(dir) = shake;
            if (refPunch != null) refPunch(dir) = punch;
            if (refPunchVel != null) refPunchVel(dir) = punchVel;
            if (refClimbPending != null) refClimbPending(dir) = climbPending;
            if (refYawPending != null) refYawPending(dir) = yawPending;
            if (refLastHealth != null) refLastHealth(dir) = me.Body.Health;

            // Feed our tactical AI PlayerInput into CombatBrain!
            PlayerInput prev = me.Input;
            me.Input = new PlayerInput
            {
                Move = moveDir,
                AimPoint = computedAimPoint,
                Run = wantRun,
                Crouch = wantCrouch,
                Prone = wantProne,
                Aim = wantAim,
                Fire = wantFire,
                FirstPerson = dir.FirstPerson || useHelmetCam,
                Reload = wantReload || prev.Reload,
                Throw = wantThrowGrenade || prev.Throw,
                Jump = wantJump || prev.Jump,
                Lean = smoothLean,
                Weapon = desiredWeaponSlot != 0 ? desiredWeaponSlot : prev.Weapon,
                BandageAt = bandageAt,
                InjectAt = injectAt,
                MedicAt = medicAt,
                RestAt = -10f,
                UseAt = -10f,
                SeatAt = -10f
            };
        }

        private bool TryGetVisibleAimSpot(Vector3 eyePos, RagdollBody myBody, CombatBrain b, out Vector3 aimSpot, out float dist)
        {
            aimSpot = Vector3.zero;
            dist = 999f;
            if (b == null || !b.Alive || b.Captive != 0 || b.Current == CombatBrain.Mode.Captive || b.Body == null || b.Body.Body == null)
                return false;

            RagdollBody eb = b.Body.Body;
            Transform chestTf = eb.Chest != null ? eb.Chest.transform : null;
            Transform headTf = eb.Head != null ? eb.Head.transform : null;
            Transform pelvisTf = eb.Pelvis != null ? eb.Pelvis.transform : null;
            if (chestTf == null && pelvisTf == null && headTf == null) return false;

            Vector3 refPos = chestTf != null ? chestTf.position : (pelvisTf != null ? pelvisTf.position : headTf.position);
            float d = Vector3.Distance(eyePos, refPos);
            if (d > 240f) return false;

            // Prefer head at <= 50m (instant kill!), chest at > 50m (higher hit probability)
            if (headTf != null && d <= 50f && HasLineOfSight(eyePos, headTf.position, myBody, eb))
            {
                aimSpot = headTf.position;
                dist = d;
                return true;
            }
            if (chestTf != null && HasLineOfSight(eyePos, chestTf.position, myBody, eb))
            {
                aimSpot = chestTf.position;
                dist = d;
                return true;
            }
            if (headTf != null && HasLineOfSight(eyePos, headTf.position, myBody, eb))
            {
                aimSpot = headTf.position;
                dist = d;
                return true;
            }
            if (pelvisTf != null && HasLineOfSight(eyePos, pelvisTf.position, myBody, eb))
            {
                aimSpot = pelvisTf.position;
                dist = d;
                return true;
            }
            return false;
        }

        private void FindBestThreats(CombatBrain me, RagdollBody myBody, Vector3 eyePos,
            out AirDrone bestDrone, out CombatBrain bestEnemy, out Vector3 hitPos, out Vector3 vel, out float dist, out bool directLos)
        {
            bestDrone = null;
            bestEnemy = null;
            hitPos = Vector3.zero;
            vel = Vector3.zero;
            dist = 999f;
            directLos = false;

            // Between 10 Hz full scans, refresh LOS & velocity on cached active target for 60 FPS tracking with minimal raycasts
            if (Time.time < nextThreatScan)
            {
                if (ModConfig.BotAntiDrone.Value && cachedBestDrone != null && cachedBestDrone.Team != me.Team && cachedBestDrone.Flying && cachedBestDrone.Spottable)
                {
                    Vector3 dp = cachedBestDrone.transform.position;
                    float dd = Vector3.Distance(eyePos, dp);
                    if (dd <= 65f && HasLineOfSight(eyePos, dp, myBody, null))
                    {
                        bestDrone = cachedBestDrone;
                        hitPos = dp;
                        vel = cachedBestDrone.Velocity;
                        dist = dd;
                        directLos = true;
                        return;
                    }
                    cachedBestDrone = null;
                }
                else
                {
                    cachedBestDrone = null;
                }

                if (cachedBestEnemy != null && cachedBestEnemy != me && cachedBestEnemy.Team != me.Team
                    && TryGetVisibleAimSpot(eyePos, myBody, cachedBestEnemy, out Vector3 cachedSpot, out float cachedDist))
                {
                    bestEnemy = cachedBestEnemy;
                    hitPos = cachedSpot;
                    vel = cachedBestEnemy.Body.Body.CenterVelocity();
                    dist = cachedDist;
                    directLos = true;
                    return;
                }
                cachedBestEnemy = null;
            }

            nextThreatScan = Time.time + 0.10f;

            // 1. Check hostile Drones FIRST (highest survival priority!)
            if (ModConfig.BotAntiDrone.Value && AirDrone.Every != null)
            {
                float bestDroneScore = float.MinValue;
                for (int i = 0; i < AirDrone.Every.Count; i++)
                {
                    AirDrone d = AirDrone.Every[i];
                    if (d == null || d.Team == me.Team || !d.Flying || !d.Spottable) continue;
                    Vector3 dp = d.transform.position;
                    float dd = Vector3.Distance(eyePos, dp);
                    if (dd > 65f) continue;
                    if (!HasLineOfSight(eyePos, dp, myBody, null)) continue;

                    float score = 200f - dd * 2.5f + (d is FpvDrone ? 60f : 0f);
                    if (score > bestDroneScore)
                    {
                        bestDroneScore = score;
                        bestDrone = d;
                        hitPos = dp;
                        vel = d.Velocity;
                        dist = dd;
                        directLos = true;
                    }
                }
                if (bestDrone != null)
                {
                    cachedBestDrone = bestDrone;
                    cachedBestEnemy = null;
                    return;
                }
            }

            // 2. Evaluate all hostile soldiers with tactical threat scoring
            float bestScore = float.MinValue;
            var all = CombatBrain.All;
            if (all == null)
            {
                cachedBestDrone = null;
                cachedBestEnemy = null;
                return;
            }

            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || b == me || b.Team == me.Team) continue;
                if (!TryGetVisibleAimSpot(eyePos, myBody, b, out Vector3 aimSpot, out float d)) continue;

                RagdollBody eb = b.Body.Body;
                float score = 150f - d * 0.9f;
                // Bonus for sticking to current target (prevents twitchy switching)
                if (b == currentTarget) score += 22f;
                // Bonus if enemy is looking/shooting toward us!
                if (eb.Chest != null)
                {
                    Vector3 toMe = (eyePos - eb.Chest.transform.position).normalized;
                    if (Vector3.Dot(eb.Chest.transform.forward, toMe) > 0.65f) score += 35f;
                }
                if (Time.time - b.LastShotTime < 1.5f) score += 25f;
                // High priority for enemy snipers, machine gunners, drone operators
                if (b.Duty == CombatBrain.Role.Sniper || b.Duty == CombatBrain.Role.Gunner || b.Duty == CombatBrain.Role.Operator) score += 20f;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestEnemy = b;
                    hitPos = aimSpot;
                    vel = eb.CenterVelocity();
                    dist = d;
                    directLos = true;
                }
            }

            cachedBestDrone = null;
            cachedBestEnemy = bestEnemy;
        }

        private Vector3 ComputeBallisticAimPoint(Vector3 origin, Vector3 targetPos, Vector3 targetVel, CarriedRifle rifle)
        {
            if (rifle == null || rifle.Def == null) return targetPos;

            WeaponDef def = rifle.Def;
            float d = Vector3.Distance(origin, targetPos);
            float flight = def.FlightTime(d);

            // Lead moving targets (running soldiers & fast FPV drones!)
            Vector3 lead = targetPos + targetVel * Mathf.Clamp(flight, 0f, 0.7f);

            // Compensate gravity drop beyond weapon's zeroing distance
            float zeroDrop = def.Drop(def.Zero) * (d / Mathf.Max(10f, def.Zero));
            float actualDrop = def.Drop(d);
            float extraDrop = Mathf.Max(0f, actualDrop - zeroDrop);
            lead += Vector3.up * extraDrop;

            // Compensate crosswind at long range (>70m)
            if (d > 70f)
            {
                Vector3 dir = (lead - origin).normalized;
                Vector3 right = Vector3.Cross(Vector3.up, dir).normalized;
                float crossWind = Vector3.Dot(Ballistics.Wind, right);
                float drift = def.Drift(d, crossWind);
                lead -= right * drift;
            }

            return lead;
        }

        private bool HasLineOfSight(Vector3 from, Vector3 to, RagdollBody ignoreSelf, RagdollBody targetBody)
        {
            Vector3 vec = to - from;
            float d = vec.magnitude;
            if (d < 0.2f) return true;
            Vector3 dir = vec / d;

            int hitCount = Physics.RaycastNonAlloc(from, dir, losHitsScratch, d, SightMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit h = losHitsScratch[i];
                if (h.distance < 0.15f || h.distance >= d - 0.15f) continue;
                HitZone hz = ShotQuery.ZoneOf(h.collider);
                if (hz != null)
                {
                    if (hz.Owner == ignoreSelf) continue;
                    if (targetBody != null && hz.Owner == targetBody) continue;
                }
                // Ignore glass (can shoot through glass!)
                if (h.collider.GetComponent<GlassPane>() != null) continue;
                return false;
            }
            return true;
        }

        private bool IsClearOfFriends(CombatBrain me, RagdollBody myBody, Vector3 muzzle, Vector3 aimTarget)
        {
            Vector3 dir = aimTarget - muzzle;
            float d = dir.magnitude;
            if (d < 0.5f) return true;
            dir /= d;

            int hitCount = Physics.SphereCastNonAlloc(muzzle, 0.32f, dir, ffHitsScratch, Mathf.Min(d - 0.4f, 120f), 256, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hitCount; i++)
            {
                HitZone hz = ShotQuery.ZoneOf(ffHitsScratch[i].collider);
                if (hz == null || hz.Owner == myBody) continue;
                CombatBrain b = hz.Owner.GetComponent<CombatBrain>();
                if (b != null && b.Team == me.Team && b.Alive) return false;
                // Respect civilian safety on the line of fire too
                if (b == null && hz.Owner.GetComponent<Civilians.CivilianAgent>() != null) return false;
            }
            return true;
        }

        private static Vector3 SoldierPosition(CombatBrain b)
        {
            return (b.Body != null && b.Body.Body != null && b.Body.Body.Pelvis != null && b.Body.Body.Pelvis.Body != null)
                ? b.Here
                : b.transform.position;
        }

        private bool FriendlyNear(CombatBrain me, Vector3 pos, float radius)
        {
            var all = CombatBrain.All;
            if (all == null) return false;
            float r2 = radius * radius;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b != null && b.Alive && b.Team == me.Team && (SoldierPosition(b) - pos).sqrMagnitude < r2)
                    return true;
            }
            return false;
        }

        private static bool CivilianNear(Vector3 pos, float radius)
        {
            var civs = Civilians.CivilianManager.All;
            if (civs == null || civs.Count == 0) return false;
            float r2 = radius * radius;
            for (int i = 0; i < civs.Count; i++)
            {
                Civilians.CivilianAgent c = civs[i];
                if (c != null && c.Alive && (c.Position - pos).sqrMagnitude < r2)
                    return true;
            }
            return false;
        }

        private float ComputeBestLean(Vector3 eyePos, Vector3 enemyPos)
        {
            Vector3 toEnemy = (enemyPos - eyePos).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, Flat(toEnemy)).normalized;
            if (Physics.Raycast(eyePos, toEnemy, 1.3f, SolidMask, QueryTriggerInteraction.Ignore))
            {
                bool rightOpen = !Physics.Raycast(eyePos + right * 0.42f, toEnemy, 3.2f, SolidMask, QueryTriggerInteraction.Ignore);
                bool leftOpen = !Physics.Raycast(eyePos - right * 0.42f, toEnemy, 3.2f, SolidMask, QueryTriggerInteraction.Ignore);
                if (rightOpen) return 1f;
                if (leftOpen) return -1f;
            }
            return 0f;
        }

        private static bool IsValidCoverFor(CombatBrain me, CoverPoint cp, Vector3 myPos, Vector3 threatPos, float maxDist)
        {
            if (cp == null) return false;
            if (cp.Occupant != null && cp.Occupant != me) return false;
            if (Mathf.Abs(cp.Position.y - myPos.y) > 2.5f) return false;
            if (!cp.Protects(threatPos)) return false;
            return Flat(cp.Position - myPos).magnitude <= maxDist;
        }

        private CoverPoint GetOrFindCover(CombatBrain me, Vector3 myPos, Vector3 threatPos, float radius = 16f)
        {
            if (IsValidCoverFor(me, activeCover, myPos, threatPos, radius + 4f))
            {
                return activeCover;
            }
            activeCover = null;
            if (Time.time < nextCoverSearch) return null;
            nextCoverSearch = Time.time + 1.2f;

            CoverPoint best = null;
            float bestScore = float.MinValue;
            TacticalCombatManager mgr = TacticalCombatManager.Instance;
            List<CoverPoint> pool;
            if (mgr != null && mgr.CoverGrid.Count > 0)
            {
                mgr.CoverGrid.QueryRadius(myPos.x, myPos.z, radius, coverScratch);
                pool = coverScratch;
            }
            else
            {
                pool = CoverPoint.All;
            }
            for (int i = 0; i < pool.Count; i++)
            {
                CoverPoint cp = pool[i];
                if (!IsValidCoverFor(me, cp, myPos, threatPos, radius)) continue;
                float d = Flat(cp.Position - myPos).magnitude;
                float score = 30f - d * 1.4f + (cp.Low ? 4f : 6f);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = cp;
                }
            }
            activeCover = best;
            return best;
        }

        private Vector3 ChooseStrategicGoal(CombatBrain me, Vector3 myPos, out string label, out bool hasGoal)
        {
            label = "ПРОДВИЖЕНИЕ";
            hasGoal = false;

            // 1. Capture Mode objectives!
            if (ModConfig.BotPlayObjectives.Value && CaptureMode.Active && CaptureMode.Instance != null && CaptureMode.Instance.Points != null)
            {
                var pts = CaptureMode.Instance.Points;
                CapturePoint bestPt = null;
                float bestScore = float.MinValue;
                for (int i = 0; i < pts.Count; i++)
                {
                    CapturePoint pt = pts[i];
                    if (pt == null) continue;
                    float d = Flat(pt.transform.position - myPos).magnitude;
                    bool owned = pt.Owner == me.Team;
                    // Push enemy/neutral points, or defend friendly point being contested
                    float score = (owned ? -35f : 80f) - d * 0.35f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestPt = pt;
                    }
                }
                if (bestPt != null && Flat(bestPt.transform.position - myPos).magnitude > 6f)
                {
                    label = bestPt.Owner == me.Team ? "ОБОРОНА ТОЧКИ" : "ЗАХВАТ ТОЧКИ";
                    hasGoal = true;
                    return bestPt.transform.position;
                }
            }

            // 2. Flank last known enemy position!
            if (Time.time - lastEnemySeenTime < 15f)
            {
                Vector3 toLast = Flat(lastEnemyPos - myPos);
                float d = toLast.magnitude;
                if (d > 14f)
                {
                    Vector3 side = Vector3.Cross(Vector3.up, toLast.normalized) * strafeSign;
                    Vector3 flankPoint = lastEnemyPos - toLast.normalized * 12f + side * Mathf.Min(16f, d * 0.4f);
                    label = "ФЛАНГОВЫЙ МАНЁВР";
                    hasGoal = true;
                    return flankPoint;
                }
            }

            // 3. Move toward nearest living enemy on the map
            CombatBrain nearest = null;
            Vector3 nearestPos = Vector3.zero;
            float bestD = float.MaxValue;
            var all = CombatBrain.All;
            if (all != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    CombatBrain b = all[i];
                    if (b == null || !b.Alive || b.Team == me.Team || b.Captive != 0 || b.Current == CombatBrain.Mode.Captive) continue;
                    Vector3 bPos = SoldierPosition(b);
                    float d = (bPos - myPos).sqrMagnitude;
                    if (d < bestD)
                    {
                        bestD = d;
                        nearest = b;
                        nearestPos = bPos;
                    }
                }
            }
            if (nearest != null)
            {
                label = "ПОИСК ПРОТИВНИКА";
                hasGoal = true;
                return nearestPos;
            }

            return Vector3.zero;
        }

        private Vector3 ComputeNavDirection(Vector3 from, Vector3 to)
        {
            if (float.IsNaN(from.x) || float.IsNaN(from.z) || float.IsNaN(to.x) || float.IsNaN(to.z)
                || float.IsInfinity(to.x) || float.IsInfinity(to.z))
            {
                return Vector3.zero;
            }
            if (Time.time >= nextPathCalc || !hasMoveGoal || (moveGoal - to).sqrMagnitude > 4f)
            {
                nextPathCalc = Time.time + 0.55f;
                moveGoal = to;
                hasMoveGoal = true;

                Vector3 start = NavMesh.SamplePosition(from, out NavMeshHit hs, 4f, -1) ? hs.position : from;
                Vector3 end = NavMesh.SamplePosition(to, out NavMeshHit he, 6f, -1) ? he.position : to;
                if (NavMesh.CalculatePath(start, end, -1, navPath) && navPath.status != NavMeshPathStatus.PathInvalid)
                {
                    navCornerCount = navPath.GetCornersNonAlloc(navCorners);
                }
                else
                {
                    navCornerCount = 0;
                }
            }

            if (navPath.status != NavMeshPathStatus.PathInvalid && navCornerCount >= 2)
            {
                for (int i = 1; i < navCornerCount; i++)
                {
                    Vector3 seg = Flat(navCorners[i] - from);
                    if (seg.sqrMagnitude > 0.65f)
                    {
                        return seg.normalized;
                    }
                }
            }

            Vector3 direct = Flat(to - from);
            return direct.sqrMagnitude > 0.25f ? direct.normalized : Vector3.zero;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private void ClearTargetInfo()
        {
            if (cachedTargetInfoKind == 0) return;
            cachedTargetInfoKind = 0;
            cachedTargetInfoMeters = -1;
            cachedTargetInfoEnemy = null;
            cachedTargetInfoName = null;
            TargetInfo = "";
        }

        private void SetTargetInfo(int kind, float dist)
        {
            int meters = Mathf.RoundToInt(dist);
            if (cachedTargetInfoKind == kind && cachedTargetInfoMeters == meters) return;
            cachedTargetInfoKind = kind;
            cachedTargetInfoMeters = meters;
            cachedTargetInfoEnemy = null;
            cachedTargetInfoName = null;
            TargetInfo = kind switch
            {
                1 => $"ДРОН {meters}м",
                3 => $"Цель за укрытием ({meters}м)",
                _ => $"{meters}м"
            };
        }

        private void SetEnemyTargetInfo(CombatBrain enemy, float dist)
        {
            int meters = Mathf.RoundToInt(dist);
            if (cachedTargetInfoKind == 2 && cachedTargetInfoEnemy == enemy && cachedTargetInfoMeters == meters) return;
            if (cachedTargetInfoEnemy != enemy)
            {
                cachedTargetInfoEnemy = enemy;
                cachedTargetInfoName = enemy != null ? enemy.name : "Противник";
            }
            cachedTargetInfoKind = 2;
            cachedTargetInfoMeters = meters;
            TargetInfo = $"{cachedTargetInfoName} ({meters}м)";
        }

        private static PlayerInput BuildNeutralInput(Vector3 aimPoint, bool firstPerson, in PlayerInput prev)
        {
            return new PlayerInput
            {
                AimPoint = aimPoint,
                FirstPerson = firstPerson,
                BandageAt = prev.BandageAt > 0f ? prev.BandageAt : -10f,
                InjectAt = prev.InjectAt > 0f ? prev.InjectAt : -10f,
                MedicAt = prev.MedicAt > 0f ? prev.MedicAt : -10f,
                RestAt = prev.RestAt > 0f ? prev.RestAt : -10f,
                UseAt = prev.UseAt > 0f ? prev.UseAt : -10f,
                SeatAt = prev.SeatAt > 0f ? prev.SeatAt : -10f
            };
        }

        // === HARMONY PATCHES ===
        [HarmonyPatch(typeof(BattleDirector), "Control")]
        private static class Patch_BattleDirector_Control
        {
            private static bool Prefix(BattleDirector __instance)
            {
                if (UI.ModUI.IsAnyWindowOpen)
                {
                    // Keep cursor unlocked & soldier calm while using live Workbench (U) or Mod Menu (F8)
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                    if (__instance.Possessed != null)
                    {
                        var cur = __instance.Possessed.Input;
                        __instance.Possessed.Input = BuildNeutralInput(cur.AimPoint, __instance.FirstPerson, cur);
                    }
                    return false;
                }
                if (UI.ContextualRadialMenu.IsOpen)
                {
                    // Lock camera look and suppress shooting/aiming while radial menu is open,
                    // while keeping cursor locked (no camera snap on release!) and allowing WASD movement.
                    if (__instance.Possessed != null)
                    {
                        var cur = __instance.Possessed.Input;
                        var neutral = BuildNeutralInput(cur.AimPoint, __instance.FirstPerson, cur);
                        Camera cam = __instance.View != null ? __instance.View : ModCameraUtil.GetActiveCamera();
                        Vector3 fwd = cam != null ? cam.transform.forward : __instance.Possessed.transform.forward;
                        fwd.y = 0f;
                        if (fwd.sqrMagnitude > 1e-4f) fwd.Normalize(); else fwd = Vector3.forward;
                        Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
                        float h = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
                        float v = (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f);
                        Vector3 move = right * h + fwd * v;
                        if (move.sqrMagnitude > 1f) move.Normalize();
                        neutral.Move = move;
                        neutral.Crouch = Keys.Held(Keys.Act.Crouch) || Input.GetKey(KeyCode.LeftControl);
                        __instance.Possessed.Input = neutral;
                    }
                    return false;
                }
                if (IsActive && Instance != null)
                {
                    Instance.TickControl(__instance);
                    return false; // Completely blocks ALL human player input while Autopilot is ON!
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(GameMenu), "Update")]
        private static class Patch_GameMenu_Update
        {
            private static bool Prefix()
            {
                if (UI.ModUI.LastEscConsumedFrame == Time.frameCount) return false;
                return true;
            }
        }

        [HarmonyPatch(typeof(CommandWheel), "Update")]
        private static class Patch_CommandWheel_Update
        {
            private static bool Prefix()
            {
                // Prevent player from opening order wheel while Autopilot, Radial Menu or Mod UI owns controls
                return !IsActive && !UI.ModUI.IsAnyWindowOpen && !UI.ContextualRadialMenu.IsOpen;
            }
        }
    }
}
