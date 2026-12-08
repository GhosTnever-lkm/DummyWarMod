using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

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
        private Vector3 lastEnemyPos;
        private float lastEnemySeenTime = -100f;

        // Movement / NavMesh / Cover
        private readonly NavMeshPath navPath = new NavMeshPath();
        private Vector3 moveGoal;
        private bool hasMoveGoal;
        private float nextPathCalc;
        private float nextCoverSearch;
        private CoverPoint activeCover;
        private Vector3 stuckCheckPos;
        private float stuckTimer;
        private float strafeSign = 1f;
        private float nextStrafeFlip;

        // Shooting / Burst / Grenade / Heal timers
        private float burstEndAt;
        private float burstCooldownUntil;
        private float nextGrenadeAt;
        private float nextHealCheck;
        private float nextScanYaw;
        private float scanYawOffset;
        private float smoothLean;
        private bool wantAim;
        private bool wantCrouch;
        private bool wantProne;
        private bool wantRun;

        // Reflected BattleDirector camera & state fields so camera works identically to native Control()
        private static readonly FieldInfo fiView = AccessTools.Field(typeof(BattleDirector), "view");
        private static readonly FieldInfo fiCamYaw = AccessTools.Field(typeof(BattleDirector), "camYaw");
        private static readonly FieldInfo fiCamPitch = AccessTools.Field(typeof(BattleDirector), "camPitch");
        private static readonly FieldInfo fiAimBlend = AccessTools.Field(typeof(BattleDirector), "aimBlend");
        private static readonly FieldInfo fiAimOn = AccessTools.Field(typeof(BattleDirector), "aimOn");
        private static readonly FieldInfo fiCrouchOn = AccessTools.Field(typeof(BattleDirector), "crouchOn");
        private static readonly FieldInfo fiRunOn = AccessTools.Field(typeof(BattleDirector), "runOn");
        private static readonly FieldInfo fiProneOn = AccessTools.Field(typeof(BattleDirector), "proneOn");
        private static readonly FieldInfo fiLeanNow = AccessTools.Field(typeof(BattleDirector), "leanNow");
        private static readonly FieldInfo fiAimPoint = AccessTools.Field(typeof(BattleDirector), "aimPoint");
        private static readonly FieldInfo fiLastOwnShot = AccessTools.Field(typeof(BattleDirector), "lastOwnShot");
        private static readonly FieldInfo fiShake = AccessTools.Field(typeof(BattleDirector), "shake");
        private static readonly FieldInfo fiPunch = AccessTools.Field(typeof(BattleDirector), "punch");
        private static readonly FieldInfo fiPunchVel = AccessTools.Field(typeof(BattleDirector), "punchVelocity");
        private static readonly FieldInfo fiClimbPending = AccessTools.Field(typeof(BattleDirector), "climbPending");
        private static readonly FieldInfo fiYawPending = AccessTools.Field(typeof(BattleDirector), "yawPending");
        private static readonly FieldInfo fiEyes = AccessTools.Field(typeof(BattleDirector), "eyes");
        private static readonly FieldInfo fiEyesVel = AccessTools.Field(typeof(BattleDirector), "eyesVelocity");
        private static readonly FieldInfo fiEyesLast = AccessTools.Field(typeof(BattleDirector), "eyesLast");
        private static readonly FieldInfo fiEyesSet = AccessTools.Field(typeof(BattleDirector), "eyesSet");
        private static readonly FieldInfo fiCheek = AccessTools.Field(typeof(BattleDirector), "cheek");
        private static readonly FieldInfo fiCheekSet = AccessTools.Field(typeof(BattleDirector), "cheekSet");
        private static readonly FieldInfo fiShoulder = AccessTools.Field(typeof(BattleDirector), "shoulder");
        private static readonly FieldInfo fiShoulderSet = AccessTools.Field(typeof(BattleDirector), "shoulderSet");
        private static readonly FieldInfo fiSteadyPivot = AccessTools.Field(typeof(BattleDirector), "steadyPivot");
        private static readonly FieldInfo fiPivotVel = AccessTools.Field(typeof(BattleDirector), "pivotVelocity");
        private static readonly FieldInfo fiPivotLast = AccessTools.Field(typeof(BattleDirector), "pivotLast");
        private static readonly FieldInfo fiPivotSet = AccessTools.Field(typeof(BattleDirector), "pivotSet");
        private static readonly FieldInfo fiHelmetHead = AccessTools.Field(typeof(BattleDirector), "helmetHead");
        private static readonly FieldInfo fiHelmetSteadySet = AccessTools.Field(typeof(BattleDirector), "helmetSteadySet");
        private static readonly FieldInfo fiLastHealth = AccessTools.Field(typeof(BattleDirector), "lastHealth");
        private static readonly FieldInfo fiBandageAt = AccessTools.Field(typeof(BattleDirector), "bandagePressedAt");
        private static readonly FieldInfo fiInjectAt = AccessTools.Field(typeof(BattleDirector), "injectPressedAt");
        private static readonly FieldInfo fiMedicAt = AccessTools.Field(typeof(BattleDirector), "medicPressedAt");
        private static readonly MethodInfo miShowOwnHead = AccessTools.Method(typeof(BattleDirector), "ShowOwnHead");
        private static readonly MethodInfo miPocket = AccessTools.Method(typeof(BattleDirector), "Pocket");

        private const int SolidMask = -261;
        private const int SightMask = -5;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (GameMenu.Blocking || SandboxEditor.Editing) return;
            if (UI.ModUI.IsAnyWindowOpen) return;

            if (Input.GetKeyDown(ModConfig.AutopilotKey.Value))
            {
                Toggle();
            }

            // Auto-disable cleanly if player left soldier or died
            if (active)
            {
                BattleDirector dir = BattleDirector.Instance;
                if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
                {
                    SetActive(false, silent: true);
                }
            }
        }

        public void Toggle()
        {
            BattleDirector dir = BattleDirector.Instance;
            if (!active)
            {
                if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
                {
                    dir?.Notice?.Invoke("Сначала возьмите управление солдатом (F), затем нажмите L");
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
                // Cleanly zero all held inputs so nothing gets stuck when returning control to player!
                dir.Possessed.Input = default(PlayerInput);
                fiAimOn?.SetValue(dir, false);
                fiCrouchOn?.SetValue(dir, false);
                fiRunOn?.SetValue(dir, false);
                fiProneOn?.SetValue(dir, false);
                fiLeanNow?.SetValue(dir, 0f);
            }

            if (!silent)
            {
                UISound.Toggle(on);
                dir?.Notice?.Invoke(on
                    ? "АВТОПИЛОТ-БОТ ВКЛЮЧЁН (управление заблокировано • L — выкл.)"
                    : "АВТОПИЛОТ-БОТ ВЫКЛЮЧЕН — управление возвращено вам");
            }
        }

        private void ResetState()
        {
            currentTarget = null;
            currentDrone = null;
            activeCover = null;
            hasMoveGoal = false;
            stuckTimer = 0f;
            smoothLean = 0f;
            wantAim = wantCrouch = wantProne = wantRun = false;
            burstEndAt = 0f;
            burstCooldownUntil = 0f;
            StatusText = "ПОИСК ЦЕЛЕЙ";
            TargetInfo = "";
        }

        /// <summary>
        /// Replaces BattleDirector.Control() while Autopilot is active.
        /// Reads ZERO player mouse/keyboard input!
        /// </summary>
        internal void TickControl(BattleDirector dir)
        {
            CombatBrain me = dir.Possessed;
            if (me == null || !me.Alive || me.Body == null || me.Body.Body == null)
            {
                SetActive(false, silent: true);
                return;
            }

            Camera view = fiView?.GetValue(dir) as Camera;
            if (view == null) return;

            // Keep cursor locked nicely during bot watch (unless TreatmentScreen is active)
            if (!TreatmentScreen.Active && !UI.ModUI.IsAnyWindowOpen && Cursor.lockState != CursorLockMode.Locked)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }

            RagdollBody myBody = me.Body.Body;
            Vector3 myPos = myBody.Pelvis.transform.position;
            Vector3 myEyePos = myBody.Head.transform.position + Vector3.up * 0.05f;
            CarriedRifle rifle = me.Body.Rifle;
            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.08f);

            // Skill parameters by preset (0 = Tactical, 1 = Pro, 2 = Ace)
            int skill = Mathf.Clamp(ModConfig.BotSkillPreset.Value, 0, 2);
            float aimSpeedDeg = skill == 2 ? 420f : (skill == 1 ? 300f : 210f);
            float fireAngleTol = skill == 2 ? 2.2f : (skill == 1 ? 3.2f : 4.5f);
            float recoilCompFactor = skill == 2 ? 0.90f : (skill == 1 ? 0.72f : 0.50f);
            float aimNoiseDeg = skill == 2 ? 0.12f : (skill == 1 ? 0.28f : 0.55f);

            // --- 1. SELF-PRESERVATION / HEALTH CHECK ---
            Physiology vitals = me.Body.Vitals;
            WoundBleeding bleeding = me.Body.GetComponent<WoundBleeding>();
            bool hasOpenWounds = bleeding != null && bleeding.WoundCount > 0;
            bool injured = vitals != null && (vitals.BloodLost > 450f || vitals.Consciousness < 0.78f || me.Body.Health < 72f || hasOpenWounds);
            bool critical = vitals != null && (vitals.BloodLost > 1000f || vitals.Consciousness < 0.55f || me.Body.Health < 45f);
            bool reloading = rifle != null && rifle.ReloadProgress > 0f;

            // --- 2. THREAT PERCEPTION (DRONES + HOSTILE SOLDIERS) ---
            FindBestThreats(me, myBody, myEyePos, out AirDrone bestDrone, out CombatBrain bestEnemy, out Vector3 bestHitPos, out Vector3 bestVel, out float bestDist, out bool hasDirectLos);

            currentDrone = bestDrone;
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
                CombatBrain attackerBrain = me.Body.LastAttacker.GetComponent<CombatBrain>();
                if (attackerBrain != null && attackerBrain.Alive && attackerBrain.Team != me.Team)
                {
                    currentTarget = attackerBrain;
                    lastEnemyPos = attackerBrain.Body.Body.Chest.transform.position;
                    lastEnemySeenTime = Time.time - 0.5f;
                }
            }

            // --- 3. SMART WEAPON MANAGEMENT ---
            int desiredWeaponSlot = 0;
            bool wantReload = false;
            bool wantThrowGrenade = false;
            float bandageAt = (float)(fiBandageAt?.GetValue(dir) ?? -10f);
            float injectAt = (float)(fiInjectAt?.GetValue(dir) ?? -10f);
            float medicAt = (float)(fiMedicAt?.GetValue(dir) ?? -10f);

            if (rifle != null)
            {
                // Anti-drone shotgun switch if available!
                if (bestDrone != null && me.Shotgun != null && rifle != me.Shotgun && !me.Shotgun.Empty && bestDist < 48f)
                {
                    desiredWeaponSlot = 3;
                }
                else if (bestDrone == null && rifle == me.Shotgun && me.Primary != null && !me.Primary.Empty && (bestDist > 38f || bestEnemy == null))
                {
                    desiredWeaponSlot = 1;
                }
                // Switch to pistol if primary is empty mid-firefight!
                else if (rifle.Loaded == 0 && rifle.SpareRounds == 0 && me.Sidearm != null && rifle != me.Sidearm && !me.Sidearm.Empty)
                {
                    desiredWeaponSlot = 2;
                }
                // Emergency sidearm switch if primary empty and enemy very close (<18m)
                else if (rifle.Loaded == 0 && hasDirectLos && bestDist < 18f && me.Sidearm != null && rifle != me.Sidearm && me.Sidearm.Loaded > 0)
                {
                    desiredWeaponSlot = 2;
                }
                // Tactical reload when magazine low & safe, or empty
                else if (!reloading && rifle.SpareRounds > 0)
                {
                    int mag = Mathf.Max(1, rifle.Def.Magazine);
                    if (rifle.Loaded == 0 || (!hasDirectLos && rifle.Loaded <= Mathf.Max(2, mag / 4)))
                    {
                        wantReload = true;
                    }
                }

                // Auto fire-mode selection: semi at long range (>58m), auto at close/mid range
                if (rifle.Def.Auto && rifle.Def.Semi)
                {
                    me.SemiAuto = hasDirectLos && bestDist > 58f && bestDrone == null;
                }

                // Auto scope magnification matching target distance!
                ScopeSight scope = rifle.GetComponentInChildren<ScopeSight>();
                if (scope != null && rifle.Def.MaxZoom > rifle.Def.MinZoom + 0.1f)
                {
                    float desiredZoom = bestDist < 35f ? rifle.Def.MinZoom
                        : (bestDist < 85f ? Mathf.Lerp(rifle.Def.MinZoom, rifle.Def.MaxZoom, 0.45f)
                        : Mathf.Lerp(rifle.Def.MinZoom, rifle.Def.MaxZoom, 0.85f));
                    scope.Zoom = Mathf.MoveTowards(scope.Zoom, Mathf.Clamp(desiredZoom, rifle.Def.MinZoom, rifle.Def.MaxZoom), dt * 6f);
                }
            }

            // --- 4. AUTO SELF-HEAL ---
            bool needCoverForHeal = ModConfig.BotAutoHeal.Value && (critical || (injured && (!hasDirectLos || bestDist > 16f)));
            if (ModConfig.BotAutoHeal.Value && Time.time >= nextHealCheck && injured && (!hasDirectLos || critical))
            {
                nextHealCheck = Time.time + 1.4f;
                if (hasOpenWounds && (me.Bandages > 0 || me.Tourniquets > 0))
                {
                    bandageAt = Time.time;
                    fiBandageAt?.SetValue(dir, bandageAt);
                }
                else if (me.Injectors > 0 && (me.Body.Health < 70f || (vitals != null && vitals.Consciousness < 0.78f)))
                {
                    injectAt = Time.time;
                    fiInjectAt?.SetValue(dir, injectAt);
                }
                if (critical)
                {
                    medicAt = Time.time;
                    fiMedicAt?.SetValue(dir, medicAt);
                }
            }

            // --- 5. TACTICAL MOVEMENT, COVER, FLANKING & OBJECTIVES ---
            Vector3 moveDir = Vector3.zero;
            bool wantJump = false;
            wantRun = false;
            wantCrouch = false;
            wantProne = false;
            float targetLean = 0f;

            // Emergency dodge from diving FPV drone!
            if (bestDrone != null && bestDist < 11f)
            {
                Vector3 side = Vector3.Cross(Vector3.up, Flat(bestHitPos - myPos)).normalized;
                moveDir = side * strafeSign;
                wantRun = true;
                StatusText = "УКЛОНЕНИЕ ОТ ДРОНА!";
                TargetInfo = $"ДРОН {Mathf.RoundToInt(bestDist)}м";
            }
            else if (needCoverForHeal || reloading || me.Suppression > 0.55f)
            {
                // Seek nearest protective CoverPoint!
                Vector3 threatPos = (Time.time - lastEnemySeenTime < 15f) ? lastEnemyPos : (myPos + view.transform.forward * 30f);
                CoverPoint cp = GetOrFindCover(myPos, threatPos);
                if (cp != null)
                {
                    float dCover = Flat(cp.Position - myPos).magnitude;
                    if (dCover > 1.35f)
                    {
                        moveDir = ComputeNavDirection(myPos, cp.Position);
                        wantRun = true;
                        StatusText = needCoverForHeal ? "ОТХОД НА ЛЕЧЕНИЕ" : (reloading ? "УКРЫТИЕ (ПЕРЕЗАРЯДКА)" : "УХОД ОТ ОГНЯ");
                    }
                    else
                    {
                        wantCrouch = true;
                        wantProne = critical;
                        StatusText = needCoverForHeal ? "ПЕРЕВЯЗКА В УКРЫТИИ" : (reloading ? "ПЕРЕЗАРЯДКА" : "В УКРЫТИИ");
                    }
                }
                else
                {
                    wantCrouch = true;
                    wantProne = critical;
                    StatusText = needCoverForHeal ? "САМОПОМОЩЬ" : "ПЕРЕЗАРЯДКА";
                }
            }
            else if (bestDrone != null)
            {
                wantCrouch = bestDist > 16f;
                StatusText = "ПВО: СБИВАЮ ДРОН";
                TargetInfo = $"ДРОН {Mathf.RoundToInt(bestDist)}м";
            }
            else if (hasDirectLos && bestEnemy != null)
            {
                StatusText = "ОГНЕВОЙ КОНТАКТ";
                TargetInfo = $"{bestEnemy.name} ({Mathf.RoundToInt(bestDist)}м)";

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
                    CoverPoint cp = GetOrFindCover(myPos, bestHitPos, 9f);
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
                    if (rifle != null && rifle.Def.Sight == SightKind.Scope && bestDist > 110f && me.Body.ProneRoom())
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
                    && Time.time - lastEnemySeenTime < 4.5f && Time.time >= nextGrenadeAt && me.Grenades > 0)
                {
                    float gDist = Flat(lastEnemyPos - myPos).magnitude;
                    if (gDist >= 11f && gDist <= 30f && !FriendlyNear(me, lastEnemyPos, 10f))
                    {
                        wantThrowGrenade = true;
                        nextGrenadeAt = Time.time + 9f;
                        StatusText = "БРОСОК ГРАНАТЫ!";
                        TargetInfo = $"Цель за укрытием ({Mathf.RoundToInt(gDist)}м)";
                    }
                }

                // Choose strategic navigation goal (Capture Point or Flank enemy!)
                if (!wantThrowGrenade)
                {
                    Vector3 goal = ChooseStrategicGoal(me, myPos, out string goalLabel);
                    if (goal != Vector3.zero)
                    {
                        moveDir = ComputeNavDirection(myPos, goal);
                        float dGoal = Flat(goal - myPos).magnitude;
                        wantRun = dGoal > 14f && !injured;
                        StatusText = goalLabel;
                        TargetInfo = $"{Mathf.RoundToInt(dGoal)}м";
                    }
                    else
                    {
                        StatusText = "ПАТРУЛЬ / ОЖИДАНИЕ";
                        TargetInfo = "";
                    }
                }
            }

            // Anti-stuck check (vault/jump + side detour if blocked while moving)
            if (moveDir.sqrMagnitude > 0.05f && !wantCrouch && !wantProne)
            {
                if ((myPos - stuckCheckPos).sqrMagnitude < 0.12f)
                {
                    stuckTimer += dt;
                    if (stuckTimer > 0.85f)
                    {
                        wantJump = true;
                        strafeSign = -strafeSign;
                        moveDir = (moveDir + Vector3.Cross(Vector3.up, moveDir) * strafeSign * 0.9f).normalized;
                        stuckTimer = 0f;
                        nextPathCalc = 0f;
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
            float camYaw = (float)(fiCamYaw?.GetValue(dir) ?? 0f);
            float camPitch = (float)(fiCamPitch?.GetValue(dir) ?? 0f);

            Vector3 desiredLookPoint;
            bool engageTarget = (bestDrone != null || (hasDirectLos && bestEnemy != null)) && !reloading && !needCoverForHeal;

            if (wantThrowGrenade)
            {
                desiredLookPoint = lastEnemyPos + Vector3.up * Mathf.Clamp(Flat(lastEnemyPos - myPos).magnitude * 0.22f, 2f, 7f);
                wantAim = false;
            }
            else if (engageTarget)
            {
                Vector3 leadPos = ComputeBallisticAimPoint(myEyePos, bestHitPos, bestVel, rifle);
                desiredLookPoint = leadPos;
                wantAim = rifle != null && me.Body.Armed && !reloading && (bestDist > 9f || bestDrone != null || rifle.Def.Sight != SightKind.Iron);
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
                Quaternion targetRot = Quaternion.LookRotation(toTarget.normalized, Vector3.up);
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
            if (engageTarget && rifle != null && me.Body.Armed && rifle.Loaded > 0 && angleError <= fireAngleTol)
            {
                bool friendSafe = bestDrone != null || IsClearOfFriends(me, myBody, rifle.Muzzle, desiredLookPoint);
                if (friendSafe)
                {
                    if (bestDist < 16f || bestDrone != null)
                    {
                        wantFire = true; // Immediate full engagement at close range / drones!
                    }
                    else if (me.SemiAuto || !rifle.Def.Auto)
                    {
                        // Precision rhythmic semi-auto taps
                        if (Time.time >= burstCooldownUntil)
                        {
                            wantFire = true;
                            burstCooldownUntil = Time.time + Mathf.Max(rifle.Def.Interval * 1.15f, bestDist > 90f ? 0.28f : 0.16f);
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
                            float burstDur = rifle.Def.Interval * UnityEngine.Random.Range(2.5f, 4.5f);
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
            float lastOwnShot = (float)(fiLastOwnShot?.GetValue(dir) ?? -10f);
            float shake = (float)(fiShake?.GetValue(dir) ?? 0f);
            Vector3 punch = (Vector3)(fiPunch?.GetValue(dir) ?? Vector3.zero);
            Vector3 punchVel = (Vector3)(fiPunchVel?.GetValue(dir) ?? Vector3.zero);
            float climbPending = (float)(fiClimbPending?.GetValue(dir) ?? 0f);
            float yawPending = (float)(fiYawPending?.GetValue(dir) ?? 0f);

            if (me.LastShotTime != lastOwnShot)
            {
                lastOwnShot = me.LastShotTime;
                shake = Mathf.Min(1f, shake + 0.22f);
                float rec = rifle != null ? rifle.Def.Recoil : 1f;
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
            bool adsActive = wantAim && me.Body.Armed && !reloading && !me.Body.Throwing;
            float aimBlend = (float)(fiAimBlend?.GetValue(dir) ?? 0f);
            float adsSpeed = rifle != null ? Mathf.Clamp(9f / Mathf.Sqrt(Mathf.Max(0.5f, rifle.Def.Mass)), 2.8f, 7.5f) : 5f;
            aimBlend = Mathf.MoveTowards(aimBlend, adsActive ? 1f : 0f, dt * adsSpeed);
            float smoothAim = Mathf.SmoothStep(0f, 1f, aimBlend);

            smoothLean = Mathf.MoveTowards(smoothLean, targetLean, dt * 4.5f);

            Quaternion baseRot = Quaternion.Euler(camPitch, camYaw, 0f);
            Quaternion kickedRot = baseRot * Quaternion.Euler(-punch.x, punch.y, punch.z);
            Quaternion camRot = kickedRot;
            if (Mathf.Abs(smoothLean) > 0.01f && dir.FirstPerson)
                camRot *= Quaternion.Euler(0f, 0f, -smoothLean * 7f);

            float fovZoom = (rifle != null && rifle.Def.Sight == SightKind.Scope) ? 0.92f
                : ((rifle != null && rifle.Def.Sight == SightKind.Reflex) ? (dir.SightZoom * 0.95f) : dir.SightZoom);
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
                if (smoothAim > 0f && rifle != null && rifle.Held)
                {
                    Vector3 pocket = (Vector3)miPocket.Invoke(null, new object[] { myBody, flatFwd, me.Body.Prone });
                    Vector3 cheekTarget = rifle.Pistol
                        ? (headEye - baseRot * Vector3.forward * 0.1f)
                        : (pocket + baseRot * rifle.EyeFromButt);
                    Vector3 prevCheek = (Vector3)(fiCheek?.GetValue(dir) ?? cheekTarget);
                    bool cheekSet = (bool)(fiCheekSet?.GetValue(dir) ?? false);
                    Vector3 cheek = cheekSet ? Vector3.Lerp(prevCheek, cheekTarget, 1f - Mathf.Exp(-dt * 40f)) : cheekTarget;
                    fiCheek?.SetValue(dir, cheek);
                    fiCheekSet?.SetValue(dir, true);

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
                    fiCheekSet?.SetValue(dir, false);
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
                Vector3 pivot = myBody.Chest.Body.position + Vector3.up * off.y;
                Vector3 ideal = pivot + baseRot * new Vector3(off.x, 0f, off.z);
                Vector3 ray = ideal - pivot;
                camPos = Physics.SphereCast(pivot, 0.25f, ray.normalized, out RaycastHit h3, ray.magnitude, SolidMask, QueryTriggerInteraction.Ignore)
                    ? (pivot + ray.normalized * Mathf.Max(0.04f, h3.distance - 0.06f))
                    : ideal;
                closeThirdPerson = (camPos - pivot).magnitude < 0.7f;
            }

            miShowOwnHead?.Invoke(dir, new object[] { !dir.FirstPerson && !useHelmetCam && !closeThirdPerson, (smoothAim > 0.3f && GameSettings.HelmetMount != 3) || closeThirdPerson });
            view.transform.SetPositionAndRotation(Vector3.Lerp(view.transform.position, camPos, dir.FirstPerson ? 1f : (1f - Mathf.Exp(-dt * 18f))), camRot);

            // Handle HelmetCam if active
            HelmetCam hc = view.GetComponent<HelmetCam>();
            if (useHelmetCam)
            {
                if (hc == null) hc = view.gameObject.AddComponent<HelmetCam>();
                Vector3 hPos = CombatSandbox.Demo.HelmetCam.Place(myBody);
                view.transform.SetPositionAndRotation(hPos, camRot);
                view.fieldOfView = GameSettings.HelmetFov * Mathf.Lerp(1f, 0.78f, smoothAim);
                view.nearClipPlane = 0.02f;
                hc.Wearer = me;
                hc.Placed = Time.frameCount;
                if (!hc.enabled) hc.enabled = true;
                Eyes.Unseen = me.Body;
            }
            else
            {
                if (hc != null && hc.enabled) hc.enabled = false;
                Eyes.Unseen = null;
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
            if (!dir.FirstPerson && me.Body.Armed && !reloading && (adsActive || wantFire) && rifle != null)
            {
                Vector3 pocket = (Vector3)miPocket.Invoke(null, new object[] { myBody, flatFwd, me.Body.Prone });
                bool isRifle = !rifle.Pistol && !rifle.Rocket;
                Vector3 aimVec = computedAimPoint - (pocket + Vector3.up * (isRifle ? (rifle.BoreHeight - 0.02f) : rifle.BoreHeight));
                if (aimVec.sqrMagnitude > 0.4f)
                {
                    Quaternion rRot = Quaternion.LookRotation(aimVec.normalized, Vector3.up);
                    rifle.Drive(isRifle ? rifle.GripForButt(pocket, rRot) : pocket, rRot);
                }
            }

            // Persist updated BattleDirector fields so BattleUI, ScopeSight, Recoil & HUD stay 100% synced!
            fiCamYaw?.SetValue(dir, camYaw);
            fiCamPitch?.SetValue(dir, camPitch);
            fiAimBlend?.SetValue(dir, aimBlend);
            fiAimOn?.SetValue(dir, wantAim);
            fiCrouchOn?.SetValue(dir, wantCrouch);
            fiRunOn?.SetValue(dir, wantRun);
            fiProneOn?.SetValue(dir, wantProne);
            fiLeanNow?.SetValue(dir, smoothLean);
            fiAimPoint?.SetValue(dir, computedAimPoint);
            fiLastOwnShot?.SetValue(dir, lastOwnShot);
            fiShake?.SetValue(dir, shake);
            fiPunch?.SetValue(dir, punch);
            fiPunchVel?.SetValue(dir, punchVel);
            fiClimbPending?.SetValue(dir, climbPending);
            fiYawPending?.SetValue(dir, yawPending);
            fiLastHealth?.SetValue(dir, me.Body.Health);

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

        private void FindBestThreats(CombatBrain me, RagdollBody myBody, Vector3 eyePos,
            out AirDrone bestDrone, out CombatBrain bestEnemy, out Vector3 hitPos, out Vector3 vel, out float dist, out bool directLos)
        {
            bestDrone = null;
            bestEnemy = null;
            hitPos = Vector3.zero;
            vel = Vector3.zero;
            dist = 999f;
            directLos = false;

            // 1. Check hostile Drones FIRST (highest survival priority!)
            if (ModConfig.BotAntiDrone.Value && AirDrone.Every != null)
            {
                float bestDroneScore = float.MinValue;
                for (int i = 0; i < AirDrone.Every.Count; i++)
                {
                    AirDrone d = AirDrone.Every[i];
                    if (d == null || d.Team == me.Team) continue;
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
                if (bestDrone != null) return;
            }

            // 2. Evaluate all hostile soldiers with tactical threat scoring
            float bestScore = float.MinValue;
            var all = CombatBrain.All;
            if (all == null) return;

            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || b == me || !b.Alive || b.Team == me.Team || b.Body == null || b.Body.Body == null) continue;
                if (b.Captive != 0) continue; // Don't shoot surrendered POWs!

                RagdollBody eb = b.Body.Body;
                Vector3 chest = eb.Chest.transform.position;
                float d = Vector3.Distance(eyePos, chest);
                if (d > 240f) continue;

                // Prefer head at <= 50m (instant kill!), chest at > 50m (higher hit probability)
                Vector3 head = eb.Head.transform.position;
                Vector3 aimSpot = Vector3.zero;
                bool visible = false;

                if (d <= 50f && HasLineOfSight(eyePos, head, myBody, eb))
                {
                    aimSpot = head;
                    visible = true;
                }
                else if (HasLineOfSight(eyePos, chest, myBody, eb))
                {
                    aimSpot = chest;
                    visible = true;
                }
                else if (HasLineOfSight(eyePos, head, myBody, eb))
                {
                    aimSpot = head;
                    visible = true;
                }
                else if (HasLineOfSight(eyePos, eb.Pelvis.transform.position, myBody, eb))
                {
                    aimSpot = eb.Pelvis.transform.position;
                    visible = true;
                }

                if (!visible) continue;

                float score = 150f - d * 0.9f;
                // Bonus for sticking to current target (prevents twitchy switching)
                if (b == currentTarget) score += 22f;
                // Bonus if enemy is looking/shooting toward us!
                Vector3 toMe = (eyePos - chest).normalized;
                if (Vector3.Dot(eb.Chest.transform.forward, toMe) > 0.65f) score += 35f;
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

            RaycastHit[] hits = Physics.RaycastAll(from, dir, d, SightMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit h = hits[i];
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

            RaycastHit[] hits = Physics.SphereCastAll(muzzle, 0.32f, dir, Mathf.Min(d - 0.4f, 120f), 256, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                HitZone hz = ShotQuery.ZoneOf(hits[i].collider);
                if (hz == null || hz.Owner == myBody) continue;
                CombatBrain b = hz.Owner.GetComponent<CombatBrain>();
                if (b != null && b.Team == me.Team && b.Alive) return false;
            }
            return true;
        }

        private bool FriendlyNear(CombatBrain me, Vector3 pos, float radius)
        {
            var all = CombatBrain.All;
            if (all == null) return false;
            float r2 = radius * radius;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b != null && b.Alive && b.Team == me.Team && (b.transform.position - pos).sqrMagnitude < r2)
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

        private CoverPoint GetOrFindCover(Vector3 myPos, Vector3 threatPos, float radius = 16f)
        {
            if (activeCover != null && activeCover.Protects(threatPos) && Flat(activeCover.Position - myPos).magnitude < radius + 4f)
            {
                return activeCover;
            }
            if (Time.time < nextCoverSearch) return activeCover;
            nextCoverSearch = Time.time + 1.2f;

            CoverPoint best = null;
            float bestScore = float.MinValue;
            CoverPoint[] all = FindObjectsByType<CoverPoint>(FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                CoverPoint cp = all[i];
                if (cp == null || !cp.Protects(threatPos)) continue;
                float d = Flat(cp.Position - myPos).magnitude;
                if (d > radius) continue;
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

        private Vector3 ChooseStrategicGoal(CombatBrain me, Vector3 myPos, out string label)
        {
            label = "ПРОДВИЖЕНИЕ";

            // 1. Capture Mode objectives!
            if (ModConfig.BotPlayObjectives.Value && CaptureMode.Active && CaptureMode.Instance != null && CaptureMode.Instance.Points != null)
            {
                CapturePoint bestPt = null;
                float bestScore = float.MinValue;
                foreach (CapturePoint pt in CaptureMode.Instance.Points)
                {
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
                    return flankPoint;
                }
            }

            // 3. Move toward nearest living enemy on the map
            CombatBrain nearest = null;
            float bestD = float.MaxValue;
            var all = CombatBrain.All;
            if (all != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    CombatBrain b = all[i];
                    if (b == null || !b.Alive || b.Team == me.Team || b.Captive != 0) continue;
                    float d = (b.transform.position - myPos).sqrMagnitude;
                    if (d < bestD)
                    {
                        bestD = d;
                        nearest = b;
                    }
                }
            }
            if (nearest != null)
            {
                label = "ПОИСК ПРОТИВНИКА";
                return nearest.transform.position;
            }

            return Vector3.zero;
        }

        private Vector3 ComputeNavDirection(Vector3 from, Vector3 to)
        {
            if (Time.time >= nextPathCalc || !hasMoveGoal || (moveGoal - to).sqrMagnitude > 4f)
            {
                nextPathCalc = Time.time + 0.55f;
                moveGoal = to;
                hasMoveGoal = true;

                Vector3 start = NavMesh.SamplePosition(from, out NavMeshHit hs, 4f, -1) ? hs.position : from;
                Vector3 end = NavMesh.SamplePosition(to, out NavMeshHit he, 6f, -1) ? he.position : to;
                NavMesh.CalculatePath(start, end, -1, navPath);
            }

            if (navPath.status != NavMeshPathStatus.PathInvalid && navPath.corners != null && navPath.corners.Length >= 2)
            {
                for (int i = 1; i < navPath.corners.Length; i++)
                {
                    Vector3 seg = Flat(navPath.corners[i] - from);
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
                        __instance.Possessed.Input = new PlayerInput
                        {
                            AimPoint = cur.AimPoint,
                            FirstPerson = __instance.FirstPerson
                        };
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
                // Prevent player from opening order wheel while Autopilot or Mod UI owns controls
                return !IsActive && !UI.ModUI.IsAnyWindowOpen;
            }
        }
    }
}
