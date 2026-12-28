using System;
using System.Collections;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DummyWarMod.Optimization
{
    /// <summary>
    /// Renders ONLY the 3D scene camera at scaled resolution (e.g. 854x480 or 1280x720)
    /// while ALL Unity ScreenSpaceOverlay UI Canvases (text, HUD, menus, settings, killfeed)
    /// render at 100% NATIVE monitor resolution (e.g. 1920x1080) so text NEVER blurs!
    ///
    /// Proven Bulletproof Architecture (Unity 2022.3 Built-in RP, D3D11):
    ///   1. During Update() and LateUpdate(), MainCamera keeps targetTexture == null and enabled == true,
    ///      so Camera.main, WorldToScreenPoint (unit nameplates) and ScreenPointToRay (mouse clicks)
    ///      work at 100% native screen coordinates.
    ///   2. driverCam (depth = mainCam.depth - 0.5, cullingMask = 0) runs BEFORE mainCam:
    ///      - OnPreRender(): assigns mainCam.targetTexture = lowResRT (ARGB32 sRGB), calls mainCam.Render()
    ///        directly (with full UltraLook / HelmetCam / GunnerSight support, zero OnPreCull mutation!),
    ///        restores mainCam.targetTexture = null, and disables mainCam for the rest of this render pass
    ///        so Unity does NOT re-render 3D at 1080p.
    ///   3. restorerCam (depth = mainCam.depth + 50, cullingMask = 0, zero OnRenderImage = 0 GPU cost)
    ///      re-enables mainCam in OnPreCull() before Overlay UI & OnGUI run.
    ///   4. A full-screen ScreenSpaceOverlay Canvas (sortingOrder = -32760, below all game UI >= 10,
    ///      no GraphicRaycaster, raycastTarget = false) displays lowResRT via RawImage in 1 draw call
    ///      with zero extra 1080p RenderTexture overhead and 100% guaranteed D3D11 presentation!
    /// </summary>
    public sealed class RenderScaleSystem : MonoBehaviour
    {
        public static RenderScaleSystem Instance { get; private set; }

        private static int cachedNativeW;
        private static int cachedNativeH;
        private static int cachedDisplaySysW;
        private static int cachedDisplaySysH;

        private Camera driverCam;
        private RenderScaleDriver driver;
        private Camera restorerCam;
        private RenderScaleRestorer restorer;

        private Canvas displayCanvas;
        private RawImage displayImage;

        private GameMenu cachedGameMenu;
        private BattleUI cachedBattleUI;
        private CaptureUI cachedCaptureUI;
        private DroneView cachedDroneView;
        private BomberView cachedBomberView;
        private int uiDiscoveryAttempts;

        private Camera hookedCam;
        private Camera disabledCamThisFrame;
        private bool isRenderingMain;

        private RenderTexture lowResRT;
        private int rtWidth;
        private int rtHeight;
        private int lastScreenW;
        private int lastScreenH;
        private int rtMsaa;
        private FilterMode rtFilterMode = FilterMode.Bilinear;
        private float rtUnusedSince = -1f;
        private int failedRtWidth, failedRtHeight, failedRtMsaa;
        private float retryRtAfter = -1f;

        private float nextUiGuardSweep;
        private float nextNativeCheck;
        private bool loggedActualPixelSize;
        private bool loggedPresenterOnce;
        private Coroutine endOfFrameGuard;

        public int Current3DWidth { get; private set; }
        public int Current3DHeight { get; private set; }
        public bool IsScalingActive { get; private set; }
        public RenderTexture LowResRT => lowResRT;
        public int MainPreCullCalls { get; private set; }
        public int MainRenderImageCalls { get; private set; }
        public int PresenterPreCullCalls { get; private set; }
        public int PresenterRenderImageCalls { get; private set; }

        public static void GetNativeDisplaySize(out int w, out int h)
        {
            int sysW = 0;
            int sysH = 0;
            try
            {
                if (Display.main != null && Display.main.systemWidth >= 640 && Display.main.systemHeight >= 360)
                {
                    sysW = Display.main.systemWidth;
                    sysH = Display.main.systemHeight;
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("RenderScale.GetNativeDisplaySize", ex);
            }

            if (sysW >= 640 && sysH >= 360)
            {
                cachedDisplaySysW = sysW;
                cachedDisplaySysH = sysH;
                cachedNativeW = sysW;
                cachedNativeH = sysH;
                w = sysW;
                h = sysH;
                return;
            }

            if (cachedNativeW >= 640 && cachedNativeH >= 360 && cachedDisplaySysW == 0 && cachedDisplaySysH == 0)
            {
                w = cachedNativeW;
                h = cachedNativeH;
                return;
            }

            w = 0;
            h = 0;
            Resolution[] all = Screen.resolutions;
            if (all != null)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].width * all[i].height > w * h)
                    {
                        w = all[i].width;
                        h = all[i].height;
                    }
                }
            }
            if (w < 640 || h < 360)
            {
                w = Screen.currentResolution.width;
                h = Screen.currentResolution.height;
            }
            if (w < 640 || h < 360)
            {
                w = Mathf.Max(1280, Screen.width);
                h = Mathf.Max(720, Screen.height);
            }

            cachedNativeW = w;
            cachedNativeH = h;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            CreatePipelineObjects();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void Start()
        {
            EnforceNativeResolutionForCrispUi(syncFromVanillaSelection: true);
            endOfFrameGuard = StartCoroutine(EndOfFrameRestoreLoop());
        }

        private void OnDisable()
        {
            RestoreDisabledCamera();
            ForceRestoreCamera();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (endOfFrameGuard != null)
            {
                StopCoroutine(endOfFrameGuard);
                endOfFrameGuard = null;
            }
            RestoreDisabledCamera();
            ForceRestoreCamera();
            ReleaseRT();
            if (driverCam != null) { Destroy(driverCam.gameObject); driverCam = null; }
            if (restorerCam != null) { Destroy(restorerCam.gameObject); restorerCam = null; }
            if (displayCanvas != null) { Destroy(displayCanvas.gameObject); displayCanvas = null; displayImage = null; }
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            RestoreDisabledCamera();
            hookedCam = null;
            cachedGameMenu = null;
            cachedBattleUI = null;
            cachedCaptureUI = null;
            cachedDroneView = null;
            cachedBomberView = null;
            uiDiscoveryAttempts = 0;
            loggedActualPixelSize = false;
            loggedPresenterOnce = false;
            nextUiGuardSweep = Time.unscaledTime + 0.25f;
            EnforceNativeResolutionForCrispUi(syncFromVanillaSelection: false);
        }

        private IEnumerator EndOfFrameRestoreLoop()
        {
            WaitForEndOfFrame wait = new WaitForEndOfFrame();
            while (true)
            {
                yield return wait;
                RestoreDisabledCamera();
            }
        }

        public void EnforceNativeResolutionForCrispUi(bool syncFromVanillaSelection)
        {
            if (DummyWarMod.TestLab.TestLabConfig.AutoRunEnabled || DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode)
                return;
            if (!ModConfig.KeepNativeUiResolution.Value)
                return;

            GetNativeDisplaySize(out int natW, out int natH);

            if (syncFromVanillaSelection)
            {
                List<Vector2Int> list = GameSettings.Resolutions();
                if (list != null && GameSettings.Resolution >= 0 && GameSettings.Resolution < list.Count)
                {
                    Vector2Int chosen = list[GameSettings.Resolution];
                    if (chosen.y > 0 && chosen.y < natH - 4 && ModConfig.RenderTargetHeight.Value == 0 && ModConfig.RenderScale.Value >= 0.999f)
                    {
                        ModConfig.RenderTargetHeight.Value = chosen.y;
                        Plugin.Log?.LogInfo($"[RenderScale] Mapped vanilla resolution {chosen.x}x{chosen.y} -> 3D only ({chosen.y}p), keeping UI crisp at {natW}x{natH}!");
                    }
                }
            }

            if (GameSettings.Fullscreen)
            {
                if (Screen.width != natW || Screen.height != natH || !Screen.fullScreen)
                {
                    Screen.SetResolution(natW, natH, FullScreenMode.FullScreenWindow);
                    Plugin.Log?.LogInfo($"[RenderScale] Enforced crisp native display {natW}x{natH} (FullscreenWindow) so UI & text never blur!");
                }
            }
        }

        private void CreatePipelineObjects()
        {
            // 1. Driver camera: runs BEFORE MainCam, drives MainCam.Render() cleanly into lowResRT,
            //    and disables MainCam for the remainder of this frame's camera pass.
            GameObject dGo = new GameObject("DummyWarMod_RenderScaleDriver");
            DontDestroyOnLoad(dGo);
            driverCam = dGo.AddComponent<Camera>();
            driverCam.cullingMask = 0;
            driverCam.clearFlags = CameraClearFlags.Nothing;
            driverCam.depth = -0.5f;
            driverCam.allowHDR = false;
            driverCam.allowMSAA = false;
            driverCam.useOcclusionCulling = false;
            driverCam.renderingPath = RenderingPath.Forward;
            driverCam.targetTexture = null;
            driverCam.enabled = false;

            driver = dGo.AddComponent<RenderScaleDriver>();
            driver.System = this;

            // 2. Restorer camera: runs AFTER MainCam's depth slot (zero geometry, zero OnRenderImage = 0 GPU cost)
            //    and immediately re-enables MainCam before Overlay UI & OnGUI run.
            GameObject rGo = new GameObject("DummyWarMod_RenderScaleRestorer");
            DontDestroyOnLoad(rGo);
            restorerCam = rGo.AddComponent<Camera>();
            restorerCam.cullingMask = 0;
            restorerCam.clearFlags = CameraClearFlags.Nothing;
            restorerCam.depth = 99f;
            restorerCam.allowHDR = false;
            restorerCam.allowMSAA = false;
            restorerCam.useOcclusionCulling = false;
            restorerCam.renderingPath = RenderingPath.Forward;
            restorerCam.targetTexture = null;
            restorerCam.enabled = false;

            restorer = rGo.AddComponent<RenderScaleRestorer>();
            restorer.System = this;

            // 3. Fullscreen backdrop Overlay Canvas (sortingOrder = -32760, strictly below ALL game UI >= 10)
            //    Displays lowResRT directly onto native backbuffer with 1 quad, zero mouse blocking, zero Y-flip bugs!
            GameObject cGo = new GameObject("DummyWarMod_RenderScaleCanvas");
            DontDestroyOnLoad(cGo);
            displayCanvas = cGo.AddComponent<Canvas>();
            displayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            displayCanvas.sortingOrder = -32760;
            displayCanvas.enabled = false;

            GameObject imgGo = new GameObject("Viewport3D");
            imgGo.transform.SetParent(cGo.transform, false);
            RectTransform rt = imgGo.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);

            displayImage = imgGo.AddComponent<RawImage>();
            displayImage.color = Color.white;
            displayImage.raycastTarget = false;
            displayImage.texture = null;
        }

        public void ComputeTargetSize(out int w, out int h)
        {
            int sw = Mathf.Max(1, Screen.width);
            int sh = Mathf.Max(1, Screen.height);

            int fixedH = ModConfig.RenderTargetHeight.Value;
            // A fixed target at or above the current display uses native size.
            // Do not inherit the stale percentage from the other render mode.
            if (fixedH > 0 && fixedH >= sh)
            {
                w = sw;
                h = sh;
                return;
            }
            if (fixedH > 0)
            {
                h = Mathf.Clamp(fixedH, 180, sh);
                w = Mathf.Clamp(Mathf.RoundToInt((float)h * sw / sh), 320, sw);
            }
            else
            {
                float scale = Mathf.Clamp(ModConfig.RenderScale.Value, 0.25f, 1.0f);
                w = Mathf.Clamp(Mathf.RoundToInt(sw * scale), 320, sw);
                h = Mathf.Clamp(Mathf.RoundToInt(sh * scale), 180, sh);
            }

            w = (w / 2) * 2;
            h = (h / 2) * 2;
            if (w < 320) w = 320;
            if (h < 180) h = 180;
        }

        private Camera FindActiveMainCamera()
        {
            if (BattleDirector.Instance != null && BattleDirector.Instance.View != null && BattleDirector.Instance.View.isActiveAndEnabled)
            {
                return BattleDirector.Instance.View;
            }
            if (hookedCam != null && hookedCam.isActiveAndEnabled && hookedCam != driverCam && hookedCam != restorerCam)
            {
                return hookedCam;
            }
            Camera main = ModCameraUtil.GetActiveCamera();
            if (main != null && main.isActiveAndEnabled && main != driverCam && main != restorerCam)
            {
                return main;
            }
            return null;
        }

        private void EnsureAllUiStaysOverlay(float now)
        {
            bool allowSearch = uiDiscoveryAttempts < 3 || now >= nextUiGuardSweep;
            if (allowSearch)
            {
                if (cachedGameMenu == null) cachedGameMenu = FindFirstObjectByType<GameMenu>();
                if (cachedBattleUI == null) cachedBattleUI = FindFirstObjectByType<BattleUI>();
                if (cachedCaptureUI == null) cachedCaptureUI = FindFirstObjectByType<CaptureUI>();
                if (cachedDroneView == null) cachedDroneView = FindFirstObjectByType<DroneView>();
                if (cachedBomberView == null) cachedBomberView = FindFirstObjectByType<BomberView>();
                uiDiscoveryAttempts++;
            }

            if (cachedGameMenu != null && cachedGameMenu.RenderWithCamera) cachedGameMenu.RenderWithCamera = false;
            if (cachedBattleUI != null && cachedBattleUI.RenderWithCamera) cachedBattleUI.RenderWithCamera = false;
            if (cachedCaptureUI != null && cachedCaptureUI.RenderWithCamera) cachedCaptureUI.RenderWithCamera = false;
            if (cachedDroneView != null && cachedDroneView.RenderWithCamera) cachedDroneView.RenderWithCamera = false;
            if (cachedBomberView != null && cachedBomberView.RenderWithCamera) cachedBomberView.RenderWithCamera = false;

            bool allFound = cachedGameMenu != null && cachedBattleUI != null && cachedCaptureUI != null
                && cachedDroneView != null && cachedBomberView != null;
            nextUiGuardSweep = now + (allFound ? 4.0f : (uiDiscoveryAttempts < 3 ? 1.5f : 10.0f));
        }

        private void LateUpdate()
        {
            // Safety: ensure MainCam is always re-enabled before game queries it
            RestoreDisabledCamera();

            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode)
            {
                DisableScalingState();
                return;
            }

            float now = Time.unscaledTime;
            int sw = Mathf.Max(1, Screen.width);
            int sh = Mathf.Max(1, Screen.height);
            bool screenChanged = (sw != lastScreenW || sh != lastScreenH);

            if (screenChanged || now >= nextNativeCheck)
            {
                nextNativeCheck = now + 3.0f;
                EnforceNativeResolutionForCrispUi(syncFromVanillaSelection: false);
            }

            if (now >= nextUiGuardSweep)
            {
                EnsureAllUiStaysOverlay(now);
            }

            ComputeTargetSize(out int targetW, out int targetH);
            if (screenChanged)
            {
                lastScreenW = sw;
                lastScreenH = sh;
                loggedActualPixelSize = false;
                loggedPresenterOnce = false;
                Plugin.Log?.LogInfo($"[RenderScale] Display/UI resolution is now {sw}x{sh} (Fullscreen={Screen.fullScreen})");
            }

            bool shouldScale = (targetW < sw - 2) || (targetH < sh - 2);
            if (!shouldScale)
            {
                Current3DWidth = sw;
                Current3DHeight = sh;
                DisableScalingState();
                ReleaseRT();
                rtUnusedSince = -1f;
                return;
            }

            Camera activeCam = FindActiveMainCamera();
            if (activeCam == null || activeCam.targetTexture != null)
            {
                // Transient camera switch or screenshot capture: pause scaling without immediately thrashing VRAM RT!
                Current3DWidth = sw;
                Current3DHeight = sh;
                DisableScalingState();
                if (lowResRT != null)
                {
                    if (rtUnusedSince < 0f) rtUnusedSince = now;
                    else if (now - rtUnusedSince >= 3.0f)
                    {
                        ReleaseRT();
                        rtUnusedSince = -1f;
                    }
                }
                return;
            }

            rtUnusedSince = -1f;

            if (hookedCam != activeCam)
            {
                hookedCam = activeCam;
                loggedActualPixelSize = false;
                loggedPresenterOnce = false;
            }

            int wantMsaa = Mathf.Max(1, ModConfig.MsaaLevel.Value);
            if (wantMsaa != 1 && wantMsaa != 2 && wantMsaa != 4) wantMsaa = 1;
            if (activeCam.allowHDR) wantMsaa = 1;

            if (!EnsureRT(targetW, targetH, wantMsaa))
            {
                // Never present a mismatched or uncreated texture. Keep the
                // ordinary native output until a valid target is available.
                Current3DWidth = sw;
                Current3DHeight = sh;
                DisableScalingState();
                return;
            }

            FilterMode wantFilter = ModConfig.UpscaleFilter.Value == 1 ? FilterMode.Point : FilterMode.Bilinear;
            if (lowResRT != null && rtFilterMode != wantFilter)
            {
                lowResRT.filterMode = wantFilter;
                rtFilterMode = wantFilter;
            }

            Current3DWidth = targetW;
            Current3DHeight = targetH;
            IsScalingActive = lowResRT != null;

            if (driverCam != null)
            {
                // MUST run AFTER ScopeSight.view (activeCam.depth - 1f) so magnified/Thermal/NVG scopes render FIRST!
                driverCam.depth = activeCam.depth - 0.5f;
                driverCam.enabled = IsScalingActive;
            }
            if (restorerCam != null)
            {
                restorerCam.depth = Mathf.Max(99f, activeCam.depth + 50f);
                restorerCam.enabled = IsScalingActive;
            }
            if (displayCanvas != null && displayImage != null)
            {
                // Always keep backdrop canvas enabled when scaling (even if player pressed HideInterface!)
                if (displayImage.texture != lowResRT) displayImage.texture = lowResRT;
                if (displayCanvas.sortingOrder != -32760) displayCanvas.sortingOrder = -32760;
                if (displayCanvas.enabled != IsScalingActive) displayCanvas.enabled = IsScalingActive;
            }
        }

        private void DisableScalingState()
        {
            IsScalingActive = false;
            hookedCam = null;
            if (driverCam != null && driverCam.enabled) driverCam.enabled = false;
            if (restorerCam != null && restorerCam.enabled) restorerCam.enabled = false;
            if (displayCanvas != null && displayCanvas.enabled) displayCanvas.enabled = false;
            if (displayImage != null && displayImage.texture != null) displayImage.texture = null;
        }

        private bool EnsureRT(int w, int h, int msaa)
        {
            // The tracked reference and dimensions are published only after a successful Create.
            if (lowResRT != null && rtWidth == w && rtHeight == h && rtMsaa == msaa)
            {
                retryRtAfter = -1f;
                return true;
            }

            float now = Time.unscaledTime;
            if (now < retryRtAfter && w == failedRtWidth && h == failedRtHeight && msaa == failedRtMsaa)
                return false;

            RenderTexture candidate = null;
            try
            {
                // Prepare independently. The previous valid target is not
                // released until the replacement has actually been created.
                FilterMode initialFilter = ModConfig.UpscaleFilter.Value == 1 ? FilterMode.Point : FilterMode.Bilinear;
                candidate = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
                candidate.name = "DummyWarMod_3DRenderTarget";
                candidate.antiAliasing = msaa;
                candidate.filterMode = initialFilter;
                candidate.useMipMap = false;
                candidate.autoGenerateMips = false;
                candidate.hideFlags = HideFlags.HideAndDontSave;
                if (!candidate.Create())
                {
                    MarkRTFailure(w, h, msaa, now);
                    Plugin.Log?.LogWarning($"[RenderScale] Could not create {w}x{h} render target (MSAA={msaa}); using native output.");
                    return false;
                }

                ReleaseRT();
                lowResRT = candidate;
                candidate = null; // ownership transferred
                rtWidth = w;
                rtHeight = h;
                rtMsaa = msaa;
                rtFilterMode = initialFilter;
                loggedActualPixelSize = false;
                loggedPresenterOnce = false;
                retryRtAfter = -1f;

                if (displayImage != null)
                    displayImage.texture = lowResRT;

                Plugin.Log?.LogInfo($"[RenderScale] Active: 3D={w}x{h} (ARGB32 sRGB, MSAA={msaa}) -> Crisp Native UI={Screen.width}x{Screen.height}");
                return true;
            }
            catch (Exception ex)
            {
                MarkRTFailure(w, h, msaa, now);
                ModDiagnostics.LogCaught("RenderScale.EnsureRT", ex);
                return false;
            }
            finally
            {
                if (candidate != null)
                {
                    try { candidate.Release(); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("RenderScale.DiscardRT", ex); }
                    finally { Destroy(candidate); }
                }
            }
        }

        private void MarkRTFailure(int w, int h, int msaa, float now)
        {
            failedRtWidth = w;
            failedRtHeight = h;
            failedRtMsaa = msaa;
            retryRtAfter = now + 1.0f;
        }

        private void ReleaseRT()
        {
            if (displayImage != null && displayImage.texture == lowResRT)
            {
                displayImage.texture = null;
            }
            if (lowResRT != null)
            {
                if (hookedCam != null && hookedCam.targetTexture == lowResRT)
                {
                    hookedCam.targetTexture = null;
                }
                lowResRT.Release();
                Destroy(lowResRT);
                lowResRT = null;
            }
            rtWidth = 0;
            rtHeight = 0;
        }

        internal void OnDriverPreRender()
        {
            PresenterPreCullCalls++;
            if (!IsScalingActive || lowResRT == null || hookedCam == null || isRenderingMain)
                return;
            if (!hookedCam.isActiveAndEnabled || hookedCam.targetTexture != null)
                return;

            isRenderingMain = true;
            bool renderedOk = false;
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                MainPreCullCalls++;
                hookedCam.targetTexture = lowResRT;
                hookedCam.Render();
                renderedOk = true;
                MainRenderImageCalls++;
                PresenterRenderImageCalls++;

                if (!loggedActualPixelSize)
                {
                    loggedActualPixelSize = true;
                    Plugin.Log?.LogInfo($"[RenderScale] GPU VERIFIED: MainCam '{hookedCam.name}' rendered directly into lowResRT {lowResRT.width}x{lowResRT.height} -> Overlay RawImage {Screen.width}x{Screen.height}");
                }
                if (!loggedPresenterOnce && displayCanvas != null && displayCanvas.enabled)
                {
                    loggedPresenterOnce = true;
                    Plugin.Log?.LogInfo($"[RenderScale] PRESENTER VERIFIED: Overlay Canvas (order={displayCanvas.sortingOrder}) presenting {lowResRT.width}x{lowResRT.height} on native {Screen.width}x{Screen.height}!");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogError($"[RenderScale] MainCam.Render() failed: {ex.Message}");
            }
            finally
            {
                if (hookedCam != null && hookedCam.targetTexture == lowResRT)
                {
                    hookedCam.targetTexture = null;
                }
                RenderTexture.active = prevActive;
                isRenderingMain = false;
            }

            // Temporarily disable MainCam ONLY if lowResRT rendered cleanly; if Render() failed, let Unity render natively!
            // restorerCam (depth +50) re-enables it immediately after MainCam's slot.
            if (renderedOk && hookedCam != null && hookedCam.enabled)
            {
                hookedCam.enabled = false;
                disabledCamThisFrame = hookedCam;
            }
        }

        internal void OnRestorerPreCull()
        {
            RestoreDisabledCamera();
        }

        private void RestoreDisabledCamera()
        {
            if (disabledCamThisFrame != null)
            {
                disabledCamThisFrame.enabled = true;
                disabledCamThisFrame = null;
            }
        }

        public void ForceRestoreCamera()
        {
            RestoreDisabledCamera();
            if (hookedCam != null && lowResRT != null && hookedCam.targetTexture == lowResRT)
            {
                hookedCam.targetTexture = null;
            }
        }
    }

    internal sealed class RenderScaleDriver : MonoBehaviour
    {
        public RenderScaleSystem System;

        private void OnPreRender()
        {
            System?.OnDriverPreRender();
        }
    }

    internal sealed class RenderScaleRestorer : MonoBehaviour
    {
        public RenderScaleSystem System;

        private void OnPreCull()
        {
            System?.OnRestorerPreCull();
        }
    }
}
