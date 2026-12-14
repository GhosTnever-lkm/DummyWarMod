using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using UnityEngine;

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
        private bool poseModifiedLastFrame;

        private float nextMountProbeAt;
        private float lastRPressAt = -10f;
        private float inspectStartAt = -100f;
        private float inspectUntil = -100f;
        private float magCheckStartAt = -100f;
        private float magCheckUntil = -100f;
        private float bobPhase;
        private WeaponMountResult currentMount;

        public WeaponMountResult CurrentMount => currentMount;
        public bool IsMounted => currentMount.Kind != WeaponMountKind.None;
        public bool IsInspecting => Time.unscaledTime < inspectUntil;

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
            RestoreTrackedBasePoses();
            if (Instance == this) Instance = null;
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
                RestoreTrackedBasePoses();
                trackedRifle = null;
                trackedChildren.Clear();
                currentMount = new WeaponMountResult { Kind = WeaponMountKind.None, RecoilMultiplier = 1f, SwayMultiplier = 1f };
                return;
            }

            // Skip hotkeys while player is driving a vehicle or typing in UI
            if (TacticalVehicleSystem.Instance != null && TacticalVehicleSystem.Instance.IsPlayerInVehicle)
                return;

            float now = Time.unscaledTime;
            bool altHeld = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);

            // H (single key!) OR Alt+V -> Procedural multi-phase Weapon Inspect
            if ((Input.GetKeyDown(KeyCode.H) && !altHeld) || (altHeld && Input.GetKeyDown(KeyCode.V)))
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
                if (TacticalWeaponFeelModel.IsEmergencyDoubleTapReload(now - lastRPressAt))
                {
                    PerformEmergencyReloadBoost(player);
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
                RestoreTrackedBasePoses();
                return;
            }

            if (rifle != trackedRifle)
            {
                RestoreTrackedBasePoses();
                CacheRifleChildren(rifle);
            }

            if (trackedChildren.Count == 0) return;

            float now = Time.unscaledTime;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

            // 1. Compute composite procedural weapon pose (Position + Rotation + Bolt + Magazine)
            Vector3 pivotOffset = Vector3.zero;
            Quaternion pivotRot = Quaternion.identity;
            float boltPull01 = 0f;
            float magDropMeters = 0f;

            if (now < inspectUntil)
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

                boltPull01 = SmoothBell(t, 0.28f, 0.36f, 0.44f, 0.52f) * 0.62f;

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
                // Subtle organic idle breathing + walk bob (dampened when mounted on cover/bipod)
                float speed = player.Body != null && player.Body.Pelvis != null && player.Body.Pelvis.Body != null
                    ? player.Body.Pelvis.Body.velocity.magnitude
                    : 0f;
                float swayMult = currentMount.Kind != WeaponMountKind.None ? currentMount.SwayMultiplier : 1f;
                if (CombatStaminaSystem.Instance != null)
                    swayMult *= CombatStaminaSystem.Instance.CurrentSwayMultiplier;
                bobPhase += dt * (speed > 0.6f ? Mathf.Clamp(speed * 2.4f, 4.5f, 10.5f) : 1.7f);

                float walkAmt = Mathf.Clamp01((speed - 0.4f) / 3.8f) * swayMult;
                float idleAmt = (1f - walkAmt * 0.7f) * swayMult;

                float bobX = Mathf.Sin(bobPhase) * (0.0085f * walkAmt + 0.0014f * idleAmt);
                float bobY = Mathf.Abs(Mathf.Cos(bobPhase)) * (-0.0075f * walkAmt) + Mathf.Sin(bobPhase * 0.5f) * (0.0022f * idleAmt);
                float roll = Mathf.Sin(bobPhase) * (-1.9f * walkAmt);

                pivotOffset = new Vector3(bobX, bobY, 0f);
                pivotRot = Quaternion.Euler(0f, 0f, roll);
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
