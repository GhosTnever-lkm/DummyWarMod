using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Autopilot;
using DummyWarMod.Civilians;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.TestLab;
using DummyWarMod.UI;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// Marker attached to a HandGrenade instance thrown as a non-lethal Zarya-2 flashbang.
    /// Intercepted in HandGrenade.Blow Prefix so zero shrapnel or lethal explosion occurs.
    /// </summary>
    public sealed class FlashbangMarker : MonoBehaviour
    {
        public int ThrowerTeam = -1;
    }

    /// <summary>
    /// Short-lived unlit visual flash burst sphere (works even at pixelLightCount=0, zero shadows).
    /// </summary>
    internal sealed class FlashbangPopVisual : MonoBehaviour
    {
        private float spawnedAt;
        private Material instanceMat;
        private const float Duration = 0.22f;

        public void InitMaterial(Material sharedFlashMat)
        {
            if (sharedFlashMat == null) return;
            instanceMat = new Material(sharedFlashMat) { hideFlags = HideFlags.HideAndDontSave };
            MeshRenderer mr = GetComponent<MeshRenderer>();
            if (mr != null) mr.sharedMaterial = instanceMat;
        }

        private void Awake()
        {
            spawnedAt = Time.unscaledTime;
        }

        private void Update()
        {
            float t = (Time.unscaledTime - spawnedAt) / Duration;
            if (t >= 1f)
            {
                Destroy(gameObject);
                return;
            }
            float easeOut = 1f - (1f - t) * (1f - t);
            float s = 0.35f + easeOut * 2.4f;
            transform.localScale = Vector3.one * s;
            if (instanceMat != null)
            {
                float alpha = Mathf.Clamp01((1f - t) * (1f - t) * 0.92f);
                instanceMat.color = new Color(1f, 0.98f, 0.90f, alpha);
            }
        }

        private void OnDestroy()
        {
            if (instanceMat != null)
            {
                Destroy(instanceMat);
                instanceMat = null;
            }
        }
    }

    /// <summary>
    /// Non-lethal tactical flashbang system ("Заря-2", IDEA-011):
    /// - Press Alt+G (or Alt + Grenade key) to throw a 1.6s fuse flashbang without consuming frag grenades.
    /// - Wall-occluded via TacticalCombatManager.HasClearThreatLineOfSight.
    /// - Blinds AI (CanSee cutoff > 2.6m, AimWithError penalty, suppression, defensive eye-shielding pose)
    ///   and flashes the player camera via ModUI white fade overlay (strictly zero audio LPF/tinnitus per IDEA-004 [NO]).
    /// - Safe around hostages/civilians (0 lethal damage, 0 dismemberment).
    /// </summary>
    public sealed class FlashbangSystem : MonoBehaviour
    {
        public static FlashbangSystem Instance { get; private set; }

        public static int PlayerFlashbangs { get; private set; } = 2;
        public static float CurrentPlayerFlashAlpha { get; private set; }
        public static float PlayerFlashHoldUntil { get; private set; } = -10f;

        private static int suppressThrowKeyFrame = -1;
        private static float lastThrowAt = -10f;
        private static readonly List<CombatBrain> detonateScratch = new List<CombatBrain>(32);
        private static Material cachedBodyMat;
        private static Material cachedFlashMat;

        public static void SetPlayerFlashbangs(int count)
        {
            PlayerFlashbangs = Mathf.Clamp(count, 0, 6);
        }

        public static void RefillPlayerFlashbangs(int minCount = 3)
        {
            PlayerFlashbangs = Mathf.Clamp(Mathf.Max(PlayerFlashbangs, minCount), 0, 6);
        }

        public static void ResetFlashOverlay()
        {
            CurrentPlayerFlashAlpha = 0f;
            PlayerFlashHoldUntil = -10f;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ResetFlashOverlay();
            if (Instance == this)
            {
                if (cachedBodyMat != null) { Destroy(cachedBodyMat); cachedBodyMat = null; }
                if (cachedFlashMat != null) { Destroy(cachedFlashMat); cachedFlashMat = null; }
                Instance = null;
            }
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            if (m == LoadSceneMode.Single)
            {
                ResetFlashOverlay();
                PlayerFlashbangs = 2;
            }
        }

        private void Update()
        {
            if (CurrentPlayerFlashAlpha > 0f)
            {
                if (Time.unscaledTime >= PlayerFlashHoldUntil)
                {
                    CurrentPlayerFlashAlpha = Mathf.MoveTowards(CurrentPlayerFlashAlpha, 0f, ModCameraUtil.SafeClampDt(Time.unscaledDeltaTime) * 0.48f);
                    if (CurrentPlayerFlashAlpha <= 0.002f) CurrentPlayerFlashAlpha = 0f;
                }
            }

            if (TestLabConfig.IsHeadless) return;
            if (GameMenu.Blocking || SandboxEditor.Editing || SandboxEditor.Typing || TreatmentScreen.Active || ModUI.IsAnyWindowOpen || AutopilotManager.IsActive)
                return;

            bool altHeld = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            if (!altHeld) return;

            KeyCode throwKey = Keys.Of(Keys.Act.Throw);
            bool pressed = Input.GetKeyDown(KeyCode.G) || (throwKey != KeyCode.None && Input.GetKeyDown(throwKey));
            if (pressed)
            {
                suppressThrowKeyFrame = Time.frameCount;
                TryThrowPlayerFlashbang();
            }
        }

        public static bool TryThrowPlayerFlashbang()
        {
            if (Time.unscaledTime - lastThrowAt < 0.45f) return false;

            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null)
                return false;

            CombatBrain player = dir.Possessed;
            if (!player.Alive || player.Body == null || player.Captive != CombatBrain.Captivity.None)
                return false;

            bool infinite = PlayerSandboxController.InfiniteAmmoEnabled;
            if (!infinite && PlayerFlashbangs <= 0)
            {
                dir.Notice?.Invoke($"Светошумовые «Заря-2» закончились (пополните в Арсенале {ModConfig.WorkbenchKey.Value})");
                return false;
            }

            GrenadeDef baseDef = GrenadeCatalog.Get("rgd5")
                ?? (GrenadeCatalog.All != null && GrenadeCatalog.All.Length > 0 ? GrenadeCatalog.All[0] : null);
            if (baseDef == null) return false;

            Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
            Vector3 eye = cam != null
                ? cam.transform.position
                : (TacticalCombatManager.SafePos(player) + Vector3.up * 1.48f);
            Vector3 fwd = cam != null ? cam.transform.forward : player.transform.forward;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = cam != null ? cam.transform.right : player.transform.right;

            Vector3 spawnPos = eye + fwd * 0.65f + right * 0.16f - Vector3.up * 0.08f;
            if (Physics.Raycast(eye, (spawnPos - eye).normalized, out RaycastHit wallHit, (spawnPos - eye).magnitude + 0.12f, -5, QueryTriggerInteraction.Ignore))
            {
                spawnPos = eye + (spawnPos - eye).normalized * Mathf.Max(0.18f, wallHit.distance - 0.12f);
            }

            Vector3 vel = fwd * 14.5f + Vector3.up * 3.6f;
            try
            {
                HandGrenade g = HandGrenade.Throw(player.Body, spawnPos, ModCameraUtil.SafeLookRotation(fwd), vel, baseDef, spin: true);
                if (g == null) return false;

                g.Fuse = 1.60f;
                FlashbangMarker marker = g.gameObject.AddComponent<FlashbangMarker>();
                marker.ThrowerTeam = player.Team;
                PaintFlashbangBody(g.gameObject);

                lastThrowAt = Time.unscaledTime;
                if (!infinite) PlayerFlashbangs = Mathf.Max(0, PlayerFlashbangs - 1);

                WeaponAudioManager.PlayDryFireJamClick(spawnPos, 0.72f);
                VoiceSoundManager.Instance?.TryPlayPlayerCommandVoice(player, VoiceCategory.FlashbangOut);
                string rem = infinite ? "∞" : PlayerFlashbangs.ToString();
                dir.Notice?.Invoke($"Брошена светошумовая «Заря-2» (осталось: {rem})");
                return true;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("FlashbangSystem.Throw", ex);
                return false;
            }
        }

        private static void PaintFlashbangBody(GameObject grenadeGo)
        {
            if (grenadeGo == null || TestLabConfig.IsHeadless) return;
            try
            {
                if (cachedBodyMat == null)
                {
                    Shader sh = Shader.Find("Standard") ?? Shader.Find("Diffuse") ?? Shader.Find("Sprites/Default");
                    if (sh != null)
                    {
                        cachedBodyMat = new Material(sh)
                        {
                            color = new Color(0.84f, 0.81f, 0.68f, 1f),
                            hideFlags = HideFlags.HideAndDontSave
                        };
                        cachedBodyMat.SetFloat("_Metallic", 0.15f);
                        cachedBodyMat.SetFloat("_Glossiness", 0.22f);
                    }
                }
                if (cachedBodyMat == null) return;
                Renderer[] rends = grenadeGo.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rends.Length; i++)
                {
                    if (rends[i] != null) rends[i].sharedMaterial = cachedBodyMat;
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("FlashbangSystem.PaintBody", ex);
            }
        }

        private static void SpawnFlashVisual(Vector3 center)
        {
            if (TestLabConfig.IsHeadless) return;
            try
            {
                Vector3 burstPt = center + Vector3.up * 0.16f;
                ShotEffects fx = ShotEffects.Instance;
                if (fx != null)
                {
                    fx.Flare(burstPt, 1.45f);
                    fx.Sparks(burstPt, Vector3.up, 14, 7.2f);
                    ParticleSystem smokePs = TacticalReflectionCache.ShotFxGunSmokeRef != null
                        ? TacticalReflectionCache.ShotFxGunSmokeRef(fx)
                        : null;
                    if (smokePs != null)
                    {
                        Color32 whiteMist = new Color32(236, 236, 232, 165);
                        for (int i = 0; i < 6; i++)
                        {
                            float a = (i / 6f) * 6.2831853f;
                            Vector3 d = new Vector3(Mathf.Cos(a), 0.18f, Mathf.Sin(a));
                            var ep = new ParticleSystem.EmitParams
                            {
                                position = burstPt,
                                velocity = d * 3.4f,
                                startLifetime = 0.55f,
                                startSize = 0.42f,
                                rotation = UnityEngine.Random.Range(0f, 360f),
                                startColor = whiteMist
                            };
                            smokePs.Emit(ep, 1);
                        }
                    }
                }
                BattlefieldVfxSystem.Instance?.TriggerFlashLight(burstPt, new Color(1.0f, 0.97f, 0.90f), 6.0f, 15f, 0.055f);
                BattlefieldVfxSystem.Instance?.StampScorchDecal(center, Vector3.up, 0.95f, 0.55f);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("FlashbangSystem.SpawnVisual", ex);
            }
        }

        public static void DetonateFlashbang(Vector3 center, ArenaTarget thrower, int throwerTeam)
        {
            WeaponAudioManager.PlayFlashbangBang(center);
            SpawnFlashVisual(center);
            CivilianManager.Instance?.BroadcastDanger(center, 1.15f);

            TacticalCombatManager mgr = TacticalCombatManager.Instance;
            if (mgr == null) return;

            Vector3 flashOrigin = center + Vector3.up * 0.25f;
            float radius = GrenadeDisciplineModel.FlashbangMaxRadiusM;
            mgr.SoldierGrid.QueryRadius(center.x, center.z, radius, detonateScratch);

            int blindedAiCount = 0;
            BattleDirector bd = BattleDirector.Instance;
            Camera playerCam = (bd != null && bd.View != null) ? bd.View : ModCameraUtil.GetActiveCamera();

            for (int i = 0; i < detonateScratch.Count; i++)
            {
                CombatBrain b = detonateScratch[i];
                if (b == null || !b.Alive) continue;

                Vector3 eye;
                Vector3 lookDir;
                if (b.PlayerControlled && playerCam != null)
                {
                    eye = playerCam.transform.position;
                    lookDir = playerCam.transform.forward;
                }
                else
                {
                    if (b.Body != null && b.Body.Body != null && b.Body.Body.Head != null && b.Body.Body.Head.Body != null)
                    {
                        eye = b.Body.Body.Head.Body.position;
                        lookDir = b.Body.Body.Head.transform.forward;
                    }
                    else
                    {
                        eye = TacticalCombatManager.SafePos(b) + Vector3.up * 1.48f;
                        lookDir = b.transform.forward;
                    }
                }

                Vector3 toFlash = flashOrigin - eye;
                float dist = toFlash.magnitude;
                if (dist > radius) continue;

                float lookDot = dist > 0.05f && lookDir.sqrMagnitude > 1e-4f
                    ? Vector3.Dot(lookDir.normalized, toFlash / dist)
                    : 1f;
                bool hasLos = dist < 0.75f || TacticalCombatManager.HasClearThreatLineOfSight(flashOrigin, eye);

                FlashbangImpactResult impact = GrenadeDisciplineModel.EvaluateFlashbangImpact(dist, lookDot, hasLos);
                if (!impact.Affected) continue;

                if (b.PlayerControlled)
                {
                    if (!PlayerSandboxController.GodModeEnabled)
                    {
                        CurrentPlayerFlashAlpha = Mathf.Max(CurrentPlayerFlashAlpha, impact.PlayerFlashAlpha);
                        PlayerFlashHoldUntil = Mathf.Max(PlayerFlashHoldUntil, Time.unscaledTime + impact.BlindDurationSec * 0.34f);
                        NightVisionSystem.Instance?.NotifyBrightFlash(impact.PlayerFlashAlpha);
                    }
                    continue;
                }

                SoldierTacticalState st = mgr.GetState(b);
                if (st == null) continue;

                st.BlindedUntil = Mathf.Max(st.BlindedUntil, Time.time + impact.BlindDurationSec);
                st.BlindAimPenaltyDeg = Mathf.Max(st.BlindAimPenaltyDeg, impact.AimPenaltyDeg);
                if (impact.TriggerHandShield) st.BlindShieldEyes = true;
                st.ThreatAimSourceWorld = flashOrigin;

                st.Suppression.AddCombatShock(impact.SuppressionShock);
                TacticalCombatManager.SetVanillaSuppression(b, st.Suppression.Level);
                if (ModConfig.EnableMoraleSystem.Value)
                {
                    st.Morale.OnExplosionShock(Mathf.Clamp01(impact.SuppressionShock * 0.55f));
                }
                if (ModConfig.EnableDetailedWoundAnimations.Value)
                {
                    st.WoundAnim.TriggerBlastConcussion(Mathf.Clamp01(impact.BlindDurationSec / 5.0f));
                }
                if (impact.TriggerHandShield)
                {
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.SuppressionPinned);
                }
                blindedAiCount++;
            }

            if (blindedAiCount > 0 && bd != null && !TestLabConfig.IsHeadless && thrower != null && thrower.Brain != null && thrower.Brain.PlayerControlled)
            {
                bd.Notice?.Invoke($"«Заря-2»: ослеплено бойцов — {blindedAiCount}");
            }
        }

        [HarmonyPatch(typeof(Keys), nameof(Keys.Down))]
        private static class Patch_Keys_Down_FlashbangSuppress
        {
            private static bool Prefix(Keys.Act a, ref bool __result)
            {
                if (a != Keys.Act.Throw) return true;
                if (Time.frameCount == suppressThrowKeyFrame
                    || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))
                {
                    __result = false;
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(HandGrenade), "Blow")]
        private static class Patch_HandGrenade_Blow
        {
            private static bool Prefix(HandGrenade __instance)
            {
                if (__instance == null) return true;
                FlashbangMarker marker = __instance.GetComponent<FlashbangMarker>();
                if (marker == null) return true;

                try
                {
                    DetonateFlashbang(__instance.transform.position, __instance.Thrower, marker.ThrowerTeam);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("FlashbangSystem.Blow", ex);
                }

                Destroy(__instance.gameObject);
                return false;
            }
        }
    }
}
