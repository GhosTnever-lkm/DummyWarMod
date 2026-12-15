using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.Weapons;
using UnityEngine;

namespace DummyWarMod.UI
{
    public enum StudioPreviewMode
    {
        Weapon = 0,
        Operator = 1
    }

    public enum GunsmithSlot
    {
        None = -1,
        Optic = 0,
        Muzzle = 1,
        Grip = 2,
        Laser = 3,
        Flashlight = 4,
        MagAmmo = 5,
        Finish = 6,
        Barrel = 7,
        Stock = 8,
        Handguard = 9
    }

    /// <summary>
    /// Isolated real-time 3D Studio renderer (Arena Breakout-style Gunsmith + Tactical Operator showcase).
    /// Renders onto a dedicated RenderTexture on Layer 30 at y = -450m.
    /// Completely disabled when OperatorLoadoutUI is closed (0 GPU/CPU cost in battle).
    /// </summary>
    public sealed class OperatorPreviewStudio : MonoBehaviour
    {
        public const int StudioLayer = 30;
        private const float Deg2Rad = 0.0174532925f;
        private static readonly Vector3 StudioOrigin = new Vector3(0f, -450f, 0f);

        private GameObject studioRoot;
        private Camera studioCam;
        private RenderTexture studioRt;
        private GameObject weaponStageRoot;
        private GameObject weaponPivot;
        private GameObject operatorStageRoot;
        private GameObject operatorPivot;

        // Per-slot attachment holders inside weaponPivot (used for Exploded View + 3D Callout anchors)
        private Transform opticHolder;
        private Transform muzzleHolder;
        private Transform gripHolder;
        private Transform laserHolder;
        private Transform flashHolder;
        private Transform barrelHolder;
        private Transform stockHolder;
        private Transform handguardHolder;
        private Transform magPieceTransform;
        private Vector3 magBaseLocalPos;

        // Base local mount coordinates (in weaponPivot space)
        private Vector3 anchorOptic;
        private Vector3 anchorMuzzle;
        private Vector3 anchorGrip;
        private Vector3 anchorLaser;
        private Vector3 anchorFlash;
        private Vector3 anchorMag;
        private Vector3 anchorFinish;
        private Vector3 anchorBarrel;
        private Vector3 anchorStock;
        private Vector3 anchorHandguard;
        private Vector3 adsEyeLocalPos;
        private Vector3 adsLookLocalPos;

        // Clean studio vs workshop backdrop toggle (defaults to clean matte charcoal studio matching reference!)
        private GameObject workshopPropsRoot;
        private GameObject cleanStudioBackdropRoot;
        private bool cleanStudioBackdrop = true;

        // Dedicated real-time 3D attachment thumbnail generator (cached 96x96 textures, 0 ongoing cost!)
        private GameObject thumbStageRoot;
        private Camera thumbCam;
        private RenderTexture thumbRt;
        private readonly Dictionary<int, Texture2D> thumbCache = new Dictionary<int, Texture2D>(64);
        private Vector3 userPanOffset = Vector3.zero;
        private Vector3 targetPanOffset = Vector3.zero;
        private Bounds weaponLocalBounds = new Bounds(Vector3.zero, new Vector3(0.12f, 0.24f, 0.80f));
        private bool rightDrawerOpen;

        private static Mesh cachedCubeMesh;
        private static Mesh cachedCylinderMesh;
        private static Mesh cachedSphereMesh;
        private static Mesh cachedCapsuleMesh;

        // Owned preview resources (never mutates shared WeaponCatalog / RifleKit assets)
        private readonly List<Material> ownedMaterials = new List<Material>(64);
        private readonly List<Material> staticStudioMaterials = new List<Material>(16);
        private readonly List<Mesh> staticStudioMeshes = new List<Mesh>(8);

        // Current studio state
        private StudioPreviewMode mode = StudioPreviewMode.Weapon;
        private GunsmithSlot focusedSlot = GunsmithSlot.None;
        private bool explodedView;
        private bool adsPreview;
        private float explodeT;
        private float adsT;
        private float customViewportAspect;

        // Smooth camera orbit / zoom / focus
        private float yawDeg = -28f;
        private float pitchDeg = 12f;
        private float distance = 0.88f;
        private float targetYawDeg = -28f;
        private float targetPitchDeg = 12f;
        private float targetDistance = 0.88f;
        private Vector3 targetFocusLocal = Vector3.zero;
        private Vector3 currentFocusLocal = Vector3.zero;
        private float currentFov = 34f;
        private float userDragVelocityX;
        private float userDragVelocityY;
        private float lastUserDragTime = -10f;
        private float weaponLengthApprox = 0.78f;

        private string lastBuildSignature = "";
        private bool isStudioActive;

        public RenderTexture OutputTexture => studioRt;
        public StudioPreviewMode Mode => mode;
        public GunsmithSlot FocusedSlot => focusedSlot;
        public bool ExplodedView => explodedView;
        public bool AdsPreview => adsPreview;
        public bool CleanStudioBackdrop => cleanStudioBackdrop;

        public void SetCleanStudioBackdrop(bool clean)
        {
            cleanStudioBackdrop = clean;
            ApplyBackdropVisibility();
        }

        private void ApplyBackdropVisibility()
        {
            if (workshopPropsRoot != null) workshopPropsRoot.SetActive(!cleanStudioBackdrop);
            if (cleanStudioBackdropRoot != null) cleanStudioBackdropRoot.SetActive(cleanStudioBackdrop);
            if (studioCam != null)
            {
                studioCam.backgroundColor = cleanStudioBackdrop
                    ? new Color(0.082f, 0.092f, 0.106f, 1f)
                    : new Color(0.11f, 0.125f, 0.145f, 1f);
            }
        }

        public void EnsureInitialized()
        {
            if (studioRoot != null && studioCam != null && studioRt != null) return;

            try
            {
                studioRt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                {
                    name = "OperatorPreviewStudio_RT",
                    antiAliasing = 2,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave
                };
                studioRt.Create();
                Plugin.Log?.LogInfo($"[StudioInit] colorSpace={QualitySettings.activeColorSpace}");

                studioRoot = new GameObject("OperatorPreviewStudio_Root");
                studioRoot.transform.position = StudioOrigin;
                studioRoot.hideFlags = HideFlags.HideAndDontSave;
                DontDestroyOnLoad(studioRoot);

                // Camera
                GameObject camGo = new GameObject("StudioCamera");
                camGo.transform.SetParent(studioRoot.transform, false);
                studioCam = camGo.AddComponent<Camera>();
                studioCam.targetTexture = studioRt;
                studioCam.cullingMask = 1 << StudioLayer;
                studioCam.clearFlags = CameraClearFlags.SolidColor;
                studioCam.backgroundColor = new Color(0.11f, 0.125f, 0.145f, 1f);
                studioCam.fieldOfView = 32f;
                studioCam.nearClipPlane = 0.03f;
                studioCam.farClipPlane = 24f;
                studioCam.depth = -20f;
                studioCam.allowHDR = false;
                studioCam.allowMSAA = true;
                studioCam.enabled = false;

                // Isolated studio lighting hook: mutes non-studio scene lights & sets balanced Armory workshop ambient
                // strictly during StudioCamera render, so Day Mode and Night Mode look 100% identical with zero blowout or black crush!
                camGo.AddComponent<StudioCameraLightingHook>();

                // Calibrated Tarkov / ABI Matte-Charcoal Studio 3-Point Rig (Linear ColorSpace -> sRGB RT, zero whiteout!)
                CreateStudioLight(camGo.transform, "CamKeyLight", new Vector3(28f, -24f, 0f), new Color(1.00f, 0.97f, 0.94f), 1.38f);
                CreateStudioLight(camGo.transform, "CamFillLight", new Vector3(14f, 46f, 0f), new Color(0.86f, 0.93f, 1.00f), 0.68f);
                CreateStudioLight(camGo.transform, "CamRimLight", new Vector3(34f, 152f, 0f), new Color(0.95f, 0.98f, 1.00f), 1.48f);
                CreateStudioLight(camGo.transform, "CamUnderBounce", new Vector3(-42f, -6f, 0f), new Color(0.84f, 0.88f, 0.94f), 0.42f);

                // Weapon Stage
                weaponStageRoot = new GameObject("WeaponStage");
                weaponStageRoot.transform.SetParent(studioRoot.transform, false);
                workshopPropsRoot = new GameObject("WorkshopBackdrop");
                workshopPropsRoot.transform.SetParent(weaponStageRoot.transform, false);
                BuildWeaponBackdrop(workshopPropsRoot.transform);
                cleanStudioBackdropRoot = new GameObject("CleanStudioBackdrop");
                cleanStudioBackdropRoot.transform.SetParent(weaponStageRoot.transform, false);
                BuildCleanStudioBackdrop(cleanStudioBackdropRoot.transform);
                ApplyBackdropVisibility();

                weaponPivot = new GameObject("WeaponPivot");
                weaponPivot.transform.SetParent(weaponStageRoot.transform, false);
                weaponPivot.transform.localPosition = new Vector3(0f, 0.02f, 0f);

                // Isolated 3D Thumbnail Renderer Stage (offset +28m away from main weapon stage on StudioLayer)
                InitThumbnailStage();

                // Operator Stage
                operatorStageRoot = new GameObject("OperatorStage");
                operatorStageRoot.transform.SetParent(studioRoot.transform, false);
                BuildOperatorPedestal(operatorStageRoot.transform);

                operatorPivot = new GameObject("OperatorPivot");
                operatorPivot.transform.SetParent(operatorStageRoot.transform, false);
                operatorPivot.transform.localPosition = Vector3.zero;

                SetLayerRecursive(studioRoot, StudioLayer);
                studioRoot.SetActive(false);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("OperatorPreviewStudio.EnsureInitialized", ex);
            }
        }

        private void CreateStudioLight(Transform parent, string name, Vector3 euler, Color color, float intensity)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localRotation = Quaternion.Euler(euler);
            Light l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = color;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            l.cullingMask = 1 << StudioLayer;
        }

        private void CreateStudioPointLight(Transform parent, string name, Vector3 localPos, Color color, float intensity, float range)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
            l.cullingMask = 1 << StudioLayer;
        }

        private void BuildWeaponBackdrop(Transform parent)
        {
            // Full 3D Tarkov / Arena Breakout Tactical Armory Workshop Room around the weapon!
            // Camera defaults to -X looking +X, so back pegboard wall sits at +X = 1.95m, workbench below at Y = -0.34m,
            // and full concrete room encloses 360 degrees so orbiting NEVER shows empty black void.
            // Calibrated for RenderTextureReadWrite.sRGB in Linear ColorSpace: rich slate pegboard & oak bench without clipping
            Material matConcreteWall = CreateStudioMat("ArmoryWall", new Color(0.26f, 0.28f, 0.31f, 1f), 0.04f, 0.14f, staticStudioMaterials);
            Material matConcreteFloor = CreateStudioMat("ArmoryFloor", new Color(0.20f, 0.21f, 0.23f, 1f), 0.05f, 0.18f, staticStudioMaterials);
            Material matCeiling = CreateStudioMat("ArmoryCeiling", new Color(0.18f, 0.19f, 0.21f, 1f), 0.04f, 0.12f, staticStudioMaterials);
            Material matPegboard = CreateStudioMat("ArmoryPegboard", new Color(0.32f, 0.34f, 0.38f, 1f), 0.10f, 0.24f, staticStudioMaterials);
            Material matPegFrame = CreateStudioMat("ArmoryPegFrame", new Color(0.18f, 0.20f, 0.23f, 1f), 0.12f, 0.32f, staticStudioMaterials);
            Material matWoodBench = CreateStudioMat("ArmoryWoodBench", new Color(0.34f, 0.24f, 0.16f, 1f), 0.04f, 0.26f, staticStudioMaterials);
            Material matRubberMat = CreateStudioMat("ArmoryRubberMat", new Color(0.18f, 0.20f, 0.19f, 1f), 0.04f, 0.16f, staticStudioMaterials);
            Material matMatTrim = CreateStudioMat("ArmoryMatTrim", new Color(0.46f, 0.40f, 0.28f, 1f), 0.06f, 0.22f, staticStudioMaterials);
            Material matSteelLeg = CreateStudioMat("ArmorySteelLeg", new Color(0.18f, 0.19f, 0.21f, 1f), 0.14f, 0.36f, staticStudioMaterials);
            Material matAmmoBox = CreateStudioMat("ArmoryAmmoBox", new Color(0.24f, 0.30f, 0.20f, 1f), 0.08f, 0.26f, staticStudioMaterials);
            Material matCrate = CreateStudioMat("ArmoryCrate", new Color(0.30f, 0.25f, 0.18f, 1f), 0.05f, 0.18f, staticStudioMaterials);

            // Balanced overhead & front softbox Point Lights illuminating workbench, pegboard & weapon
            CreateStudioPointLight(parent, "BenchShopLight_C", new Vector3(0.25f, 1.32f, 0.0f), new Color(1.00f, 0.96f, 0.90f), 1.65f, 7.0f);
            CreateStudioPointLight(parent, "BenchShopLight_L", new Vector3(-0.35f, 0.95f, -1.05f), new Color(0.92f, 0.96f, 1.00f), 1.05f, 6.0f);
            CreateStudioPointLight(parent, "BenchShopLight_R", new Vector3(-0.35f, 0.95f, 1.05f), new Color(1.00f, 0.95f, 0.88f), 1.05f, 6.0f);

            Shader unlitSh = Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
            Material matLampGlow = new Material(unlitSh) { name = "ArmoryLampGlow", color = new Color(0.96f, 0.92f, 0.84f, 1f), hideFlags = HideFlags.HideAndDontSave };
            staticStudioMaterials.Add(matLampGlow);

            // 1. Gunsmith Wooden Workbench & Tactical Cleaning Mat below the weapon
            CreatePrimitivePart(parent, PrimitiveType.Cube, "WorkbenchTop",
                new Vector3(0.15f, -0.40f, 0f), Vector3.zero, new Vector3(1.55f, 0.07f, 3.0f), matWoodBench);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "GunsmithMat",
                new Vector3(0.02f, -0.361f, 0f), Vector3.zero, new Vector3(0.66f, 0.008f, 1.38f), matRubberMat);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "GunsmithMatBorder",
                new Vector3(0.02f, -0.363f, 0f), Vector3.zero, new Vector3(0.68f, 0.005f, 1.40f), matMatTrim);
            // Workbench legs & lower shelf
            CreatePrimitivePart(parent, PrimitiveType.Cube, "BenchLeg_FL", new Vector3(-0.55f, -0.80f, -1.35f), Vector3.zero, new Vector3(0.07f, 0.78f, 0.07f), matSteelLeg);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "BenchLeg_FR", new Vector3(-0.55f, -0.80f, 1.35f), Vector3.zero, new Vector3(0.07f, 0.78f, 0.07f), matSteelLeg);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "BenchLeg_BL", new Vector3(0.85f, -0.80f, -1.35f), Vector3.zero, new Vector3(0.07f, 0.78f, 0.07f), matSteelLeg);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "BenchLeg_BR", new Vector3(0.85f, -0.80f, 1.35f), Vector3.zero, new Vector3(0.07f, 0.78f, 0.07f), matSteelLeg);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "BenchLowerShelf", new Vector3(0.15f, -0.92f, 0f), Vector3.zero, new Vector3(1.40f, 0.04f, 2.70f), matSteelLeg);

            // Subtle workshop props on workbench far edges (clear of rifle!)
            CreatePrimitivePart(parent, PrimitiveType.Cube, "AmmoBox_L", new Vector3(0.45f, -0.27f, -1.05f), new Vector3(0f, 14f, 0f), new Vector3(0.28f, 0.19f, 0.16f), matAmmoBox);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "AmmoBox_R", new Vector3(0.50f, -0.29f, 1.08f), new Vector3(0f, -18f, 0f), new Vector3(0.32f, 0.15f, 0.22f), matAmmoBox);
            CreatePrimitivePart(parent, PrimitiveType.Cylinder, "GunOilCan", new Vector3(0.32f, -0.30f, -0.80f), Vector3.zero, new Vector3(0.055f, 0.065f, 0.055f), matSteelLeg);

            // 2. Back Pegboard Weapon Rack Wall (+X = 1.95m, softly lit behind the weapon!)
            CreatePrimitivePart(parent, PrimitiveType.Cube, "ArmoryWall_Back",
                new Vector3(2.15f, 0.45f, 0f), Vector3.zero, new Vector3(0.18f, 3.6f, 7.6f), matConcreteWall);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "PegboardPanel",
                new Vector3(2.02f, 0.28f, 0f), Vector3.zero, new Vector3(0.04f, 1.45f, 3.10f), matPegboard);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "PegboardFrame_Top",
                new Vector3(1.99f, 1.02f, 0f), Vector3.zero, new Vector3(0.06f, 0.05f, 3.16f), matPegFrame);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "PegboardFrame_Bot",
                new Vector3(1.99f, -0.46f, 0f), Vector3.zero, new Vector3(0.06f, 0.05f, 3.16f), matPegFrame);
            // Horizontal pegboard rail ribs for subtle industrial depth
            for (int r = -2; r <= 2; r++)
            {
                CreatePrimitivePart(parent, PrimitiveType.Cube, "PegRib_" + r,
                    new Vector3(1.995f, 0.28f + r * 0.26f, 0f), Vector3.zero, new Vector3(0.015f, 0.014f, 2.98f), matPegFrame);
            }

            // Overhead industrial workshop fluorescent light bar above workbench
            CreatePrimitivePart(parent, PrimitiveType.Cube, "ShopLampHood",
                new Vector3(0.25f, 1.48f, 0f), Vector3.zero, new Vector3(0.24f, 0.06f, 1.85f), matSteelLeg);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "ShopLampTube",
                new Vector3(0.25f, 1.445f, 0f), Vector3.zero, new Vector3(0.12f, 0.02f, 1.75f), matLampGlow);

            // 3. Full 360-degree Concrete Armory Enclosure (front, left, right walls, floor, ceiling & corner crates)
            CreatePrimitivePart(parent, PrimitiveType.Cube, "ArmoryWall_Front",
                new Vector3(-3.65f, 0.45f, 0f), Vector3.zero, new Vector3(0.18f, 3.6f, 7.6f), matConcreteWall);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "ArmoryWall_Left",
                new Vector3(-0.75f, 0.45f, -3.75f), Vector3.zero, new Vector3(6.0f, 3.6f, 0.18f), matConcreteWall);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "ArmoryWall_Right",
                new Vector3(-0.75f, 0.45f, 3.75f), Vector3.zero, new Vector3(6.0f, 3.6f, 0.18f), matConcreteWall);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "ArmoryFloor",
                new Vector3(-0.75f, -1.22f, 0f), Vector3.zero, new Vector3(6.2f, 0.12f, 7.8f), matConcreteFloor);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "ArmoryCeiling",
                new Vector3(-0.75f, 2.15f, 0f), Vector3.zero, new Vector3(6.2f, 0.12f, 7.8f), matCeiling);

            // Structural steel columns + military supply crates in back corners
            CreatePrimitivePart(parent, PrimitiveType.Cube, "Col_BL", new Vector3(1.92f, 0.45f, -2.35f), Vector3.zero, new Vector3(0.22f, 3.5f, 0.22f), matSteelLeg);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "Col_BR", new Vector3(1.92f, 0.45f, 2.35f), Vector3.zero, new Vector3(0.22f, 3.5f, 0.22f), matSteelLeg);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "CornerCrate_L", new Vector3(1.45f, -0.78f, -2.85f), new Vector3(0f, 8f, 0f), new Vector3(0.75f, 0.78f, 1.05f), matCrate);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "CornerCrate_R", new Vector3(1.45f, -0.78f, 2.85f), new Vector3(0f, -10f, 0f), new Vector3(0.75f, 0.78f, 1.05f), matCrate);
        }

        private void BuildOperatorPedestal(Transform parent)
        {
            // Dark matte-charcoal Tarkov / ABI studio cyclorama (calibrated for Linear ColorSpace: #1B1F26 center -> #0E1115 edges)
            Material matBack = CreateStudioMat("OpStudioWall", new Color(0.056f, 0.064f, 0.076f, 1f), 0.0f, 0.04f, staticStudioMaterials);
            Material matSide = CreateStudioMat("OpStudioSide", new Color(0.036f, 0.041f, 0.048f, 1f), 0.0f, 0.04f, staticStudioMaterials);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "OpCyclo_Back", new Vector3(0f, 1.4f, -2.8f), Vector3.zero, new Vector3(9.0f, 5.4f, 0.14f), matBack);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "OpCyclo_Front", new Vector3(0f, 1.4f, 5.4f), Vector3.zero, new Vector3(9.0f, 5.4f, 0.14f), matSide);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "OpCyclo_L", new Vector3(-4.4f, 1.4f, 1.3f), Vector3.zero, new Vector3(0.14f, 5.4f, 8.4f), matSide);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "OpCyclo_R", new Vector3(4.4f, 1.4f, 1.3f), Vector3.zero, new Vector3(0.14f, 5.4f, 8.4f), matSide);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "OpCyclo_Floor", new Vector3(0f, -0.14f, 1.3f), Vector3.zero, new Vector3(9.0f, 0.12f, 8.4f), matSide);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "OpCyclo_Ceil", new Vector3(0f, 4.1f, 1.3f), Vector3.zero, new Vector3(9.0f, 0.12f, 8.4f), matSide);

            // Soft sculpted operator studio lighting (halo behind + gentle key + cool rim)
            CreateStudioPointLight(parent, "OpBackHalo", new Vector3(0f, 1.45f, -1.35f), new Color(0.86f, 0.92f, 1.00f), 0.95f, 5.0f);
            CreateStudioPointLight(parent, "OpFrontKey", new Vector3(-1.35f, 2.15f, 2.15f), new Color(1.00f, 0.97f, 0.92f), 0.85f, 6.2f);
            CreateStudioPointLight(parent, "OpRimFill", new Vector3(1.45f, 1.90f, -0.95f), new Color(0.84f, 0.93f, 1.00f), 0.80f, 5.8f);

            Material matBase = CreateStudioMat("OpPedestal", new Color(0.092f, 0.105f, 0.124f, 1f), 0.10f, 0.34f, staticStudioMaterials);
            Material matRing = CreateStudioMat("OpPedestalRing", new Color(0.28f, 0.33f, 0.40f, 1f), 0.12f, 0.52f, staticStudioMaterials);

            CreatePrimitivePart(parent, PrimitiveType.Cylinder, "PedestalMain",
                new Vector3(0f, -0.045f, 0f), Vector3.zero, new Vector3(1.16f, 0.042f, 1.16f), matBase);
            CreatePrimitivePart(parent, PrimitiveType.Cylinder, "PedestalRim",
                new Vector3(0f, -0.002f, 0f), Vector3.zero, new Vector3(1.20f, 0.004f, 1.20f), matRing);
        }

        public void SetActive(bool active)
        {
            isStudioActive = active;
            if (active)
            {
                EnsureInitialized();
            }
            if (studioRoot != null) studioRoot.SetActive(active);
            if (studioCam != null) studioCam.enabled = active;
        }

        public void SetMode(StudioPreviewMode newMode, bool resetCamera = true)
        {
            bool changed = mode != newMode;
            mode = newMode;
            if (weaponStageRoot != null) weaponStageRoot.SetActive(mode == StudioPreviewMode.Weapon);
            if (operatorStageRoot != null) operatorStageRoot.SetActive(mode == StudioPreviewMode.Operator);

            if (changed || resetCamera)
            {
                if (mode == StudioPreviewMode.Operator)
                {
                    adsPreview = false;
                    explodedView = false;
                    focusedSlot = GunsmithSlot.None;
                    targetYawDeg = 20f;
                    targetPitchDeg = 7f;
                    targetDistance = 3.55f;
                    targetFocusLocal = new Vector3(0f, 0.92f, 0f);
                    targetPanOffset = Vector3.zero;
                    if (changed) SnapCameraImmediate();
                }
                else
                {
                    ResetWeaponCamera();
                    if (changed) SnapCameraImmediate();
                }
            }
        }

        public void SetRightDrawerOpen(bool open)
        {
            rightDrawerOpen = open;
            if (mode == StudioPreviewMode.Weapon && !adsPreview && focusedSlot == GunsmithSlot.None)
            {
                targetFocusLocal = ComputeDefaultWeaponFocus();
            }
        }

        private Vector3 ComputeDefaultWeaponFocus()
        {
            bool wide = customViewportAspect > 1.55f;
            // Looking +X: +Z is screen-left, -Z is screen-right.
            // Shifting look target to -Z shifts weapon LEFT (clear of right drawer);
            // shifting look target to +Z shifts weapon RIGHT (clear of left telemetry bars).
            // Slight +Y shifts weapon ~2.5% down so top callouts stay cleanly below top toolbar.
            float zBias = rightDrawerOpen ? -0.095f : (wide ? 0.032f : 0.0f);
            float yBias = wide ? 0.018f : 0.005f;
            return new Vector3(0f, yBias, zBias);
        }

        private float ComputeFittedWeaponDistance(bool exploded)
        {
            bool wide = customViewportAspect > 1.55f;
            float aspect = customViewportAspect > 0.4f ? customViewportAspect : 1.77f;
            float tanHalfV = Mathf.Tan(33f * 0.5f * Deg2Rad);
            float tanHalfH = tanHalfV * aspect;
            // Guarantee full weapon length (including suppressor + stock) fits cleanly with generous side margins!
            float fillFrac = exploded ? 0.52f : (wide ? 0.64f : 0.68f);
            float fitH = (weaponLengthApprox * 0.5f) / Mathf.Max(0.10f, tanHalfH * fillFrac);
            float fitV = (Mathf.Max(0.24f, weaponLocalBounds.size.y) * 0.5f) / Mathf.Max(0.10f, tanHalfV * (exploded ? 0.42f : 0.50f));
            float dist = Mathf.Max(fitH, fitV);
            return Mathf.Clamp(dist, exploded ? 0.88f : 0.54f, exploded ? 1.85f : 1.58f);
        }

        public void SetExplodedView(bool enabled)
        {
            explodedView = enabled;
            if (enabled)
            {
                adsPreview = false;
                if (mode == StudioPreviewMode.Weapon)
                {
                    targetFocusLocal = ComputeDefaultWeaponFocus();
                    targetDistance = ComputeFittedWeaponDistance(exploded: true);
                }
            }
            else if (mode == StudioPreviewMode.Weapon && focusedSlot == GunsmithSlot.None)
            {
                ResetWeaponCamera();
            }
        }

        public void SetAdsPreview(bool enabled)
        {
            adsPreview = enabled;
            if (enabled)
            {
                explodedView = false;
                focusedSlot = GunsmithSlot.None;
            }
            else if (mode == StudioPreviewMode.Weapon)
            {
                ResetWeaponCamera();
            }
        }

        public void FocusSlot(GunsmithSlot slot)
        {
            focusedSlot = slot;
            if (mode != StudioPreviewMode.Weapon) return;
            adsPreview = false;

            switch (slot)
            {
                case GunsmithSlot.Optic:
                    targetFocusLocal = anchorOptic + new Vector3(0f, 0.025f, 0f);
                    targetYawDeg = -32f;
                    targetPitchDeg = 14f;
                    targetDistance = Mathf.Clamp(weaponLengthApprox * 0.68f, 0.42f, 0.66f);
                    break;
                case GunsmithSlot.Muzzle:
                    targetFocusLocal = anchorMuzzle;
                    targetYawDeg = -40f;
                    targetPitchDeg = 10f;
                    targetDistance = Mathf.Clamp(weaponLengthApprox * 0.65f, 0.40f, 0.64f);
                    break;
                case GunsmithSlot.Grip:
                    targetFocusLocal = anchorGrip;
                    targetYawDeg = -28f;
                    targetPitchDeg = -6f;
                    targetDistance = Mathf.Clamp(weaponLengthApprox * 0.68f, 0.42f, 0.66f);
                    break;
                case GunsmithSlot.Laser:
                    targetFocusLocal = anchorLaser;
                    targetYawDeg = -55f;
                    targetPitchDeg = 10f;
                    targetDistance = Mathf.Clamp(weaponLengthApprox * 0.66f, 0.40f, 0.64f);
                    break;
                case GunsmithSlot.Flashlight:
                    targetFocusLocal = anchorFlash;
                    targetYawDeg = 55f;
                    targetPitchDeg = 10f;
                    targetDistance = Mathf.Clamp(weaponLengthApprox * 0.66f, 0.40f, 0.64f);
                    break;
                case GunsmithSlot.MagAmmo:
                    targetFocusLocal = anchorMag;
                    targetYawDeg = -24f;
                    targetPitchDeg = -4f;
                    targetDistance = Mathf.Clamp(weaponLengthApprox * 0.72f, 0.44f, 0.68f);
                    break;
                case GunsmithSlot.Finish:
                    targetFocusLocal = Vector3.zero;
                    targetYawDeg = -18f;
                    targetPitchDeg = 9f;
                    targetDistance = Mathf.Clamp(weaponLengthApprox * 1.05f, 0.60f, 1.10f);
                    break;
                case GunsmithSlot.Barrel:
                    targetFocusLocal = anchorBarrel;
                    targetYawDeg = -34f;
                    targetPitchDeg = 8f;
                    targetDistance = Mathf.Clamp(weaponLengthApprox * 0.68f, 0.42f, 0.66f);
                    break;
                case GunsmithSlot.Stock:
                    targetFocusLocal = anchorStock;
                    targetYawDeg = -22f;
                    targetPitchDeg = 8f;
                    targetDistance = Mathf.Clamp(weaponLengthApprox * 0.72f, 0.46f, 0.74f);
                    break;
                case GunsmithSlot.Handguard:
                    targetFocusLocal = anchorHandguard;
                    targetYawDeg = -30f;
                    targetPitchDeg = 10f;
                    targetDistance = Mathf.Clamp(weaponLengthApprox * 0.68f, 0.42f, 0.68f);
                    break;
                default:
                    ResetWeaponCamera();
                    break;
            }
        }

        public void ResetView()
        {
            adsPreview = false;
            focusedSlot = GunsmithSlot.None;
            targetPanOffset = Vector3.zero;
            if (mode == StudioPreviewMode.Operator)
            {
                targetYawDeg = 20f;
                targetPitchDeg = 7f;
                targetDistance = 3.55f;
                targetFocusLocal = new Vector3(0f, 0.92f, 0f);
            }
            else
            {
                ResetWeaponCamera();
            }
        }

        public void AddPanDrag(float deltaX, float deltaY)
        {
            if (adsPreview || studioCam == null) return;
            float scale = distance * 0.0014f;
            Vector3 right = studioCam.transform.right;
            Vector3 up = studioCam.transform.up;
            targetPanOffset -= (right * deltaX + up * deltaY) * scale;
            targetPanOffset = Vector3.ClampMagnitude(targetPanOffset, mode == StudioPreviewMode.Operator ? 0.65f : 0.36f);
        }

        public void SetViewportAspect(float aspect)
        {
            if (aspect < 0.4f || aspect > 4.0f) return;
            customViewportAspect = aspect;
            if (studioCam != null)
            {
                studioCam.aspect = aspect;
            }
        }

        private void ResetWeaponCamera()
        {
            bool wide = customViewportAspect > 1.55f;
            targetFocusLocal = ComputeDefaultWeaponFocus();
            targetPanOffset = Vector3.zero;
            // Clean gallery angle matching Arena Breakout / EFT Gunsmith
            targetYawDeg = wide ? -6f : 10f;
            targetPitchDeg = wide ? 5f : 7f;
            targetDistance = ComputeFittedWeaponDistance(explodedView);
        }

        public void AddOrbitDrag(float deltaX, float deltaY)
        {
            if (adsPreview)
            {
                adsPreview = false;
            }
            float sens = 0.38f;
            targetYawDeg += deltaX * sens;
            targetPitchDeg = Mathf.Clamp(targetPitchDeg - deltaY * sens, -42f, 55f);
            userDragVelocityX = deltaX * 0.14f;
            userDragVelocityY = -deltaY * 0.10f;
            lastUserDragTime = Time.unscaledTime;
        }

        public void AddZoom(float scrollDelta)
        {
            if (adsPreview) return;
            float minD = mode == StudioPreviewMode.Operator ? 1.55f : 0.34f;
            float maxD = mode == StudioPreviewMode.Operator ? 3.80f : 1.55f;
            targetDistance = Mathf.Clamp(targetDistance - scrollDelta * (mode == StudioPreviewMode.Operator ? 0.22f : 0.10f), minD, maxD);
        }

        public void SetAuditCamera(float yawDeg, float pitchDeg, float dist)
        {
            targetYawDeg = yawDeg;
            this.yawDeg = yawDeg;
            targetPitchDeg = pitchDeg;
            this.pitchDeg = pitchDeg;
            targetDistance = dist;
            distance = dist;
            userDragVelocityX = 0f;
            userDragVelocityY = 0f;
            SnapCameraImmediate();
        }

        public void SnapCameraImmediate()
        {
            yawDeg = targetYawDeg;
            pitchDeg = targetPitchDeg;
            distance = targetDistance;
            currentFocusLocal = targetFocusLocal;
            userPanOffset = targetPanOffset;
            explodeT = (mode == StudioPreviewMode.Weapon && explodedView) ? 1f : 0f;
            adsT = (mode == StudioPreviewMode.Weapon && adsPreview) ? 1f : 0f;
            ApplyExplodedOffsets(explodeT);
            ApplyCameraTransform(immediate: true);
        }

        public void SyncProfile(OperatorProfile p, bool forceRebuild = false)
        {
            if (p == null) return;
            EnsureInitialized();

            string sig = $"{p.PrimaryWeaponId}|{p.WeaponFinishIndex}|{p.Optic}|{p.Muzzle}|{p.Grip}|{p.Laser}|{p.Flashlight}|{p.MagAmmo}|" +
                         $"{p.Barrel}|{p.Stock}|{p.Handguard}|" +
                         $"{p.CamoIndex}|{p.ArmorTier}|{p.Team}|{p.RoleIndex}|{p.HasNvg}|{p.HasRiotShield}|{p.HasFpvDrone}|{p.HasAtgm}|{p.GrenadeCount}";
            if (!forceRebuild && sig == lastBuildSignature) return;
            lastBuildSignature = sig;

            try
            {
                ClearOwnedMaterials();
                RebuildWeaponPreview(p);
                RebuildOperatorPreview(p);

                if (weaponStageRoot != null) weaponStageRoot.SetActive(mode == StudioPreviewMode.Weapon);
                if (operatorStageRoot != null) operatorStageRoot.SetActive(mode == StudioPreviewMode.Operator);
                SetLayerRecursive(studioRoot, StudioLayer);

                if (mode == StudioPreviewMode.Weapon && focusedSlot == GunsmithSlot.None && !adsPreview)
                {
                    targetDistance = ComputeFittedWeaponDistance(explodedView);
                    targetFocusLocal = ComputeDefaultWeaponFocus();
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("OperatorPreviewStudio.SyncProfile", ex);
            }
        }

        private void RebuildWeaponPreview(OperatorProfile p)
        {
            ClearChildren(weaponPivot.transform);
            opticHolder = null;
            muzzleHolder = null;
            gripHolder = null;
            laserHolder = null;
            flashHolder = null;
            barrelHolder = null;
            stockHolder = null;
            handguardHolder = null;
            magPieceTransform = null;

            WeaponDef def = OperatorLoadoutSystem.FindWeaponDef(p.PrimaryWeaponId);
            if (def == null) return;

            RifleKit kit = CustomWeaponRegistry.EnsureKitBuilt(def) ?? def.Kit;
            if (kit == null) return;

            GameObject gunRoot = BuildWeaponAssembly(
                weaponPivot.transform, def, kit, p,
                out opticHolder, out muzzleHolder, out gripHolder, out laserHolder, out flashHolder,
                out barrelHolder, out stockHolder, out handguardHolder,
                out magPieceTransform, out magBaseLocalPos,
                out Vector3 topRail, out Vector3 muzzlePos, out Vector3 sideRight, out Vector3 sideLeft, out Vector3 underPos,
                out Vector3 magAnchor, out Vector3 barrelAnchor, out Vector3 stockAnchor, out Vector3 hgAnchor,
                out Vector3 boundsCenter, out Vector3 boundsSize, out float gunLen);

            if (gunRoot == null) return;

            // Center weapon around its visual bounding box center inside weaponPivot
            gunRoot.transform.localPosition = -boundsCenter;
            weaponLengthApprox = Mathf.Clamp(gunLen, 0.36f, 1.28f);
            weaponLocalBounds = new Bounds(Vector3.zero, boundsSize);

            // Anchor Stock Optic directly ON top dust cover/rail (zero floating in mid-air!); mounted optics anchor on housing
            anchorOptic = topRail - boundsCenter + new Vector3(0f, p.Optic > 0 ? 0.026f : 0.004f, 0f);
            anchorMuzzle = muzzlePos - boundsCenter;
            anchorGrip = underPos - boundsCenter + new Vector3(0f, p.Grip > 0 ? -0.052f : -0.012f, 0f);
            anchorLaser = sideRight - boundsCenter + new Vector3(0.015f, 0f, 0f);
            anchorFlash = sideLeft - boundsCenter + new Vector3(-0.015f, 0f, 0f);
            anchorMag = magAnchor - boundsCenter;
            anchorBarrel = barrelAnchor - boundsCenter;
            anchorStock = stockAnchor - boundsCenter;
            anchorHandguard = hgAnchor - boundsCenter;
            // Anchor Finish directly on the solid receiver side instead of empty space below the gun
            anchorFinish = new Vector3(0f, (topRail.y + underPos.y) * 0.52f, (topRail.z + stockAnchor.z) * 0.42f) - boundsCenter;

            // ADS camera anchor strictly aligned along topRail centerline looking straight down +Z barrel axis
            OpticSpec oSpec = AttachmentCatalog.GetOptic((OpticType)p.Optic);
            float opticEyeY = p.Optic > 0
                ? (topRail.y + Mathf.Max(0.020f, oSpec.SightRiseY))
                : (topRail.y + 0.023f);
            float opticEyeZ = p.Optic > 0
                ? (topRail.z - Mathf.Max(0.16f, oSpec.Length * 0.85f))
                : (topRail.z - 0.19f);
            adsEyeLocalPos = new Vector3(0f, opticEyeY, opticEyeZ) - boundsCenter;
            adsLookLocalPos = new Vector3(0f, opticEyeY + 0.002f, muzzlePos.z + 1.20f) - boundsCenter;
        }

        private GameObject BuildWeaponAssembly(
            Transform parent,
            WeaponDef def,
            RifleKit kit,
            OperatorProfile p,
            out Transform outOptic,
            out Transform outMuzzle,
            out Transform outGrip,
            out Transform outLaser,
            out Transform outFlash,
            out Transform outBarrel,
            out Transform outStock,
            out Transform outHandguard,
            out Transform outMagTf,
            out Vector3 outMagBasePos,
            out Vector3 topRail,
            out Vector3 muzzlePos,
            out Vector3 sideRight,
            out Vector3 sideLeft,
            out Vector3 underPos,
            out Vector3 magAnchor,
            out Vector3 barrelAnchor,
            out Vector3 stockAnchor,
            out Vector3 hgAnchor,
            out Vector3 boundsCenter,
            out Vector3 boundsSize,
            out float gunLength)
        {
            GameObject root = new GameObject("PreviewGun_" + def.Id);
            root.transform.SetParent(parent, false);

            bool hasCustomOptic = p.Optic > 0;
            outMagTf = null;
            outMagBasePos = Vector3.zero;

            // 1. Instantiate RifleKit pieces
            if (kit.Pieces != null)
            {
                for (int i = 0; i < kit.Pieces.Length; i++)
                {
                    RifleKit.Piece piece = kit.Pieces[i];
                    if (piece == null || piece.Mesh == null) continue;

                    string pName = piece.Name ?? ("Part_" + i);
                    if (hasCustomOptic && WeaponModSystem.IsStockOpticPieceName(pName))
                    {
                        continue;
                    }

                    GameObject pGo = new GameObject(pName);
                    pGo.transform.SetParent(root.transform, false);
                    pGo.transform.localPosition = piece.Position;
                    MeshFilter mf = pGo.AddComponent<MeshFilter>();
                    mf.sharedMesh = piece.Mesh;
                    MeshRenderer mr = pGo.AddComponent<MeshRenderer>();
                    if (piece.Materials != null && piece.Materials.Length > 0)
                    {
                        mr.sharedMaterials = CloneFinishMaterials(piece.Materials, pName, p.WeaponFinishIndex);
                    }

                    if (pName == "Magazine")
                    {
                        outMagTf = pGo.transform;
                        outMagBasePos = piece.Position;
                        if (p.MagAmmo == (int)MagAmmoType.ExtendedMag)
                        {
                            pGo.transform.localScale = new Vector3(1.06f, 1.32f, 1.06f);
                        }
                    }
                }
            }

            // 2. Compute exact mesh-surface attachment mounts (shared with WeaponModSystem!)
            WeaponModSystem.ComputeSurfaceMounts(kit, def, hasCustomOptic,
                out topRail, out muzzlePos, out sideRight, out sideLeft, out underPos, out magAnchor);
            if (outMagTf != null)
            {
                magAnchor = outMagBasePos + new Vector3(0f, -0.05f, 0f);
            }
            barrelAnchor = muzzlePos + new Vector3(0f, 0f, -0.055f);
            stockAnchor = new Vector3(0f, topRail.y - 0.048f, topRail.z - (def.Pistol ? 0.09f : 0.21f));
            hgAnchor = new Vector3(0f, (topRail.y + underPos.y) * 0.5f, underPos.z);

            // 3. Build attachments inside separate slot holders for smooth Exploded View
            outOptic = new GameObject("Slot_Optic").transform;
            outOptic.SetParent(root.transform, false);
            if (p.Optic > 0 && AttachmentCatalog.IsOpticCompatible(def, (OpticType)p.Optic))
            {
                OpticSpec spec = AttachmentCatalog.GetOptic((OpticType)p.Optic);
                AttachmentMeshFactory.BuildOptic(outOptic, spec, topRail);
            }

            outBarrel = new GameObject("Slot_Barrel").transform;
            outBarrel.SetParent(root.transform, false);
            Vector3 effectiveMuzzle = muzzlePos;
            if (p.Barrel > 0 && AttachmentCatalog.IsBarrelCompatible(def, (BarrelType)p.Barrel))
            {
                AttachmentMeshFactory.BuildBarrelUnit(outBarrel, (BarrelType)p.Barrel, muzzlePos, def.Pistol, out float barrelExt);
                effectiveMuzzle = muzzlePos + new Vector3(0f, 0f, barrelExt);
                muzzlePos = effectiveMuzzle;
            }

            outMuzzle = new GameObject("Slot_Muzzle").transform;
            outMuzzle.SetParent(root.transform, false);
            if (p.Muzzle > 0 && AttachmentCatalog.IsMuzzleCompatible(def, (MuzzleType)p.Muzzle))
            {
                AttachmentMeshFactory.BuildMuzzle(outMuzzle, (MuzzleType)p.Muzzle, effectiveMuzzle, def.Pistol, out _);
            }

            outGrip = new GameObject("Slot_Grip").transform;
            outGrip.SetParent(root.transform, false);
            if (p.Grip > 0 && AttachmentCatalog.IsGripCompatible(def, (GripType)p.Grip))
            {
                AttachmentMeshFactory.BuildGripUnit(outGrip, (GripType)p.Grip, underPos);
            }

            outLaser = new GameObject("Slot_Laser").transform;
            outLaser.SetParent(root.transform, false);
            if (p.Laser > 0)
            {
                AttachmentMeshFactory.BuildLaserUnit(outLaser, (LaserType)p.Laser, sideRight, out _);
            }

            outFlash = new GameObject("Slot_Flashlight").transform;
            outFlash.SetParent(root.transform, false);
            if (p.Flashlight > 0)
            {
                AttachmentMeshFactory.BuildFlashlightUnit(outFlash, (FlashlightType)p.Flashlight, sideLeft, out _);
            }

            outStock = new GameObject("Slot_Stock").transform;
            outStock.SetParent(root.transform, false);
            if (p.Stock > 0 && AttachmentCatalog.IsStockCompatible(def, (StockType)p.Stock))
            {
                AttachmentMeshFactory.BuildStockUnit(outStock, (StockType)p.Stock, stockAnchor);
            }

            outHandguard = new GameObject("Slot_Handguard").transform;
            outHandguard.SetParent(root.transform, false);
            if (p.Handguard > 0 && AttachmentCatalog.IsHandguardCompatible(def, (HandguardType)p.Handguard))
            {
                AttachmentMeshFactory.BuildHandguardUnit(outHandguard, (HandguardType)p.Handguard, hgAnchor);
            }

            // Normalize attachment materials on studio clones so dark metal scopes/suppressors stay crisp and never turn black
            NormalizeAttachmentStudioMaterials(outOptic);
            NormalizeAttachmentStudioMaterials(outMuzzle);
            NormalizeAttachmentStudioMaterials(outBarrel);
            NormalizeAttachmentStudioMaterials(outGrip);
            NormalizeAttachmentStudioMaterials(outLaser);
            NormalizeAttachmentStudioMaterials(outFlash);
            NormalizeAttachmentStudioMaterials(outStock);
            NormalizeAttachmentStudioMaterials(outHandguard);

            // 4. Measure visual bounds so camera frames pistols, SMGs, rifles & snipers identically
            Bounds combined = new Bounds(Vector3.zero, Vector3.zero);
            bool hasBounds = false;
            Renderer[] rends = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                if (r == null) continue;
                if (!hasBounds)
                {
                    combined = r.bounds;
                    hasBounds = true;
                }
                else
                {
                    combined.Encapsulate(r.bounds);
                }
            }

            if (hasBounds)
            {
                boundsCenter = root.transform.InverseTransformPoint(combined.center);
                boundsSize = combined.size;
                gunLength = Mathf.Max(combined.size.z, combined.size.x, combined.size.y * 1.4f);
            }
            else
            {
                boundsCenter = new Vector3(0f, 0f, 0.16f);
                boundsSize = new Vector3(0.12f, 0.24f, 0.78f);
                gunLength = 0.78f;
            }

            return root;
        }

        private static bool loggedVanillaMatDiag;

        private Material[] CloneFinishMaterials(Material[] source, string pieceName, int finishIndex)
        {
            if (pieceName.IndexOf("Lens", StringComparison.OrdinalIgnoreCase) >= 0
                || pieceName.IndexOf("Reticle", StringComparison.OrdinalIgnoreCase) >= 0
                || pieceName.IndexOf("Tritium", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return source;
            }

            Shader stdShader = Shader.Find("Standard");
            Color tint = finishIndex > 0 ? OperatorLoadoutSystem.GetWeaponFinishColor(finishIndex) : Color.white;
            var result = new Material[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                Material src = source[i];
                if (src == null)
                {
                    result[i] = null;
                    continue;
                }

                bool isCustomShader = src.shader == null || !string.Equals(src.shader.name, "Standard", StringComparison.OrdinalIgnoreCase);
                if (!loggedVanillaMatDiag && (isCustomShader || src.IsKeywordEnabled("_METALLICGLOSSMAP") || (src.HasProperty("_Metallic") && src.GetFloat("_Metallic") > 0.6f)))
                {
                    loggedVanillaMatDiag = true;
                    string shName = src.shader != null ? src.shader.name : "null";
                    Color dbgCol = src.HasProperty("_Color") ? src.color : (src.HasProperty("_BaseColor") ? src.GetColor("_BaseColor") : Color.magenta);
                    Plugin.Log?.LogInfo($"[StudioMatDiag] piece='{pieceName}' shader='{shName}' col=({dbgCol.r:F2},{dbgCol.g:F2},{dbgCol.b:F2}) hasTex={(src.mainTexture != null)} metMap={src.IsKeywordEnabled("_METALLICGLOSSMAP")} met={(src.HasProperty("_Metallic") ? src.GetFloat("_Metallic") : -1f):F2}");
                }

                Material inst;
                Color orig;
                if (isCustomShader && stdShader != null)
                {
                    inst = new Material(stdShader)
                    {
                        name = src.name + "_StudioStdMat",
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    if (src.HasProperty("_BaseMap")) inst.mainTexture = src.GetTexture("_BaseMap");
                    else if (src.HasProperty("_MainTex")) inst.mainTexture = src.mainTexture;
                    if (src.HasProperty("_BumpMap") && inst.HasProperty("_BumpMap"))
                    {
                        Texture bump = src.GetTexture("_BumpMap");
                        if (bump != null)
                        {
                            inst.SetTexture("_BumpMap", bump);
                            inst.EnableKeyword("_NORMALMAP");
                        }
                    }
                    orig = src.HasProperty("_Color") ? src.color
                         : (src.HasProperty("_BaseColor") ? src.GetColor("_BaseColor") : new Color(0.32f, 0.34f, 0.37f, 1f));
                }
                else
                {
                    inst = new Material(src)
                    {
                        name = src.name + "_StudioMat",
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    orig = src.HasProperty("_Color") ? src.color : new Color(0.32f, 0.34f, 0.37f, 1f);
                }

                // CRITICAL: Disable _METALLICGLOSSMAP & _SPECGLOSSMAP on studio clones!
                // Otherwise Unity Standard shader ignores _Metallic float and reflects the dark Night skybox as 100% black mirror!
                inst.DisableKeyword("_METALLICGLOSSMAP");
                inst.DisableKeyword("_SPECGLOSSMAP");
                if (inst.HasProperty("_MetallicGlossMap")) inst.SetTexture("_MetallicGlossMap", null);
                if (inst.HasProperty("_SpecGlossMap")) inst.SetTexture("_SpecGlossMap", null);
                if (inst.HasProperty("_OcclusionStrength")) inst.SetFloat("_OcclusionStrength", 0.30f);

                // Keep authentic weapon colors while guaranteeing crisp contrast against dark matte studio in Linear Space:
                // 1) Lift crushed black gunmetal up to 0.42 sRGB so suppressors, rails & rivets stay detailed.
                // 2) Compress over-bright whites down to 0.64 so highlights never blow out.
                float maxCh = Mathf.Max(orig.r, Mathf.Max(orig.g, orig.b));
                if (maxCh < 0.42f)
                {
                    float lift = 0.42f - maxCh;
                    orig = new Color(
                        Mathf.Clamp01(orig.r + lift * 0.94f),
                        Mathf.Clamp01(orig.g + lift * 0.97f),
                        Mathf.Clamp01(orig.b + lift * 1.02f),
                        orig.a);
                }
                else if (maxCh > 0.64f && inst.mainTexture == null)
                {
                    float k = 0.64f / maxCh;
                    orig = new Color(orig.r * k, orig.g * k, orig.b * k, orig.a);
                }

                if (finishIndex > 0)
                {
                    inst.color = new Color(
                        Mathf.Lerp(orig.r, tint.r, 0.72f),
                        Mathf.Lerp(orig.g, tint.g, 0.72f),
                        Mathf.Lerp(orig.b, tint.b, 0.72f),
                        orig.a);
                }
                else
                {
                    inst.color = orig;
                }

                // CRITICAL: In Unity Built-in Standard without a Skybox ReflectionProbe, high _Metallic turns black!
                // Cap _Metallic <= 0.14f and keep _Glossiness [0.46..0.64] for crisp Tarkov specular rail highlights!
                if (inst.HasProperty("_Metallic") && inst.GetFloat("_Metallic") > 0.14f)
                {
                    inst.SetFloat("_Metallic", 0.14f);
                }
                if (inst.HasProperty("_Glossiness"))
                {
                    inst.SetFloat("_Glossiness", Mathf.Clamp(inst.GetFloat("_Glossiness"), 0.46f, 0.64f));
                }

                ownedMaterials.Add(inst);
                result[i] = inst;
            }
            return result;
        }

        private void NormalizeAttachmentStudioMaterials(Transform slotRoot, float minLuma = 0.42f)
        {
            if (slotRoot == null) return;
            Renderer[] rends = slotRoot.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                if (r == null) continue;
                string n = r.gameObject.name ?? "";
                if (n.IndexOf("Lens", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Reticle", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Tritium", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Dot", StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }
                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;
                bool changed = false;
                var cloned = new Material[mats.Length];
                for (int m = 0; m < mats.Length; m++)
                {
                    Material src = mats[m];
                    if (src == null || !src.HasProperty("_Color") || (src.shader != null && src.shader.name.IndexOf("Sprites", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        cloned[m] = src;
                        continue;
                    }
                    Material inst = new Material(src)
                    {
                        name = src.name + "_StudioAttMat",
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    Color c = src.color;
                    float maxCh = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                    if (maxCh < minLuma)
                    {
                        float lift = minLuma - maxCh;
                        inst.color = new Color(
                            Mathf.Clamp01(c.r + lift * 0.94f),
                            Mathf.Clamp01(c.g + lift * 0.97f),
                            Mathf.Clamp01(c.b + lift * 1.02f),
                            c.a);
                    }
                    else if (maxCh > 0.68f && inst.mainTexture == null)
                    {
                        float k = 0.68f / maxCh;
                        inst.color = new Color(c.r * k, c.g * k, c.b * k, c.a);
                    }
                    if (inst.HasProperty("_Metallic") && inst.GetFloat("_Metallic") > 0.14f)
                    {
                        inst.SetFloat("_Metallic", 0.14f);
                    }
                    if (inst.HasProperty("_Glossiness"))
                    {
                        inst.SetFloat("_Glossiness", Mathf.Clamp(inst.GetFloat("_Glossiness"), 0.46f, 0.64f));
                    }
                    ownedMaterials.Add(inst);
                    cloned[m] = inst;
                    changed = true;
                }
                if (changed) r.sharedMaterials = cloned;
            }
        }

        private void RebuildOperatorPreview(OperatorProfile p)
        {
            ClearChildren(operatorPivot.transform);

            Color camo = OperatorLoadoutSystem.GetCamoPreviewColor(p.CamoIndex);
            // Calibrate operator camo for Linear ColorSpace: lift dark camos >= 0.28 and cap light camos <= 0.60 (zero whiteout!)
            float camoMax = Mathf.Max(camo.r, Mathf.Max(camo.g, camo.b));
            if (camoMax < 0.28f)
            {
                float l = 0.28f - camoMax;
                camo = new Color(Mathf.Clamp01(camo.r + l), Mathf.Clamp01(camo.g + l), Mathf.Clamp01(camo.b + l), 1f);
            }
            else if (camoMax > 0.60f)
            {
                float k = 0.60f / camoMax;
                camo = new Color(camo.r * k, camo.g * k, camo.b * k, 1f);
            }
            Color teamColor = p.Team == 0 ? new Color(0.24f, 0.56f, 0.86f, 1f) : new Color(0.84f, 0.26f, 0.24f, 1f);
            Color darkGear = new Color(
                Mathf.Clamp01(camo.r * 0.52f + 0.08f),
                Mathf.Clamp01(camo.g * 0.52f + 0.08f),
                Mathf.Clamp01(camo.b * 0.52f + 0.09f), 1f);
            Color pouchGear = new Color(
                Mathf.Clamp01(camo.r * 0.66f + 0.07f),
                Mathf.Clamp01(camo.g * 0.66f + 0.07f),
                Mathf.Clamp01(camo.b * 0.66f + 0.07f), 1f);
            Color skinCol = new Color(0.62f, 0.48f, 0.39f, 1f);
            Color balaclavaCol = new Color(0.18f, 0.20f, 0.22f, 1f);
            Color bootCol = new Color(0.20f, 0.21f, 0.23f, 1f);
            Color visorCol = new Color(0.16f, 0.22f, 0.30f, 1f);

            Material matUniform = CreateStudioMat("OpUniform", camo, 0.04f, 0.22f, ownedMaterials);
            Material matArmor = CreateStudioMat("OpArmor", darkGear, 0.10f, 0.36f, ownedMaterials);
            Material matPouch = CreateStudioMat("OpPouch", pouchGear, 0.08f, 0.28f, ownedMaterials);
            Material matBoot = CreateStudioMat("OpBoot", bootCol, 0.10f, 0.34f, ownedMaterials);
            Material matBalaclava = CreateStudioMat("OpBalaclava", balaclavaCol, 0.04f, 0.20f, ownedMaterials);
            Material matSkin = CreateStudioMat("OpSkin", skinCol, 0.02f, 0.18f, ownedMaterials);
            Material matVisor = CreateStudioMat("OpVisor", visorCol, 0.14f, 0.85f, ownedMaterials);
            Material matTeam = CreateStudioMat("OpTeam", teamColor, 0.08f, 0.55f, ownedMaterials);
            Material matNvgGlow = CreateStudioMat("OpNvg", new Color(0.16f, 0.92f, 0.52f, 1f), 0.10f, 0.88f, ownedMaterials);
            if (matNvgGlow.HasProperty("_EmissionColor"))
            {
                matNvgGlow.EnableKeyword("_EMISSION");
                matNvgGlow.SetColor("_EmissionColor", new Color(0.12f, 0.78f, 0.42f, 1f) * 1.15f);
            }

            Transform root = operatorPivot.transform;

            // --- LEGS & BOOTS (connected hip -> knee -> ankle -> boot, tactical stance) ---
            Vector3 hipL = new Vector3(-0.11f, 0.88f, 0.01f);
            Vector3 kneeL = new Vector3(-0.125f, 0.49f, 0.045f);
            Vector3 ankleL = new Vector3(-0.12f, 0.11f, 0.02f);
            Vector3 hipR = new Vector3(0.11f, 0.88f, -0.01f);
            Vector3 kneeR = new Vector3(0.135f, 0.49f, -0.01f);
            Vector3 ankleR = new Vector3(0.13f, 0.11f, -0.04f);

            CreateLimbSegment(root, "ThighL", hipL, kneeL, 0.155f, matUniform);
            CreateLimbSegment(root, "ShinL", kneeL, ankleL, 0.125f, matUniform);
            CreateLimbSegment(root, "ThighR", hipR, kneeR, 0.155f, matUniform);
            CreateLimbSegment(root, "ShinR", kneeR, ankleR, 0.125f, matUniform);

            // Tactical knee pads
            CreatePrimitivePart(root, PrimitiveType.Cube, "KneePadL", kneeL + new Vector3(0f, 0f, 0.068f), new Vector3(4f, -6f, 0f), new Vector3(0.095f, 0.11f, 0.035f), matArmor);
            CreatePrimitivePart(root, PrimitiveType.Cube, "KneePadR", kneeR + new Vector3(0f, 0f, 0.068f), new Vector3(-2f, 8f, 0f), new Vector3(0.095f, 0.11f, 0.035f), matArmor);

            // Combat boots (sole + vamp + ankle cuff)
            CreatePrimitivePart(root, PrimitiveType.Cube, "BootL", new Vector3(-0.12f, 0.055f, 0.055f), new Vector3(0f, -8f, 0f), new Vector3(0.105f, 0.11f, 0.23f), matBoot);
            CreatePrimitivePart(root, PrimitiveType.Cube, "BootR", new Vector3(0.13f, 0.055f, -0.005f), new Vector3(0f, 12f, 0f), new Vector3(0.105f, 0.11f, 0.23f), matBoot);

            // --- PELVIS, DUTY BELT & HOLSTER ---
            CreatePrimitivePart(root, PrimitiveType.Cube, "Pelvis", new Vector3(0f, 0.89f, 0f), Vector3.zero, new Vector3(0.35f, 0.16f, 0.21f), matUniform);
            CreatePrimitivePart(root, PrimitiveType.Cube, "WarBelt", new Vector3(0f, 0.95f, 0f), Vector3.zero, new Vector3(0.38f, 0.075f, 0.235f), matBoot);
            CreatePrimitivePart(root, PrimitiveType.Cube, "DropHolster", new Vector3(0.185f, 0.72f, 0.01f), new Vector3(0f, 0f, -4f), new Vector3(0.06f, 0.16f, 0.10f), matArmor);

            // --- TORSO, NECK & PLATE CARRIER ---
            CreatePrimitivePart(root, PrimitiveType.Cube, "Torso", new Vector3(0f, 1.21f, 0f), Vector3.zero, new Vector3(0.38f, 0.48f, 0.22f), matUniform);
            CreatePrimitivePart(root, PrimitiveType.Cylinder, "Neck", new Vector3(0f, 1.48f, 0.005f), Vector3.zero, new Vector3(0.125f, 0.075f, 0.125f), matBalaclava);

            float vestThickness = 0.255f + p.ArmorTier * 0.026f;
            float vestWidth = 0.34f + p.ArmorTier * 0.022f;
            CreatePrimitivePart(root, PrimitiveType.Cube, "PlateCarrier",
                new Vector3(0f, 1.22f, 0.005f), Vector3.zero, new Vector3(vestWidth, 0.36f, vestThickness), matArmor);
            // Shoulder straps connecting vest cleanly over traps
            CreatePrimitivePart(root, PrimitiveType.Cube, "StrapL", new Vector3(-0.11f, 1.43f, 0.005f), Vector3.zero, new Vector3(0.07f, 0.07f, 0.20f), matArmor);
            CreatePrimitivePart(root, PrimitiveType.Cube, "StrapR", new Vector3(0.11f, 1.43f, 0.005f), Vector3.zero, new Vector3(0.07f, 0.07f, 0.20f), matArmor);
            // 3 MOLLE front magazine pouches + radio + ID patch
            for (int m = -1; m <= 1; m++)
            {
                CreatePrimitivePart(root, PrimitiveType.Cube, "MagPouch_" + (m + 1),
                    new Vector3(m * 0.078f, 1.12f, vestThickness * 0.5f + 0.026f), Vector3.zero, new Vector3(0.064f, 0.135f, 0.044f), matPouch);
            }
            CreatePrimitivePart(root, PrimitiveType.Cube, "TeamPatch",
                new Vector3(0f, 1.33f, vestThickness * 0.5f + 0.012f), Vector3.zero, new Vector3(0.105f, 0.040f, 0.012f), matTeam);

            // Grenade pouches on belt
            int visGrenades = Mathf.Clamp(p.GrenadeCount, 0, 4);
            for (int g = 0; g < visGrenades; g++)
            {
                float gx = -0.145f + g * 0.095f;
                CreatePrimitivePart(root, PrimitiveType.Cylinder, "Grenade_" + g,
                    new Vector3(gx, 0.95f, 0.135f), Vector3.zero, new Vector3(0.042f, 0.045f, 0.042f), matPouch);
            }

            if (p.ArmorTier >= 2)
            {
                CreatePrimitivePart(root, PrimitiveType.Cube, "ShoulderPadL", new Vector3(-0.245f, 1.37f, 0f), new Vector3(0f, 0f, 14f), new Vector3(0.11f, 0.13f, 0.16f), matArmor);
                CreatePrimitivePart(root, PrimitiveType.Cube, "ShoulderPadR", new Vector3(0.245f, 1.37f, 0f), new Vector3(0f, 0f, -14f), new Vector3(0.11f, 0.13f, 0.16f), matArmor);
            }
            if (p.ArmorTier >= 3)
            {
                CreatePrimitivePart(root, PrimitiveType.Cylinder, "BallisticCollar", new Vector3(0f, 1.46f, 0f), Vector3.zero, new Vector3(0.26f, 0.048f, 0.24f), matArmor);
            }

            // --- HEAD, BALACLAVA, FAST HELMET, HEADSET & VISOR ---
            CreatePrimitivePart(root, PrimitiveType.Sphere, "HeadBase", new Vector3(0f, 1.595f, 0.01f), Vector3.zero, new Vector3(0.205f, 0.235f, 0.215f), matBalaclava);
            // Eye strip skin visible under goggles
            CreatePrimitivePart(root, PrimitiveType.Cube, "FaceStrip", new Vector3(0f, 1.60f, 0.098f), Vector3.zero, new Vector3(0.13f, 0.045f, 0.04f), matSkin);
            // Sculpted FAST Ops-Core helmet shell + rear nape + ARC side rails + Peltor headset ear-pro
            CreatePrimitivePart(root, PrimitiveType.Sphere, "HelmetDome", new Vector3(0f, 1.645f, -0.005f), Vector3.zero, new Vector3(0.242f, 0.205f, 0.258f), matArmor);
            CreatePrimitivePart(root, PrimitiveType.Cube, "EarProL", new Vector3(-0.118f, 1.59f, 0.005f), Vector3.zero, new Vector3(0.036f, 0.088f, 0.072f), matBoot);
            CreatePrimitivePart(root, PrimitiveType.Cube, "EarProR", new Vector3(0.118f, 1.59f, 0.005f), Vector3.zero, new Vector3(0.036f, 0.088f, 0.072f), matBoot);
            CreatePrimitivePart(root, PrimitiveType.Cube, "Goggles", new Vector3(0f, 1.608f, 0.112f), Vector3.zero, new Vector3(0.155f, 0.052f, 0.036f), matVisor);
            CreatePrimitivePart(root, PrimitiveType.Cube, "HelmetPatch", new Vector3(-0.118f, 1.655f, 0f), Vector3.zero, new Vector3(0.016f, 0.042f, 0.074f), matTeam);

            if (p.HasNvg)
            {
                CreatePrimitivePart(root, PrimitiveType.Cube, "NvgMount", new Vector3(0f, 1.685f, 0.132f), new Vector3(12f, 0f, 0f), new Vector3(0.055f, 0.044f, 0.045f), matBoot);
                CreatePrimitivePart(root, PrimitiveType.Cylinder, "NvgTubeL", new Vector3(-0.038f, 1.675f, 0.165f), new Vector3(88f, 0f, 0f), new Vector3(0.032f, 0.048f, 0.032f), matBoot);
                CreatePrimitivePart(root, PrimitiveType.Cylinder, "NvgTubeR", new Vector3(0.038f, 1.675f, 0.165f), new Vector3(88f, 0f, 0f), new Vector3(0.032f, 0.048f, 0.032f), matBoot);
                CreatePrimitivePart(root, PrimitiveType.Cylinder, "NvgLensL", new Vector3(-0.038f, 1.675f, 0.214f), new Vector3(88f, 0f, 0f), new Vector3(0.024f, 0.004f, 0.024f), matNvgGlow);
                CreatePrimitivePart(root, PrimitiveType.Cylinder, "NvgLensR", new Vector3(0.038f, 1.675f, 0.214f), new Vector3(88f, 0f, 0f), new Vector3(0.024f, 0.004f, 0.024f), matNvgGlow);
            }

            if (p.HasRiotShield)
            {
                Material matShield = CreateStudioMat("OpShield", new Color(0.14f, 0.16f, 0.19f, 1f), 0.35f, 0.40f, ownedMaterials);
                Material matShieldVisor = CreateStudioMat("OpShieldVisor", new Color(0.24f, 0.46f, 0.62f, 1f), 0.15f, 0.85f, ownedMaterials);
                CreatePrimitivePart(root, PrimitiveType.Cube, "RiotShield", new Vector3(-0.38f, 1.04f, 0.24f), new Vector3(0f, -24f, 0f), new Vector3(0.42f, 0.90f, 0.032f), matShield);
                CreatePrimitivePart(root, PrimitiveType.Cube, "RiotVisor", new Vector3(-0.38f, 1.34f, 0.26f), new Vector3(0f, -24f, 0f), new Vector3(0.22f, 0.085f, 0.018f), matShieldVisor);
            }

            if (p.HasAtgm)
            {
                Material matTube = CreateStudioMat("OpAtgm", new Color(0.26f, 0.32f, 0.21f, 1f), 0.15f, 0.30f, ownedMaterials);
                CreatePrimitivePart(root, PrimitiveType.Cylinder, "AtgmTube", new Vector3(0.06f, 1.24f, -0.20f), new Vector3(8f, 0f, -28f), new Vector3(0.11f, 0.50f, 0.11f), matTube);
            }

            if (p.HasFpvDrone)
            {
                Material matDrone = CreateStudioMat("OpFpv", new Color(0.16f, 0.18f, 0.21f, 1f), 0.25f, 0.50f, ownedMaterials);
                CreatePrimitivePart(root, PrimitiveType.Cube, "FpvPack", new Vector3(-0.04f, 1.20f, -0.19f), Vector3.zero, new Vector3(0.22f, 0.25f, 0.095f), matDrone);
                CreatePrimitivePart(root, PrimitiveType.Cylinder, "FpvProp1", new Vector3(-0.13f, 1.30f, -0.245f), new Vector3(90f, 0f, 0f), new Vector3(0.085f, 0.008f, 0.085f), matTeam);
                CreatePrimitivePart(root, PrimitiveType.Cylinder, "FpvProp2", new Vector3(0.05f, 1.30f, -0.245f), new Vector3(90f, 0f, 0f), new Vector3(0.085f, 0.008f, 0.085f), matTeam);
            }

            // --- LIVE CUSTOMIZED WEAPON HELD CLEANLY AT LOW-READY + CONNECTED ARMS & GLOVED HANDS ---
            Vector3 handR = new Vector3(0.14f, 1.07f, 0.25f);
            Vector3 handL = new Vector3(-0.07f, 1.11f, 0.32f);

            WeaponDef def = OperatorLoadoutSystem.FindWeaponDef(p.PrimaryWeaponId);
            if (def != null)
            {
                RifleKit kit = CustomWeaponRegistry.EnsureKitBuilt(def) ?? def.Kit;
                if (kit != null)
                {
                    GameObject heldHolder = new GameObject("HeldWeaponHolder");
                    heldHolder.transform.SetParent(root, false);
                    // Weapon cleanly positioned in front of plate carrier (barrel pointing down-left)
                    heldHolder.transform.localPosition = new Vector3(0.01f, 1.13f, 0.28f);
                    heldHolder.transform.localRotation = Quaternion.Euler(14f, -68f, 8f);

                    GameObject gun = BuildWeaponAssembly(
                        heldHolder.transform, def, kit, p,
                        out _, out _, out _, out _, out _, out _, out _, out _, out _, out _,
                        out _, out _, out _, out _, out Vector3 underMount, out _, out _, out _, out _, out Vector3 center, out _, out _);
                    if (gun != null)
                    {
                        gun.transform.localPosition = -center;
                        // Position gloved hands cleanly on pistol grip (right) & under handguard (left) with ZERO clipping!
                        Vector3 gripLocal = new Vector3(0f, -0.055f, -0.04f) - center;
                        Vector3 supportLocal = (def.Pistol ? new Vector3(0f, -0.055f, 0.01f) : (underMount + new Vector3(0f, -0.025f, 0f))) - center;
                        handR = heldHolder.transform.localPosition + heldHolder.transform.localRotation * gripLocal;
                        handL = heldHolder.transform.localPosition + heldHolder.transform.localRotation * supportLocal;
                    }
                }
            }

            // Connected 2-segment arms (shoulder -> elbow -> gloved hand)
            Vector3 shR = new Vector3(0.22f, 1.38f, 0.01f);
            Vector3 elR = new Vector3(0.28f, 1.16f, 0.10f);
            Vector3 shL = new Vector3(-0.22f, 1.38f, 0.01f);
            Vector3 elL = new Vector3(-0.26f, 1.15f, 0.16f);

            CreateLimbSegment(root, "ArmR_Upper", shR, elR, 0.102f, matUniform);
            CreateLimbSegment(root, "ArmR_Fore", elR, handR, 0.088f, matUniform);
            CreatePrimitivePart(root, PrimitiveType.Sphere, "GloveR", handR, Vector3.zero, Vector3.one * 0.082f, matBoot);

            CreateLimbSegment(root, "ArmL_Upper", shL, elL, 0.102f, matUniform);
            CreateLimbSegment(root, "ArmL_Fore", elL, handL, 0.088f, matUniform);
            CreatePrimitivePart(root, PrimitiveType.Sphere, "GloveL", handL, Vector3.zero, Vector3.one * 0.082f, matBoot);
        }

        private static Mesh GetBuiltinPrimitiveMesh(PrimitiveType kind)
        {
            switch (kind)
            {
                case PrimitiveType.Cube:
                    if (cachedCubeMesh == null) cachedCubeMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                    if (cachedCubeMesh != null) return cachedCubeMesh;
                    break;
                case PrimitiveType.Cylinder:
                    if (cachedCylinderMesh == null) cachedCylinderMesh = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
                    if (cachedCylinderMesh != null) return cachedCylinderMesh;
                    break;
                case PrimitiveType.Sphere:
                    if (cachedSphereMesh == null) cachedSphereMesh = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
                    if (cachedSphereMesh != null) return cachedSphereMesh;
                    break;
                case PrimitiveType.Capsule:
                    if (cachedCapsuleMesh == null) cachedCapsuleMesh = Resources.GetBuiltinResource<Mesh>("Capsule.fbx");
                    if (cachedCapsuleMesh != null) return cachedCapsuleMesh;
                    break;
            }
            GameObject tmp = GameObject.CreatePrimitive(kind);
            Mesh m = tmp.GetComponent<MeshFilter>()?.sharedMesh;
            DestroyImmediate(tmp);
            switch (kind)
            {
                case PrimitiveType.Cube: cachedCubeMesh = m; break;
                case PrimitiveType.Cylinder: cachedCylinderMesh = m; break;
                case PrimitiveType.Sphere: cachedSphereMesh = m; break;
                case PrimitiveType.Capsule: cachedCapsuleMesh = m; break;
            }
            return m;
        }

        private static void CreateLimbSegment(Transform parent, string name, Vector3 a, Vector3 b, float diameter, Material mat)
        {
            Vector3 delta = b - a;
            float len = delta.magnitude;
            if (len < 0.005f) return;
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = (a + b) * 0.5f;
            Quaternion look = ModCameraUtil.SafeLookRotation(delta.normalized, Vector3.up);
            // Capsule local +Y is its long axis; rotate +90 around X so +Y aligns with +Z (look direction)
            go.transform.localRotation = look * Quaternion.Euler(90f, 0f, 0f);
            go.transform.localScale = new Vector3(diameter, len * 0.54f, diameter);
            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = GetBuiltinPrimitiveMesh(PrimitiveType.Capsule);
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            if (mat != null) r.sharedMaterial = mat;
        }

        private void Update()
        {
            if (!isStudioActive || studioCam == null || studioRoot == null) return;

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.05f);

            // Smooth drag inertia
            if (Mathf.Abs(userDragVelocityX) > 0.01f || Mathf.Abs(userDragVelocityY) > 0.01f)
            {
                targetYawDeg += userDragVelocityX * dt * 28f;
                targetPitchDeg = Mathf.Clamp(targetPitchDeg + userDragVelocityY * dt * 28f, -42f, 55f);
                float damp = Mathf.Exp(-7.5f * dt);
                userDragVelocityX *= damp;
                userDragVelocityY *= damp;
            }
            else if (mode == StudioPreviewMode.Operator && (Time.unscaledTime - lastUserDragTime) > 3.5f)
            {
                // Subtle living studio turntable rotation on the operator mannequin when idle
                targetYawDeg += dt * 7.5f;
            }

            // Smooth Exploded View & ADS interpolation
            float expTarget = (mode == StudioPreviewMode.Weapon && explodedView) ? 1f : 0f;
            explodeT = Mathf.Lerp(explodeT, expTarget, 1f - Mathf.Exp(-9f * dt));
            ApplyExplodedOffsets(explodeT);

            float adsTarget = (mode == StudioPreviewMode.Weapon && adsPreview) ? 1f : 0f;
            adsT = Mathf.Lerp(adsT, adsTarget, 1f - Mathf.Exp(-9f * dt));

            // Smooth camera orbit / focus / pan
            float camLerp = 1f - Mathf.Exp(-10f * dt);
            yawDeg = Mathf.Lerp(yawDeg, targetYawDeg, camLerp);
            pitchDeg = Mathf.Lerp(pitchDeg, targetPitchDeg, camLerp);
            distance = Mathf.Lerp(distance, targetDistance, camLerp);
            currentFocusLocal = Vector3.Lerp(currentFocusLocal, targetFocusLocal, camLerp);
            userPanOffset = Vector3.Lerp(userPanOffset, targetPanOffset, camLerp);

            ApplyCameraTransform(immediate: false, camLerp: camLerp);
        }

        private void ApplyCameraTransform(bool immediate, float camLerp = 1f)
        {
            if (studioCam == null || operatorPivot == null || weaponPivot == null) return;

            Transform pivot = mode == StudioPreviewMode.Operator ? operatorPivot.transform : weaponPivot.transform;
            Vector3 orbitCenter = pivot.position + currentFocusLocal + userPanOffset;

            float yawRad = yawDeg * Deg2Rad;
            float pitchRad = pitchDeg * Deg2Rad;
            float cosP = Mathf.Cos(pitchRad);

            // Weapon faces +Z in local space; camera on -X side looking +X puts muzzle on LEFT and stock on RIGHT!
            Vector3 orbitOffset;
            if (mode == StudioPreviewMode.Weapon)
            {
                orbitOffset = new Vector3(
                    -Mathf.Cos(yawRad) * cosP,
                    Mathf.Sin(pitchRad),
                    Mathf.Sin(yawRad) * cosP) * distance;
            }
            else
            {
                orbitOffset = new Vector3(
                    Mathf.Sin(yawRad) * cosP,
                    Mathf.Sin(pitchRad),
                    Mathf.Cos(yawRad) * cosP) * distance;
            }

            Vector3 orbitCamPos = orbitCenter + orbitOffset;
            Vector3 orbitLookAt = orbitCenter;

            Vector3 finalPos = orbitCamPos;
            Vector3 finalLook = orbitLookAt;
            float targetFov = mode == StudioPreviewMode.Operator ? 34f : 33f;

            if (adsT > 0.002f && mode == StudioPreviewMode.Weapon)
            {
                Vector3 adsPosWorld = weaponPivot.transform.TransformPoint(adsEyeLocalPos);
                Vector3 adsLookWorld = weaponPivot.transform.TransformPoint(adsLookLocalPos);
                finalPos = Vector3.Lerp(orbitCamPos, adsPosWorld, adsT);
                finalLook = Vector3.Lerp(orbitLookAt, adsLookWorld, adsT);
                targetFov = Mathf.Lerp(33f, 24f, adsT);
            }

            currentFov = immediate ? targetFov : Mathf.Lerp(currentFov, targetFov, camLerp);
            studioCam.fieldOfView = currentFov;
            studioCam.transform.position = finalPos;
            Vector3 lookDir = finalLook - finalPos;
            if (lookDir.sqrMagnitude > 0.00001f)
            {
                studioCam.transform.rotation = ModCameraUtil.SafeLookRotation(lookDir.normalized, Vector3.up);
            }
        }

        public bool TryGetWeaponScreenBounds01(out Vector2 min01, out Vector2 max01)
        {
            min01 = new Vector2(0.25f, 0.35f);
            max01 = new Vector2(0.75f, 0.65f);
            if (!isStudioActive || studioCam == null || weaponPivot == null || mode != StudioPreviewMode.Weapon)
                return false;

            Vector3 c = weaponLocalBounds.center;
            Vector3 e = weaponLocalBounds.extents + new Vector3(0.02f, 0.03f + 0.09f * explodeT, 0.04f + 0.14f * explodeT);
            float minX = 1f, minY = 1f, maxX = 0f, maxY = 0f;
            bool any = false;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        Vector3 lp = new Vector3(c.x + sx * e.x, c.y + sy * e.y, c.z + sz * e.z);
                        if (TryProjectLocalToViewport01(lp, out Vector2 vp))
                        {
                            any = true;
                            if (vp.x < minX) minX = vp.x;
                            if (vp.y < minY) minY = vp.y;
                            if (vp.x > maxX) maxX = vp.x;
                            if (vp.y > maxY) maxY = vp.y;
                        }
                    }
                }
            }
            if (!any) return false;
            min01 = new Vector2(Mathf.Clamp01(minX), Mathf.Clamp01(minY));
            max01 = new Vector2(Mathf.Clamp01(maxX), Mathf.Clamp01(maxY));
            return true;
        }

        private bool TryProjectLocalToViewport01(Vector3 localAnchor, out Vector2 viewport01)
        {
            viewport01 = new Vector2(0.5f, 0.5f);
            Vector3 worldPos = weaponPivot.transform.TransformPoint(localAnchor);
            Vector3 camLocal = studioCam.transform.InverseTransformPoint(worldPos);
            if (camLocal.z <= 0.02f) return false;

            float tanHalfFov = Mathf.Tan(studioCam.fieldOfView * 0.5f * Deg2Rad);
            float aspect = customViewportAspect > 0.2f
                ? customViewportAspect
                : ((studioRt != null && studioRt.height > 0) ? ((float)studioRt.width / studioRt.height) : (1280f / 600f));
            float ndcY = camLocal.y / (camLocal.z * tanHalfFov);
            float ndcX = camLocal.x / (camLocal.z * tanHalfFov * aspect);

            viewport01 = new Vector2(ndcX * 0.5f + 0.5f, ndcY * 0.5f + 0.5f);
            return true;
        }

        private void ApplyExplodedOffsets(float t)
        {
            if (opticHolder != null) opticHolder.localPosition = new Vector3(0f, 0.115f * t, 0f);
            if (muzzleHolder != null) muzzleHolder.localPosition = new Vector3(0f, 0f, 0.145f * t);
            if (barrelHolder != null) barrelHolder.localPosition = new Vector3(0f, 0f, 0.068f * t);
            if (gripHolder != null) gripHolder.localPosition = new Vector3(0f, -0.105f * t, 0f);
            if (laserHolder != null) laserHolder.localPosition = new Vector3(0.105f * t, 0.015f * t, 0f);
            if (flashHolder != null) flashHolder.localPosition = new Vector3(-0.105f * t, 0.015f * t, 0f);
            if (stockHolder != null) stockHolder.localPosition = new Vector3(0f, 0f, -0.125f * t);
            if (handguardHolder != null) handguardHolder.localPosition = new Vector3(0f, 0.032f * t, 0.035f * t);
            if (magPieceTransform != null) magPieceTransform.localPosition = magBaseLocalPos + new Vector3(0f, -0.095f * t, 0f);
        }

        public bool TryGetSlotViewportPos(GunsmithSlot slot, out Vector2 viewport01)
        {
            viewport01 = new Vector2(0.5f, 0.5f);
            if (!isStudioActive || studioCam == null || weaponPivot == null || mode != StudioPreviewMode.Weapon || adsT > 0.35f)
                return false;

            Vector3 localAnchor;
            switch (slot)
            {
                case GunsmithSlot.Optic: localAnchor = anchorOptic + new Vector3(0f, 0.115f * explodeT, 0f); break;
                case GunsmithSlot.Muzzle: localAnchor = anchorMuzzle + new Vector3(0f, 0f, 0.145f * explodeT); break;
                case GunsmithSlot.Barrel: localAnchor = anchorBarrel + new Vector3(0f, 0f, 0.068f * explodeT); break;
                case GunsmithSlot.Grip: localAnchor = anchorGrip + new Vector3(0f, -0.105f * explodeT, 0f); break;
                case GunsmithSlot.Laser: localAnchor = anchorLaser + new Vector3(0.105f * explodeT, 0.015f * explodeT, 0f); break;
                case GunsmithSlot.Flashlight: localAnchor = anchorFlash + new Vector3(-0.105f * explodeT, 0.015f * explodeT, 0f); break;
                case GunsmithSlot.MagAmmo: localAnchor = anchorMag + new Vector3(0f, -0.095f * explodeT, 0f); break;
                case GunsmithSlot.Stock: localAnchor = anchorStock + new Vector3(0f, 0f, -0.125f * explodeT); break;
                case GunsmithSlot.Handguard: localAnchor = anchorHandguard + new Vector3(0f, 0.032f * explodeT, 0.035f * explodeT); break;
                case GunsmithSlot.Finish: localAnchor = anchorFinish; break;
                default: return false;
            }

            Vector3 worldPos = weaponPivot.transform.TransformPoint(localAnchor);
            // Pure perspective projection (immune to stripped Camera.WorldToViewportPoint)
            Vector3 camLocal = studioCam.transform.InverseTransformPoint(worldPos);
            if (camLocal.z <= 0.02f) return false;

            float tanHalfFov = Mathf.Tan(studioCam.fieldOfView * 0.5f * Deg2Rad);
            float aspect = customViewportAspect > 0.2f
                ? customViewportAspect
                : ((studioRt != null && studioRt.height > 0) ? ((float)studioRt.width / studioRt.height) : (1280f / 600f));
            float ndcY = camLocal.y / (camLocal.z * tanHalfFov);
            float ndcX = camLocal.x / (camLocal.z * tanHalfFov * aspect);

            viewport01 = new Vector2(ndcX * 0.5f + 0.5f, ndcY * 0.5f + 0.5f);
            return true;
        }

        private static GameObject CreatePrimitivePart(
            Transform parent, PrimitiveType kind, string name,
            Vector3 localPos, Vector3 localEuler, Vector3 localScale, Material mat)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(localEuler);
            go.transform.localScale = localScale;
            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = GetBuiltinPrimitiveMesh(kind);
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            if (mat != null) r.sharedMaterial = mat;
            return go;
        }

        private static Material CreateStudioMat(string name, Color color, float metallic, float gloss, List<Material> ownerList)
        {
            Shader sh = Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
            Material m = new Material(sh)
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (m.HasProperty("_Color")) m.color = color;
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
            ownerList?.Add(m);
            return m;
        }

        private static void ClearChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform ch = parent.GetChild(i);
                if (ch != null) Destroy(ch.gameObject);
            }
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            Transform t = go.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                SetLayerRecursive(t.GetChild(i).gameObject, layer);
            }
        }

        private void ClearOwnedMaterials()
        {
            for (int i = 0; i < ownedMaterials.Count; i++)
            {
                if (ownedMaterials[i] != null) Destroy(ownedMaterials[i]);
            }
            ownedMaterials.Clear();
        }

        private void BuildCleanStudioBackdrop(Transform parent)
        {
            // Dark matte-charcoal Tarkov / Arena Breakout studio cyclorama (calibrated for Linear ColorSpace: #1B2027 center -> #0E1115 edges!)
            Material matBack = CreateStudioMat("CleanStudioWall", new Color(0.056f, 0.064f, 0.076f, 1f), 0.0f, 0.04f, staticStudioMaterials);
            Material matSide = CreateStudioMat("CleanStudioSide", new Color(0.036f, 0.041f, 0.048f, 1f), 0.0f, 0.04f, staticStudioMaterials);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "StudioCyclorama_Back", new Vector3(2.8f, 0f, 0f), Vector3.zero, new Vector3(0.12f, 4.8f, 8.6f), matBack);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "StudioCyclorama_Front", new Vector3(-3.8f, 0f, 0f), Vector3.zero, new Vector3(0.12f, 4.8f, 8.6f), matSide);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "StudioCyclorama_L", new Vector3(-0.5f, 0f, -4.2f), Vector3.zero, new Vector3(6.8f, 4.8f, 0.12f), matSide);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "StudioCyclorama_R", new Vector3(-0.5f, 0f, 4.2f), Vector3.zero, new Vector3(6.8f, 4.8f, 0.12f), matSide);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "StudioCyclorama_Floor", new Vector3(-0.5f, -1.6f, 0f), Vector3.zero, new Vector3(6.8f, 0.12f, 8.6f), matSide);
            CreatePrimitivePart(parent, PrimitiveType.Cube, "StudioCyclorama_Ceil", new Vector3(-0.5f, 2.2f, 0f), Vector3.zero, new Vector3(6.8f, 0.12f, 8.6f), matSide);
            // Gentle radial gallery spotlight behind the weapon creating crisp subtle center halo without blowing out dark background
            CreateStudioPointLight(parent, "CleanStudioGlow", new Vector3(1.35f, 0.25f, 0f), new Color(0.88f, 0.93f, 1.00f), 0.95f, 4.8f);
        }

        private void InitThumbnailStage()
        {
            if (thumbStageRoot != null) return;
            thumbRt = new RenderTexture(96, 96, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = "GunsmithPartThumb_RT",
                antiAliasing = 2,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            thumbRt.Create();

            thumbStageRoot = new GameObject("ThumbStage");
            thumbStageRoot.transform.SetParent(studioRoot.transform, false);
            thumbStageRoot.transform.localPosition = new Vector3(28f, 0f, 0f);

            GameObject camGo = new GameObject("ThumbCamera");
            camGo.transform.SetParent(thumbStageRoot.transform, false);
            thumbCam = camGo.AddComponent<Camera>();
            thumbCam.targetTexture = thumbRt;
            thumbCam.cullingMask = 1 << StudioLayer;
            thumbCam.clearFlags = CameraClearFlags.SolidColor;
            thumbCam.backgroundColor = new Color(0.086f, 0.098f, 0.116f, 0f);
            thumbCam.fieldOfView = 30f;
            thumbCam.nearClipPlane = 0.01f;
            thumbCam.farClipPlane = 8f;
            thumbCam.allowHDR = false;
            thumbCam.allowMSAA = true;
            thumbCam.enabled = false;
            camGo.AddComponent<StudioCameraLightingHook>();

            CreateStudioLight(camGo.transform, "ThumbKey", new Vector3(28f, -26f, 0f), new Color(1f, 0.98f, 0.95f), 1.72f);
            CreateStudioLight(camGo.transform, "ThumbFill", new Vector3(12f, 48f, 0f), new Color(0.88f, 0.94f, 1f), 0.92f);
            CreateStudioLight(camGo.transform, "ThumbRim", new Vector3(26f, 152f, 0f), new Color(0.92f, 0.97f, 1f), 1.55f);
            SetLayerRecursive(thumbStageRoot, StudioLayer);
        }

        /// <summary>
        /// Renders and caches a real 96x96 3D isometric thumbnail of any Gunsmith attachment directly from AttachmentMeshFactory!
        /// Cached in thumbCache so each part is rendered at most once per session.
        /// </summary>
        public Texture2D GetAttachmentThumbnail(GunsmithSlot slot, int optionIndex)
        {
            int key = ((int)slot << 8) | (optionIndex & 0xFF);
            if (thumbCache.TryGetValue(key, out Texture2D cached) && cached != null)
            {
                return cached;
            }

            try
            {
                EnsureInitialized();
                if (thumbStageRoot == null) InitThumbnailStage();
                if (thumbCam == null || thumbRt == null) return null;

                bool wasRootActive = studioRoot != null && studioRoot.activeSelf;
                if (!wasRootActive && studioRoot != null) studioRoot.SetActive(true);

                GameObject holder = new GameObject("ThumbPartHolder");
                holder.transform.SetParent(thumbStageRoot.transform, false);
                holder.transform.localPosition = Vector3.zero;

                bool built = false;
                switch (slot)
                {
                    case GunsmithSlot.Optic:
                        if (optionIndex > 0)
                        {
                            AttachmentMeshFactory.BuildOptic(holder.transform, AttachmentCatalog.GetOptic((OpticType)optionIndex), Vector3.zero);
                            built = true;
                        }
                        break;
                    case GunsmithSlot.Muzzle:
                        if (optionIndex > 0)
                        {
                            AttachmentMeshFactory.BuildMuzzle(holder.transform, (MuzzleType)optionIndex, Vector3.zero, false, out _);
                            built = true;
                        }
                        break;
                    case GunsmithSlot.Grip:
                        if (optionIndex > 0)
                        {
                            AttachmentMeshFactory.BuildGripUnit(holder.transform, (GripType)optionIndex, Vector3.zero);
                            built = true;
                        }
                        break;
                    case GunsmithSlot.Laser:
                        if (optionIndex > 0)
                        {
                            AttachmentMeshFactory.BuildLaserUnit(holder.transform, (LaserType)optionIndex, Vector3.zero, out _);
                            built = true;
                        }
                        break;
                    case GunsmithSlot.Flashlight:
                        if (optionIndex > 0)
                        {
                            AttachmentMeshFactory.BuildFlashlightUnit(holder.transform, (FlashlightType)optionIndex, Vector3.zero, out _);
                            built = true;
                        }
                        break;
                    case GunsmithSlot.MagAmmo:
                        AttachmentMeshFactory.BuildMagazinePreviewMesh(holder.transform, (MagAmmoType)Mathf.Clamp(optionIndex, 0, 4));
                        built = true;
                        break;
                    case GunsmithSlot.Barrel:
                        if (optionIndex > 0)
                        {
                            AttachmentMeshFactory.BuildBarrelUnit(holder.transform, (BarrelType)optionIndex, Vector3.zero, false, out _);
                            built = true;
                        }
                        else
                        {
                            AttachmentMeshFactory.BuildBarrelUnit(holder.transform, BarrelType.Short_CQB, Vector3.zero, false, out _);
                            built = true;
                        }
                        break;
                    case GunsmithSlot.Stock:
                        AttachmentMeshFactory.BuildStockUnit(holder.transform, optionIndex > 0 ? (StockType)optionIndex : StockType.Tactical_Buffer, Vector3.zero);
                        built = true;
                        break;
                    case GunsmithSlot.Handguard:
                        AttachmentMeshFactory.BuildHandguardUnit(holder.transform, optionIndex > 0 ? (HandguardType)optionIndex : HandguardType.Lightweight_MLOK, Vector3.zero);
                        built = true;
                        break;
                    case GunsmithSlot.Finish:
                    {
                        Color fin = OperatorLoadoutSystem.GetWeaponFinishColor(optionIndex);
                        Material mat = CreateStudioMat("ThumbFin_" + optionIndex, fin, 0.14f, 0.52f, staticStudioMaterials);
                        CreatePrimitivePart(holder.transform, PrimitiveType.Cube, "FinishPlate", Vector3.zero, new Vector3(18f, -32f, 10f), new Vector3(0.08f, 0.055f, 0.025f), mat);
                        built = true;
                        break;
                    }
                }

                if (!built || holder.transform.childCount == 0)
                {
                    DestroyImmediate(holder);
                    if (!wasRootActive && studioRoot != null) studioRoot.SetActive(false);
                    return null;
                }

                NormalizeAttachmentStudioMaterials(holder.transform, minLuma: 0.48f);
                SetLayerRecursive(holder, StudioLayer);

                Bounds b = new Bounds(holder.transform.position, Vector3.one * 0.02f);
                bool hasB = false;
                Renderer[] rs = holder.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rs.Length; i++)
                {
                    if (rs[i] == null) continue;
                    if (!hasB) { b = rs[i].bounds; hasB = true; }
                    else b.Encapsulate(rs[i].bounds);
                }

                float radius = Mathf.Max(0.025f, b.extents.magnitude);
                float dist = (radius / Mathf.Tan(thumbCam.fieldOfView * 0.5f * Deg2Rad)) * 1.16f;
                Vector3 camDir = new Vector3(-0.82f, 0.34f, -0.46f).normalized;
                thumbCam.transform.position = b.center + camDir * dist;
                thumbCam.transform.rotation = ModCameraUtil.SafeLookRotation((b.center - thumbCam.transform.position).normalized, Vector3.up);

                RenderTexture prevActive = RenderTexture.active;
                thumbCam.Render();
                RenderTexture.active = thumbRt;
                Texture2D snap = new Texture2D(thumbRt.width, thumbRt.height, TextureFormat.RGBA32, false)
                {
                    name = $"Thumb_{slot}_{optionIndex}",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };
                snap.ReadPixels(new Rect(0, 0, thumbRt.width, thumbRt.height), 0, 0);
                snap.Apply(false, false);
                RenderTexture.active = prevActive;

                DestroyImmediate(holder);
                if (!wasRootActive && studioRoot != null) studioRoot.SetActive(false);

                thumbCache[key] = snap;
                return snap;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("OperatorPreviewStudio.GetAttachmentThumbnail", ex);
                return null;
            }
        }

        private void OnDestroy()
        {
            ClearOwnedMaterials();
            foreach (var kv in thumbCache)
            {
                if (kv.Value != null) Destroy(kv.Value);
            }
            thumbCache.Clear();
            if (thumbCam != null) thumbCam.targetTexture = null;
            if (thumbRt != null)
            {
                thumbRt.Release();
                Destroy(thumbRt);
                thumbRt = null;
            }
            for (int i = 0; i < staticStudioMaterials.Count; i++)
            {
                if (staticStudioMaterials[i] != null) Destroy(staticStudioMaterials[i]);
            }
            staticStudioMaterials.Clear();
            for (int i = 0; i < staticStudioMeshes.Count; i++)
            {
                if (staticStudioMeshes[i] != null) Destroy(staticStudioMeshes[i]);
            }
            staticStudioMeshes.Clear();

            if (studioCam != null) studioCam.targetTexture = null;
            if (studioRt != null)
            {
                studioRt.Release();
                Destroy(studioRt);
                studioRt = null;
            }
            if (studioRoot != null)
            {
                Destroy(studioRoot);
                studioRoot = null;
            }
        }
    }

    /// <summary>
    /// Attached to StudioCamera: temporarily applies clean Trilight studio ambient lighting
    /// and disables scene fog strictly during StudioCamera rendering, then restores the scene's
    /// exact RenderSettings immediately in OnPostRender(). Guarantees crisp weapon visibility
    /// even when the battlefield or main menu is set to Night (LightingMode=2) or Dusk.
    /// </summary>
    internal sealed class StudioCameraLightingHook : MonoBehaviour
    {
        private UnityEngine.Rendering.AmbientMode savedAmbientMode;
        private Color savedAmbientLight;
        private float savedAmbientIntensity;
        private bool savedFog;
        private bool applied;

        private readonly List<Light> mutedSceneLights = new List<Light>(8);
        private readonly List<int> savedLightMasks = new List<int>(8);
        private Light[] cachedAllLights;
        private float nextLightScanTime;

        private void OnPreRender()
        {
            savedAmbientMode = RenderSettings.ambientMode;
            savedAmbientLight = RenderSettings.ambientLight;
            savedAmbientIntensity = RenderSettings.ambientIntensity;
            savedFog = RenderSettings.fog;

            // Exclude StudioLayer from ALL non-studio scene lights (Day Sun, arena lights, etc.)
            // so Day Mode and Night Mode produce 100% identical Tarkov studio exposure with zero blowout!
            mutedSceneLights.Clear();
            savedLightMasks.Clear();
            if (cachedAllLights == null || Time.unscaledTime >= nextLightScanTime)
            {
                cachedAllLights = FindObjectsByType<Light>(FindObjectsSortMode.None);
                nextLightScanTime = Time.unscaledTime + 1.5f;
            }
            int studioBit = 1 << OperatorPreviewStudio.StudioLayer;
            if (cachedAllLights != null)
            {
                for (int i = 0; i < cachedAllLights.Length; i++)
                {
                    Light l = cachedAllLights[i];
                    if (l == null || !l.enabled) continue;
                    if (l.gameObject.layer == OperatorPreviewStudio.StudioLayer) continue;
                    if ((l.cullingMask & studioBit) != 0)
                    {
                        mutedSceneLights.Add(l);
                        savedLightMasks.Add(l.cullingMask);
                        l.cullingMask &= ~studioBit;
                    }
                }
            }

            RenderSettings.fog = false;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.32f, 0.35f, 0.39f, 1f);
            RenderSettings.ambientIntensity = 0.78f;
            applied = true;
        }

        private void OnPostRender()
        {
            if (!applied) return;
            applied = false;
            for (int i = 0; i < mutedSceneLights.Count; i++)
            {
                if (mutedSceneLights[i] != null)
                {
                    mutedSceneLights[i].cullingMask = savedLightMasks[i];
                }
            }
            mutedSceneLights.Clear();
            savedLightMasks.Clear();

            RenderSettings.ambientMode = savedAmbientMode;
            RenderSettings.ambientLight = savedAmbientLight;
            RenderSettings.ambientIntensity = savedAmbientIntensity;
            RenderSettings.fog = savedFog;
        }
    }
}
