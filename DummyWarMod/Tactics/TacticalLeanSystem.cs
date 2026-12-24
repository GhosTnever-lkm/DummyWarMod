using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Responsive, deep tactical leaning/peeking system (Q/E):
    /// - Eliminates vanilla double-smoothing lag (4/s -> 4/s) with crisp 11.5-14.5/s transition rates
    /// - Deepens torso roll (~30 deg, safe within 42 deg Chest.Joint limit) and camera roll (~14 deg)
    /// - Adds wall-safe SphereCast lateral head/camera peek offset in 1st person &amp; ADS
    /// - Shifts cheek + rifle.DriveToEye synchronously around the optical axis for 0% ScopeSight parallax
    /// - Dynamically swings 3rd-person shoulder camera left/right across the torso
    /// - Recomputes AimPoint from the peeked camera position via zero-GC RaycastNonAlloc
    /// - Supports Hold (default) and Toggle Q/E modes with auto-reset on sprint/prone/vehicle/death
    /// </summary>
    public sealed class TacticalLeanSystem : MonoBehaviour
    {
        public static TacticalLeanSystem Instance { get; private set; }
        public static float CurrentLean => ModConfig.EnableEnhancedLean == null || ModConfig.EnableEnhancedLean.Value ? currentCamLean : 0f;

        private const int SolidWallMask = -261;
        private const int AimRayMask = -5;

        private static int toggledLeanSide;
        private static float currentCamLean;
        private static float smoothWallScale = 1f;
        private static int lastTrackedBrainId;
        private static readonly HashSet<int> expandedSpineJointIds = new HashSet<int>(128);
        private static readonly HashSet<int> stabilizedPlayerRagdollIds = new HashSet<int>(16);
        private static readonly RaycastHit[] aimHitsScratch = new RaycastHit[16];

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

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ResetLeanState();
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            ResetLeanState();
            expandedSpineJointIds.Clear();
            stabilizedPlayerRagdollIds.Clear();
        }

        public static void ResetLeanState()
        {
            toggledLeanSide = 0;
            currentCamLean = 0f;
            smoothWallScale = 1f;
            lastTrackedBrainId = 0;
        }

        private static LeanTuning BuildTuning()
        {
            return new LeanTuning
            {
                Enabled = ModConfig.EnableEnhancedLean == null || ModConfig.EnableEnhancedLean.Value,
                ToggleMode = ModConfig.LeanToggleMode != null && ModConfig.LeanToggleMode.Value,
                SpeedMultiplier = ModConfig.LeanSpeedMultiplier != null ? ModConfig.LeanSpeedMultiplier.Value : 1.0f,
                DepthMultiplier = ModConfig.LeanDepthMultiplier != null ? ModConfig.LeanDepthMultiplier.Value : 1.0f
            };
        }

        private static float ProbeVanillaAutoCoverLean(BattleDirector dir, CombatBrain possessed)
        {
            if (dir == null || possessed == null || possessed.Body == null || possessed.Body.Body == null) return 0f;
            ArenaTarget body = possessed.Body;
            if (!dir.AimingDownSights || body.Phase != ActiveRagdollPhase.Walking || body.KneelBlend >= 0.5f) return 0f;
            HitZone head = body.Body.Head;
            if (head == null) return 0f;

            float camYaw = TacticalReflectionCache.DirectorCamYawRef != null ? TacticalReflectionCache.DirectorCamYawRef(dir) : head.transform.eulerAngles.y;
            float camPitch = TacticalReflectionCache.DirectorCamPitchRef != null ? TacticalReflectionCache.DirectorCamPitchRef(dir) : 0f;
            Vector3 fwd = Quaternion.Euler(camPitch, camYaw, 0f) * Vector3.forward;
            Vector3 flatFwd = Vector3.ProjectOnPlane(fwd, Vector3.up);
            if (flatFwd.sqrMagnitude < 1e-4f) return 0f;
            flatFwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, flatFwd);
            Vector3 headPos = head.transform.position;

            if (Physics.Raycast(headPos, fwd, 1.1f, SolidWallMask, QueryTriggerInteraction.Ignore))
            {
                if (!Physics.Raycast(headPos + right * 0.38f, fwd, 3f, SolidWallMask, QueryTriggerInteraction.Ignore))
                    return 1f;
                if (!Physics.Raycast(headPos - right * 0.38f, fwd, 3f, SolidWallMask, QueryTriggerInteraction.Ignore))
                    return -1f;
            }
            else if (Mathf.Abs(currentCamLean) > 0.1f)
            {
                float sign = currentCamLean >= 0f ? 1f : -1f;
                if (Physics.Raycast(headPos - right * (0.38f * sign), fwd, 1.1f, SolidWallMask, QueryTriggerInteraction.Ignore))
                    return sign;
            }
            return 0f;
        }

        private struct ControlLeanState
        {
            public bool Active;
            public bool SavedOffsets;
            public Vector3 OrigShoulder;
            public Vector3 OrigAim;
            public LeanStepResult Step;
        }

        [HarmonyPatch(typeof(BattleDirector), "Control")]
        private static class Patch_BattleDirector_Control_Lean
        {
            private static void Prefix(BattleDirector __instance, out ControlLeanState __state)
            {
                __state = default;
                if (ModConfig.EnableEnhancedLean == null || !ModConfig.EnableEnhancedLean.Value)
                {
                    ResetLeanState();
                    return;
                }
                if (__instance == null || __instance.Mode != BattleDirector.ViewMode.Possessed || __instance.Possessed == null || !__instance.Possessed.Alive)
                {
                    ResetLeanState();
                    return;
                }
                if (GameMenu.Blocking || SandboxEditor.Typing || SandboxEditor.Editing || TreatmentScreen.Active
                    || UI.ModUI.IsAnyWindowOpen || UI.OperatorLoadoutUI.IsOpen || UI.ContextualRadialMenu.IsOpen
                    || Autopilot.AutopilotManager.IsActive)
                {
                    return;
                }

                CombatBrain possessed = __instance.Possessed;
                int brainId = possessed.GetInstanceID();
                if (brainId != lastTrackedBrainId)
                {
                    lastTrackedBrainId = brainId;
                    toggledLeanSide = 0;
                    currentCamLean = 0f;
                    smoothWallScale = 1f;
                }

                bool inVeh = possessed.Body != null && possessed.Body.Vehicle != null;
                if (inVeh || __instance.InPeriscope || __instance.InGunSight)
                {
                    toggledLeanSide = 0;
                    currentCamLean = 0f;
                    smoothWallScale = 1f;
                    return;
                }

                LeanTuning tuning = BuildTuning();
                bool runOn = TacticalReflectionCache.DirectorRunOnRef != null && TacticalReflectionCache.DirectorRunOnRef(__instance);
                bool proneOn = TacticalReflectionCache.DirectorProneOnRef != null && TacticalReflectionCache.DirectorProneOnRef(__instance);
                bool moving = Mathf.Abs(Keys.Axis(Keys.Act.Forward, Keys.Act.Back)) > 0.1f
                    || Mathf.Abs(Keys.Axis(Keys.Act.Right, Keys.Act.Left)) > 0.1f;

                float manualAxis = Keys.Axis(Keys.Act.LeanRight, Keys.Act.LeanLeft);
                float autoCoverLean = 0f;
                if (Mathf.Abs(manualAxis) <= 0.01f && toggledLeanSide == 0 && !runOn && !proneOn)
                {
                    autoCoverLean = ProbeVanillaAutoCoverLean(__instance, possessed);
                }

                var inp = new LeanInputState
                {
                    ManualAxis = manualAxis,
                    PressedLeft = Keys.Down(Keys.Act.LeanLeft),
                    PressedRight = Keys.Down(Keys.Act.LeanRight),
                    AutoCoverLean = autoCoverLean,
                    IsSprinting = runOn && moving,
                    IsProne = proneOn,
                    InVehicle = false,
                    IsAlive = possessed.Alive
                };

                LeanStepResult step = TacticalLeanModel.StepCameraLean(currentCamLean, toggledLeanSide, in inp, in tuning, Time.unscaledDeltaTime);
                toggledLeanSide = step.ToggledSide;
                currentCamLean = step.LeanValue;

                __state.Active = true;
                __state.Step = step;

                if (TacticalReflectionCache.DirectorLeanNowRef != null)
                {
                    TacticalReflectionCache.DirectorLeanNowRef(__instance) = step.LeanValue;
                }

                // 3rd-person dynamic shoulder swing left/right across the torso (vanilla SphereCast protects against walls!)
                if (!__instance.FirstPerson && !__instance.HelmetCam && !CameraFx.WeaponCameraController.SideCamActive && Mathf.Abs(step.LeanValue) > 0.002f)
                {
                    __state.SavedOffsets = true;
                    __state.OrigShoulder = __instance.ShoulderOffset;
                    __state.OrigAim = __instance.AimOffset;

                    float depth = tuning.DepthMultiplier;
                    Vector3 sh = __state.OrigShoulder;
                    sh.x = TacticalLeanModel.ComputeThirdPersonShoulderX(sh.x, step.LeanValue, depth);
                    sh.y -= step.FirstPersonDropOffsetM * 0.8f;
                    __instance.ShoulderOffset = sh;

                    Vector3 ao = __state.OrigAim;
                    ao.x = TacticalLeanModel.ComputeThirdPersonShoulderX(ao.x, step.LeanValue, depth);
                    ao.y -= step.FirstPersonDropOffsetM * 0.6f;
                    __instance.AimOffset = ao;
                }
            }

            private static void Postfix(BattleDirector __instance, ControlLeanState __state)
            {
                if (__state.SavedOffsets && __instance != null)
                {
                    __instance.ShoulderOffset = __state.OrigShoulder;
                    __instance.AimOffset = __state.OrigAim;
                }

                if (!__state.Active || __instance == null || __instance.Possessed == null || !__instance.Possessed.Alive)
                    return;

                try
                {
                    CombatBrain possessed = __instance.Possessed;
                    ArenaTarget at = possessed.Body;
                    RagdollBody body = at != null ? at.Body : null;

                    float postVanillaLean = TacticalReflectionCache.DirectorLeanNowRef != null
                        ? TacticalReflectionCache.DirectorLeanNowRef(__instance)
                        : __state.Step.LeanValue;

                    float lean = __state.Step.LeanValue;
                    if (TacticalReflectionCache.DirectorLeanNowRef != null)
                        TacticalReflectionCache.DirectorLeanNowRef(__instance) = lean;

                    PlayerInput inp = possessed.Input;
                    inp.Lean = lean;

                    // 1st-person wall-safe lateral peek, crisp roll, zero-parallax ADS DriveToEye, and AimPoint recomputation
                    if (Mathf.Abs(lean) <= 0.005f)
                    {
                        smoothWallScale = 1f;
                    }
                    else if (__instance.FirstPerson && !__instance.HelmetCam && !__instance.InPeriscope && !__instance.InGunSight
                        && !CameraFx.WeaponCameraController.GunCamActive && !CameraFx.WeaponCameraController.SideCamActive
                        && __instance.View != null && body != null && body.Head != null)
                    {
                        Camera cam = __instance.View;
                        float camYaw = TacticalReflectionCache.DirectorCamYawRef != null ? TacticalReflectionCache.DirectorCamYawRef(__instance) : cam.transform.eulerAngles.y;
                        float camPitch = TacticalReflectionCache.DirectorCamPitchRef != null ? TacticalReflectionCache.DirectorCamPitchRef(__instance) : cam.transform.eulerAngles.x;
                        Quaternion baseRot = Quaternion.Euler(camPitch, camYaw, 0f);
                        Vector3 flatFwd = Vector3.ProjectOnPlane(baseRot * Vector3.forward, Vector3.up);
                        if (flatFwd.sqrMagnitude > 1e-4f) flatFwd.Normalize();
                        else flatFwd = Vector3.forward;
                        Vector3 rightFlat = Vector3.Cross(Vector3.up, flatFwd);

                        float aimBlend = TacticalReflectionCache.DirectorAimBlendRef != null
                            ? Mathf.SmoothStep(0f, 1f, TacticalReflectionCache.DirectorAimBlendRef(__instance))
                            : 0f;
                        CarriedRifle rifle = at.Rifle;
                        float restScale = (rifle != null && rifle.Held && aimBlend > 0.01f)
                            ? Mathf.Clamp01(1f - rifle.RestBlend * aimBlend)
                            : 1f;

                        float latM = Mathf.Lerp(__state.Step.FirstPersonLateralOffsetM, __state.Step.AdsLateralOffsetM, aimBlend);
                        float dropM = Mathf.Lerp(__state.Step.FirstPersonDropOffsetM, __state.Step.AdsDropOffsetM, aimBlend);
                        Vector3 desiredOff = (rightFlat * latM - Vector3.up * dropM) * restScale;

                        Vector3 baseCamPos = cam.transform.position;
                        float offDist = desiredOff.magnitude;
                        float targetWallScale = 1f;
                        if (offDist > 0.002f)
                        {
                            Vector3 offDir = desiredOff / offDist;
                            if (Physics.SphereCast(baseCamPos, 0.09f, offDir, out RaycastHit wallHit, offDist + 0.03f, SolidWallMask, QueryTriggerInteraction.Ignore))
                            {
                                float allowed = Mathf.Max(0f, wallHit.distance - 0.03f);
                                targetWallScale = Mathf.Clamp01(allowed / offDist);
                            }
                        }
                        float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.0001f, 0.05f);
                        float wallAlpha = targetWallScale < smoothWallScale
                            ? (1f - Mathf.Exp(-dt * 35f))
                            : (1f - Mathf.Exp(-dt * 14f));
                        smoothWallScale = Mathf.Lerp(smoothWallScale, targetWallScale, wallAlpha);

                        Vector3 appliedOff = desiredOff * smoothWallScale;
                        Vector3 finalCamPos = baseCamPos + appliedOff;
                        cam.transform.position = finalCamPos;

                        float vanillaRoll = Mathf.Abs(postVanillaLean) > 0.01f ? -postVanillaLean * TacticalLeanModel.VanillaCameraRollDeg : 0f;
                        float targetRoll = -lean * __state.Step.CameraTotalRollDeg;
                        float deltaRoll = targetRoll - vanillaRoll;
                        cam.transform.rotation = cam.transform.rotation * Quaternion.Euler(0f, 0f, deltaRoll);

                        // Synchronously shift & cant rifle around the eye point -> 0% ScopeSight parallax!
                        if (aimBlend > 0.005f && rifle != null && rifle.Held)
                        {
                            Vector3 punch = TacticalReflectionCache.DirectorPunchRef != null ? TacticalReflectionCache.DirectorPunchRef(__instance) : Vector3.zero;
                            Quaternion q2 = baseRot * Quaternion.Euler(-punch.x, punch.y, punch.z);
                            Quaternion leanedLook = q2 * Quaternion.Euler(0f, 0f, targetRoll * aimBlend);
                            Vector3 baseCheek = (TacticalReflectionCache.DirectorCheekRef != null
                                && TacticalReflectionCache.DirectorCheekSetRef != null
                                && TacticalReflectionCache.DirectorCheekSetRef(__instance))
                                ? TacticalReflectionCache.DirectorCheekRef(__instance)
                                : baseCamPos;
                            // NEVER write shiftedCheek back into DirectorCheekRef!
                            // Writing back causes exponential offset buildup (offset / t) and per-frame FPS jitter.
                            rifle.DriveToEye(baseCheek + appliedOff, leanedLook);
                        }

                        // Recompute AimPoint strictly from the peeked camera so shots clear the corner accurately
                        Vector3 rayDir = baseRot * Vector3.forward;
                        Vector3 newAim = finalCamPos + rayDir * 300f;
                        int hits = Physics.RaycastNonAlloc(finalCamPos, rayDir, aimHitsScratch, 300f, AimRayMask, QueryTriggerInteraction.Ignore);
                        float bestDist = float.MaxValue;
                        for (int i = 0; i < hits; i++)
                        {
                            RaycastHit h = aimHitsScratch[i];
                            if (h.collider == null || h.distance <= 0.5f || h.distance >= bestDist) continue;
                            HitZone hz = ShotQuery.ZoneOf(h.collider);
                            if (hz != null && hz.Owner == body) continue;
                            bestDist = h.distance;
                            newAim = h.point;
                        }
                        if (TacticalReflectionCache.DirectorAimPointRef != null)
                            TacticalReflectionCache.DirectorAimPointRef(__instance) = newAim;
                        inp.AimPoint = newAim;
                    }

                    possessed.Input = inp;
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("TacticalLeanSystem.ControlPostfix", ex);
                }
            }
        }

        private static void BoostSolver(HitZone hz)
        {
            if (hz == null || hz.Body == null) return;
            hz.Body.solverIterations = 36;
            hz.Body.solverVelocityIterations = 10;
        }

        [HarmonyPatch(typeof(ArenaTarget), "DriveStandingPose")]
        private static class Patch_ArenaTarget_DriveStandingPose_Lean
        {
            private static void Prefix(ArenaTarget __instance)
            {
                if (ModConfig.EnableEnhancedLean == null || !ModConfig.EnableEnhancedLean.Value) return;
                if (__instance == null || __instance.Body == null) return;

                try
                {
                    bool isPlayer = __instance.Brain != null && __instance.Brain.PlayerControlled;
                    if (TacticalReflectionCache.TargetLeanNowRef != null)
                    {
                        float target = (__instance.Orders.Active && __instance.Phase == ActiveRagdollPhase.Walking)
                            ? Mathf.Clamp(__instance.Orders.Lean, -1f, 1f)
                            : 0f;
                        float cur = TacticalReflectionCache.TargetLeanNowRef(__instance);
                        float dt = Time.fixedDeltaTime;
                        float desiredBodyLean = TacticalLeanModel.StepBodyLean(
                            cur, target, isPlayer, BuildTuning(), dt);
                        TacticalReflectionCache.TargetLeanNowRef(__instance) = TacticalLeanModel.ComputePreVanillaBodyLean(
                            cur, desiredBodyLean, target, dt);
                    }

                    HitZone chest = __instance.Body.Chest;
                    if (chest != null && chest.Joint != null && !chest.Fractured && !chest.Severed && !__instance.Body.Dead)
                    {
                        bool upgradedPlayer = isPlayer && stabilizedPlayerRagdollIds.Add(__instance.Body.GetInstanceID());
                        if (upgradedPlayer || expandedSpineJointIds.Add(chest.Joint.GetInstanceID()))
                        {
                            chest.Joint.angularYLimit = new SoftJointLimit
                            {
                                limit = isPlayer ? TacticalLeanModel.PlayerChestAngularYLimitDeg : TacticalLeanModel.AiChestAngularYLimitDeg
                            };
                            chest.Joint.angularZLimit = new SoftJointLimit
                            {
                                limit = isPlayer ? TacticalLeanModel.PlayerChestAngularZLimitDeg : TacticalLeanModel.AiChestAngularZLimitDeg
                            };
                            chest.Joint.projectionAngle = isPlayer ? 12f : 10f;
                            chest.Joint.projectionDistance = isPlayer ? 0.015f : 0.012f;
                        }

                        if (upgradedPlayer)
                        {
                            RagdollBody rag = __instance.Body;
                            BoostSolver(rag.Pelvis);
                            BoostSolver(rag.Chest);
                            BoostSolver(rag.Head);
                            for (int i = 0; i < 2; i++)
                            {
                                if (rag.UpperArms != null && i < rag.UpperArms.Length) BoostSolver(rag.UpperArms[i]);
                                if (rag.Forearms != null && i < rag.Forearms.Length) BoostSolver(rag.Forearms[i]);
                                if (rag.Hands != null && i < rag.Hands.Length) BoostSolver(rag.Hands[i]);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("TacticalLeanSystem.DriveStandingPose", ex);
                }
            }
        }

        [HarmonyPatch(typeof(ArenaTarget), "Drive", new[] { typeof(HitZone), typeof(Quaternion), typeof(float), typeof(float), typeof(float), typeof(float), typeof(float) })]
        private static class Patch_ArenaTarget_Drive_ChestLean
        {
            private static void Prefix(
                ArenaTarget __instance,
                HitZone part,
                ref Quaternion relative,
                ref float spring,
                ref float damping,
                ref float maximum,
                ref float smoothing)
            {
                if (ModConfig.EnableEnhancedLean == null || !ModConfig.EnableEnhancedLean.Value) return;
                if (__instance == null || __instance.Phase != ActiveRagdollPhase.Walking || __instance.Body == null || part != __instance.Body.Chest)
                    return;

                float lean = __instance.Leaning;
                if (Mathf.Abs(lean) <= 0.005f) return;

                bool isPlayer = __instance.Brain != null && __instance.Brain.PlayerControlled;
                float depth = isPlayer
                    ? (ModConfig.LeanDepthMultiplier != null ? ModConfig.LeanDepthMultiplier.Value : 1.0f)
                    : 0.65f;
                float extraDeg = TacticalLeanModel.ComputeExtraChestRollDeg(lean, depth);
                relative = relative * Quaternion.Euler(0f, 0f, -extraDeg);
                spring *= isPlayer ? 1.10f : 1.06f;
                damping *= isPlayer ? 1.48f : 1.18f;
                maximum *= isPlayer ? 1.25f : 1.12f;
                smoothing *= isPlayer ? 0.80f : 0.85f;
            }
        }
    }
}
