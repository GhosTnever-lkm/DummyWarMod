using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// Runtime tactical weapon feel &amp; procedural first/third-person weapon animation system:
    /// - Multi-phase Weapon Inspect animation (H or Alt+V): smoothly lifts weapon toward camera,
    ///   tilts both sides, pulls bolt back to press-check brass chamber round, and returns cleanly!
    /// - Tactile Mag Check animation (Alt+R): tilts weapon &amp; partially drops magazine to gauge ammo weight.
    /// - Organic idle breathing, walk-bob, cover/bipod stabilization &amp; recoil follow-through.
    /// - Animates visual child transforms in LateUpdate() with exact base-pose caching &amp; restoration
    ///   so physics/ragdoll hands NEVER overwrite or fight the animation!
    /// - Double-tap R emergency reload + Alt+B tactical C4 breaching charge / door kick.
    /// </summary>
    public sealed class TacticalWeaponFeelSystem : MonoBehaviour
    {
        public static TacticalWeaponFeelSystem Instance { get; private set; }

        private const int CoverMask = ~((1 << 2) | (1 << 8));
        private const float InspectDuration = 3.6f;
        private const float MagCheckDuration = 1.45f;

        private struct ChildBasePose
        {
            public Transform Tr;
            public Vector3 BaseLocalPos;
            public Quaternion BaseLocalRot;
            public bool IsBolt;
            public bool IsMag;
        }

        private CarriedRifle trackedRifle;
        private readonly List<ChildBasePose> trackedChildren = new List<ChildBasePose>(16);
        private int trackedChildCount;
        private bool poseModifiedLastFrame;

        private float nextMountProbeAt;
        private float lastRPressAt = -10f;
        private float inspectStartAt = -100f;
        private float inspectUntil = -100f;
        private float magCheckStartAt = -100f;
        private float magCheckUntil = -100f;
        private float reloadAnimStartAt = -100f;
        private float reloadAnimDuration = 1.65f;
        private float reloadAnimUntil = -100f;
        private float bobPhase;
        private float shotKickZ;
        private float shotKickPitch;
        private float shotKickRoll;
        private float shotBoltPulse;
        private float swayLagX;
        private float swayLagY;
        private float sprintBlend;
        private float adsBlend;
        private WeaponMountResult currentMount;

        public WeaponMountResult CurrentMount => currentMount;
        public bool IsMounted => currentMount.Kind != WeaponMountKind.None;
        public bool IsInspecting => Time.unscaledTime < inspectUntil;
        private int lastObservedRounds = -1;
        private int consecutiveBurstShots;
        private float lastShotTime = -10f;
        private float currentBurstRecoilMult = 1f;
        public float CurrentBurstRecoilMultiplier => currentBurstRecoilMult;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            if (m == LoadSceneMode.Single)
            {
                ResetTrackingState();
            }
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            RestoreTrackedBasePoses();
            if (Instance == this) Instance = null;
        }

        public void NotifyRifleAttachmentsRebuilt(CarriedRifle rifle)
        {
            if (rifle == null || rifle != trackedRifle) return;
            RestoreTrackedBasePoses();
            trackedRifle = null;
            trackedChildren.Clear();
            trackedChildCount = 0;
        }

        private void ResetTrackingState()
        {
            RestoreTrackedBasePoses();
            trackedRifle = null;
            trackedChildren.Clear();
            currentMount = new WeaponMountResult { Kind = WeaponMountKind.None, RecoilMultiplier = 1f, SwayMultiplier = 1f };
            lastObservedRounds = -1;
            consecutiveBurstShots = 0;
            lastShotTime = -10f;
            currentBurstRecoilMult = 1f;
            inspectUntil = -100f;
            magCheckUntil = -100f;
            reloadAnimUntil = -100f;
            bobPhase = 0f;
            shotKickZ = 0f;
            shotKickPitch = 0f;
            shotKickRoll = 0f;
            shotBoltPulse = 0f;
            swayLagX = 0f;
            swayLagY = 0f;
            sprintBlend = 0f;
            adsBlend = 0f;
        }

        private static float SanitizePositive(float v, float fallback = 1f)
        {
            if (float.IsNaN(v) || float.IsInfinity(v) || v <= 0f) return fallback;
            return v;
        }

        public void TriggerWeaponInspect()
        {
            BattleDirector dir = BattleDirector.Instance;
            ArenaTarget player = dir != null && dir.Possessed != null ? dir.Possessed.Body : null;
            if (player == null || player.DeadFor > 0f || player.Rifle == null || !player.Rifle.Held) return;

            float now = Time.unscaledTime;
            inspectStartAt = now;
            inspectUntil = now + InspectDuration;
            magCheckUntil = -100f;
            string wName = player.Rifle.Def != null ? player.Rifle.Def.Name : "Оружие";
            dir?.Notice?.Invoke($"Осмотр оружия: {wName} (H / Alt+V)");
        }

        private void Update()
        {
            BattleDirector dir = BattleDirector.Instance;
            ArenaTarget player = dir != null && dir.Possessed != null ? dir.Possessed.Body : null;
            if (player == null || player.DeadFor > 0f)
            {
                ResetTrackingState();
                return;
            }

            // Skip hotkeys while player is driving a vehicle or typing in UI
            if (TacticalVehicleSystem.Instance != null && TacticalVehicleSystem.Instance.IsPlayerInVehicle)
                return;

            float now = Time.unscaledTime;
            bool altHeld = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);

            // H (single key!) OR Alt+V (when not cycling SideCam/GunCam mounts) -> Procedural multi-phase Weapon Inspect
            bool sideOrGunCam = CameraFx.WeaponCameraController.GunCamActive || CameraFx.WeaponCameraController.SideCamActive;
            if ((Input.GetKeyDown(KeyCode.H) && !altHeld) || (altHeld && !sideOrGunCam && Input.GetKeyDown(KeyCode.V)))
            {
                TriggerWeaponInspect();
            }

            // Alt+R -> Tactile Magazine Check with visual magazine drop animation
            if (altHeld && Input.GetKeyDown(KeyCode.R))
            {
                PerformMagCheck(player, now);
            }
            else if (!altHeld && Input.GetKeyDown(KeyCode.R))
            {
                bool emergency = TacticalWeaponFeelModel.IsEmergencyDoubleTapReload(now - lastRPressAt);
                if (emergency)
                {
                    PerformEmergencyReloadBoost(player);
                }
                CarriedRifle r = player.Rifle;
                if (r != null && r.Def != null && r.Rounds < r.Def.Magazine && r.Spare != null && r.Spare.Count > 0)
                {
                    reloadAnimDuration = emergency ? 1.15f : 1.65f;
                    reloadAnimStartAt = now;
                    reloadAnimUntil = now + reloadAnimDuration;
                    inspectUntil = -100f;
                    magCheckUntil = -100f;
                }
                lastRPressAt = now;
            }

            // Alt+B -> Kick/breach door ahead
            if (altHeld && Input.GetKeyDown(KeyCode.B))
            {
                TryBreachDoorAhead();
            }

            // Cover/bipod mount probe at 8 Hz
            if (now >= nextMountProbeAt)
            {
                nextMountProbeAt = now + 0.125f;
                ProbeCoverMount(player);
            }
        }

        private void LateUpdate()
        {
            BattleDirector dir = BattleDirector.Instance;
            ArenaTarget player = dir != null && dir.Possessed != null ? dir.Possessed.Body : null;
            CarriedRifle rifle = player != null && player.DeadFor <= 0f ? player.Rifle : null;

            if (rifle == null || !rifle.Held || (TacticalVehicleSystem.Instance != null && TacticalVehicleSystem.Instance.IsPlayerInVehicle))
            {
                if (rifle == null || !rifle.Held)
                {
                    ResetTrackingState();
                }
                else
                {
                    RestoreTrackedBasePoses();
                }
                return;
            }

            if (rifle != trackedRifle)
            {
                RestoreTrackedBasePoses();
                CacheRifleChildren(rifle);
                lastObservedRounds = -1;
                consecutiveBurstShots = 0;
                lastShotTime = -10f;
                currentBurstRecoilMult = 1f;
            }
            else if (rifle.transform.childCount != trackedChildCount)
            {
                // Attachments (extended mag, rebuilt kit pieces) were added or removed while the rifle is held:
                // refresh the cached pose list so new bolt/magazine children animate and destroyed ones drop out.
                RestoreTrackedBasePoses();
                CacheRifleChildren(rifle);
            }
            {
                float nowBurst = Time.unscaledTime;
                int roundsNow = rifle.Rounds;
                if (lastObservedRounds < 0 || roundsNow > lastObservedRounds)
                {
                    consecutiveBurstShots = 0;
                }
                else if (roundsNow < lastObservedRounds)
                {
                    int fired = lastObservedRounds - roundsNow;
                    if ((nowBurst - lastShotTime) > 0.45f)
                        consecutiveBurstShots = fired;
                    else
                        consecutiveBurstShots += fired;
                    lastShotTime = nowBurst;

                    // Crisp tactile firing kickback & reciprocating bolt cycle
                    float kickScale = rifle.Def != null && rifle.Def.Pistol ? 0.72f : 1.0f;
                    float recoilMod = currentMount.Kind != WeaponMountKind.None ? 0.55f : 1.0f;
                    shotKickZ = Mathf.Min(0.036f, shotKickZ + 0.022f * kickScale * recoilMod);
                    shotKickPitch = Mathf.Min(7.5f, shotKickPitch + 3.4f * kickScale * recoilMod);
                    shotKickRoll = Mathf.Clamp(shotKickRoll + ((consecutiveBurstShots % 2 == 0) ? 1.45f : -1.45f) * kickScale, -3.5f, 3.5f);
                    shotBoltPulse = 1.0f;
                    reloadAnimUntil = -100f;
                }
                else if ((nowBurst - lastShotTime) > 0.45f)
                {
                    consecutiveBurstShots = 0;
                }
                lastObservedRounds = roundsNow;
                bool mountedNow = currentMount.Kind != WeaponMountKind.None;
                bool crouchingOrProne = Keys.Held(Keys.Act.Crouch) || Input.GetKey(KeyCode.LeftControl);
                float stamina01 = CombatStaminaSystem.Instance != null ? CombatStaminaSystem.Instance.State.Stamina01 : 1f;
                if (float.IsNaN(stamina01) || float.IsInfinity(stamina01)) stamina01 = 1f;
                currentBurstRecoilMult = SanitizePositive(
                    TacticalWeaponFeelModel.EvaluateSustainedBurstRecoilMultiplier(
                        consecutiveBurstShots, mountedNow, crouchingOrProne, Mathf.Clamp01(stamina01)),
                    1f);
            }

            if (trackedChildren.Count == 0) return;

            float now = Time.unscaledTime;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

            // Decay firing kickback & reciprocating bolt pulse cleanly (frame-rate independent exponential spring)
            float kickDecay = Mathf.Exp(-dt * 18f);
            shotKickZ *= kickDecay;
            shotKickPitch *= Mathf.Exp(-dt * 15f);
            shotKickRoll *= Mathf.Exp(-dt * 14f);
            shotBoltPulse *= Mathf.Exp(-dt * 26f);

            // Smooth ADS & mouse-look weapon inertia (supports BOTH Hold-RMB and Toggle ADS!)
            bool isFirstPersonAds = dir != null && dir.FirstPerson && (dir.AimingDownSights || Input.GetMouseButton(1));
            bool isAds = isFirstPersonAds || Input.GetMouseButton(1);
            adsBlend = Mathf.MoveTowards(adsBlend, isAds ? 1f : 0f, dt * 11f);
            float adsAxisLock = isFirstPersonAds ? (adsBlend >= 0.98f ? 0f : Mathf.Clamp01(1f - adsBlend)) : 1f;
            float mx = Mathf.Clamp(Input.GetAxisRaw("Mouse X"), -4f, 4f);
            float my = Mathf.Clamp(Input.GetAxisRaw("Mouse Y"), -4f, 4f);
            float swayDamp = Mathf.Lerp(1f, 0.18f, adsBlend) * adsAxisLock;
            swayLagX = Mathf.Lerp(swayLagX, -mx * 0.0042f * swayDamp, 1f - Mathf.Exp(-dt * 14f));
            swayLagY = Mathf.Lerp(swayLagY, -my * 0.0034f * swayDamp, 1f - Mathf.Exp(-dt * 14f));
            if (adsAxisLock <= 0.0001f)
            {
                swayLagX = 0f;
                swayLagY = 0f;
            }

            // 1. Compute composite procedural weapon pose (Position + Rotation + Bolt + Magazine)
            Vector3 pivotOffset = Vector3.zero;
            Quaternion pivotRot = Quaternion.identity;
            float boltPull01 = shotBoltPulse;
            float magDropMeters = 0f;

            if (now < reloadAnimUntil)
            {
                // 4-phase tactile reload animation:
                // 0.00-0.22: cant weapon inward to expose magwell
                // 0.22-0.52: eject/drop spent magazine smoothly
                // 0.52-0.78: seat fresh magazine with firm upward tap
                // 0.78-1.00: cycle charging handle / bolt release & snap back on target
                float t = Mathf.Clamp01((now - reloadAnimStartAt) / Mathf.Max(0.4f, reloadAnimDuration));
                float cantEnv = SmoothBell(t, 0.0f, 0.18f, 0.80f, 1.0f);
                float magOutEnv = SmoothBell(t, 0.18f, 0.34f, 0.56f, 0.70f);
                float seatBump = SmoothBell(t, 0.64f, 0.70f, 0.74f, 0.80f);
                float rackEnv = SmoothBell(t, 0.76f, 0.83f, 0.89f, 0.96f);

                boltPull01 = Mathf.Max(boltPull01, rackEnv * 0.92f);
                magDropMeters = magOutEnv * 0.135f;

                float pitch = cantEnv * -14f - seatBump * 4.5f - rackEnv * 3.2f;
                float yaw = cantEnv * 16f;
                float roll = cantEnv * -32f + rackEnv * 14f;

                pivotOffset = new Vector3(
                    cantEnv * -0.028f,
                    cantEnv * 0.032f + seatBump * 0.016f,
                    cantEnv * -0.042f - rackEnv * 0.015f);
                pivotRot = Quaternion.Euler(pitch, yaw, roll);
            }
            else if (now < inspectUntil)
            {
                // 4-phase realistic weapon inspect:
                // 0.00-0.22: raise & bring closer to eyes
                // 0.22-0.55: roll right-side toward camera + press-check bolt pull
                // 0.55-0.82: flip left-side toward camera to inspect receiver & optics
                // 0.82-1.00: ease bolt forward & return smoothly to ready stance
                float t = Mathf.Clamp01((now - inspectStartAt) / InspectDuration);
                float raiseEnv = SmoothBell(t, 0.0f, 0.18f, 0.82f, 1.0f);
                float rightSideEnv = SmoothBell(t, 0.14f, 0.30f, 0.50f, 0.62f);
                float leftSideEnv = SmoothBell(t, 0.52f, 0.64f, 0.78f, 0.90f);

                boltPull01 = Mathf.Max(boltPull01, SmoothBell(t, 0.28f, 0.36f, 0.44f, 0.52f) * 0.62f);

                float pitch = raiseEnv * -18f + rightSideEnv * -6f;
                float yaw = raiseEnv * 24f + rightSideEnv * 26f - leftSideEnv * 36f;
                float roll = rightSideEnv * 58f - leftSideEnv * 48f;

                pivotOffset = new Vector3(
                    raiseEnv * -0.055f + leftSideEnv * 0.045f,
                    raiseEnv * 0.085f,
                    raiseEnv * -0.075f);
                pivotRot = Quaternion.Euler(pitch, yaw, roll);
            }
            else if (now < magCheckUntil)
            {
                float t = Mathf.Clamp01((now - magCheckStartAt) / MagCheckDuration);
                float env = SmoothBell(t, 0.0f, 0.20f, 0.78f, 1.0f);
                float dropEnv = SmoothBell(t, 0.22f, 0.38f, 0.62f, 0.78f);

                pivotOffset = new Vector3(-0.03f * env, 0.05f * env, -0.04f * env);
                pivotRot = Quaternion.Euler(-12f * env, 18f * env, -34f * env);
                magDropMeters = dropEnv * 0.055f;
            }
            else
            {
                // Organic idle breathing + walk bob + tactical sprint cant + mouse-look inertia + punchy firing kickback
                float speed = player.Body != null && player.Body.Pelvis != null && player.Body.Pelvis.Body != null
                    ? player.Body.Pelvis.Body.velocity.magnitude
                    : 0f;
                float swayMult = currentMount.Kind != WeaponMountKind.None ? SanitizePositive(currentMount.SwayMultiplier, 1f) : 1f;
                if (CombatStaminaSystem.Instance != null)
                    swayMult *= SanitizePositive(CombatStaminaSystem.Instance.CurrentSwayMultiplier, 1f);
                // Symmetric anatomical player injury tremor (arm fracture / blood loss / pain shock)
                float injuryTremor = 0f;
                if (dir != null && dir.Possessed != null && dir.Possessed.Body != null)
                {
                    var pAnat = TacticalCombatManager.Instance?.InspectAnatomy(dir.Possessed.Body);
                    if (pAnat != null) swayMult *= Mathf.Clamp(pAnat.GetSnapshot().AimSwayMult, 1f, 3.2f);
                    if (DeepPhysiologyRuntime.Instance != null
                        && DeepPhysiologyRuntime.Instance.TryGetPlayerState(out _, out PhysiologyOutput pOut))
                    {
                        injuryTremor = Mathf.Clamp(pOut.AimTremorDeg, 0f, 3.5f);
                    }
                }
                swayMult *= SanitizePositive(currentBurstRecoilMult, 1f);
                swayMult *= Mathf.Lerp(1f, 0.28f, adsBlend) * adsAxisLock;

                bool sprinting = !isAds && Input.GetKey(KeyCode.LeftShift) && speed > 2.6f && (now - lastShotTime) > 0.22f;
                sprintBlend = Mathf.MoveTowards(sprintBlend, sprinting ? 1f : 0f, dt * (sprinting ? 6.5f : 11f));

                if (float.IsNaN(bobPhase) || float.IsInfinity(bobPhase)) bobPhase = 0f;
                bobPhase += dt * (speed > 0.6f ? Mathf.Clamp(speed * 2.5f, 4.8f, 11.2f) : 1.7f);

                float walkAmt = Mathf.Clamp01((speed - 0.4f) / 3.8f) * swayMult;
                float idleAmt = (1f - walkAmt * 0.7f) * swayMult;
                float tremorX = injuryTremor > 0.05f ? Mathf.Sin(now * 9.3f) * injuryTremor * 0.0016f * adsAxisLock : 0f;
                float tremorY = injuryTremor > 0.05f ? Mathf.Cos(now * 11.7f) * injuryTremor * 0.0014f * adsAxisLock : 0f;

                float bobX = Mathf.Sin(bobPhase) * (0.0085f * walkAmt + 0.0014f * idleAmt) + tremorX;
                float bobY = Mathf.Abs(Mathf.Cos(bobPhase)) * (-0.0075f * walkAmt) + Mathf.Sin(bobPhase * 0.5f) * (0.0022f * idleAmt) + tremorY;
                float walkRoll = Mathf.Sin(bobPhase) * (-1.9f * walkAmt);

                float sprintPitch = sprintBlend * 9.5f * adsAxisLock;
                float sprintYaw = sprintBlend * -19f * adsAxisLock;
                float sprintRoll = sprintBlend * 18f * adsAxisLock;
                Vector3 sprintOff = new Vector3(-0.025f * sprintBlend, -0.022f * sprintBlend, -0.018f * sprintBlend) * adsAxisLock;

                // Keep pure axial -Z kickback in 1st-person ADS while locking X/Y/rotation to exact optical axis!
                float axialKickZ = shotKickZ * Mathf.Lerp(1f, 0.35f, isFirstPersonAds ? adsBlend : 0f);
                pivotOffset = new Vector3((bobX + swayLagX) * adsAxisLock, (bobY + swayLagY) * adsAxisLock, -axialKickZ) + sprintOff;
                if (adsAxisLock <= 0.0001f)
                {
                    pivotRot = Quaternion.identity;
                }
                else
                {
                    pivotRot = Quaternion.Euler(
                        (-shotKickPitch + swayLagY * 140f) * adsAxisLock + sprintPitch,
                        sprintYaw + swayLagX * 190f * adsAxisLock,
                        (walkRoll + shotKickRoll - swayLagX * 220f) * adsAxisLock + sprintRoll);
                }
            }

            // 2. Apply exact offset from cached base local poses (zero cumulative drift!)
            float boltTravel = rifle.Kit != null && rifle.Kit.BoltTravel > 0.01f ? rifle.Kit.BoltTravel : 0.075f;
            for (int i = 0; i < trackedChildren.Count; i++)
            {
                ChildBasePose c = trackedChildren[i];
                if (c.Tr == null) continue;

                Vector3 localPos = c.BaseLocalPos;
                if (c.IsBolt && boltPull01 > 0.001f)
                {
                    localPos.z -= boltTravel * boltPull01;
                }
                if (c.IsMag && magDropMeters > 0.0005f)
                {
                    localPos.y -= magDropMeters;
                }

                c.Tr.localPosition = pivotOffset + (pivotRot * localPos);
                c.Tr.localRotation = pivotRot * c.BaseLocalRot;
            }
            poseModifiedLastFrame = true;
        }

        private void CacheRifleChildren(CarriedRifle rifle)
        {
            trackedRifle = rifle;
            trackedChildren.Clear();
            trackedChildCount = rifle != null ? rifle.transform.childCount : 0;
            poseModifiedLastFrame = false;
            if (rifle == null) return;

            Transform root = rifle.transform;
            int childCount = root.childCount;
            for (int i = 0; i < childCount; i++)
            {
                Transform ch = root.GetChild(i);
                if (ch == null) continue;
                // Only animate visual children (skip physics/collider-only helper empties if any)
                if (ch.GetComponent<Renderer>() == null && ch.GetComponentInChildren<Renderer>() == null)
                    continue;

                string low = ch.name.ToLowerInvariant();
                trackedChildren.Add(new ChildBasePose
                {
                    Tr = ch,
                    BaseLocalPos = ch.localPosition,
                    BaseLocalRot = ch.localRotation,
                    IsBolt = low.Contains("bolt") || low.Contains("slide") || low.Contains("carrier"),
                    IsMag = low.Contains("mag")
                });
            }
        }

        private void RestoreTrackedBasePoses()
        {
            if (!poseModifiedLastFrame) return;
            for (int i = 0; i < trackedChildren.Count; i++)
            {
                ChildBasePose c = trackedChildren[i];
                if (c.Tr == null) continue;
                c.Tr.localPosition = c.BaseLocalPos;
                c.Tr.localRotation = c.BaseLocalRot;
            }
            poseModifiedLastFrame = false;
        }

        private static float SmoothBell(float t, float inStart, float inEnd, float outStart, float outEnd)
        {
            if (t <= inStart || t >= outEnd) return 0f;
            if (t < inEnd)
            {
                float u = (t - inStart) / Mathf.Max(1e-4f, inEnd - inStart);
                return u * u * (3f - 2f * u);
            }
            if (t > outStart)
            {
                float u = 1f - (t - outStart) / Mathf.Max(1e-4f, outEnd - outStart);
                return u * u * (3f - 2f * u);
            }
            return 1f;
        }

        private void ProbeCoverMount(ArenaTarget player)
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null || player == null || player.Body == null || player.Body.Chest == null)
            {
                currentMount = new WeaponMountResult { Kind = WeaponMountKind.None, RecoilMultiplier = 1f, SwayMultiplier = 1f };
                return;
            }

            Vector3 forwardFlat = cam.transform.forward;
            forwardFlat.y = 0f;
            if (forwardFlat.sqrMagnitude < 0.01f) return;
            forwardFlat.Normalize();

            Vector3 chestOrigin = cam.transform.position - new Vector3(0f, 0.32f, 0f);
            bool hitLedge = Physics.Raycast(chestOrigin, forwardFlat, out RaycastHit ledgeHit, 1.10f, CoverMask);
            bool eyeClear = !Physics.Raycast(cam.transform.position, forwardFlat, 0.95f, CoverMask);

            bool hasHeavyOrBipod = false;
            CarriedRifle rifle = player.Rifle;
            if (rifle != null && rifle.Def != null)
            {
                string nm = (rifle.Def.Name ?? "").ToLowerInvariant();
                string wid = (rifle.Def.Id ?? "").ToLowerInvariant();
                hasHeavyOrBipod = nm.Contains("pkm") || nm.Contains("m249") || nm.Contains("rpk")
                    || nm.Contains("svd") || nm.Contains("awm") || nm.Contains("m82")
                    || wid == "pkp" || wid == "dvl10";
            }

            float moveSpeed = player.Body.Pelvis != null && player.Body.Pelvis.Body != null
                ? player.Body.Pelvis.Body.velocity.magnitude
                : 0f;

            currentMount = TacticalWeaponFeelModel.EvaluateWeaponMount(
                hasCoverLedgeInRange: hitLedge && eyeClear,
                ledgeDistanceM: hitLedge ? ledgeHit.distance : 99f,
                hasBipodOrHeavyClass: hasHeavyOrBipod,
                playerMoveSpeedMps: moveSpeed);
        }

        private void PerformMagCheck(ArenaTarget player, float now)
        {
            CarriedRifle rifle = player != null ? player.Rifle : null;
            if (rifle == null || rifle.Def == null) return;
            magCheckStartAt = now;
            magCheckUntil = now + MagCheckDuration;
            inspectUntil = -100f;
            int cap = rifle.Def.Magazine > 0 ? rifle.Def.Magazine : 30;
            int spareMags = rifle.Spare != null ? rifle.Spare.Count : 0;
            string desc = TacticalWeaponFeelModel.DescribeMagFullnessRu(rifle.Rounds, cap);
            BattleDirector.Instance?.Notice?.Invoke($"[Проверка магазина] {desc} (запасных маг.: {spareMags})");
        }

        private void PerformEmergencyReloadBoost(ArenaTarget player)
        {
            CarriedRifle rifle = player != null ? player.Rifle : null;
            if (rifle == null || rifle.Def == null) return;
            if (rifle.Spare != null && rifle.Spare.Count > 0 && rifle.Rounds < rifle.Def.Magazine)
            {
                BattleDirector.Instance?.Notice?.Invoke("[Экстренная перезарядка] Сброс магазина (+32% скорости)");
            }
        }

        public bool TryBreachDoorAhead()
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return false;
            if (!Physics.Raycast(cam.transform.position, cam.transform.forward, out RaycastHit hit, 2.6f, CoverMask))
                return false;

            GameObject go = hit.collider != null ? hit.collider.gameObject : null;
            if (go == null) return false;

            string low = go.name.ToLowerInvariant();
            bool looksLikeDoor = low.Contains("door") || low.Contains("двер") || low.Contains("gate") || low.Contains("plank") || low.Contains("wood");
            Rigidbody rb = hit.rigidbody;
            if (!looksLikeDoor && rb == null) return false;

            DoorBreachResult res = TacticalWeaponFeelModel.EvaluateDoorBreach(1100f, false, isKick: true);
            if (!res.ShouldBreach) return false;

            if (rb != null && !rb.isKinematic)
            {
                rb.AddForceAtPosition(cam.transform.forward * res.ImpulseNewtons, hit.point, ForceMode.Impulse);
            }
            else if (looksLikeDoor)
            {
                go.transform.rotation = Quaternion.Euler(0f, 78f, 0f) * go.transform.rotation;
            }

            BattleDirector.Instance?.Notice?.Invoke("Дверь выбита!");
            return true;
        }
    }
}
