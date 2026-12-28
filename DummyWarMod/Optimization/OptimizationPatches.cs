using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Optimization
{
    public static class OptimizationPatches
    {
        private static int bloodFieldTick;
        private static int bloodSheetTick;
        private static int footprintTick;
        private static int fleshTick;
        private static float casingAccum;
        private static float dropletAccum;
        private static float impactAccum;
        private static float lastTickFixedTime = -1f;
        private static int fixedTickStep;

        private static readonly FieldInfo fiFlashLight = AccessTools.Field(typeof(ShotEffects), "flashLight");
        private static readonly FieldInfo fiScopeImage = AccessTools.Field(typeof(ScopeSight), "image");
        private static readonly FieldInfo fiScopeView = AccessTools.Field(typeof(ScopeSight), "view");
        private static readonly FieldInfo fiScopeMat = AccessTools.Field(typeof(ScopeSight), "material");
        private static readonly FieldInfo fiScopeEyepiece = AccessTools.Field(typeof(ScopeSight), "eyepiece");
        private static readonly FieldInfo fiUltraMat = AccessTools.Field(typeof(UltraLook), "m");

        private static readonly AccessTools.FieldRef<ShotEffects, Light> refFlashLight = TacticalReflectionCache.ShotFxFlashLightRef ?? TacticalReflectionCache.SafeFieldRef<ShotEffects, Light>("flashLight");
        private static readonly AccessTools.FieldRef<UltraLook, Material> refUltraMat = TacticalReflectionCache.UltraLookMatRef ?? TacticalReflectionCache.SafeFieldRef<UltraLook, Material>("m");
        private static readonly AccessTools.FieldRef<ScopeSight, Material> refScopeMat = TacticalReflectionCache.ScopeSightMatRef ?? TacticalReflectionCache.SafeFieldRef<ScopeSight, Material>("material");
        private static readonly AccessTools.FieldRef<ScopeSight, MeshRenderer> refScopeEyepiece = TacticalReflectionCache.ScopeSightEyepieceRef ?? TacticalReflectionCache.SafeFieldRef<ScopeSight, MeshRenderer>("eyepiece");
        private static readonly AccessTools.FieldRef<NearLamp, Light> refNearLampLight = TacticalReflectionCache.NearLampLightRef ?? TacticalReflectionCache.SafeFieldRef<NearLamp, Light>("lamp");
        private static readonly AccessTools.FieldRef<RenderTexture> refScopeImage = TacticalReflectionCache.ScopeSightImageStaticRef ?? TacticalReflectionCache.SafeStaticFieldRef<RenderTexture>(typeof(ScopeSight), "image");
        private static readonly AccessTools.FieldRef<Camera> refScopeView = TacticalReflectionCache.ScopeSightViewStaticRef ?? TacticalReflectionCache.SafeStaticFieldRef<Camera>(typeof(ScopeSight), "view");

        private static readonly int PropBodyCam = Shader.PropertyToID("_BodyCam");
        private static readonly int PropAO = Shader.PropertyToID("_AO");
        private static readonly int PropScopeTex = Shader.PropertyToID("_ScopeTex");
        private static readonly List<Material> createdUltraMats = new List<Material>(4);
        private static Texture2D cachedBlackTex;

        private static Texture2D GetBlackTexture()
        {
            if (cachedBlackTex == null)
            {
                cachedBlackTex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
                {
                    name = "DW_Black1x1",
                    hideFlags = HideFlags.HideAndDontSave
                };
                cachedBlackTex.SetPixel(0, 0, Color.black);
                cachedBlackTex.Apply(false, true);
            }
            return cachedBlackTex;
        }
        private sealed class SsaoRuntime
        {
            public QuarterResSsaoState State = new QuarterResSsaoState { Active = true };
            public int Frame = -1;
            public bool RenderLogged;
            public float Fade;
            public RenderTexture History;
            public bool HistoryValid, Refresh;
            public float NextRefreshAt, MovingUntil;
            public Vector3 PreviousPosition, PreviousForward;
            public int Rendered, Displayed, Refreshes;
        }
        internal static bool SuppressSsaoForAudit;
        private static readonly Dictionary<int, SsaoRuntime> ssaoStates = new Dictionary<int, SsaoRuntime>(4);

        private static SsaoRuntime StepSsao(Camera camera)
        {
            int id = camera.GetInstanceID();
            if (!ssaoStates.TryGetValue(id, out SsaoRuntime state))
                ssaoStates[id] = state = new SsaoRuntime();
            if (state.Frame != Time.frameCount)
            {
                state.Frame = Time.frameCount;
                int alive = 0;
                for (int i = 0; i < CombatBrain.All.Count; i++)
                    if (CombatBrain.All[i] != null && CombatBrain.All[i].Alive) alive++;
                var gov = PerformanceGovernorSystem.Instance;
                bool wasActive = state.State.Active;
                state.State = GraphicsVfxModel.EvaluateQuarterResSsaoState(state.State,
                    gov != null ? gov.CurrentDecision.Tier : GovernorTier.Balanced,
                    gov != null ? gov.EmaFrameMs : 16.6f, alive, Time.unscaledDeltaTime);
                state.Fade = Mathf.MoveTowards(state.Fade, state.State.Active ? 1f : 0f, Time.unscaledDeltaTime * 2f);
                float now = Time.unscaledTime;
                bool moving = (camera.transform.position - state.PreviousPosition).sqrMagnitude > 0.0001f
                    || Vector3.Dot(camera.transform.forward, state.PreviousForward) < 0.99998f;
                if (moving) state.MovingUntil = now + 0.15f;
                if ((camera.transform.position - state.PreviousPosition).sqrMagnitude > 1f
                    || Vector3.Dot(camera.transform.forward, state.PreviousForward) < 0.98f) state.HistoryValid = false;
                state.PreviousPosition = camera.transform.position; state.PreviousForward = camera.transform.forward;
                if (!state.State.Active) state.HistoryValid = false;
                state.Refresh = GraphicsVfxModel.ShouldRefreshSsao(state.State.Active, state.HistoryValid, now, state.NextRefreshAt);
                if (wasActive != state.State.Active)
                    Plugin.Log?.LogInfo($"[GraphicsOverhaul] SSAO active={state.State.Active} emaMs={(gov != null ? gov.EmaFrameMs : 16.6f):0.00} alive={alive} tier={(gov != null ? gov.CurrentDecision.Tier : GovernorTier.Balanced)} camera={camera.name}");
            }
            // Keep native depth consumers stable: toggling the camera prepass per refresh can flash the whole scene.
            if (state.State.Active) camera.depthTextureMode |= DepthTextureMode.Depth;
            else camera.depthTextureMode &= ~DepthTextureMode.Depth;
            return state;
        }

        public static void ClearCache()
        {
            LogSsaoStatistics();
            foreach (SsaoRuntime state in ssaoStates.Values) ReleaseAoHistory(state);
            ssaoStates.Clear();
            SuppressSsaoForAudit = false;
            for (int i = createdUltraMats.Count - 1; i >= 0; i--)
            {
                Material mat = createdUltraMats[i];
                if (mat != null) UnityEngine.Object.Destroy(mat);
                createdUltraMats[i] = null;
            }
            createdUltraMats.Clear();
            if (cachedBlackTex != null)
            {
                UnityEngine.Object.Destroy(cachedBlackTex);
                cachedBlackTex = null;
            }
        }
        internal static void LogSsaoAuditFrame(string label)
        {
            Camera camera = ModCameraUtil.GetActiveCamera();
            if (camera == null || !ssaoStates.TryGetValue(camera.GetInstanceID(), out SsaoRuntime s)) return;
            var gov = PerformanceGovernorSystem.Instance;
            Plugin.Log?.LogInfo($"[GraphicsOverhaul] AO_FRAME {label} active={s.State.Active} refresh={s.Refresh} fade={s.Fade:0.00} history={s.HistoryValid} depth={camera.depthTextureMode} emaMs={(gov != null ? gov.EmaFrameMs : 0f):0.00}");
        }
        private static void ReleaseAoHistory(SsaoRuntime state)
        {
            if (state.History != null) { state.History.Release(); UnityEngine.Object.Destroy(state.History); }
            state.History = null; state.HistoryValid = false;
        }
        internal static void LogSsaoStatistics()
        {
            foreach (var entry in ssaoStates)
            {
                SsaoRuntime s = entry.Value;
                if (s.Rendered > 0) Plugin.Log?.LogInfo($"[GraphicsOverhaul] AO_STATS cameraId={entry.Key} displayed={s.Displayed}/{s.Rendered} refreshes={s.Refreshes} cadence=10Hz-static/20Hz-moving cachedCompositeEveryFrame=True");
            }
        }

        // 1. Detail distance scaling (scales Eyes, KitSwing, SoldierLook, CarriedRifle, ShotEffects LOD globally!)
        [HarmonyPatch(typeof(Detail), nameof(Detail.Near))]
        private static class Patch_Detail_Near
        {
            private static void Prefix(ref float metres)
            {
                float scale = ModConfig.DetailDistanceScale.Value;
                if (OptimizationManager.Instance != null)
                {
                    float crowdMult = OptimizationManager.Instance.CurrentBudget.DetailDistMult;
                    if (crowdMult > 0.05f && crowdMult < 0.999f)
                        scale *= crowdMult;
                }
                if (scale < 0.999f || scale > 1.001f)
                {
                    metres *= scale;
                }
            }
        }

        // 2. BloodField constructor: reduce VRAM-heavy 4096x4096 ARGBHalf atlas (128MB!) to configured size
        [HarmonyPatch(typeof(BloodField), MethodType.Constructor, new[] { typeof(Vector3), typeof(float), typeof(float), typeof(int), typeof(int) })]
        private static class Patch_BloodField_Ctor
        {
            private static void Prefix(ref int res, ref int atlasSize)
            {
                int targetAtlas = ModConfig.BloodFieldAtlas.Value;
                if (targetAtlas <= 0)
                {
                    // Minimum tiny allocation to keep null-checks safe while BloodField.Step is skipped
                    res = 64;
                    atlasSize = 256;
                }
                else if (targetAtlas < atlasSize)
                {
                    atlasSize = targetAtlas;
                    if (targetAtlas <= 1024) res = 128;
                    else if (targetAtlas <= 2048) res = 192;
                }
            }
        }

        // 3. BloodField.Step GPU simulation throttle (auto-scales under 50v50 / 100v100 crowd budgets)
        [HarmonyPatch(typeof(BloodField), nameof(BloodField.Step))]
        private static class Patch_BloodField_Step
        {
            private static bool Prefix()
            {
                int div = ModConfig.BloodSimDivisor.Value;
                if (div <= 0 || ModConfig.BloodFieldAtlas.Value <= 0) return false;
                if (OptimizationManager.Instance != null)
                {
                    int crowdDiv = OptimizationManager.Instance.CurrentBudget.FleshTickDivisor;
                    if (crowdDiv > div) div = crowdDiv;
                }
                if (div <= 1) return true;
                bloodFieldTick++;
                return (bloodFieldTick % div) == 0;
            }
        }

        // 4. BloodSheets.Step GPU simulation throttle
        [HarmonyPatch(typeof(BloodSheets), nameof(BloodSheets.Step))]
        private static class Patch_BloodSheets_Step
        {
            private static bool Prefix()
            {
                int div = ModConfig.BloodSimDivisor.Value;
                if (div <= 0) return false;
                if (OptimizationManager.Instance != null)
                {
                    int crowdDiv = OptimizationManager.Instance.CurrentBudget.FleshTickDivisor;
                    if (crowdDiv > div) div = crowdDiv;
                }
                if (div <= 1) return true;
                bloodSheetTick++;
                return (bloodSheetTick % div) == 0;
            }
        }

        public static bool BypassDropletThrottle;

        // 5. BloodDroplets.Emit density throttle
        [HarmonyPatch(typeof(BloodDroplets), nameof(BloodDroplets.Emit))]
        private static class Patch_BloodDroplets_Emit
        {
            private static bool Prefix(ref bool __result)
            {
                if (BypassDropletThrottle) return true;
                float rate = ModConfig.BloodDropletScale.Value;
                if (OptimizationManager.Instance != null)
                    rate *= OptimizationManager.Instance.CurrentBudget.DropletRateMult;
                if (rate >= 0.999f) return true;
                if (rate <= 0.001f) { __result = false; return false; }
                dropletAccum += rate;
                if (dropletAccum < 1f)
                {
                    __result = false;
                    return false;
                }
                dropletAccum -= 1f;
                return true;
            }
        }

        // 6. FleshDamage deformation / rivulet FixedUpdate throttle (auto-throttles in 50v50 / 100v100!)
        [HarmonyPatch(typeof(FleshDamage), "FixedUpdate")]
        private static class Patch_FleshDamage_FixedUpdate
        {
            private static bool Prefix()
            {
                int mode = ModConfig.FleshDamageMode.Value;
                if (mode <= 0) return false;
                int div = mode >= 2 ? 1 : 4;
                if (OptimizationManager.Instance != null)
                {
                    int crowdDiv = OptimizationManager.Instance.CurrentBudget.FleshTickDivisor;
                    if (crowdDiv > div) div = crowdDiv;
                }
                if (div <= 1) return true;
                fleshTick++;
                return (fleshTick % div) == 0;
            }
        }

        // 7. Bloody footprints TrackFoot throttle (vanilla loops all soldiers x 15 body parts every 0.04s!)
        [HarmonyPatch(typeof(BloodTracePool), nameof(BloodTracePool.TrackFoot))]
        private static class Patch_BloodTracePool_TrackFoot
        {
            private static bool Prefix()
            {
                int div = ModConfig.FootprintThrottle.Value;
                if (div <= 0) return false;
                if (OptimizationManager.Instance != null)
                {
                    int mult = OptimizationManager.Instance.CurrentBudget.FootprintDivisorMult;
                    if (mult > 1) div *= mult;
                }
                if (div <= 1) return true;
                footprintTick++;
                return (footprintTick % div) == 0;
            }
        }

        // 8. Shell casing spawn budget
        [HarmonyPatch(typeof(CasingSystem), nameof(CasingSystem.Eject), new[] { typeof(Vector3), typeof(Transform), typeof(Vector3), typeof(WeaponDef) })]
        private static class Patch_CasingSystem_Eject
        {
            private static bool Prefix()
            {
                float rate = ModConfig.ShellCasingRate.Value;
                if (OptimizationManager.Instance != null)
                    rate *= OptimizationManager.Instance.CurrentBudget.CasingRateMult;
                if (rate >= 0.999f) return true;
                if (rate <= 0.001f) return false;
                casingAccum += rate;
                if (casingAccum < 1f) return false;
                casingAccum -= 1f;
                return true;
            }
        }

        // 9. Impact VFX throttle & muzzle flash point light killer
        [HarmonyPatch(typeof(ShotEffects), "Impact")]
        private static class Patch_ShotEffects_Impact
        {
            private static bool Prefix(RaycastHit hit)
            {
                float rate = ModConfig.ImpactEffectsRate.Value;
                if (rate >= 0.999f) return true;
                if (rate <= 0.001f) return false;
                // Always render close impacts (< 36m from camera) so bullet hits remain immediately readable!
                Camera cam = BattleDirector.Instance != null && BattleDirector.Instance.View != null ? BattleDirector.Instance.View : ModCameraUtil.GetActiveCamera();
                if (cam != null && (hit.point - cam.transform.position).sqrMagnitude <= 36f * 36f)
                {
                    return true;
                }
                impactAccum += rate;
                if (impactAccum < 1f) return false;
                impactAccum -= 1f;
                return true;
            }
        }

        [HarmonyPatch(typeof(ShotEffects), nameof(ShotEffects.Flash), new[] { typeof(Vector3), typeof(Vector3), typeof(float), typeof(ShotEffects.Muzzle), typeof(float) })]
        private static class Patch_ShotEffects_Flash
        {
            private static void Postfix(ShotEffects __instance)
            {
                if (ModConfig.DisableDynamicLights.Value)
                {
                    Light l = refFlashLight != null ? refFlashLight(__instance) : (fiFlashLight?.GetValue(__instance) as Light);
                    if (l != null && l.enabled) l.enabled = false;
                }
            }
        }

        // 10. Atmosphere realtime ReflectionProbe killer (eliminates cubemap stutter spikes!)
        [HarmonyPatch(typeof(Atmosphere), "Update")]
        private static class Patch_Atmosphere_Update
        {
            private static bool Prefix()
            {
                return !ModConfig.DisableReflectionProbe.Value && !ModConfig.EnableOneShotSkyReflections.Value;
            }
        }

        // 11. NearLamp killer when dynamic lights disabled
        [HarmonyPatch(typeof(NearLamp), "LateUpdate")]
        private static class Patch_NearLamp_LateUpdate
        {
            private static bool Prefix(NearLamp __instance)
            {
                if (!ModConfig.DisableDynamicLights.Value) return true;
                Light l = refNearLampLight != null ? refNearLampLight(__instance) : __instance.GetComponent<Light>();
                if (l != null && l.enabled) l.enabled = false;
                return false;
            }
        }

        // 1b. Raise ShotEffects.MarkCapacity before Awake allocates instanced bullet-hole decal pools
        [HarmonyPatch(typeof(ShotEffects), "Awake")]
        private static class Patch_ShotEffects_Awake_MarkCap
        {
            private static void Prefix(ShotEffects __instance)
            {
                if (__instance == null) return;
                if (ModConfig.EnablePersistentBattleScars != null && !ModConfig.EnablePersistentBattleScars.Value)
                    return;
                var preset = ModConfig.VfxQualityMode != null ? (VfxQualityPreset)ModConfig.VfxQualityMode.Value : VfxQualityPreset.AutoZeroLoss;
                if (preset == VfxQualityPreset.VanillaOff) return;
                int targetCap = preset == VfxQualityPreset.UltraRealism ? 1024
                    : (preset == VfxQualityPreset.LightFast ? 384 : 768);
                if (__instance.MarkCapacity < targetCap)
                {
                    __instance.MarkCapacity = targetCap;
                }
            }
        }

        // 12. UltraLook optimization:
        //     0 = Vanilla (full SSAO + 5-pass HDR Bloom + Depth prepass)
        //     1 = Fast (color grading only, NO depth prepass, NO bloom)
        //     2 = Off (blit only, NO depth prepass)
        //     3 = Smart (Quarter-Res Micro-Bloom w/4->w/8 + Color Profile + Upscale Crispness, NO SSAO, NO depth prepass!)
        [HarmonyPatch(typeof(UltraLook), nameof(UltraLook.Keep))]
        private static class Patch_UltraLook_Keep
        {
            private static bool Prefix(Camera c)
            {
                if (ModConfig.UltraLookMode.Value == 4 && c != null)
                {
                    UltraLook lite = c.GetComponent<UltraLook>();
                    if (lite == null) lite = c.gameObject.AddComponent<UltraLook>();
                    lite.enabled = true;
                    StepSsao(c); // before culling: depth must be requested before OnRenderImage!
                    return false;
                }
                if (ModConfig.UltraLookMode.Value == 2)
                {
                    if (c != null)
                    {
                        UltraLook ul = c.GetComponent<UltraLook>();
                        if (ul != null && ul.enabled) ul.enabled = false;
                        c.depthTextureMode = DepthTextureMode.None;
                    }
                    return false;
                }
                return true;
            }
        }

        private static Material EnsureUltraMat(UltraLook instance)
        {
            Material m = refUltraMat != null ? refUltraMat(instance) : (fiUltraMat?.GetValue(instance) as Material);
            if (m != null) return m;
            Shader s = Shader.Find("Hidden/CombatSandbox/Ultra look");
            if (s == null) return null;
            m = new Material(s) { hideFlags = HideFlags.HideAndDontSave };
            if (createdUltraMats.Count >= 8)
            {
                for (int i = createdUltraMats.Count - 1; i >= 0; i--)
                {
                    if (createdUltraMats[i] == null) createdUltraMats.RemoveAt(i);
                }
            }
            createdUltraMats.Add(m);
            if (refUltraMat != null) refUltraMat(instance) = m;
            else fiUltraMat?.SetValue(instance, m);
            return m;
        }

        [HarmonyPatch(typeof(UltraLook), "OnRenderImage")]
        private static class Patch_UltraLook_OnRenderImage
        {
            private static bool Prefix(UltraLook __instance, RenderTexture src, RenderTexture dst)
            {
                int mode = ModConfig.UltraLookMode.Value;
                Camera ulCam = __instance.GetComponent<Camera>();
                if (mode == 2)
                {
                    if (ulCam != null && ulCam.depthTextureMode != DepthTextureMode.None)
                        ulCam.depthTextureMode = DepthTextureMode.None;
                    Graphics.Blit(src, dst);
                    return false;
                }

                if (mode == 0)
                {
                    if (ulCam != null && (ulCam.depthTextureMode & DepthTextureMode.Depth) == 0)
                        ulCam.depthTextureMode |= DepthTextureMode.Depth;
                    return true;
                }

                // Modes 1 (Fast Color Only) & 3 (Smart Quarter-Res Micro-Bloom) do NOT use SSAO ->
                // disable DepthTextureMode.Depth to eliminate Unity's full-scene duplicate geometry prepass!
                SsaoRuntime aoState = mode == 4 && ulCam != null ? StepSsao(ulCam) : null;
                bool useAo = aoState != null && aoState.State.Active && !SuppressSsaoForAudit;
                if (aoState != null) aoState.Rendered++;
                if (mode == 4 && ulCam != null && !StepSsao(ulCam).RenderLogged)
                {
                    StepSsao(ulCam).RenderLogged = true;
                    Plugin.Log?.LogInfo($"[GraphicsOverhaul] Mode4 render src={src.width}x{src.height} AO={src.width / 4}x{src.height / 4} R8={SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8)} active={useAo} depth={ulCam.depthTextureMode}");
                }
                if ((aoState == null || !aoState.State.Active) && ulCam != null && ulCam.depthTextureMode != DepthTextureMode.None)
                {
                    ulCam.depthTextureMode &= ~DepthTextureMode.Depth;
                }

                Material m = EnsureUltraMat(__instance);
                if (m == null)
                {
                    Graphics.Blit(src, dst);
                    return false;
                }

                float effScale = (src != null && Screen.height > 0) ? Mathf.Clamp((float)src.height / Screen.height, 0.25f, 1.0f) : 1.0f;
                int colorProf = ModConfig.ColorGradingProfile != null ? ModConfig.ColorGradingProfile.Value : 0;
                int lightMode = ModConfig.LightingMode != null ? ModConfig.LightingMode.Value : 0;
                bool shadowsOff = ModConfig.ShadowMode != null && ModConfig.ShadowMode.Value == 0;
                WeatherMode weather = DynamicWeatherAndAcousticsSystem.Instance != null
                    ? DynamicWeatherAndAcousticsSystem.Instance.CurrentWeather
                    : WeatherMode.Clear;
                HelmetCam hc = ulCam != null ? ulCam.GetComponent<HelmetCam>() : null;
                bool bodyCamActive = hc != null && hc.enabled;

                PostGradeSpec grade = GraphicsVfxModel.EvaluatePostGrade(
                    (ColorGradingProfileId)colorProf, effScale, lightMode, weather, shadowsOff);

                m.SetVector("_AOParams", Vector4.zero);
                m.SetTexture(PropAO, Texture2D.whiteTexture);
                m.SetVector("_Grade", new Vector4(grade.GradeX_Exposure, grade.GradeY_Contrast, grade.GradeZ_Saturation, grade.GradeW_Vignette));
                m.SetVector("_WhiteBalance", new Vector4(grade.WbR, grade.WbG, grade.WbB, 1f));
                m.SetFloat(PropBodyCam, bodyCamActive ? 1f : 0f);

                RenderTexture aoRaw = null;
                try
                {
                if (useAo && src != null)
                {
                    int aw = Mathf.Max(1, src.width / 4);
                    int ah = Mathf.Max(1, src.height / 4);
                    m.SetVector("_AOParams", new Vector4(0.5f, 0.45f, aoState.Fade, 0f));
                    if (aoState.History == null || aoState.History.width != aw || aoState.History.height != ah)
                    {
                        ReleaseAoHistory(aoState);
                        aoState.History = new RenderTexture(aw, ah, 0, RenderTextureFormat.R8)
                            { name = "DW_QuarterAO_History", hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear };
                        aoState.History.Create();
                    }
                    // Refresh was decided in Keep, before culling. Never request a late depth prepass here.
                    if (aoState.Refresh)
                    {
                        aoRaw = RenderTexture.GetTemporary(aw, ah, 0, RenderTextureFormat.R8);
                        m.SetVector("_AOParams", new Vector4(0.5f, 0.45f, aoState.Fade, 0f));
                        Graphics.Blit(src, aoRaw, m, 0);
                        Graphics.Blit(aoRaw, aoState.History, m, 1);
                        aoState.HistoryValid = true; aoState.Refreshes++;
                        aoState.NextRefreshAt = Time.unscaledTime + GraphicsVfxModel.GetSsaoRefreshIntervalSec(Time.unscaledTime < aoState.MovingUntil);
                    }
                    if (aoState.HistoryValid) { m.SetTexture(PropAO, aoState.History); aoState.Displayed++; }
                }
                if ((mode == 3 || mode == 4) && src != null && src.width >= 64 && src.height >= 64)
                {
                    var vfxPreset = ModConfig.VfxQualityMode != null ? (VfxQualityPreset)ModConfig.VfxQualityMode.Value : VfxQualityPreset.AutoZeroLoss;
                    var gov = PerformanceGovernorSystem.Instance;
                    GovernorTier tier = gov != null ? gov.CurrentDecision.Tier : GovernorTier.Balanced;
                    float emaMs = gov != null ? gov.EmaFrameMs : 16.6f;
                    int aliveCount = CombatBrain.All != null ? CombatBrain.All.Count : 0;
                    VfxFrameBudget budget = GraphicsVfxModel.EvaluateVfxFrameBudget(vfxPreset, tier, emaMs, aliveCount, effScale);

                    if (budget.AllowQuarterResMicroBloom)
                    {
                        m.SetVector("_BloomParams", new Vector4(grade.BloomThreshold, grade.BloomSoftKnee, grade.BloomIntensity, 0f));
                        int qw = Mathf.Max(16, src.width / 4);
                        int qh = Mathf.Max(16, src.height / 4);
                        int ew = Mathf.Max(8, qw / 2);
                        int eh = Mathf.Max(8, qh / 2);
                        RenderTexture rtQ0 = null;
                        RenderTexture rtE = null;
                        RenderTexture rtQ1 = null;
                        try
                        {
                            rtQ0 = RenderTexture.GetTemporary(qw, qh, 0, RenderTextureFormat.DefaultHDR);
                            rtE = RenderTexture.GetTemporary(ew, eh, 0, RenderTextureFormat.DefaultHDR);
                            rtQ1 = RenderTexture.GetTemporary(qw, qh, 0, RenderTextureFormat.DefaultHDR);
                            Graphics.Blit(src, rtQ0, m, 2); // Pass 2: HDR threshold prefilter (1/4 res)
                            Graphics.Blit(rtQ0, rtE, m, 3);  // Pass 3: Downsample blur (1/8 res)
                            m.SetTexture("_BloomLow", rtQ0); // Match vanilla UltraLook Pass 4: higher-res (1/4) mip in _BloomLow
                            Graphics.Blit(rtE, rtQ1, m, 4);  // Lower-res (1/8) mip as _MainTex
                            m.SetTexture("_Bloom", rtQ1);
                            m.SetFloat(PropBodyCam, bodyCamActive ? 1f : 0f);
                            Graphics.Blit(src, dst, m, 5);   // Pass 5: Composite
                            return false;
                        }
                        finally
                        {
                            if (rtQ0 != null) RenderTexture.ReleaseTemporary(rtQ0);
                            if (rtE != null) RenderTexture.ReleaseTemporary(rtE);
                            if (rtQ1 != null) RenderTexture.ReleaseTemporary(rtQ1);
                        }
                    }
                }

                // Fallback / Mode 1 (Fast) / EmergencyLow: single Pass 5 color grading + upscale crispness (NEVER flip _BodyCam!)
                m.SetVector("_BloomParams", Vector4.zero);
                m.SetTexture("_Bloom", GetBlackTexture());
                m.SetFloat(PropBodyCam, bodyCamActive ? 1f : 0f);
                Graphics.Blit(src, dst, m, 5);
                return false;
                }
                finally
                {
                    m.SetTexture(PropAO, Texture2D.whiteTexture);
                    m.SetTexture("_Bloom", GetBlackTexture());
                    if (aoRaw != null) RenderTexture.ReleaseTemporary(aoRaw);
                }
            }
        }

        // 13. ScopeSight PiP Resolution & MSAA Optimization!
        [HarmonyPatch(typeof(ScopeSight), "LateUpdate")]
        private static class Patch_ScopeSight_LateUpdate
        {
            private static void Prefix(ScopeSight __instance)
            {
                int desiredRes = Mathf.Clamp(ModConfig.ScopeResolution.Value, 192, 1024);
                // Vanilla computes (Quality >= 3) ? Resolution : Resolution / 2
                bool highQual = QualitySettings.GetQualityLevel() >= 3;
                __instance.Resolution = highQual ? desiredRes : desiredRes * 2;
            }

            private static void Postfix(ScopeSight __instance)
            {
                if (__instance == null) return;

                // Ensure forgiving, crystal-clear eyebox for all optics so slight head/cheek sway NEVER blacks out the lens!
                // Note: Material.GetVector is stripped in Unity 2022.3.22 -> recompute _Eye directly from camera & LensRear!
                Material scopeMat = refScopeMat != null ? refScopeMat(__instance) : (fiScopeMat?.GetValue(__instance) as Material);
                MeshRenderer eyepiece = refScopeEyepiece != null ? refScopeEyepiece(__instance) : (fiScopeEyepiece?.GetValue(__instance) as MeshRenderer);
                // Self-healing invariant: keep the live eyepiece renderer bound to ScopeSight's own material.
                if (eyepiece != null && scopeMat != null && eyepiece.sharedMaterial != scopeMat)
                {
                    eyepiece.sharedMaterial = scopeMat;
                }
                if (__instance.Live)
                {
                    // Avoid redundant full-scene depth prepass copied from main camera onto the PiP scope camera.
                    Camera liveScopeCam = refScopeView != null ? refScopeView() : (fiScopeView?.GetValue(null) as Camera);
                    if (liveScopeCam != null && liveScopeCam.depthTextureMode != DepthTextureMode.None)
                    {
                        liveScopeCam.depthTextureMode = DepthTextureMode.None;
                    }
                }
                if (scopeMat != null && __instance.Live && __instance.Rifle != null && __instance.Rifle.Kit != null && __instance.Rifle.Def != null)
                {
                    Camera mainCam = BattleDirector.Instance != null && BattleDirector.Instance.View != null ? BattleDirector.Instance.View : ModCameraUtil.GetActiveCamera();
                    if (mainCam != null)
                    {
                        RifleKit kit = __instance.Rifle.Kit;
                        Vector3 rel = __instance.Rifle.transform.InverseTransformPoint(mainCam.transform.position) - kit.LensRear;
                        float r = Mathf.Max(0.002f, kit.LensRadius);
                        float er = Mathf.Max(0.03f, __instance.Rifle.Def.EyeRelief);
                        float ex = rel.x / r * 0.5f;
                        float ey = rel.y / r * 0.5f;
                        float ez = (0f - rel.z - er) / er;
                        if (float.IsNaN(ex) || float.IsInfinity(ex)) ex = 0f;
                        if (float.IsNaN(ey) || float.IsInfinity(ey)) ey = 0f;
                        if (float.IsNaN(ez) || float.IsInfinity(ez)) ez = 0f;
                        Vector4 eye = new Vector4(
                            Mathf.Clamp(ex, -0.10f, 0.10f),
                            Mathf.Clamp(ey, -0.10f, 0.10f),
                            Mathf.Clamp(ez, -0.12f, 0.12f),
                            0f);
                        scopeMat.SetVector("_Eye", eye);
                    }
                }

                if (!ModConfig.ScopeMsaa.Value && (refScopeImage != null || fiScopeImage != null))
                {
                    RenderTexture img = refScopeImage != null ? refScopeImage() : (fiScopeImage.GetValue(null) as RenderTexture);
                    if (img != null && img.name != "Scope image (Fast)")
                    {
                        int w = img.width;
                        int h = img.height;
                        Camera scopeCam = refScopeView != null ? refScopeView() : (fiScopeView?.GetValue(null) as Camera);
                        RenderTexture fresh = new RenderTexture(w, h, 24)
                        {
                            name = "Scope image (Fast)",
                            antiAliasing = 1
                        };
                        if (scopeCam != null) scopeCam.targetTexture = fresh;
                        if (scopeMat != null) scopeMat.SetTexture(PropScopeTex, fresh);
                        if (refScopeImage != null) refScopeImage() = fresh;
                        else fiScopeImage.SetValue(null, fresh);
                        img.Release();
                        UnityEngine.Object.Destroy(img);
                    }
                }
            }
        }

        // 14. Dynamic Distance & Crowd-Aware AI Think Throttling (never throttles player, medics, rescue, escort, or near combat!)
        [HarmonyPatch(typeof(CombatBrain), "Tick")]
        private static class Patch_CombatBrain_Tick
        {
            private static bool Prefix(CombatBrain __instance)
            {
                if (__instance == null || __instance.PlayerControlled) return true;
                if (__instance.Current == CombatBrain.Mode.Dead
                    || __instance.Current == CombatBrain.Mode.Treat
                    || __instance.Current == CombatBrain.Mode.Rescue
                    || __instance.Current == CombatBrain.Mode.Escort
                    || __instance.Current == CombatBrain.Mode.Aid)
                    return true;

                int div = 1;
                if (ModConfig.EnablePhysicsAiLod.Value && TacticalCombatManager.Instance != null)
                {
                    div = TacticalCombatManager.Instance.GetState(__instance).Lod.AiTickDivisor;
                }
                else
                {
                    int mode = ModConfig.DistantAiThrottle.Value;
                    if (mode <= 0) return true;
                    Camera main = BattleDirector.Instance != null && BattleDirector.Instance.View != null ? BattleDirector.Instance.View : ModCameraUtil.GetActiveCamera();
                    if (main == null) return true;
                    float sqrDist = (__instance.transform.position - main.transform.position).sqrMagnitude;
                    float thresh = mode == 1 ? 65f * 65f : 42f * 42f;
                    if (sqrDist < thresh) return true;
                    div = mode == 1 ? 6 : 10;
                }

                if (div <= 1) return true;
                float ft = Time.fixedTime;
                if (ft != lastTickFixedTime)
                {
                    lastTickFixedTime = ft;
                    fixedTickStep++;
                }
                return ((fixedTickStep + (__instance.GetInstanceID() & 0xFFFF)) % div) == 0;
            }
        }

        // 15. Apply Ragdoll solver preset immediately on creation so we never spawn at 48/12 when optimized
        [HarmonyPatch(typeof(RagdollBody), "Part")]
        private static class Patch_RagdollBody_Part
        {
            private static void Postfix(HitZone __result)
            {
                int preset = ModConfig.RagdollSolverPreset.Value;
                if (preset <= 0 || __result == null || __result.Body == null) return;
                switch (preset)
                {
                    case 1: __result.Body.solverIterations = 24; __result.Body.solverVelocityIterations = 6; break;
                    case 2: __result.Body.solverIterations = 16; __result.Body.solverVelocityIterations = 4; break;
                    default:
                        bool guardLiving = ModConfig.EnableRagdollPhysicsOverhaul != null && ModConfig.EnableRagdollPhysicsOverhaul.Value;
                        __result.Body.solverIterations = guardLiving ? DummyWarMod.Simulation.RagdollPhysicsModel.MinLivingSolverIterations : 10;
                        __result.Body.solverVelocityIterations = guardLiving ? DummyWarMod.Simulation.RagdollPhysicsModel.MinLivingSolverVelocityIterations : 2;
                        break;
                }
            }
        }

        // 16. Slow motion / Pause respects configured PhysicsTickHz
        [HarmonyPatch(typeof(GameMenu), "ApplySettings")]
        private static class Patch_GameMenu_ApplySettings
        {
            private static void Postfix()
            {
                OptimizationManager.Instance?.ApplyAllSettings();
            }
        }

        // 17. Inject 360p / 480p / 540p / 720p / 900p + Native Display Resolution into DummyWar's native Graphics -> Resolution list!
        [HarmonyPatch(typeof(GameSettings), nameof(GameSettings.Resolutions))]
        private static class Patch_GameSettings_Resolutions
        {
            private static bool augmented;

            private static void Postfix(List<Vector2Int> __result)
            {
                if (augmented || __result == null) return;
                augmented = true;

                RenderScaleSystem.GetNativeDisplaySize(out int natW, out int natH);
                float aspect = natH > 0 ? (float)natW / natH : (16f / 9f);

                int[] extraHeights = { 360, 480, 540, 720, 900 };
                for (int i = 0; i < extraHeights.Length; i++)
                {
                    int h = extraHeights[i];
                    if (h >= natH) continue;
                    int w = (Mathf.RoundToInt(h * aspect) / 2) * 2;
                    Vector2Int item = new Vector2Int(w, h);
                    if (!__result.Contains(item))
                    {
                        __result.Add(item);
                    }
                }

                Vector2Int nativeItem = new Vector2Int(natW, natH);
                if (!__result.Contains(nativeItem))
                {
                    __result.Add(nativeItem);
                }

                __result.Sort((a, b) =>
                {
                    int c = a.y.CompareTo(b.y);
                    return c != 0 ? c : a.x.CompareTo(b.x);
                });
            }
        }

        // 17b. Label low resolutions in Graphics -> Resolution so user clearly sees UI stays crisp at native resolution!
        [HarmonyPatch(typeof(GameSettings), nameof(GameSettings.ResolutionNames))]
        private static class Patch_GameSettings_ResolutionNames
        {
            private static void Postfix(string[] __result)
            {
                if (__result == null || !ModConfig.KeepNativeUiResolution.Value) return;
                List<Vector2Int> list = GameSettings.Resolutions();
                if (list == null || list.Count != __result.Length) return;

                RenderScaleSystem.GetNativeDisplaySize(out int natW, out int natH);
                bool ru = !Loc.English;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].y < natH - 4 && GameSettings.Fullscreen)
                    {
                        __result[i] = list[i].x + " × " + list[i].y + " (3D)";
                    }
                    else if (list[i].x == natW && list[i].y == natH)
                    {
                        __result[i] = list[i].x + " × " + list[i].y + (ru ? " (Натив)" : " (Native)");
                    }
                }
            }
        }

        // 18. Intercept GameSettings.Apply(): NEVER shrink the UI backbuffer in Fullscreen!
        //     Keep display & ALL text/UI razor-sharp at native monitor resolution (e.g. 1920x1080),
        //     and route any lower selected resolution (480p/720p/etc.) ONLY to 3D RenderScale!
        [HarmonyPatch(typeof(GameSettings), nameof(GameSettings.Apply))]
        private static class Patch_GameSettings_Apply
        {
            private struct ApplyState
            {
                public int OrigRes;
                public bool Intercepted;
                public bool NotifyOpt;
            }

            private static int lastAppliedResIndex = -1;

            private static void Prefix(bool save, out ApplyState __state)
            {
                __state = new ApplyState { OrigRes = GameSettings.Resolution, Intercepted = false, NotifyOpt = false };
                if (DummyWarMod.TestLab.TestLabConfig.AutoRunEnabled || DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode)
                    return;
                if (!ModConfig.KeepNativeUiResolution.Value || !GameSettings.Fullscreen)
                    return;

                List<Vector2Int> list = GameSettings.Resolutions();
                if (list == null || list.Count == 0) return;

                RenderScaleSystem.GetNativeDisplaySize(out int natW, out int natH);
                int chosenIdx = Mathf.Clamp(GameSettings.Resolution, 0, list.Count - 1);
                Vector2Int chosen = list[chosenIdx];

                // When user changes resolution in native Graphics menu (save=true) or on first load with no mod override yet:
                if (save && chosenIdx != lastAppliedResIndex)
                {
                    lastAppliedResIndex = chosenIdx;
                    if (chosen.y < natH - 4)
                    {
                        ModConfig.RenderTargetHeight.Value = chosen.y;
                        ModConfig.RenderScale.Value = 1.0f;
                    }
                    else
                    {
                        ModConfig.RenderTargetHeight.Value = 0;
                        ModConfig.RenderScale.Value = 1.0f;
                    }
                    __state.NotifyOpt = true;
                }
                else if (lastAppliedResIndex < 0)
                {
                    lastAppliedResIndex = chosenIdx;
                    if (chosen.y < natH - 4 && ModConfig.RenderTargetHeight.Value == 0 && ModConfig.RenderScale.Value >= 0.999f)
                    {
                        ModConfig.RenderTargetHeight.Value = chosen.y;
                    }
                }

                // Point GameSettings.Resolution to native monitor entry so Screen.SetResolution keeps native 1080p UI!
                int nativeIdx = list.Count - 1;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].x == natW && list[i].y == natH)
                    {
                        nativeIdx = i;
                        break;
                    }
                }
                GameSettings.Resolution = nativeIdx;
                __state.Intercepted = true;
            }

            private static void Postfix(ApplyState __state)
            {
                if (!__state.Intercepted)
                    return;

                // Restore user's displayed resolution choice in Graphics menu selector & PlayerPrefs
                GameSettings.Resolution = __state.OrigRes;
                PlayerPrefs.SetInt("cs.resolution", __state.OrigRes);
                if (__state.NotifyOpt)
                {
                    ModConfig.NotifyOptimizationChanged();
                }
                RenderScaleSystem.Instance?.EnforceNativeResolutionForCrispUi(syncFromVanillaSelection: false);
            }
        }
        // 19. Bulletproof Screen.SetResolution guard: in Fullscreen with KeepNativeUiResolution ON,
        //     NOTHING in the game can ever shrink the display/UI backbuffer below native monitor resolution!
        //     Any lower resolution call is cleanly redirected to 3D RenderScale only.
        [HarmonyPatch(typeof(Screen), nameof(Screen.SetResolution), new[] { typeof(int), typeof(int), typeof(FullScreenMode) })]
        private static class Patch_Screen_SetResolution_3
        {
            private static void Prefix(ref int width, ref int height, ref FullScreenMode fullscreenMode)
            {
                GuardNativeFullscreen(ref width, ref height, ref fullscreenMode);
            }
        }

        [HarmonyPatch(typeof(Screen), nameof(Screen.SetResolution), new[] { typeof(int), typeof(int), typeof(FullScreenMode), typeof(RefreshRate) })]
        private static class Patch_Screen_SetResolution_4
        {
            private static void Prefix(ref int width, ref int height, ref FullScreenMode fullscreenMode)
            {
                GuardNativeFullscreen(ref width, ref height, ref fullscreenMode);
            }
        }

        private static void GuardNativeFullscreen(ref int width, ref int height, ref FullScreenMode mode)
        {
            if (DummyWarMod.TestLab.TestLabConfig.AutoRunEnabled || DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode)
                return;
            if (!ModConfig.KeepNativeUiResolution.Value)
                return;
            if (mode != FullScreenMode.FullScreenWindow && mode != FullScreenMode.ExclusiveFullScreen)
                return;

            RenderScaleSystem.GetNativeDisplaySize(out int natW, out int natH);
            if (width < natW - 2 || height < natH - 2)
            {
                Plugin.Log?.LogInfo($"[RenderScale] Intercepted Screen.SetResolution({width}x{height}, {mode}) -> locking Display/UI to native {natW}x{natH} (3D only = {height}p)");
                width = natW;
                height = natH;
                mode = FullScreenMode.FullScreenWindow;
            }
        }
        // 20. Bulletproof Frozen-Corpse Shield: prevent vanilla LoadGovernor/ArenaTarget from freezing or making static
        //     a dead soldier while they are still falling, kneeling, or standing upright!
        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Freeze))]
        private static class Patch_ArenaTarget_Freeze
        {
            private static bool Prefix(ArenaTarget __instance)
            {
                if (__instance == null || __instance.Body == null || !__instance.Body.Dead) return true;
                if (!OptimizationManager.IsCorpseSettledOnGround(__instance))
                {
                    if (__instance.DeadFor >= 0.8f && OptimizationManager.IsCorpseStuckUpright(__instance))
                    {
                        OptimizationManager.NudgeStuckUprightCorpse(__instance);
                    }
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.MakeStatic))]
        private static class Patch_ArenaTarget_MakeStatic
        {
            private static bool Prefix(ArenaTarget __instance)
            {
                if (__instance == null || __instance.Body == null || !__instance.Body.Dead) return true;
                if (!OptimizationManager.IsCorpseSettledOnGround(__instance))
                {
                    return false;
                }
                // Keep dead bodies tangible (with colliders intact) for CorpseTangibleDurationSec (default 60s = 1 minute) everywhere!
                // While waiting, Freeze() puts rigidbodies to kinematic sleep so CPU stays fast while corpses remain solid.
                float tangibleSec = ModConfig.CorpseTangibleDurationSec != null ? ModConfig.CorpseTangibleDurationSec.Value : 60f;
                if (__instance.DeadFor < tangibleSec)
                {
                    if (!__instance.Frozen && __instance.DeadFor >= 4.5f)
                        __instance.Freeze();
                    return false;
                }
                return true;
            }
        }
    }
}
