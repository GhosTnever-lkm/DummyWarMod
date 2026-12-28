using System;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.CameraFx
{
    /// <summary>
    /// Weapon-Mounted Tactical Camera ("Вид от автомата / Gun Cam") integrated directly into the V (Keys.Act.View) cycle!
    /// Cycle: Third Person -> First Person -> (Helmet Cam if enabled) -> GUN CAM (Вид от автомата) -> Third Person.
    /// Press Alt+V while in Gun Cam to cycle mount position: Top Rail / Side Barrel / Under Barrel!
    /// </summary>
    public sealed class WeaponCameraController : MonoBehaviour
    {
        public static WeaponCameraController Instance { get; private set; }
        public static bool GunCamActive { get; private set; }
        public static bool SideCamActive { get; private set; }
        public static bool RearViewActive { get; private set; }

        public static readonly string[] MountNamesRu =
        {
            "Планка (сверху)",
            "Сбоку ствола",
            "Под стволом (цевьё)"
        };

        private static readonly MethodInfo miShowOwnHead = AccessTools.Method(typeof(BattleDirector), "ShowOwnHead", new[] { typeof(bool), typeof(bool) });
        private static readonly FieldInfo fiAimOn = AccessTools.Field(typeof(BattleDirector), "aimOn");
        private static readonly AccessTools.FieldRef<BattleDirector, bool> refAimOn = BindAimOnRef();
        private static readonly Action<BattleDirector, bool, bool> fnShowOwnHead = BindShowOwnHead();

        private static bool suppressNextViewKey;
        private static bool suppressVanillaRestDown;
        private static RearViewHoldState rearState;
        private static bool rearAppliedLastFrame;
        private static Vector3 savedFwdCamPos;
        private static Quaternion savedFwdCamRot = Quaternion.identity;
        private static Vector3 smoothCamPos;
        private static Quaternion smoothCamRot = Quaternion.identity;
        private static bool smoothPrimed;
        private static CarriedRifle lastTrackedRifle;
        private static CombatBrain lastPossessedBrain;
        private static float droppedGraceUntil;

        private static Camera cachedCam;
        private static HelmetCam cachedHelmetCam;
        private static Camera nearClipCam;
        private static float savedNearClip;
        private static bool nearClipSaved;
        private static float smoothFov = 68f;
        private static bool smoothFovPrimed;
        private static Quaternion sideHeadSteady = Quaternion.identity;
        private static bool sideHeadSteadySet;
        private static float sideSmoothFov = SideCameraModel.HipFovDeg;
        private static bool sideSmoothFovPrimed;
        private static readonly RaycastHit[] sideAimHitsScratch = new RaycastHit[16];

        private static AccessTools.FieldRef<BattleDirector, bool> BindAimOnRef()
        {
            if (fiAimOn == null) return null;
            try { return AccessTools.FieldRefAccess<BattleDirector, bool>(fiAimOn); }
            catch (Exception ex) { ModDiagnostics.LogCaught("WeaponCamera.BindAimOn", ex); return null; }
        }

        private static Action<BattleDirector, bool, bool> BindShowOwnHead()
        {
            if (miShowOwnHead == null) return null;
            try { return (Action<BattleDirector, bool, bool>)Delegate.CreateDelegate(typeof(Action<BattleDirector, bool, bool>), miShowOwnHead); }
            catch (Exception ex) { ModDiagnostics.LogCaught("WeaponCamera.BindShowOwnHead", ex); return null; }
        }

        private static void RestoreNearClip()
        {
            if (nearClipSaved)
            {
                if (nearClipCam != null)
                {
                    nearClipCam.nearClipPlane = (!float.IsNaN(savedNearClip) && !float.IsInfinity(savedNearClip))
                        ? Mathf.Clamp(savedNearClip, 0.01f, 0.5f)
                        : 0.05f;
                }
                nearClipCam = null;
                nearClipSaved = false;
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            if (m == LoadSceneMode.Single) ResetCam();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ResetCam();
            cachedCam = null;
            cachedHelmetCam = null;
            if (Instance == this) Instance = null;
        }

        public static void ResetCam()
        {
            GunCamActive = false;
            SideCamActive = false;
            RearViewActive = false;
            rearState = default;
            rearAppliedLastFrame = false;
            suppressVanillaRestDown = false;
            smoothPrimed = false;
            smoothFovPrimed = false;
            sideHeadSteadySet = false;
            sideSmoothFovPrimed = false;
            lastTrackedRifle = null;
            lastPossessedBrain = null;
            droppedGraceUntil = 0f;
            suppressNextViewKey = false;
            DisableHelmetCamOverlay();
            RestoreNearClip();
        }

        private static void DisableHelmetCamOverlay()
        {
            if (cachedHelmetCam != null && cachedHelmetCam.enabled)
                cachedHelmetCam.enabled = false;
            Eyes.Unseen = null;
        }

        private static int GetSideSign()
        {
            return SideCameraModel.NormalizeSide(ModConfig.SideCameraSide != null ? ModConfig.SideCameraSide.Value : 1);
        }

        public static string ActiveHudLabel()
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null)
                return null;
            if (RearViewActive)
                return "◉ ВИД СЗАДИ [C]";
            if (SideCamActive)
            {
                bool rec = ModConfig.SideCameraBodycamEffect != null && ModConfig.SideCameraBodycamEffect.Value;
                string sideRu = GetSideSign() > 0 ? "Справа" : "Слева";
                return $"{(rec ? "● REC  " : "◉ ")}БОКОВАЯ КАМЕРА [{Keys.Label(Keys.Act.View)}]  •  {sideRu} (Alt+V)";
            }
            if (!GunCamActive) return null;
            CarriedRifle r = dir.Possessed.Body != null ? dir.Possessed.Body.Rifle : null;
            string wName = (r != null && r.Def != null) ? r.Def.Name : "Оружие";
            int m = Mathf.Clamp(ModConfig.GunCameraMount.Value, 0, MountNamesRu.Length - 1);
            return $"● REC  КАМЕРА АВТОМАТА [{Keys.Label(Keys.Act.View)}]  •  {wName}  ({MountNamesRu[m]} • Alt+V)";
        }

        private void Update()
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
            {
                if (GunCamActive || SideCamActive) ResetCam();
                return;
            }

            if ((GunCamActive || SideCamActive) && !GameMenu.Blocking && !SandboxEditor.Typing
                && !TreatmentScreen.Active && !UI.ModUI.IsAnyWindowOpen
                && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))
                && Keys.Down(Keys.Act.View))
            {
                if (SideCamActive)
                {
                    int nextSide = SideCameraModel.ToggleSide(GetSideSign());
                    ModConfig.SideCameraSide.Value = nextSide;
                    suppressNextViewKey = true;
                    dir.Notice?.Invoke($"Боковая камера: {(nextSide > 0 ? "Справа" : "Слева")}");
                }
                else
                {
                    int next = (ModConfig.GunCameraMount.Value + 1) % MountNamesRu.Length;
                    ModConfig.GunCameraMount.Value = next;
                    suppressNextViewKey = true;
                    dir.Notice?.Invoke($"Крепление камеры автомата: {MountNamesRu[next]}");
                }
            }
        }

        // Suppress vanilla V handling when our Prefix already stepped into/out of GunCam or Alt+V cycled mount
        [HarmonyPatch(typeof(Keys), nameof(Keys.Down))]
        private static class Patch_Keys_Down_GunCam
        {
            private static bool Prefix(Keys.Act a, ref bool __result)
            {
                if (a == Keys.Act.View && suppressNextViewKey)
                {
                    __result = false;
                    return false;
                }
                if (a == Keys.Act.Rest && suppressVanillaRestDown)
                {
                    __result = false;
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(BattleDirector), "Control")]
        private static class Patch_BattleDirector_Control
        {
            private static void Prefix(BattleDirector __instance)
            {
                suppressNextViewKey = false;
                suppressVanillaRestDown = false;
                if (rearAppliedLastFrame && __instance != null && __instance.View != null)
                {
                    // Restore forward pose before vanilla Control() so Lerp, WASD and AimPoint stay forward-facing.
                    __instance.View.transform.SetPositionAndRotation(savedFwdCamPos, savedFwdCamRot);
                    rearAppliedLastFrame = false;
                }
                bool gunEnabled = ModConfig.EnableGunCamera != null && ModConfig.EnableGunCamera.Value;
                bool sideEnabled = ModConfig.EnableSideCamera != null && ModConfig.EnableSideCamera.Value;
                bool rearEnabled = ModConfig.EnableRearViewCamera != null && ModConfig.EnableRearViewCamera.Value;
                if ((!gunEnabled && !sideEnabled && !rearEnabled) || __instance == null || __instance.Possessed == null)
                {
                    if (GunCamActive || SideCamActive || RearViewActive || nearClipSaved) ResetCam();
                    return;
                }

                if (TreatmentScreen.Active || UI.ModUI.IsAnyWindowOpen)
                {
                    rearState = default;
                    RearViewActive = false;
                    return;
                }

                bool altHeld = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                bool viewKeyDown = !altHeld && Keys.Down(Keys.Act.View);

                // Evaluate Hold-C 3rd-person rear-view before view switch so V cancels cleanly
                bool isThirdPersonAllowed = __instance.Possessed.Alive
                    && !__instance.FirstPerson && !__instance.HelmetCam
                    && !SideCamActive && !GunCamActive
                    && !__instance.InPeriscope && !__instance.InGunSight;
                bool aimOrFire = Input.GetMouseButton(0) || Input.GetMouseButton(1) || __instance.TestAim || __instance.TestFire;
                var rearOut = RearViewCameraModel.Step(ref rearState, new RearViewInput
                {
                    Enabled = rearEnabled,
                    IsThirdPersonAllowed = isThirdPersonAllowed,
                    MenuOrUiBlocking = GameMenu.Blocking || SandboxEditor.Typing || CommandWheel.Open,
                    AltHeld = altHeld,
                    KeyDown = Input.GetKeyDown(KeyCode.C),
                    KeyHeld = Input.GetKey(KeyCode.C),
                    AimOrFirePressed = aimOrFire,
                    ViewSwitchPressed = viewKeyDown,
                    DeltaSec = Mathf.Clamp(Time.unscaledDeltaTime, 0.0001f, 0.05f)
                });
                suppressVanillaRestDown = rearOut.SuppressVanillaRestDown && Keys.Of(Keys.Act.Rest) == KeyCode.C;
                if (rearOut.EmitShortTapRest && TacticalReflectionCache.DirectorRestPressedAtRef != null)
                {
                    TacticalReflectionCache.DirectorRestPressedAtRef(__instance) = Time.time;
                }
                RearViewActive = rearOut.Active || rearOut.Blend01 > 0.02f;

                if (altHeld && (GunCamActive || SideCamActive) && Keys.Down(Keys.Act.View))
                {
                    suppressNextViewKey = true;
                    return;
                }

                if (viewKeyDown)
                {
                    TacticalCameraViewMode cur = GunCamActive
                        ? TacticalCameraViewMode.GunCam
                        : (SideCamActive
                            ? TacticalCameraViewMode.SideCam
                            : (__instance.HelmetCam
                                ? TacticalCameraViewMode.HelmetCam
                                : (__instance.FirstPerson ? TacticalCameraViewMode.FirstPerson : TacticalCameraViewMode.ThirdPerson)));

                    CarriedRifle r = __instance.Possessed.Body != null ? __instance.Possessed.Body.Rifle : null;
                    TacticalCameraViewMode next = SideCameraModel.NextViewMode(cur, GameSettings.HelmetCam, sideEnabled, gunEnabled, r != null);

                    if (cur == TacticalCameraViewMode.SideCam || cur == TacticalCameraViewMode.GunCam
                        || next == TacticalCameraViewMode.SideCam || next == TacticalCameraViewMode.GunCam)
                    {
                        ResetCam();
                        suppressNextViewKey = true;
                        switch (next)
                        {
                            case TacticalCameraViewMode.SideCam:
                                SideCamActive = true;
                                __instance.FirstPerson = false;
                                __instance.HelmetCam = false;
                                __instance.Notice?.Invoke($"Камера: БОКОВАЯ ({(GetSideSign() > 0 ? "Справа" : "Слева")}) — Alt+V меняет сторону");
                                break;
                            case TacticalCameraViewMode.GunCam:
                                GunCamActive = true;
                                lastTrackedRifle = r;
                                __instance.FirstPerson = true;
                                __instance.HelmetCam = false;
                                int m = Mathf.Clamp(ModConfig.GunCameraMount.Value, 0, MountNamesRu.Length - 1);
                                __instance.Notice?.Invoke($"Камера: ВИД ОТ АВТОМАТА ({MountNamesRu[m]}) — Alt+V меняет крепление");
                                break;
                            case TacticalCameraViewMode.FirstPerson:
                                __instance.FirstPerson = true;
                                __instance.HelmetCam = false;
                                break;
                            case TacticalCameraViewMode.HelmetCam:
                                __instance.FirstPerson = false;
                                __instance.HelmetCam = true;
                                break;
                            default:
                                __instance.FirstPerson = false;
                                __instance.HelmetCam = false;
                                __instance.Notice?.Invoke("Камера: 3-е лицо");
                                break;
                        }
                    }
                }
            }

            private static void Postfix(BattleDirector __instance)
            {
                suppressNextViewKey = false;
                suppressVanillaRestDown = false;
                if (SideCamActive && __instance != null && __instance.View != null && __instance.Possessed != null)
                {
                    ApplySideCamera(__instance);
                    return;
                }
                if (!GunCamActive && __instance != null && __instance.View != null && __instance.Possessed != null)
                {
                    savedFwdCamPos = __instance.View.transform.position;
                    savedFwdCamRot = __instance.View.transform.rotation;
                    rearAppliedLastFrame = false;
                    if (rearState.Blend01 > 0.001f)
                    {
                        ApplyRearViewCamera(__instance);
                    }
                    return;
                }
                if (!GunCamActive || __instance == null || __instance.View == null || __instance.Possessed == null)
                    return;

                if (!ModConfig.EnableGunCamera.Value || __instance.InGunSight || __instance.InPeriscope)
                {
                    RestoreNearClip();
                    return;
                }

                CombatBrain possessed = __instance.Possessed;
                if (possessed != lastPossessedBrain)
                {
                    lastPossessedBrain = possessed;
                    lastTrackedRifle = null;
                    smoothPrimed = false;
                    droppedGraceUntil = 0f;
                }
                ArenaTarget body = possessed.Body;
                if (body == null || body.Body == null) return;

                CarriedRifle rifle = body.Rifle;
                if (rifle != null && rifle.Held)
                {
                    lastTrackedRifle = rifle;
                    droppedGraceUntil = Time.time + 0.75f;
                }
                else if (lastTrackedRifle != null && lastTrackedRifle.gameObject.activeInHierarchy && Time.time < droppedGraceUntil)
                {
                    // Brief dramatic grace window if gun was just dropped/tossed!
                    rifle = lastTrackedRifle;
                }
                else
                {
                    // No rifle held -> stay cleanly in FirstPerson until player picks one up
                    RestoreNearClip();
                    return;
                }

                Camera cam = __instance.View;
                Transform rTf = rifle.transform;
                float boreY = rifle.BoreHeight;
                float muzzleZ = Mathf.Max(0.25f, rifle.MuzzleLocal.z);
                bool isPistol = rifle.Pistol;

                // Mount offsets relative to rifle transform (barrel along +Z, up along +Y)
                int mount = Mathf.Clamp(ModConfig.GunCameraMount.Value, 0, 2);
                Vector3 localOffset;
                Vector3 localLookTarget;

                if (isPistol)
                {
                    if (mount == 1)
                        localOffset = new Vector3(0.055f, boreY + 0.025f, -0.05f);
                    else if (mount == 2)
                        localOffset = new Vector3(-0.036f, boreY - 0.040f, 0.035f);
                    else
                        localOffset = new Vector3(-0.038f, boreY + 0.062f, -0.10f);
                    localLookTarget = new Vector3(0f, boreY + 0.01f, 8.0f);
                }
                else if (mount == 1) // Side Barrel tactical GoPro
                {
                    localOffset = new Vector3(0.088f, boreY + 0.028f, Mathf.Clamp(muzzleZ * 0.25f, 0.06f, 0.22f));
                    localLookTarget = new Vector3(0.015f, boreY + 0.012f, 18.0f);
                }
                else if (mount == 2) // Under Barrel action-cam
                {
                    localOffset = new Vector3(-0.055f, boreY - 0.052f, Mathf.Clamp(muzzleZ * 0.42f, 0.14f, 0.34f));
                    localLookTarget = new Vector3(0f, boreY - 0.01f, 18.0f);
                }
                else // Top Receiver Rail (classic action-cam looking over receiver, optic & barrel!)
                {
                    localOffset = new Vector3(-0.052f, boreY + 0.088f, -0.09f);
                    localLookTarget = new Vector3(0f, boreY + 0.018f, 18.0f);
                }

                Vector3 desiredPos = rTf.TransformPoint(localOffset);
                Vector3 anchorOrigin = rTf.TransformPoint(new Vector3(0f, boreY, 0.08f));
                Vector3 toCam = desiredPos - anchorOrigin;
                float camDist = toCam.magnitude;
                if (camDist > 0.01f && Physics.SphereCast(anchorOrigin, 0.03f, toCam / camDist, out RaycastHit wallHit, camDist + 0.03f, -261, QueryTriggerInteraction.Ignore))
                {
                    HitZone hz = ShotQuery.ZoneOf(wallHit.collider);
                    if (hz == null || hz.Owner != body.Body)
                    {
                        desiredPos = anchorOrigin + (toCam / camDist) * Mathf.Max(0.02f, wallHit.distance - 0.02f);
                    }
                }

                Vector3 lookWorld = rTf.TransformPoint(localLookTarget);
                Vector3 lookVec = lookWorld - desiredPos;
                Vector3 lookDir = lookVec.sqrMagnitude > 1e-6f ? lookVec.normalized : (rTf.forward.sqrMagnitude > 1e-6f ? rTf.forward : Vector3.forward);
                Vector3 upRef = Vector3.Slerp(rTf.up, Vector3.up, 0.55f);
                if (upRef.sqrMagnitude < 0.01f) upRef = Vector3.up;
                Quaternion desiredRot = ModCameraUtil.SafeLookRotation(lookDir, upRef.normalized);

                // Smooth out micro-frequency physics jitter while keeping crisp recoil kick
                float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.0001f, 0.05f);
                if (!smoothPrimed || (desiredPos - smoothCamPos).sqrMagnitude > 2.5f)
                {
                    smoothCamPos = desiredPos;
                    smoothCamRot = desiredRot;
                    smoothPrimed = true;
                }
                else
                {
                    float posAlpha = 1f - Mathf.Exp(-dt * 42f);
                    float rotAlpha = 1f - Mathf.Exp(-dt * 26f);
                    smoothCamPos = Vector3.Lerp(smoothCamPos, desiredPos, posAlpha);
                    smoothCamRot = Quaternion.Slerp(smoothCamRot, desiredRot, rotAlpha);
                }

                cam.transform.SetPositionAndRotation(smoothCamPos, smoothCamRot);
                if (!nearClipSaved || nearClipCam != cam)
                {
                    RestoreNearClip();
                    nearClipCam = cam;
                    savedNearClip = cam.nearClipPlane;
                    nearClipSaved = true;
                }
                cam.nearClipPlane = 0.012f;

                bool aiming = refAimOn != null ? refAimOn(__instance) : (fiAimOn != null && (bool)fiAimOn.GetValue(__instance));
                float targetFov = aiming ? 46f : 68f;
                if (!smoothFovPrimed || float.IsNaN(smoothFov) || float.IsInfinity(smoothFov))
                {
                    smoothFov = Mathf.Clamp(cam.fieldOfView, 30f, 95f);
                    smoothFovPrimed = true;
                }
                smoothFov = Mathf.Lerp(smoothFov, targetFov, 1f - Mathf.Exp(-dt * 14f));
                cam.fieldOfView = smoothFov;

                // Ensure HelmetCam overlay is turned off & own hands/head stay cleanly visible from weapon angle
                if (cam != cachedCam)
                {
                    cachedCam = cam;
                    cachedHelmetCam = cam.GetComponent<HelmetCam>();
                }
                if (cachedHelmetCam != null && cachedHelmetCam.enabled) cachedHelmetCam.enabled = false;
                Eyes.Unseen = null;
                if (fnShowOwnHead != null)
                {
                    try { fnShowOwnHead(__instance, true, false); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("WeaponCamera.ShowOwnHead", ex); }
                }
                else if (miShowOwnHead != null)
                {
                    try { miShowOwnHead.Invoke(__instance, new object[] { true, false }); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("WeaponCamera.ShowOwnHead", ex); }
                }
            }

            private static void ApplySideCamera(BattleDirector dir)
            {
                if (ModConfig.EnableSideCamera == null || !ModConfig.EnableSideCamera.Value
                    || dir.InGunSight || dir.InPeriscope
                    || (dir.Possessed.Body != null && dir.Possessed.Body.Vehicle != null))
                {
                    DisableHelmetCamOverlay();
                    RestoreNearClip();
                    return;
                }

                CombatBrain possessed = dir.Possessed;
                if (possessed != lastPossessedBrain)
                {
                    lastPossessedBrain = possessed;
                    smoothPrimed = false;
                    sideHeadSteadySet = false;
                    sideSmoothFovPrimed = false;
                }

                ArenaTarget at = possessed.Body;
                RagdollBody body = at != null ? at.Body : null;
                if (body == null || body.Head == null) return;

                Camera cam = dir.View;
                float camYaw = TacticalReflectionCache.DirectorCamYawRef != null ? TacticalReflectionCache.DirectorCamYawRef(dir) : cam.transform.eulerAngles.y;
                float camPitch = TacticalReflectionCache.DirectorCamPitchRef != null ? TacticalReflectionCache.DirectorCamPitchRef(dir) : cam.transform.eulerAngles.x;
                float rawAim = TacticalReflectionCache.DirectorAimBlendRef != null ? TacticalReflectionCache.DirectorAimBlendRef(dir) : 0f;
                float aimBlend = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(rawAim));
                Vector3 punch = TacticalReflectionCache.DirectorPunchRef != null ? TacticalReflectionCache.DirectorPunchRef(dir) : Vector3.zero;

                Quaternion baseRot = Quaternion.Euler(camPitch, camYaw, 0f);
                Quaternion aimRot = baseRot * Quaternion.Euler(-punch.x, punch.y, punch.z);
                Vector3 flatFwd = Vector3.ProjectOnPlane(baseRot * Vector3.forward, Vector3.up);
                if (flatFwd.sqrMagnitude > 1e-4f) flatFwd.Normalize();
                else flatFwd = Vector3.forward;
                Vector3 rightFlat = Vector3.Cross(Vector3.up, flatFwd);

                float leanDepth = ModConfig.LeanDepthMultiplier != null ? ModConfig.LeanDepthMultiplier.Value : 1.0f;
                SideCameraPose pose = SideCameraModel.ComputePose(GetSideSign(), aimBlend, TacticalLeanSystem.CurrentLean, leanDepth, at.Prone);

                Vector3 headPos = body.Head.transform.position;
                Vector3 desiredPos = headPos + rightFlat * pose.RightM + Vector3.up * pose.UpM + flatFwd * pose.ForwardM;
                Vector3 toCam = desiredPos - headPos;
                float camDist = toCam.magnitude;
                if (camDist > 0.01f && Physics.SphereCast(headPos, 0.08f, toCam / camDist, out RaycastHit wh, camDist + 0.04f, -261, QueryTriggerInteraction.Ignore))
                {
                    desiredPos = headPos + (toCam / camDist) * Mathf.Max(0.02f, wh.distance - 0.03f);
                }

                float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.0001f, 0.05f);
                Quaternion headRot = body.Head.transform.rotation;
                sideHeadSteady = sideHeadSteadySet ? Quaternion.Slerp(sideHeadSteady, headRot, 1f - Mathf.Exp(-dt * 10f)) : headRot;
                sideHeadSteadySet = true;
                (Quaternion.Inverse(sideHeadSteady) * headRot).ToAngleAxis(out float hAng, out Vector3 hAxis);
                if (hAng > 180f) hAng -= 360f;
                Quaternion microJitter = (!float.IsNaN(hAng) && hAxis.sqrMagnitude > 0.001f)
                    ? Quaternion.AngleAxis(Mathf.Clamp(hAng, -2.5f, 2.5f) * 0.45f, hAxis.normalized)
                    : Quaternion.identity;

                Quaternion finalRot = aimRot * Quaternion.Euler(0f, 0f, pose.RollDeg) * microJitter;

                if (!smoothPrimed || (desiredPos - smoothCamPos).sqrMagnitude > 6.25f)
                {
                    smoothCamPos = desiredPos;
                    smoothCamRot = finalRot;
                    smoothPrimed = true;
                }
                else
                {
                    smoothCamPos = Vector3.Lerp(smoothCamPos, desiredPos, 1f - Mathf.Exp(-dt * 38f));
                    smoothCamRot = finalRot;
                }

                cam.transform.SetPositionAndRotation(smoothCamPos, smoothCamRot);
                if (!nearClipSaved || nearClipCam != cam)
                {
                    RestoreNearClip();
                    nearClipCam = cam;
                    savedNearClip = cam.nearClipPlane;
                    nearClipSaved = true;
                }
                cam.nearClipPlane = 0.018f;

                if (!sideSmoothFovPrimed || float.IsNaN(sideSmoothFov) || float.IsInfinity(sideSmoothFov))
                {
                    sideSmoothFov = pose.FovDeg;
                    sideSmoothFovPrimed = true;
                }
                sideSmoothFov = Mathf.Lerp(sideSmoothFov, pose.FovDeg, 1f - Mathf.Exp(-dt * 14f));
                cam.fieldOfView = sideSmoothFov;

                if (cam != cachedCam)
                {
                    cachedCam = cam;
                    cachedHelmetCam = cam.GetComponent<HelmetCam>();
                }
                bool useBodycam = ModConfig.SideCameraBodycamEffect != null && ModConfig.SideCameraBodycamEffect.Value;
                if (useBodycam)
                {
                    if (cachedHelmetCam == null) cachedHelmetCam = cam.gameObject.AddComponent<HelmetCam>();
                    cachedHelmetCam.Wearer = possessed;
                    cachedHelmetCam.Placed = Time.frameCount;
                    if (!cachedHelmetCam.enabled) cachedHelmetCam.enabled = true;
                    Eyes.Unseen = at;
                }
                else
                {
                    DisableHelmetCamOverlay();
                }

                // Hide own head only so right shoulder, sleeve & entire rifle profile remain crisp in frame
                if (fnShowOwnHead != null)
                {
                    try { fnShowOwnHead(dir, false, false); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("WeaponCamera.SideShowOwnHead", ex); }
                }
                else if (miShowOwnHead != null)
                {
                    try { miShowOwnHead.Invoke(dir, new object[] { false, false }); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("WeaponCamera.SideShowOwnHeadInvoke", ex); }
                }

                // Recompute aimPoint from SideCam center reticle so shots land on the crosshair
                Vector3 rayDir = baseRot * Vector3.forward;
                Vector3 newAim = smoothCamPos + rayDir * 300f;
                int hits = Physics.RaycastNonAlloc(smoothCamPos, rayDir, sideAimHitsScratch, 300f, -5, QueryTriggerInteraction.Ignore);
                float bestDist = float.MaxValue;
                for (int i = 0; i < hits; i++)
                {
                    RaycastHit h = sideAimHitsScratch[i];
                    if (h.collider == null || h.distance <= 0.5f || h.distance >= bestDist) continue;
                    HitZone hz = ShotQuery.ZoneOf(h.collider);
                    if (hz != null && hz.Owner == body) continue;
                    bestDist = h.distance;
                    newAim = h.point;
                }
                if (TacticalReflectionCache.DirectorAimPointRef != null)
                    TacticalReflectionCache.DirectorAimPointRef(dir) = newAim;

                PlayerInput inp = possessed.Input;
                inp.AimPoint = newAim;
                inp.FirstPerson = true;
                possessed.Input = inp;

                CarriedRifle rifle = at.Rifle;
                if (at.Armed && rifle != null && rifle.ReloadProgress == 0f && (aimBlend > 0.1f || inp.Fire) && body.Chest != null)
                {
                    Vector3 pkt = TacticalReflectionCache.DirectorPocket != null
                        ? TacticalReflectionCache.DirectorPocket(body, flatFwd, at.Prone)
                        : CarriedRifle.ShoulderPocket(body.Chest.transform, flatFwd, at.Prone);
                    bool isLong = !rifle.Pistol && !rifle.Rocket;
                    Vector3 v = newAim - (pkt + Vector3.up * (isLong ? (rifle.BoreHeight - 0.02f) : rifle.BoreHeight));
                    if (v.sqrMagnitude > 0.5f)
                    {
                        Quaternion rRot = ModCameraUtil.SafeLookRotation(v.normalized, Vector3.up);
                        rifle.Drive(isLong ? rifle.GripForButt(pkt, rRot) : pkt, rRot);
                    }
                }
            }

            private static void ApplyRearViewCamera(BattleDirector dir)
            {
                ArenaTarget at = dir.Possessed.Body;
                RagdollBody body = at != null ? at.Body : null;
                Camera cam = dir.View;
                if (cam == null || body == null || body.Chest == null || body.Chest.Body == null) return;

                float camYaw = TacticalReflectionCache.DirectorCamYawRef != null ? TacticalReflectionCache.DirectorCamYawRef(dir) : savedFwdCamRot.eulerAngles.y;
                float camPitch = TacticalReflectionCache.DirectorCamPitchRef != null ? TacticalReflectionCache.DirectorCamPitchRef(dir) : savedFwdCamRot.eulerAngles.x;
                Vehicle veh = at.Vehicle;
                RearViewPose pose = RearViewCameraModel.ComputeRearPose(camYaw, camPitch, veh != null);
                Quaternion rearRot = Quaternion.Euler(pose.RearPitchDeg, pose.RearYawDeg, 0f);
                Vector3 rearTargetPos;

                if (veh != null)
                {
                    Vector3 pivot = TacticalReflectionCache.DirectorRideCentreRef != null
                        ? TacticalReflectionCache.DirectorRideCentreRef(dir)
                        : veh.transform.position + Vector3.up * (veh.CameraOffset.y + 0.8f);
                    float zoom = TacticalReflectionCache.DirectorRideZoomRef != null ? TacticalReflectionCache.DirectorRideZoomRef(dir) : 1f;
                    float dist = Mathf.Max(2.2f, Mathf.Abs(veh.CameraOffset.z) * zoom);
                    Vector3 rayDir = -(rearRot * Vector3.forward);
                    RaycastHit[] hits = Physics.SphereCastAll(pivot, 0.30f, rayDir, dist, -261, QueryTriggerInteraction.Ignore);
                    float best = dist;
                    for (int i = 0; i < hits.Length; i++)
                    {
                        if (hits[i].collider == null || veh.Holds(hits[i].collider)) continue;
                        if (hits[i].distance < best) best = hits[i].distance;
                    }
                    rearTargetPos = pivot + rayDir * Mathf.Max(0.8f, best - 0.1f);
                }
                else
                {
                    Vector3 pivot = body.Chest.Body.position + Vector3.up * pose.UpOffsetM;
                    Vector3 desired = pivot + rearRot * new Vector3(pose.RightOffsetM, 0f, -pose.BackDistanceM);
                    Vector3 toCam = desired - pivot;
                    float len = toCam.magnitude;
                    if (len > 0.01f && Physics.SphereCast(pivot, 0.25f, toCam / len, out RaycastHit hit, len, -261, QueryTriggerInteraction.Ignore))
                    {
                        HitZone hz = ShotQuery.ZoneOf(hit.collider);
                        if (hz == null || hz.Owner != body)
                        {
                            desired = pivot + (toCam / len) * Mathf.Max(0.08f, hit.distance - 0.06f);
                        }
                    }
                    rearTargetPos = desired;
                }

                float s = Mathf.SmoothStep(0f, 1f, rearState.Blend01);
                cam.transform.SetPositionAndRotation(
                    Vector3.Lerp(savedFwdCamPos, rearTargetPos, s),
                    Quaternion.Slerp(savedFwdCamRot, rearRot, s));
                rearAppliedLastFrame = true;

                if (fnShowOwnHead != null)
                {
                    try { fnShowOwnHead(dir, true, false); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("WeaponCamera.RearShowOwnHead", ex); }
                }
            }
        }
    }
}
