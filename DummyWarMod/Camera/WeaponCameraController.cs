using System;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using HarmonyLib;
using UnityEngine;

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

        public static readonly string[] MountNamesRu =
        {
            "Планка (сверху)",
            "Сбоку ствола",
            "Под стволом (цевьё)"
        };

        private static readonly MethodInfo miShowOwnHead = AccessTools.Method(typeof(BattleDirector), "ShowOwnHead");
        private static readonly FieldInfo fiAimOn = AccessTools.Field(typeof(BattleDirector), "aimOn");

        private static bool suppressNextViewKey;
        private static Vector3 smoothCamPos;
        private static Quaternion smoothCamRot = Quaternion.identity;
        private static bool smoothPrimed;
        private static CarriedRifle lastTrackedRifle;
        private static float droppedGraceUntil;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        private void OnDestroy()
        {
            GunCamActive = false;
            if (Instance == this) Instance = null;
        }

        public static void ResetCam()
        {
            GunCamActive = false;
            smoothPrimed = false;
            lastTrackedRifle = null;
        }

        public static string ActiveHudLabel()
        {
            if (!GunCamActive) return null;
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null)
                return null;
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
                if (GunCamActive) ResetCam();
                return;
            }

            if (GunCamActive && !GameMenu.Blocking && !SandboxEditor.Typing
                && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))
                && Keys.Down(Keys.Act.View))
            {
                int next = (ModConfig.GunCameraMount.Value + 1) % MountNamesRu.Length;
                ModConfig.GunCameraMount.Value = next;
                suppressNextViewKey = true;
                dir.Notice?.Invoke($"Крепление камеры автомата: {MountNamesRu[next]}");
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
                return true;
            }
        }

        [HarmonyPatch(typeof(BattleDirector), "Control")]
        private static class Patch_BattleDirector_Control
        {
            private static void Prefix(BattleDirector __instance)
            {
                suppressNextViewKey = false;
                if (!ModConfig.EnableGunCamera.Value || __instance == null || __instance.Possessed == null)
                {
                    GunCamActive = false;
                    return;
                }

                if (TreatmentScreen.Active || UI.ModUI.IsAnyWindowOpen) return;

                bool altHeld = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (altHeld && Keys.Down(Keys.Act.View))
                {
                    suppressNextViewKey = true;
                    return;
                }

                if (Keys.Down(Keys.Act.View))
                {
                    if (GunCamActive)
                    {
                        // GunCam -> Third Person
                        GunCamActive = false;
                        smoothPrimed = false;
                        __instance.FirstPerson = false;
                        __instance.HelmetCam = false;
                        suppressNextViewKey = true;
                        __instance.Notice?.Invoke("Камера: 3-е лицо");
                    }
                    else if (__instance.HelmetCam || (__instance.FirstPerson && !GameSettings.HelmetCam))
                    {
                        // Enter GunCam right after HelmetCam (or right after FirstPerson if HelmetCam disabled)
                        CarriedRifle r = __instance.Possessed.Body != null ? __instance.Possessed.Body.Rifle : null;
                        if (r != null)
                        {
                            GunCamActive = true;
                            smoothPrimed = false;
                            lastTrackedRifle = r;
                            // Keep FirstPerson=true internally so mouse aim, recoil, & shoulder pocket stay ultra-responsive!
                            __instance.FirstPerson = true;
                            __instance.HelmetCam = false;
                            suppressNextViewKey = true;
                            int m = Mathf.Clamp(ModConfig.GunCameraMount.Value, 0, MountNamesRu.Length - 1);
                            __instance.Notice?.Invoke($"Камера: ВИД ОТ АВТОМАТА ({MountNamesRu[m]}) — Alt+V меняет крепление");
                        }
                    }
                }
            }

            private static void Postfix(BattleDirector __instance)
            {
                suppressNextViewKey = false;
                if (!GunCamActive || __instance == null || __instance.View == null || __instance.Possessed == null)
                    return;

                if (!ModConfig.EnableGunCamera.Value || __instance.InGunSight || __instance.InPeriscope)
                    return;

                CombatBrain possessed = __instance.Possessed;
                ArenaTarget body = possessed.Body;
                if (body == null || body.Body == null) return;

                CarriedRifle rifle = body.Rifle;
                if (rifle != null && rifle.Held)
                {
                    lastTrackedRifle = rifle;
                    droppedGraceUntil = Time.time + 0.75f;
                }
                else if (lastTrackedRifle != null && Time.time < droppedGraceUntil)
                {
                    // Brief dramatic grace window if gun was just dropped/tossed!
                    rifle = lastTrackedRifle;
                }
                else
                {
                    // No rifle held -> stay cleanly in FirstPerson until player picks one up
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
                    localOffset = mount == 1
                        ? new Vector3(0.055f, boreY + 0.025f, -0.05f)
                        : new Vector3(-0.038f, boreY + 0.062f, -0.10f);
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
                Vector3 upRef = Vector3.Slerp(rTf.up, Vector3.up, 0.55f);
                if (upRef.sqrMagnitude < 0.01f) upRef = Vector3.up;
                Quaternion desiredRot = Quaternion.LookRotation((lookWorld - desiredPos).normalized, upRef.normalized);

                // Smooth out micro-frequency physics jitter while keeping crisp recoil kick
                float dt = Mathf.Max(0.0001f, Time.unscaledDeltaTime);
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
                cam.nearClipPlane = 0.012f;

                bool aiming = fiAimOn != null && (bool)fiAimOn.GetValue(__instance);
                cam.fieldOfView = aiming ? 46f : 68f;

                // Ensure HelmetCam overlay is turned off & own hands/head stay cleanly visible from weapon angle
                HelmetCam hc = cam.GetComponent<HelmetCam>();
                if (hc != null && hc.enabled) hc.enabled = false;
                Eyes.Unseen = null;
                if (miShowOwnHead != null)
                {
                    try { miShowOwnHead.Invoke(__instance, new object[] { true, false }); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("WeaponCamera.ShowOwnHead", ex); }
                }
            }
        }
    }
}
