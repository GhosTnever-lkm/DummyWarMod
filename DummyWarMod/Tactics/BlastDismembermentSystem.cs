using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics.TerminalBallistics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Realistic blast &amp; ballistic limb dismemberment with multi-layer anatomical stumps:
    /// 1. Synchronizes vanilla ReconstructionDemo.Dismemberment with ModConfig.EnableBlastDismemberment.
    /// 2. Evaluates LOS-protected blast proximity on ReconstructionDemo.Detonate (capped per blast &amp; victim)
    ///    and heavy-caliber / concentrated-fire ballistic amputation via TryBallisticLimbDismemberment.
    /// 3. On ArenaTarget.LoseLimb: cleanly detaches severed limb triangles from UniformSkin (zero rubber-taffy),
    ///    restores detached HitZone + descendants' Surface renderers, disables severed AnatomyHitboxRig child
    ///    triggers, syncs arterial wound into SoldierTacticalState.Medical, spawns 7-layer textured anatomical
    ///    stumps on BOTH cut faces (blood-soaked torn cloth cuff, subcutaneous fat rim, striated wet muscle
    ///    texture, deep fascia cavity, dangling flesh/tendon strips, splintered cortical bone(s) with dark
    ///    marrow core — dual Tibia+Fibula / Radius+Ulna on shin &amp; forearm — and severed artery/vein nozzles),
    ///    sprays wall blood splatter via WallBloodDecalPool, and registers live pulsing arterial jets in
    ///    SeveredStumpBleederSystem (stops cleanly on death, bleed-out, or tourniquet application).
    /// </summary>
    public static class BlastDismembermentPatches
    {
        private const int MaxSeverPerStandardBlast = 2;
        private const int MaxSeverPerHeavyBlast = 3;
        private const int MaxSeverPerVictimStandard = 1;
        private const int MaxSeverPerVictimHeavy = 2;
        private const int MaxGlobalStumps = 32;
        private const int MaxTrackedLimbHits = 256;

        // Matches vanilla ReconstructionDemo.Detonate LOS mask: ignores IgnoreRaycast (layer 2) & Ragdoll parts (layer 8)
        private const int BlastLosMask = -261;

        private struct LimbCandidate
        {
            public HitZone Zone;
            public Vector3 Point;
            public float Distance;
        }

        private struct LoseLimbState
        {
            public bool Valid;
            public bool WasAlive;
            public bool WasHead;
            public Vector3 CutPoint;
            public Vector3 PartCenter;
            public HitZone Proximal;
        }

        private static readonly List<LimbCandidate> candidateScratch = new List<LimbCandidate>(16);
        private static readonly List<HitZone> descScratch = new List<HitZone>(6);
        private static readonly List<HitZone> loseLimbDescScratch = new List<HitZone>(6);
        private static readonly HashSet<int> preLostDescScratch = new HashSet<int>();
        private static readonly List<GameObject> activeStumps = new List<GameObject>(MaxGlobalStumps + 4);
        private static readonly Dictionary<int, int> limbHitCounts = new Dictionary<int, int>(128);

        // Procedural textured materials (64x64 RGBA32, HideAndDontSave)
        private static Texture2D texStumpMuscle;
        private static Texture2D texTornCloth;
        private static Texture2D texSplinterBone;

        private static Material matStumpFlesh;
        private static Material matDeepMuscle;
        private static Material matStumpCore;
        private static Material matSubcutFat;
        private static Material matTornCloth;
        private static Material matStumpBone;
        private static Material matBoneMarrow;
        private static Material matTendon;
        private static Material matCartilage;
        private static Material matDarkLumen;
        private static Material matSpinalCord;
        private static Material matArteryTip;
        private static Material matVeinTip;

        // Shared procedural anatomical stump meshes (unit-scaled, +Z outward)
        private static Mesh meshStumpCap;
        private static Mesh meshSubcutRing;
        private static Mesh meshTornClothCuff;
        private static Mesh meshBrokenBone;
        private static Mesh meshBoneMarrow;
        private static Mesh meshFleshTag;
        private static Mesh meshVesselNozzle;
        private static Mesh meshMuscleBundle;
        private static Mesh meshTracheaRinged;
        private static Mesh meshVertebra;

        public static void ResetSceneState()
        {
            for (int i = 0; i < activeStumps.Count; i++)
            {
                if (activeStumps[i] != null) UnityEngine.Object.Destroy(activeStumps[i]);
            }
            activeStumps.Clear();
            limbHitCounts.Clear();
            candidateScratch.Clear();
            descScratch.Clear();
            loseLimbDescScratch.Clear();
            preLostDescScratch.Clear();
            SeveredStumpBleederSystem.Instance?.ClearAll();
        }

        private static Quaternion SafeLookRotation(Vector3 forward, Vector3 preferredUp, Vector3 fallbackUp)
        {
            Vector3 fwd = forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.up;
            Vector3 up = preferredUp.sqrMagnitude > 1e-6f ? preferredUp.normalized : Vector3.forward;
            if (Mathf.Abs(Vector3.Dot(fwd, up)) > 0.92f)
            {
                up = fallbackUp.sqrMagnitude > 1e-6f ? fallbackUp.normalized : Vector3.right;
                if (Mathf.Abs(Vector3.Dot(fwd, up)) > 0.92f)
                {
                    up = Mathf.Abs(fwd.y) < 0.9f ? Vector3.up : Vector3.right;
                }
            }
            return ModCameraUtil.SafeLookRotation(fwd, up);
        }

        // =========================================================================
        //  PROCEDURAL TEXTURES (STRIATED MUSCLE, BLOOD-SOAKED CLOTH, SPLINTER BONE)
        // =========================================================================

        private static Texture2D BuildMuscleCrossSectionTexture()
        {
            const int size = 64;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Mod_TexStumpMuscle64",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            Color32[] px = new Color32[size * size];
            float invHalf = 2f / size;

            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) * invHalf - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) * invHalf - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);

                    // Radial fascicle bundles + organic Perlin marbling (epimysium / perimysium septa)
                    float n1 = Mathf.PerlinNoise(nx * 4.5f + 11.3f, ny * 4.5f + 7.1f);
                    float n2 = Mathf.PerlinNoise(nx * 11.0f + 3.7f, ny * 11.0f + 19.4f);
                    float septa = Mathf.Abs(Mathf.Sin(ang * 5.0f + n1 * 2.4f));
                    float fascicleLine = septa < 0.14f ? (1f - septa / 0.14f) : 0f;

                    // Deep wet striated crimson muscle tone (zero cartoonish yellow)
                    float cr = 0.28f + 0.17f * n1 - 0.08f * n2;
                    float cg = 0.016f + 0.018f * n1;
                    float cb = 0.022f + 0.018f * n1;

                    // Thin blood-stained pinkish-red connective fascia septa dividing muscle bundles
                    if (fascicleLine > 0.01f && r > 0.18f && r < 0.86f)
                    {
                        float f = fascicleLine * 0.36f * (0.6f + 0.4f * n2);
                        cr = Mathf.Lerp(cr, 0.56f, f);
                        cg = Mathf.Lerp(cg, 0.18f, f);
                        cb = Mathf.Lerp(cb, 0.20f, f);
                    }

                    // Blood-soaked dermal/subcutaneous border (deep dark crimson-rose, NO yellow fat tint)
                    if (r > 0.78f)
                    {
                        float rimT = Mathf.Clamp01((r - 0.78f) / 0.17f) * (0.65f + 0.35f * n2);
                        cr = Mathf.Lerp(cr, 0.38f, rimT * 0.65f);
                        cg = Mathf.Lerp(cg, 0.08f, rimT * 0.55f);
                        cb = Mathf.Lerp(cb, 0.09f, rimT * 0.55f);
                    }

                    // Dark clotted blood pooling toward central core & outer soaked border
                    if (r < 0.28f)
                    {
                        float coreT = Mathf.Clamp01(1f - r / 0.28f);
                        cr = Mathf.Lerp(cr, 0.09f, coreT * 0.82f);
                        cg = Mathf.Lerp(cg, 0.005f, coreT * 0.90f);
                        cb = Mathf.Lerp(cb, 0.008f, coreT * 0.90f);
                    }
                    else if (r > 0.93f)
                    {
                        float edgeT = Mathf.Clamp01((r - 0.93f) / 0.12f);
                        cr = Mathf.Lerp(cr, 0.12f, edgeT * 0.78f);
                        cg = Mathf.Lerp(cg, 0.012f, edgeT * 0.85f);
                        cb = Mathf.Lerp(cb, 0.015f, edgeT * 0.85f);
                    }

                    px[y * size + x] = new Color32(
                        (byte)(Mathf.Clamp01(cr) * 255f),
                        (byte)(Mathf.Clamp01(cg) * 255f),
                        (byte)(Mathf.Clamp01(cb) * 255f),
                        255);
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildTornClothTexture()
        {
            const int size = 64;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Mod_TexTornCloth64",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)(size - 1); // v=0 intact sleeve, v=1 ragged blood-soaked tear edge
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)(size - 1);
                    // Woven ripstop fabric cross-hatch + organic dirt/camouflage noise
                    float weave = (((x & 3) == 0) || ((y & 3) == 0)) ? 0.90f : 1.04f;
                    float n = Mathf.PerlinNoise(u * 8.0f + 2.1f, v * 8.0f + 5.7f);
                    float stain = Mathf.PerlinNoise(u * 5.2f + 14.2f, v * 4.6f + 9.8f);

                    // Dark olive-charcoal soaked uniform base
                    float cr = (0.14f + 0.07f * n) * weave;
                    float cg = (0.15f + 0.06f * n) * weave;
                    float cb = (0.11f + 0.04f * n) * weave;

                    // Heavy wet blood saturation increasing toward the torn lip (v -> 1)
                    float bloodMask = Mathf.Clamp01((v - 0.15f) * 1.15f + (stain - 0.45f) * 0.65f);
                    cr = Mathf.Lerp(cr, 0.22f + 0.06f * stain, bloodMask * 0.88f);
                    cg = Mathf.Lerp(cg, 0.015f, bloodMask * 0.92f);
                    cb = Mathf.Lerp(cb, 0.018f, bloodMask * 0.92f);

                    px[y * size + x] = new Color32(
                        (byte)(Mathf.Clamp01(cr) * 255f),
                        (byte)(Mathf.Clamp01(cg) * 255f),
                        (byte)(Mathf.Clamp01(cb) * 255f),
                        255);
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildSplinterBoneTexture()
        {
            const int size = 64;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Mod_TexSplinterBone64",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)(size - 1); // v=0 blood-coated base near flesh, v=1 ivory splinter tip
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)(size - 1);
                    float grain = Mathf.PerlinNoise(u * 14.0f + 4.0f, v * 3.5f + 1.5f);
                    float crack = Mathf.PerlinNoise(u * 22.0f + 9.2f, v * 6.0f + 12.1f);

                    // Cool natural cortical bone (muted grey-ivory, zero yellow ochre)
                    float cr = 0.78f - 0.09f * grain;
                    float cg = 0.74f - 0.09f * grain;
                    float cb = 0.72f - 0.09f * grain;

                    // Fine longitudinal fracture cracks stained with blood
                    if (crack > 0.74f)
                    {
                        float ck = Mathf.Clamp01((crack - 0.74f) / 0.16f);
                        cr = Mathf.Lerp(cr, 0.32f, ck * 0.75f);
                        cg = Mathf.Lerp(cg, 0.06f, ck * 0.85f);
                        cb = Mathf.Lerp(cb, 0.05f, ck * 0.85f);
                    }

                    // Blood film coating base of bone emerging from torn muscle (v < 0.42)
                    if (v < 0.44f)
                    {
                        float baseBlood = Mathf.Clamp01(1f - v / (0.34f + 0.14f * grain));
                        cr = Mathf.Lerp(cr, 0.34f, baseBlood * 0.82f);
                        cg = Mathf.Lerp(cg, 0.025f, baseBlood * 0.90f);
                        cb = Mathf.Lerp(cb, 0.025f, baseBlood * 0.90f);
                    }

                    px[y * size + x] = new Color32(
                        (byte)(Mathf.Clamp01(cr) * 255f),
                        (byte)(Mathf.Clamp01(cg) * 255f),
                        (byte)(Mathf.Clamp01(cb) * 255f),
                        255);
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        public static void WarmupAssets()
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;
            EnsureStumpAssets();
        }

        public static void ClearCaches()
        {
            ReleaseSharedAssets();
        }

        public static void ReleaseSharedAssets()
        {
            DestroyObject(ref matStumpFlesh);
            DestroyObject(ref matDeepMuscle);
            DestroyObject(ref matStumpCore);
            DestroyObject(ref matSubcutFat);
            DestroyObject(ref matTornCloth);
            DestroyObject(ref matStumpBone);
            DestroyObject(ref matBoneMarrow);
            DestroyObject(ref matTendon);
            DestroyObject(ref matCartilage);
            DestroyObject(ref matDarkLumen);
            DestroyObject(ref matSpinalCord);
            DestroyObject(ref matArteryTip);
            DestroyObject(ref matVeinTip);

            DestroyObject(ref texStumpMuscle);
            DestroyObject(ref texTornCloth);
            DestroyObject(ref texSplinterBone);

            DestroyObject(ref meshStumpCap);
            DestroyObject(ref meshSubcutRing);
            DestroyObject(ref meshTornClothCuff);
            DestroyObject(ref meshBrokenBone);
            DestroyObject(ref meshBoneMarrow);
            DestroyObject(ref meshFleshTag);
            DestroyObject(ref meshVesselNozzle);
            DestroyObject(ref meshMuscleBundle);
            DestroyObject(ref meshTracheaRinged);
            DestroyObject(ref meshVertebra);
        }

        private static void DestroyObject<T>(ref T obj) where T : UnityEngine.Object
        {
            if (obj != null)
            {
                UnityEngine.Object.Destroy(obj);
                obj = null;
            }
        }

        private static void EnsureStumpAssets()
        {
            if (texStumpMuscle != null && texTornCloth != null && texSplinterBone != null
                && matStumpFlesh != null && matDeepMuscle != null && matStumpCore != null && matSubcutFat != null
                && matTornCloth != null && matStumpBone != null && matBoneMarrow != null
                && matTendon != null && matCartilage != null && matDarkLumen != null && matSpinalCord != null
                && matArteryTip != null && matVeinTip != null
                && meshStumpCap != null && meshSubcutRing != null && meshTornClothCuff != null
                && meshBrokenBone != null && meshBoneMarrow != null && meshFleshTag != null && meshVesselNozzle != null
                && meshMuscleBundle != null && meshTracheaRinged != null && meshVertebra != null)
                return;

            Shader std = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            if (std == null) return;

            if (texStumpMuscle == null) texStumpMuscle = BuildMuscleCrossSectionTexture();
            if (texTornCloth == null) texTornCloth = BuildTornClothTexture();
            if (texSplinterBone == null) texSplinterBone = BuildSplinterBoneTexture();

            if (matStumpFlesh == null)
            {
                matStumpFlesh = new Material(std)
                {
                    name = "Mod_SeveredStumpFlesh",
                    color = Color.white,
                    mainTexture = texStumpMuscle,
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matStumpFlesh.HasProperty("_Glossiness")) matStumpFlesh.SetFloat("_Glossiness", 0.84f);
                if (matStumpFlesh.HasProperty("_Metallic")) matStumpFlesh.SetFloat("_Metallic", 0.03f);
            }

            if (matDeepMuscle == null)
            {
                matDeepMuscle = new Material(std)
                {
                    name = "Mod_SeveredDeepMuscle",
                    color = new Color(0.68f, 0.55f, 0.58f),
                    mainTexture = texStumpMuscle,
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matDeepMuscle.HasProperty("_Glossiness")) matDeepMuscle.SetFloat("_Glossiness", 0.86f);
                if (matDeepMuscle.HasProperty("_Metallic")) matDeepMuscle.SetFloat("_Metallic", 0.04f);
            }

            if (matStumpCore == null)
            {
                matStumpCore = new Material(std)
                {
                    name = "Mod_SeveredStumpCavity",
                    color = new Color(0.08f, 0.006f, 0.009f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matStumpCore.HasProperty("_Glossiness")) matStumpCore.SetFloat("_Glossiness", 0.78f);
            }

            if (matSubcutFat == null)
            {
                // Blood-soaked torn dermal/subcutaneous collar (deep crimson-rose, ZERO yellow)
                matSubcutFat = new Material(std)
                {
                    name = "Mod_SeveredDermalRim",
                    color = new Color(0.38f, 0.075f, 0.085f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matSubcutFat.HasProperty("_Glossiness")) matSubcutFat.SetFloat("_Glossiness", 0.68f);
                if (matSubcutFat.HasProperty("_Metallic")) matSubcutFat.SetFloat("_Metallic", 0.0f);
            }

            if (matTornCloth == null)
            {
                matTornCloth = new Material(std)
                {
                    name = "Mod_SeveredTornCloth",
                    color = Color.white,
                    mainTexture = texTornCloth,
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matTornCloth.HasProperty("_Glossiness")) matTornCloth.SetFloat("_Glossiness", 0.34f);
                if (matTornCloth.HasProperty("_Metallic")) matTornCloth.SetFloat("_Metallic", 0.0f);
            }

            if (matStumpBone == null)
            {
                matStumpBone = new Material(std)
                {
                    name = "Mod_SeveredBrokenBone",
                    color = Color.white,
                    mainTexture = texSplinterBone,
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matStumpBone.HasProperty("_Glossiness")) matStumpBone.SetFloat("_Glossiness", 0.40f);
                if (matStumpBone.HasProperty("_Metallic")) matStumpBone.SetFloat("_Metallic", 0.0f);
            }

            if (matBoneMarrow == null)
            {
                matBoneMarrow = new Material(std)
                {
                    name = "Mod_SeveredBoneMarrow",
                    color = new Color(0.18f, 0.012f, 0.018f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matBoneMarrow.HasProperty("_Glossiness")) matBoneMarrow.SetFloat("_Glossiness", 0.74f);
            }

            if (matTendon == null)
            {
                // Wet blood-tinted fibrous tendon (muted rose-white, zero yellow)
                matTendon = new Material(std)
                {
                    name = "Mod_SeveredTendon",
                    color = new Color(0.60f, 0.34f, 0.36f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matTendon.HasProperty("_Glossiness")) matTendon.SetFloat("_Glossiness", 0.62f);
            }

            if (matCartilage == null)
            {
                // Tracheal cartilage rings (cool grey-pink stained with blood)
                matCartilage = new Material(std)
                {
                    name = "Mod_SeveredTracheaCartilage",
                    color = new Color(0.58f, 0.40f, 0.42f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matCartilage.HasProperty("_Glossiness")) matCartilage.SetFloat("_Glossiness", 0.66f);
            }

            if (matDarkLumen == null)
            {
                matDarkLumen = new Material(std)
                {
                    name = "Mod_SeveredAirwayLumen",
                    color = new Color(0.035f, 0.004f, 0.006f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matDarkLumen.HasProperty("_Glossiness")) matDarkLumen.SetFloat("_Glossiness", 0.45f);
            }

            if (matSpinalCord == null)
            {
                matSpinalCord = new Material(std)
                {
                    name = "Mod_SeveredSpinalCord",
                    color = new Color(0.74f, 0.62f, 0.64f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matSpinalCord.HasProperty("_Glossiness")) matSpinalCord.SetFloat("_Glossiness", 0.72f);
            }

            if (matArteryTip == null)
            {
                matArteryTip = new Material(std)
                {
                    name = "Mod_SeveredArteryTip",
                    color = new Color(0.64f, 0.020f, 0.026f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matArteryTip.HasProperty("_Glossiness")) matArteryTip.SetFloat("_Glossiness", 0.90f);
            }

            if (matVeinTip == null)
            {
                matVeinTip = new Material(std)
                {
                    name = "Mod_SeveredVeinTip",
                    color = new Color(0.15f, 0.012f, 0.048f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matVeinTip.HasProperty("_Glossiness")) matVeinTip.SetFloat("_Glossiness", 0.82f);
            }

            if (meshStumpCap == null) meshStumpCap = BuildUnitStumpCapMesh();
            if (meshSubcutRing == null) meshSubcutRing = BuildUnitSubcutRingMesh();
            if (meshTornClothCuff == null) meshTornClothCuff = BuildUnitTornClothCuffMesh();
            if (meshBrokenBone == null) meshBrokenBone = BuildUnitBrokenBoneMesh();
            if (meshBoneMarrow == null) meshBoneMarrow = BuildUnitMarrowCoreMesh();
            if (meshFleshTag == null) meshFleshTag = BuildUnitFleshTagMesh();
            if (meshVesselNozzle == null) meshVesselNozzle = BuildUnitVesselNozzleMesh();
            if (meshMuscleBundle == null) meshMuscleBundle = BuildUnitMuscleBundleMesh();
            if (meshTracheaRinged == null) meshTracheaRinged = BuildUnitTracheaMesh();
            if (meshVertebra == null) meshVertebra = BuildUnitVertebraMesh();
        }

        // =========================================================================
        //  PROCEDURAL MULTI-LAYER ANATOMICAL STUMP MESHES (WITH FULL UV MAPPING)
        // =========================================================================

        /// <summary>
        /// Jagged wet striated muscle cross-section stump cap (unit XY radius = 1.0, z = -0.36..+0.22 along +Z),
        /// with planar radial UVs so texStumpMuscle maps fascicles, fascia septa, and adipose rim accurately.
        /// </summary>
        private static Mesh BuildUnitStumpCapMesh()
        {
            const int segs = 16;
            var verts = new List<Vector3>(segs * 3 + 2);
            var norms = new List<Vector3>(segs * 3 + 2);
            var uvs = new List<Vector2>(segs * 3 + 2);
            var tris = new List<int>(segs * 24);

            // Center vertex (0)
            verts.Add(new Vector3(0f, 0f, 0.10f));
            norms.Add(Vector3.forward);
            uvs.Add(new Vector2(0.5f, 0.5f));

            // Mid muscle ring (1..segs) for organic bumpy cross-section relief
            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                float midZ = 0.13f + 0.07f * Mathf.PerlinNoise(cx * 3.4f + 2.2f, sy * 3.4f + 6.4f);
                verts.Add(new Vector3(cx * 0.52f, sy * 0.52f, midZ));
                norms.Add(new Vector3(cx * 0.22f, sy * 0.22f, 0.97f).normalized);
                uvs.Add(new Vector2(0.5f + cx * 0.26f, 0.5f + sy * 0.26f));
            }

            // Front ragged lip ring (segs+1..2*segs)
            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                float jag = 0.88f + 0.22f * Mathf.PerlinNoise(cx * 2.6f + 5.1f, sy * 2.6f + 2.7f);
                float zJag = 0.12f + 0.14f * Mathf.PerlinNoise(cx * 3.3f + 1.3f, sy * 3.3f - 4.2f);
                verts.Add(new Vector3(cx * jag, sy * jag, zJag));
                norms.Add(new Vector3(cx * 0.48f, sy * 0.48f, 0.87f).normalized);
                uvs.Add(new Vector2(0.5f + cx * 0.46f, 0.5f + sy * 0.46f));
            }

            // Back sleeve tucked into host limb (2*segs+1..3*segs)
            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                verts.Add(new Vector3(cx * 0.96f, sy * 0.96f, -0.36f));
                norms.Add(new Vector3(cx, sy, -0.15f).normalized);
                uvs.Add(new Vector2(0.5f + cx * 0.49f, 0.5f + sy * 0.49f));
            }

            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                int m0 = 1 + i;
                int m1 = 1 + next;
                int f0 = 1 + segs + i;
                int f1 = 1 + segs + next;
                int b0 = 1 + segs * 2 + i;
                int b1 = 1 + segs * 2 + next;

                // Inner face
                tris.Add(0); tris.Add(m0); tris.Add(m1);
                // Outer cross-section ring
                tris.Add(m0); tris.Add(f0); tris.Add(f1);
                tris.Add(m0); tris.Add(f1); tris.Add(m1);
                // Side torn cuff (double-sided for lip overhang)
                tris.Add(b0); tris.Add(b1); tris.Add(f0);
                tris.Add(b1); tris.Add(f1); tris.Add(f0);
                tris.Add(b0); tris.Add(f0); tris.Add(b1);
                tris.Add(b1); tris.Add(f0); tris.Add(f1);
            }

            Mesh m = new Mesh { name = "ModSeveredStumpCapMesh", hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Thin ragged subcutaneous fat/dermal collar ring framing the muscle cross-section.
        /// </summary>
        private static Mesh BuildUnitSubcutRingMesh()
        {
            const int segs = 14;
            var verts = new List<Vector3>(segs * 2);
            var norms = new List<Vector3>(segs * 2);
            var uvs = new List<Vector2>(segs * 2);
            var tris = new List<int>(segs * 12);

            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                float n = Mathf.PerlinNoise(cx * 3.8f + 4.4f, sy * 3.8f + 9.1f);
                float rIn = 0.80f + 0.08f * n;
                float rOut = 1.03f + 0.09f * n;
                float zOff = 0.14f + 0.09f * n;

                verts.Add(new Vector3(cx * rIn, sy * rIn, zOff + 0.02f));
                norms.Add(new Vector3(cx * 0.25f, sy * 0.25f, 0.96f).normalized);
                uvs.Add(new Vector2(i / (float)segs, 0f));

                verts.Add(new Vector3(cx * rOut, sy * rOut, zOff - 0.06f));
                norms.Add(new Vector3(cx * 0.72f, sy * 0.72f, 0.69f).normalized);
                uvs.Add(new Vector2(i / (float)segs, 1f));
            }

            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                int a0 = i * 2;
                int a1 = i * 2 + 1;
                int b0 = next * 2;
                int b1 = next * 2 + 1;

                tris.Add(a0); tris.Add(a1); tris.Add(b1);
                tris.Add(a0); tris.Add(b1); tris.Add(b0);
                // Double-sided rim visibility
                tris.Add(a0); tris.Add(b1); tris.Add(a1);
                tris.Add(a0); tris.Add(b0); tris.Add(b1);
            }

            Mesh m = new Mesh { name = "ModSubcutRingMesh", hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Ragged torn blood-soaked uniform cloth sleeve wrapping around the limb edge (z = -0.62 .. +0.34)
        /// with irregular jagged hanging cloth flaps so the amputation never looks like a clean plastic cut.
        /// </summary>
        private static Mesh BuildUnitTornClothCuffMesh()
        {
            const int segs = 16;
            var verts = new List<Vector3>(segs * 2);
            var norms = new List<Vector3>(segs * 2);
            var uvs = new List<Vector2>(segs * 2);
            var tris = new List<int>(segs * 12);

            for (int i = 0; i < segs; i++)
            {
                float u = i / (float)segs;
                float ang = u * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);

                // Back ring snug around intact limb
                verts.Add(new Vector3(cx * 1.03f, sy * 1.03f, -0.60f));
                norms.Add(new Vector3(cx, sy, 0f));
                uvs.Add(new Vector2(u * 2f, 0f));

                // Front ragged torn cloth edge with flared flaps
                float jag = Mathf.PerlinNoise(cx * 4.1f + 8.3f, sy * 4.1f + 1.9f);
                float spike = (i & 1) == 0 ? 0.16f : -0.08f;
                float zTip = 0.08f + 0.24f * jag + spike;
                float rTip = 1.08f + 0.15f * jag + (spike > 0f ? 0.05f : -0.02f);
                verts.Add(new Vector3(cx * rTip, sy * rTip, zTip));
                norms.Add(new Vector3(cx * 0.92f, sy * 0.92f, 0.39f).normalized);
                uvs.Add(new Vector2(u * 2f, 1f));
            }

            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                int b0 = i * 2;
                int f0 = i * 2 + 1;
                int b1 = next * 2;
                int f1 = next * 2 + 1;

                // Outer face
                tris.Add(b0); tris.Add(b1); tris.Add(f0);
                tris.Add(b1); tris.Add(f1); tris.Add(f0);
                // Inner face so flared torn cloth flaps never vanish from inside
                tris.Add(b0); tris.Add(f0); tris.Add(b1);
                tris.Add(b1); tris.Add(f0); tris.Add(f1);
            }

            Mesh m = new Mesh { name = "ModTornClothCuffMesh", hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Jagged splintered cortical bone shaft (unit XY radius = 1.0, z = -0.10 .. ~1.12) with cylindrical UVs.
        /// </summary>
        private static Mesh BuildUnitBrokenBoneMesh()
        {
            const int segs = 10;
            var verts = new List<Vector3>(segs * 2 + 1);
            var norms = new List<Vector3>(segs * 2 + 1);
            var uvs = new List<Vector2>(segs * 2 + 1);
            var tris = new List<int>(segs * 12);

            for (int i = 0; i < segs; i++)
            {
                float u = i / (float)segs;
                float ang = u * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                verts.Add(new Vector3(cx, sy, -0.10f));
                norms.Add(new Vector3(cx, sy, 0f));
                uvs.Add(new Vector2(u, 0f));
            }
            for (int i = 0; i < segs; i++)
            {
                float u = i / (float)segs;
                float ang = u * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                // Oblique snapped diaphysis with sharp splinters
                float tipZ = 0.70f + 0.36f * Mathf.Clamp01(0.5f + 0.5f * cx) + 0.16f * ((i & 1) == 0 ? 1f : -0.45f);
                float tipR = 0.85f + 0.12f * ((i & 1) == 0 ? 1f : -1f);
                verts.Add(new Vector3(cx * tipR, sy * tipR, tipZ));
                norms.Add(new Vector3(cx * 0.88f, sy * 0.88f, 0.46f).normalized);
                uvs.Add(new Vector2(u, 1f));
            }

            int tipCenter = verts.Count;
            verts.Add(new Vector3(0f, 0f, 0.72f));
            norms.Add(Vector3.forward);
            uvs.Add(new Vector2(0.5f, 0.95f));

            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                int b0 = i;
                int b1 = next;
                int t0 = segs + i;
                int t1 = segs + next;

                tris.Add(b0); tris.Add(b1); tris.Add(t0);
                tris.Add(b1); tris.Add(t1); tris.Add(t0);
                tris.Add(tipCenter); tris.Add(t0); tris.Add(t1);
            }

            Mesh m = new Mesh { name = "ModBrokenBoneCapMesh", hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Dark crimson medullary marrow core nestled inside the snapped cortical bone tip.
        /// </summary>
        private static Mesh BuildUnitMarrowCoreMesh()
        {
            const int segs = 8;
            var verts = new List<Vector3>(segs + 1);
            var norms = new List<Vector3>(segs + 1);
            var tris = new List<int>(segs * 3);

            verts.Add(new Vector3(0f, 0f, 0.82f));
            norms.Add(Vector3.forward);
            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                verts.Add(new Vector3(cx * 0.52f, sy * 0.52f, 0.78f + 0.14f * Mathf.Clamp01(0.5f + 0.5f * cx)));
                norms.Add(new Vector3(cx * 0.25f, sy * 0.25f, 0.96f).normalized);
            }
            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                tris.Add(0); tris.Add(1 + i); tris.Add(1 + next);
            }

            Mesh m = new Mesh { name = "ModBoneMarrowMesh", hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Tapered irregular dangling strip of torn muscle / tendon hanging beyond the stump rim (+Z).
        /// </summary>
        private static Mesh BuildUnitFleshTagMesh()
        {
            var verts = new Vector3[]
            {
                new Vector3(-0.34f, -0.14f, 0.00f),
                new Vector3( 0.34f, -0.14f, 0.00f),
                new Vector3( 0.24f,  0.14f, 0.04f),
                new Vector3(-0.24f,  0.14f, 0.04f),
                new Vector3(-0.18f, -0.12f, 0.55f),
                new Vector3( 0.20f, -0.08f, 0.58f),
                new Vector3( 0.12f,  0.09f, 0.60f),
                new Vector3(-0.14f,  0.08f, 0.56f),
                new Vector3( 0.02f, -0.05f, 1.00f)
            };
            var uvs = new Vector2[]
            {
                new Vector2(0.2f, 0.2f), new Vector2(0.8f, 0.2f),
                new Vector2(0.7f, 0.4f), new Vector2(0.3f, 0.4f),
                new Vector2(0.3f, 0.6f), new Vector2(0.7f, 0.6f),
                new Vector2(0.6f, 0.8f), new Vector2(0.4f, 0.8f),
                new Vector2(0.5f, 0.95f)
            };
            var tris = new int[]
            {
                // Base to mid
                0, 1, 5,  0, 5, 4,
                1, 2, 6,  1, 6, 5,
                2, 3, 7,  2, 7, 6,
                3, 0, 4,  3, 4, 7,
                // Mid to ragged tip
                4, 5, 8,
                5, 6, 8,
                6, 7, 8,
                7, 4, 8
            };

            Mesh m = new Mesh { name = "ModFleshTagMesh", hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Short protruding severed blood vessel nozzle (artery / vein) with open beveled end.
        /// </summary>
        private static Mesh BuildUnitVesselNozzleMesh()
        {
            const int segs = 6;
            var verts = new List<Vector3>(segs * 2);
            var norms = new List<Vector3>(segs * 2);
            var tris = new List<int>(segs * 12);

            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                verts.Add(new Vector3(cx, sy, 0f));
                norms.Add(new Vector3(cx, sy, 0f));
                verts.Add(new Vector3(cx * 0.88f, sy * 0.88f, 0.88f + 0.18f * cx));
                norms.Add(new Vector3(cx * 0.9f, sy * 0.9f, 0.44f).normalized);
            }

            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                int b0 = i * 2;
                int t0 = i * 2 + 1;
                int b1 = next * 2;
                int t1 = next * 2 + 1;

                // Outer + inner lumen wall
                tris.Add(b0); tris.Add(b1); tris.Add(t0);
                tris.Add(b1); tris.Add(t1); tris.Add(t0);
                tris.Add(b0); tris.Add(t0); tris.Add(b1);
                tris.Add(b1); tris.Add(t0); tris.Add(t1);
            }

            Mesh m = new Mesh { name = "ModVesselNozzleMesh", hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Organic protruding torn muscle belly bundle (unit XY radius ~1.0, Z = -0.18..+1.0)
        /// so amputations have real 3D meat volume and uneven anatomical muscle depth instead of a flat cap.
        /// </summary>
        private static Mesh BuildUnitMuscleBundleMesh()
        {
            const int segs = 10;
            var verts = new List<Vector3>(segs * 3 + 1);
            var uvs = new List<Vector2>(segs * 3 + 1);
            var tris = new List<int>(segs * 15);

            // Base ring tucked inside stump (0..segs-1)
            for (int i = 0; i < segs; i++)
            {
                float u = i / (float)segs;
                float ang = u * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                verts.Add(new Vector3(cx * 0.94f, sy * 0.88f, -0.18f));
                uvs.Add(new Vector2(0.5f + cx * 0.44f, 0.5f + sy * 0.44f));
            }
            // Mid bulged muscle belly ring (segs..2*segs-1)
            for (int i = 0; i < segs; i++)
            {
                float u = i / (float)segs;
                float ang = u * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                float n = Mathf.PerlinNoise(cx * 3.1f + 6.2f, sy * 3.1f + 3.8f);
                float rad = 0.96f + 0.16f * n;
                verts.Add(new Vector3(cx * rad, sy * rad * 0.92f, 0.42f + 0.14f * n));
                uvs.Add(new Vector2(0.5f + cx * 0.36f, 0.5f + sy * 0.36f));
            }
            // Jagged torn tip ring (2*segs..3*segs-1)
            for (int i = 0; i < segs; i++)
            {
                float u = i / (float)segs;
                float ang = u * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                float n = Mathf.PerlinNoise(cx * 4.7f + 1.4f, sy * 4.7f + 8.9f);
                float rad = 0.54f + 0.24f * n;
                float zTip = 0.78f + 0.28f * n + ((i & 1) == 0 ? 0.08f : -0.06f);
                verts.Add(new Vector3(cx * rad, sy * rad * 0.90f, zTip));
                uvs.Add(new Vector2(0.5f + cx * 0.22f, 0.5f + sy * 0.22f));
            }
            int centerIdx = verts.Count;
            verts.Add(new Vector3(0.04f, -0.02f, 0.92f));
            uvs.Add(new Vector2(0.5f, 0.5f));

            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                int b0 = i, b1 = next;
                int m0 = segs + i, m1 = segs + next;
                int t0 = segs * 2 + i, t1 = segs * 2 + next;

                tris.Add(b0); tris.Add(b1); tris.Add(m0);
                tris.Add(b1); tris.Add(m1); tris.Add(m0);
                tris.Add(m0); tris.Add(m1); tris.Add(t0);
                tris.Add(m1); tris.Add(t1); tris.Add(t0);
                tris.Add(centerIdx); tris.Add(t0); tris.Add(t1);
            }

            Mesh m = new Mesh { name = "ModMuscleBundleMesh", hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Corrugated ringed hyaline-cartilage trachea airway tube (open hollow bore along +Z).
        /// </summary>
        private static Mesh BuildUnitTracheaMesh()
        {
            const int segs = 12;
            const int rings = 7;
            var verts = new List<Vector3>(segs * rings);
            var tris = new List<int>(segs * (rings - 1) * 12);

            for (int r = 0; r < rings; r++)
            {
                float t = r / (float)(rings - 1);
                float z = t * 1.0f;
                // Alternating cartilage ring ridges & annular ligaments
                float rad = (r & 1) == 0 ? 1.06f : 0.84f;
                for (int i = 0; i < segs; i++)
                {
                    float ang = (i / (float)segs) * 6.2831853f;
                    verts.Add(new Vector3(Mathf.Cos(ang) * rad, Mathf.Sin(ang) * rad * 0.92f, z));
                }
            }

            for (int r = 0; r < rings - 1; r++)
            {
                int row0 = r * segs;
                int row1 = (r + 1) * segs;
                for (int i = 0; i < segs; i++)
                {
                    int next = (i + 1) % segs;
                    int a0 = row0 + i, a1 = row0 + next;
                    int b0 = row1 + i, b1 = row1 + next;
                    // Outer + inner bore visibility
                    tris.Add(a0); tris.Add(a1); tris.Add(b0);
                    tris.Add(a1); tris.Add(b1); tris.Add(b0);
                    tris.Add(a0); tris.Add(b0); tris.Add(a1);
                    tris.Add(a1); tris.Add(b0); tris.Add(b1);
                }
            }

            Mesh m = new Mesh { name = "ModTracheaRingedMesh", hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Anatomical cervical vertebra cross-section (vertebral body + transverse &amp; spinous processes) along +Z.
        /// </summary>
        private static Mesh BuildUnitVertebraMesh()
        {
            const int segs = 12;
            var verts = new List<Vector3>(segs * 2 + 1);
            var uvs = new List<Vector2>(segs * 2 + 1);
            var tris = new List<int>(segs * 9);

            for (int ring = 0; ring < 2; ring++)
            {
                float z = ring == 0 ? -0.15f : 0.95f;
                for (int i = 0; i < segs; i++)
                {
                    float u = i / (float)segs;
                    float ang = u * 6.2831853f;
                    float cx = Mathf.Cos(ang);
                    float sy = Mathf.Sin(ang);
                    // Vertebral body anteriorly (+Y), transverse processes laterally (+/-X), spinous process posteriorly (-Y)
                    float rad = 0.82f;
                    if (sy < -0.75f) rad = 1.48f; // spinous process spike
                    else if (Mathf.Abs(cx) > 0.80f && sy < 0.25f) rad = 1.24f; // transverse processes
                    else if (sy > 0.35f) rad = 0.96f; // vertebral body
                    float zJag = ring == 1 ? (z + 0.14f * ((i & 1) == 0 ? 1f : -0.5f)) : z;
                    verts.Add(new Vector3(cx * rad, sy * rad, zJag));
                    uvs.Add(new Vector2(u, ring));
                }
            }
            int tipC = verts.Count;
            verts.Add(new Vector3(0f, 0.10f, 0.88f));
            uvs.Add(new Vector2(0.5f, 0.95f));

            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                int b0 = i, b1 = next;
                int t0 = segs + i, t1 = segs + next;
                tris.Add(b0); tris.Add(b1); tris.Add(t0);
                tris.Add(b1); tris.Add(t1); tris.Add(t0);
                tris.Add(tipC); tris.Add(t0); tris.Add(t1);
            }

            Mesh m = new Mesh { name = "ModCervicalVertebraMesh", hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        private static void AddStumpSubPart(Transform parent, string name, Vector3 localPos, Quaternion localRot, Vector3 localScale, Mesh mesh, Material mat)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
        }

        private static void SpawnSeveredStump(HitZone hostZone, Vector3 cutWorld, Vector3 outwardDir, BodyRegion severedRegion, bool isProximalSide)
        {
            if (hostZone == null) return;
            EnsureStumpAssets();
            if (matStumpFlesh == null || matStumpCore == null || matStumpBone == null
                || meshStumpCap == null || meshBrokenBone == null) return;

            for (int i = activeStumps.Count - 1; i >= 0; i--)
            {
                if (activeStumps[i] == null) activeStumps.RemoveAt(i);
            }
            while (activeStumps.Count >= MaxGlobalStumps)
            {
                GameObject oldest = activeStumps[0];
                activeStumps.RemoveAt(0);
                if (oldest != null) UnityEngine.Object.Destroy(oldest);
            }

            Vector3 dir = outwardDir.sqrMagnitude > 1e-6f ? outwardDir.normalized : hostZone.transform.up;
            Quaternion rot = SafeLookRotation(dir, hostZone.transform.forward, hostZone.transform.right);

            float stumpRadius;
            float boneRadius;
            float boneLen;
            bool dualBone = false;
            bool hasClothCuff = true;
            int fleshTagCount = 3;

            switch (severedRegion)
            {
                case BodyRegion.Thigh:
                    stumpRadius = 0.084f;
                    boneRadius = 0.016f;
                    boneLen = 0.036f;
                    break;
                case BodyRegion.Shin: // "Half leg" below knee — Tibia + Fibula + heavy torn trouser cuff!
                    stumpRadius = 0.058f;
                    boneRadius = 0.011f;
                    boneLen = 0.032f;
                    dualBone = true;
                    break;
                case BodyRegion.UpperArm:
                    stumpRadius = 0.060f;
                    boneRadius = 0.0125f;
                    boneLen = 0.030f;
                    break;
                case BodyRegion.Forearm: // "Half arm" below elbow — Radius + Ulna!
                    stumpRadius = 0.045f;
                    boneRadius = 0.0088f;
                    boneLen = 0.027f;
                    dualBone = true;
                    break;
                case BodyRegion.Head:
                    stumpRadius = isProximalSide ? 0.074f : 0.080f;
                    boneRadius = 0.017f;
                    boneLen = 0.030f;
                    hasClothCuff = isProximalSide; // Uniform collar on neck, deep blood-soaked skin rim on severed head
                    fleshTagCount = 5;
                    break;
                default: // Hand / Foot
                    stumpRadius = 0.040f;
                    boneRadius = 0.0085f;
                    boneLen = 0.022f;
                    fleshTagCount = 3;
                    break;
            }

            GameObject root = new GameObject(isProximalSide ? "ModSeveredStump_Prox" : "ModSeveredStump_Dist");
            root.transform.SetParent(hostZone.transform, worldPositionStays: true);
            root.transform.SetPositionAndRotation(cutWorld, rot);

            // Normalize scale against hostZone lossyScale so anatomical dimensions stay true in meters
            Vector3 pScale = hostZone.transform.lossyScale;
            root.transform.localScale = new Vector3(
                1f / Mathf.Max(0.05f, Mathf.Abs(pScale.x)),
                1f / Mathf.Max(0.05f, Mathf.Abs(pScale.y)),
                1f / Mathf.Max(0.05f, Mathf.Abs(pScale.z)));

            float rollSeed = ((hostZone.GetInstanceID() * 37) & 255) * 1.41f + (isProximalSide ? 18f : 193f);

            // Layer 1: Wide torn cloth cuff overlapping deep into the sleeve/trouser hem so zero hollow backface gap is visible!
            if (hasClothCuff && meshTornClothCuff != null && matTornCloth != null)
            {
                AddStumpSubPart(root.transform, "Stump_ClothCuff",
                    new Vector3(0f, 0f, -stumpRadius * 0.22f),
                    Quaternion.Euler(0f, 0f, rollSeed),
                    new Vector3(stumpRadius * 1.32f, stumpRadius * 1.32f, stumpRadius * 1.55f),
                    meshTornClothCuff, matTornCloth);
            }

            // Layer 2: Blood-soaked dermal / subcutaneous collar framing the muscle cross-section (ZERO yellow)
            if (meshSubcutRing != null && matSubcutFat != null)
            {
                AddStumpSubPart(root.transform, "Stump_DermalRim",
                    new Vector3(0f, 0f, -stumpRadius * 0.04f),
                    Quaternion.Euler(0f, 0f, rollSeed * 0.7f),
                    new Vector3(stumpRadius * 1.18f, stumpRadius * 1.18f, stumpRadius * 1.08f),
                    meshSubcutRing, matSubcutFat);
            }

            // Layer 3: Wet striated muscle cross-section cap (sealed wide to prevent any see-through interior)
            AddStumpSubPart(root.transform, "Stump_MuscleCap",
                new Vector3(0f, 0f, -stumpRadius * 0.02f),
                Quaternion.Euler(0f, 0f, rollSeed * 1.3f),
                new Vector3(stumpRadius * 1.16f, stumpRadius * 1.16f, stumpRadius * 1.05f),
                meshStumpCap, matStumpFlesh);

            // Layer 4: Dark deep fascial/blood cavity
            AddStumpSubPart(root.transform, "Stump_DeepCore",
                new Vector3(0f, 0f, stumpRadius * 0.14f),
                Quaternion.identity,
                new Vector3(stumpRadius * 0.54f, stumpRadius * 0.54f, stumpRadius * 0.44f),
                meshStumpCap, matStumpCore);

            // Layer 4.5: Distinct 3D protruding anatomical muscle bellies (breaks up flat silhouette!)
            if (meshMuscleBundle != null)
            {
                int bundleCount = severedRegion == BodyRegion.Head ? 4 : 4;
                for (int b = 0; b < bundleCount; b++)
                {
                    float ang = (b / (float)bundleCount) * 6.2831853f + (severedRegion == BodyRegion.Head ? 0.78f : (rollSeed * 0.02f));
                    float radOff = stumpRadius * (severedRegion == BodyRegion.Head ? 0.52f : 0.46f);
                    float bRad = stumpRadius * (0.34f + 0.08f * (b & 1));
                    float bLen = stumpRadius * (0.36f + 0.16f * ((b + 1) % 3) * 0.5f);
                    AddStumpSubPart(root.transform, "Stump_MuscleBundle_" + b,
                        new Vector3(Mathf.Cos(ang) * radOff, Mathf.Sin(ang) * radOff, stumpRadius * 0.04f),
                        Quaternion.Euler((b - 1.5f) * 6f, (b & 1) == 0 ? 7f : -7f, ang * 57.29578f),
                        new Vector3(bRad, bRad * 0.84f, bLen),
                        meshMuscleBundle, (b & 1) == 0 ? matStumpFlesh : (matDeepMuscle ?? matStumpFlesh));
                }
            }

            // Layer 5: Region-specific deep internal anatomy!
            if (severedRegion == BodyRegion.Head)
            {
                // FULL NECK ANATOMY: Cervical vertebra + spinal cord + corrugated ringed trachea + esophagus + bilateral carotid/jugular!
                if (meshVertebra != null)
                {
                    Vector3 vertPos = new Vector3(0f, -stumpRadius * 0.24f, stumpRadius * 0.08f);
                    Vector3 vertScale = new Vector3(boneRadius * 1.15f, boneRadius * 1.15f, boneLen * 1.05f);
                    AddStumpSubPart(root.transform, "Stump_CervicalVertebra", vertPos, Quaternion.Euler(4f, 0f, 0f), vertScale, meshVertebra, matStumpBone);
                    if (meshBoneMarrow != null && matDarkLumen != null)
                    {
                        AddStumpSubPart(root.transform, "Stump_SpinalCanal",
                            vertPos + new Vector3(0f, -boneRadius * 0.22f, boneLen * 0.06f),
                            Quaternion.identity,
                            new Vector3(boneRadius * 0.58f, boneRadius * 0.52f, boneLen * 0.96f),
                            meshBoneMarrow, matDarkLumen);
                    }
                    if (meshBoneMarrow != null && matSpinalCord != null)
                    {
                        AddStumpSubPart(root.transform, "Stump_SpinalCord",
                            vertPos + new Vector3(0f, -boneRadius * 0.22f, boneLen * 0.14f),
                            Quaternion.identity,
                            new Vector3(boneRadius * 0.34f, boneRadius * 0.30f, boneLen * 0.92f),
                            meshBoneMarrow, matSpinalCord);
                    }
                }

                // Corrugated hyaline-cartilage trachea airway (anteriorly, +Y) with dark open lumen
                if (meshTracheaRinged != null && matCartilage != null)
                {
                    float trRad = stumpRadius * 0.21f;
                    float trLen = boneLen * 0.92f;
                    Vector3 trPos = new Vector3(0f, stumpRadius * 0.28f, stumpRadius * 0.06f);
                    AddStumpSubPart(root.transform, "Stump_Trachea", trPos, Quaternion.Euler(-6f, 0f, 0f),
                        new Vector3(trRad, trRad * 0.92f, trLen), meshTracheaRinged, matCartilage);
                    if (meshStumpCap != null && matDarkLumen != null)
                    {
                        AddStumpSubPart(root.transform, "Stump_TracheaLumen",
                            trPos + new Vector3(0f, 0f, trLen * 0.80f), Quaternion.identity,
                            new Vector3(trRad * 0.68f, trRad * 0.64f, trLen * 0.16f), meshStumpCap, matDarkLumen);
                    }
                }

                // Flattened dark muscular esophagus between trachea and cervical vertebra
                if (meshVesselNozzle != null && matStumpCore != null)
                {
                    AddStumpSubPart(root.transform, "Stump_Esophagus",
                        new Vector3(0f, stumpRadius * 0.03f, stumpRadius * 0.10f),
                        Quaternion.identity,
                        new Vector3(stumpRadius * 0.16f, stumpRadius * 0.08f, boneLen * 0.72f),
                        meshVesselNozzle, matStumpCore);
                }

                // Bilateral Carotid arteries + Internal Jugular veins flanking the trachea
                if (meshVesselNozzle != null && matArteryTip != null && matVeinTip != null)
                {
                    float vRad = stumpRadius * 0.095f;
                    float vLen = stumpRadius * 0.32f;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        AddStumpSubPart(root.transform, side < 0 ? "Stump_Carotid_L" : "Stump_Carotid_R",
                            new Vector3(side * stumpRadius * 0.34f, stumpRadius * 0.14f, stumpRadius * 0.12f),
                            Quaternion.Euler(6f, side * -9f, 0f),
                            new Vector3(vRad, vRad, vLen), meshVesselNozzle, matArteryTip);
                        AddStumpSubPart(root.transform, side < 0 ? "Stump_Jugular_L" : "Stump_Jugular_R",
                            new Vector3(side * stumpRadius * 0.46f, stumpRadius * 0.04f, stumpRadius * 0.10f),
                            Quaternion.Euler(-5f, side * 11f, 30f),
                            new Vector3(vRad * 1.18f, vRad * 1.18f, vLen * 0.88f), meshVesselNozzle, matVeinTip);
                    }
                }
            }
            else if (dualBone)
            {
                for (int k = 0; k < 2; k++)
                {
                    float offsetX = (k == 0 ? -1f : 1f) * (stumpRadius * 0.29f);
                    float offsetY = (k == 0 ? 0.06f : -0.08f) * stumpRadius;
                    float rScale = k == 0 ? boneRadius : (boneRadius * 0.72f);
                    float lScale = k == 0 ? boneLen : (boneLen * 0.80f);
                    Quaternion bRot = Quaternion.Euler(k == 0 ? 5f : -6f, k == 0 ? -4f : 7f, k * 140f + rollSeed * 0.25f);
                    Vector3 bPos = new Vector3(offsetX, offsetY, stumpRadius * 0.10f);
                    Vector3 bScale = new Vector3(rScale, rScale, lScale);

                    AddStumpSubPart(root.transform, "Stump_Bone_" + k, bPos, bRot, bScale, meshBrokenBone, matStumpBone);
                    if (meshBoneMarrow != null && matBoneMarrow != null)
                    {
                        AddStumpSubPart(root.transform, "Stump_Marrow_" + k, bPos, bRot, bScale, meshBoneMarrow, matBoneMarrow);
                    }
                }
            }
            else
            {
                Quaternion bRot = Quaternion.Euler(4f, -5f, isProximalSide ? 25f : 195f);
                Vector3 bPos = new Vector3(0f, 0f, stumpRadius * 0.10f);
                Vector3 bScale = new Vector3(boneRadius, boneRadius, boneLen);

                AddStumpSubPart(root.transform, "Stump_Bone", bPos, bRot, bScale, meshBrokenBone, matStumpBone);
                if (meshBoneMarrow != null && matBoneMarrow != null)
                {
                    AddStumpSubPart(root.transform, "Stump_Marrow", bPos, bRot, bScale, meshBoneMarrow, matBoneMarrow);
                }
                // Angled sharp cortical fracture splinter beside main shaft
                AddStumpSubPart(root.transform, "Stump_BoneSplinter",
                    new Vector3(boneRadius * 0.72f, -boneRadius * 0.45f, stumpRadius * 0.12f),
                    Quaternion.Euler(14f, -18f, rollSeed * 0.4f),
                    new Vector3(boneRadius * 0.42f, boneRadius * 0.26f, boneLen * 0.78f),
                    meshBrokenBone, matStumpBone);
            }

            // Layer 6: Dangling torn muscle flaps & fibrous snapped tendons hanging beyond the cut lip
            if (meshFleshTag != null)
            {
                for (int t = 0; t < fleshTagCount; t++)
                {
                    float ang = (t / (float)fleshTagCount) * 6.2831853f + rollSeed * 0.04f;
                    float rad = stumpRadius * (0.68f + 0.15f * (t & 1));
                    Vector3 tPos = new Vector3(Mathf.Cos(ang) * rad, Mathf.Sin(ang) * rad, stumpRadius * 0.12f);
                    bool isTendonStrip = (t == fleshTagCount - 1) && matTendon != null;
                    float tagW = stumpRadius * (isTendonStrip ? 0.18f : 0.36f);
                    float tagL = stumpRadius * (isTendonStrip ? 0.68f : (0.54f + 0.22f * (t % 2)));
                    Quaternion tRot = Quaternion.Euler(
                        (t - 1) * 14f,
                        (t == 0 ? 18f : -16f),
                        ang * 57.29578f);

                    AddStumpSubPart(root.transform, isTendonStrip ? "Stump_Tendon" : ("Stump_FleshTag_" + t),
                        tPos, tRot,
                        new Vector3(tagW, tagW * 0.65f, tagL),
                        meshFleshTag,
                        isTendonStrip ? matTendon : ((t & 1) == 0 ? matStumpFlesh : (matDeepMuscle ?? matStumpFlesh)));
                }
            }

            // Layer 7: Open severed major artery (bright red) + adjacent deep vein (dark maroon-violet) for limbs
            if (severedRegion != BodyRegion.Head && meshVesselNozzle != null && matArteryTip != null && matVeinTip != null)
            {
                float vRad = Mathf.Clamp(stumpRadius * 0.095f, 0.0035f, 0.0075f);
                float vLen = Mathf.Clamp(stumpRadius * 0.28f, 0.009f, 0.020f);
                AddStumpSubPart(root.transform, "Stump_Artery",
                    new Vector3(stumpRadius * 0.24f, -stumpRadius * 0.22f, stumpRadius * 0.14f),
                    Quaternion.Euler(8f, -10f, 0f),
                    new Vector3(vRad, vRad, vLen),
                    meshVesselNozzle, matArteryTip);
                AddStumpSubPart(root.transform, "Stump_Vein",
                    new Vector3(stumpRadius * 0.36f, -stumpRadius * 0.10f, stumpRadius * 0.12f),
                    Quaternion.Euler(-6f, 9f, 45f),
                    new Vector3(vRad * 1.12f, vRad * 1.12f, vLen * 0.85f),
                    meshVesselNozzle, matVeinTip);
            }

            activeStumps.Add(root);
        }

        private static Material ResolveUniformMaterial(ArenaTarget target)
        {
            if (target == null) return null;
            UniformSkin us = target.GetComponent<UniformSkin>() ?? (target.Body != null ? target.Body.GetComponent<UniformSkin>() : null);
            if (us != null && us.Skins != null)
            {
                Material fallback = null;
                for (int i = 0; i < us.Skins.Length; i++)
                {
                    SkinnedMeshRenderer smr = us.Skins[i];
                    if (smr == null) continue;
                    Material[] mats = smr.sharedMaterials;
                    if (mats == null) continue;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        Material mat = mats[m];
                        if (mat == null) continue;
                        if (fallback == null) fallback = mat;
                        string mn = mat.name;
                        if (mn.IndexOf("black", StringComparison.OrdinalIgnoreCase) >= 0
                            || mn.IndexOf("skin", StringComparison.OrdinalIgnoreCase) >= 0)
                            continue;
                        return mat;
                    }
                }
                return fallback;
            }
            return null;
        }

        private static bool IsClothedLimbRegion(BodyRegion region)
        {
            return region == BodyRegion.Thigh || region == BodyRegion.Shin
                || region == BodyRegion.UpperArm || region == BodyRegion.Forearm;
        }

        private static void RestoreLimbSurfaceRenderer(HitZone hz, Material uniformMat)
        {
            if (hz == null) return;
            Transform surf = hz.transform.Find("Surface");
            if (surf != null)
            {
                MeshRenderer mr = surf.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    // Preserve soldier's actual uniform camouflage material on clothed severed limbs
                    // so detached thighs/shins/arms never turn into bare solid-color capsules!
                    bool isClothedLimb = hz.Region == BodyRegion.Thigh || hz.Region == BodyRegion.Shin
                        || hz.Region == BodyRegion.UpperArm || hz.Region == BodyRegion.Forearm;
                    if (isClothedLimb && uniformMat != null)
                    {
                        mr.sharedMaterial = uniformMat;
                    }
                    mr.forceRenderingOff = false;
                    mr.enabled = true;
                }
            }
        }

        private static void EmitSeverArterialSpray(ArenaTarget target, Vector3 cutWorld, Vector3 outwardDir, bool isMajorLimb)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;
            ReconstructionDemo demo = ReconstructionDemo.Instance;
            if (demo == null || demo.Droplets == null || target == null) return;

            int srcId = target.Body != null ? target.Body.GetInstanceID() : target.GetInstanceID();
            Vector3 bodyVel = (target.Body != null && target.Body.Chest != null && target.Body.Chest.Body != null)
                ? Vector3.ClampMagnitude(target.Body.Chest.Body.velocity, 5f)
                : Vector3.zero;
            Vector3 dir = outwardDir.sqrMagnitude > 1e-6f ? outwardDir.normalized : Vector3.up;
            int drops = isMajorLimb ? 18 : 12;

            Optimization.OptimizationPatches.BypassDropletThrottle = true;
            try
            {
                for (int i = 0; i < drops; i++)
                {
                    Vector3 spread = UnityEngine.Random.insideUnitSphere * 0.40f;
                    Vector3 jet = (dir + Vector3.up * 0.25f + spread).normalized;
                    float spd = UnityEngine.Random.Range(2.4f, isMajorLimb ? 6.6f : 4.8f);
                    float vol = UnityEngine.Random.Range(0.26f, 0.66f);
                    float diam = Mathf.Pow(6f * vol * 1e-6f / 3.14159265f, 1f / 3f) * UnityEngine.Random.Range(1.18f, 1.58f);
                    demo.Droplets.Emit(cutWorld + dir * 0.02f, bodyVel + jet * spd, diam, vol, DropKind.Spray, srcId, 4.8f, 0f, 0.98f, 0, -1);
                }

                // Bright arterial aerosol mist burst right at amputation point
                for (int p = 0; p < 2; p++)
                {
                    demo.Droplets.Emit(cutWorld + dir * 0.03f, bodyVel + dir * (1.2f + p * 0.6f) + UnityEngine.Random.insideUnitSphere * 0.35f,
                        isMajorLimb ? 0.19f : 0.14f, 0f, DropKind.Puff, srcId, 0.52f, 0f, 0.98f, 0, -1);
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("BlastDismember.ArterialSpray", ex);
            }
            finally
            {
                Optimization.OptimizationPatches.BypassDropletThrottle = false;
            }
        }

        private static void ApplySeveredVelocity(HitZone hz, Vector3 velocityDelta, Vector3 angularVel)
        {
            if (hz == null || hz.Body == null || hz.Body.isKinematic) return;
            Vector3 clampedDelta = Vector3.ClampMagnitude(velocityDelta, 14.0f);
            hz.Body.AddForce(clampedDelta, ForceMode.VelocityChange);
            hz.Body.angularVelocity = Vector3.ClampMagnitude(hz.Body.angularVelocity + angularVel, 24.0f);
        }

        private static void TryAddCandidate(HitZone zone, Vector3 blastCentre, float maxScanDist)
        {
            if (zone == null || zone.Body == null || zone.Joint == null || zone.Lost) return;
            Vector3 pt = zone.Shape != null ? zone.Shape.ClosestPoint(blastCentre) : zone.Body.position;
            float d = Vector3.Distance(blastCentre, pt);
            if (d <= maxScanDist)
            {
                candidateScratch.Add(new LimbCandidate { Zone = zone, Point = pt, Distance = d });
            }
        }

        private static WoundZoneKind MapWoundZone(BodyRegion region)
        {
            switch (region)
            {
                case BodyRegion.Head: return WoundZoneKind.Head;
                case BodyRegion.UpperArm:
                case BodyRegion.Forearm:
                case BodyRegion.Hand: return WoundZoneKind.Arm;
                case BodyRegion.Thigh:
                case BodyRegion.Shin:
                case BodyRegion.Foot: return WoundZoneKind.Leg;
                default: return WoundZoneKind.Chest;
            }
        }

        // =========================================================================
        //  BALLISTIC LIMB DISMEMBERMENT (.50 BMG / .338 / 4-GA / CONCENTRATED FIRE)
        // =========================================================================

        public static bool TryBallisticLimbDismemberment(
            ArenaTarget target,
            HitZone zone,
            Vector3 hitPoint,
            Vector3 shotDir,
            float incomingEnergy,
            bool boneShattered)
        {
            if (!ModConfig.EnableBlastDismemberment.Value) return false;
            if (target == null || target.Body == null || zone == null || zone.Lost || zone.Severed || zone.Joint == null)
                return false;
            if (PlayerSandboxController.IsProtectedPlayer(target))
                return false;

            AnatomicalRegion reg = BodyDeformationSystem.MapRegion(zone.Region);
            if (!DismembermentModel.CanRegionDismember(reg)) return false;

            // Track cumulative hits on this specific limb segment (bounded dictionary to prevent growth)
            int zid = zone.GetInstanceID();
            if (limbHitCounts.Count >= MaxTrackedLimbHits && !limbHitCounts.ContainsKey(zid))
            {
                limbHitCounts.Clear();
            }
            limbHitCounts.TryGetValue(zid, out int prevHits);
            int hits = prevHits + 1;
            limbHitCounts[zid] = hits;

            RagdollBody rag = target.Body;
            bool alreadyDead = rag.Dead;

            BallisticDismembermentResult res = DismembermentModel.EvaluateBallisticDismemberment(
                reg, incomingEnergy, hits, boneShattered, alreadyDead, UnityEngine.Random.value);
            if (!res.ShouldSever) return false;

            Vector3 dir = shotDir.sqrMagnitude > 1e-4f ? shotDir.normalized : Vector3.forward;
            Vector3 cutPoint = zone.Joint != null ? zone.transform.TransformPoint(zone.Joint.anchor) : hitPoint;
            HitZone proximal = (zone.Joint != null && zone.Joint.connectedBody != null)
                ? zone.Joint.connectedBody.GetComponent<HitZone>()
                : null;

            // Record already-detached descendants before calling LoseLimb
            preLostDescScratch.Clear();
            descScratch.Clear();
            rag.Descendants(zone, descScratch);
            for (int d = 0; d < descScratch.Count; d++)
            {
                HitZone dz = descScratch[d];
                if (dz != null && (dz.Lost || dz.Severed))
                {
                    preLostDescScratch.Add(dz.GetInstanceID());
                }
            }

            DeathPhysicsPatches.RecordBlastOrDismemberContext(target, reg);
            target.LoseLimb(zone);
            if (!zone.Severed) return false;

            FleshDamage fd = rag.GetComponent<FleshDamage>();
            if (fd != null)
            {
                try
                {
                    fd.Stump(zone, cutPoint, -dir);
                    if (proximal != null) fd.Stump(proximal, cutPoint, dir);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("BallisticDismember.FleshStump", ex);
                }
            }

            WoundBleeding wb = TacticalReflectionCache.TargetBleedingRef != null
                ? TacticalReflectionCache.TargetBleedingRef(target)
                : rag.GetComponent<WoundBleeding>();
            if (wb != null)
            {
                try
                {
                    if (proximal != null)
                        wb.RegisterHit(proximal, cutPoint, dir, Mathf.Clamp(res.ArterialBleedRate * 1.4f, 35f, 95f), arterial: true, venous: true);
                    wb.RegisterHit(zone, cutPoint, -dir, Mathf.Clamp(res.ArterialBleedRate * 0.7f, 20f, 55f), arterial: false, venous: true);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("BallisticDismember.WoundBleeding", ex);
                }
            }

            if (!alreadyDead && !rag.Dead && target.Vitals != null && res.ArterialBleedRate > 0f)
            {
                try { target.Vitals.Bleed(res.ArterialBleedRate * 0.40f); }
                catch (Exception ex) { ModDiagnostics.LogCaught("BallisticDismember.VitalsBleed", ex); }
            }

            // Launch severed half-limb along bullet trajectory + natural tumble
            Vector3 launchVel = dir * res.ThrowSpeed + Vector3.up * res.UpwardLift;
            Vector3 tumbleAxis = Vector3.Cross(Vector3.up, dir);
            if (tumbleAxis.sqrMagnitude < 0.01f) tumbleAxis = Vector3.right;
            tumbleAxis = (tumbleAxis.normalized + UnityEngine.Random.insideUnitSphere * 0.30f).normalized;
            Vector3 angVel = tumbleAxis * res.AngularTumble;

            ApplySeveredVelocity(zone, launchVel, angVel);
            descScratch.Clear();
            rag.Descendants(zone, descScratch);
            for (int d = 0; d < descScratch.Count; d++)
            {
                HitZone dz = descScratch[d];
                if (dz == null || dz.Severed || preLostDescScratch.Contains(dz.GetInstanceID())) continue;
                ApplySeveredVelocity(dz, launchVel * 0.90f, angVel * 0.85f);
            }

            return true;
        }

        // =========================================================================
        //  HARMONY PATCHES: ReconstructionDemo.Awake / Detonate & ArenaTarget.LoseLimb
        // =========================================================================

        [HarmonyPatch(typeof(ReconstructionDemo), "Awake")]
        private static class Patch_ReconstructionDemo_Awake
        {
            private static void Postfix()
            {
                ReconstructionDemo.Dismemberment = ModConfig.EnableBlastDismemberment.Value;
            }
        }

        [HarmonyPatch(typeof(ReconstructionDemo), nameof(ReconstructionDemo.Detonate))]
        private static class Patch_ReconstructionDemo_Detonate_Dismember
        {
            private static void Prefix()
            {
                // Suppress vanilla uncapped Detonate dismemberment so ONLY our calibrated, LOS-checked, capped
                // DismembermentModel runs (fixes double-dipping dismemberment causing 7-8 severs per 7-8 deaths!)
                ReconstructionDemo.Dismemberment = false;
            }

            private static void Postfix(ReconstructionDemo __instance, Vector3 centre, float power)
            {
                bool enabled = ModConfig.EnableBlastDismemberment.Value;
                ReconstructionDemo.Dismemberment = enabled;
                if (!enabled || __instance == null || __instance.Targets == null)
                    return;

                float clampedPower = Mathf.Clamp(power, 0.5f, 3.0f);
                bool heavyBlast = clampedPower >= 1.8f;
                int maxBlastSevers = heavyBlast ? MaxSeverPerHeavyBlast : MaxSeverPerStandardBlast;
                int maxVictimSevers = heavyBlast ? MaxSeverPerVictimHeavy : MaxSeverPerVictimStandard;
                float scanRadius = 3.6f * Mathf.Sqrt(clampedPower);
                float coarseRadiusSq = (scanRadius + 1.35f) * (scanRadius + 1.35f);

                IReadOnlyList<ArenaTarget> targets = __instance.Targets;
                int blastSeverCount = 0;

                for (int ti = 0; ti < targets.Count && blastSeverCount < maxBlastSevers; ti++)
                {
                    ArenaTarget target = targets[ti];
                    if (target == null || target.Body == null || target.Body.Chest == null || target.Body.Chest.Body == null)
                        continue;
                    if (PlayerSandboxController.IsProtectedPlayer(target))
                        continue;

                    RagdollBody rag = target.Body;
                    Vector3 chestPos = rag.Chest.Body.position;
                    if ((chestPos - centre).sqrMagnitude > coarseRadiusSq)
                        continue;

                    candidateScratch.Clear();
                    if (rag.Feet != null) { for (int i = 0; i < rag.Feet.Length; i++) TryAddCandidate(rag.Feet[i], centre, scanRadius); }
                    if (rag.Hands != null) { for (int i = 0; i < rag.Hands.Length; i++) TryAddCandidate(rag.Hands[i], centre, scanRadius); }
                    if (rag.Shins != null) { for (int i = 0; i < rag.Shins.Length; i++) TryAddCandidate(rag.Shins[i], centre, scanRadius); }
                    if (rag.Forearms != null) { for (int i = 0; i < rag.Forearms.Length; i++) TryAddCandidate(rag.Forearms[i], centre, scanRadius); }
                    if (rag.Thighs != null) { for (int i = 0; i < rag.Thighs.Length; i++) TryAddCandidate(rag.Thighs[i], centre, scanRadius); }
                    if (rag.UpperArms != null) { for (int i = 0; i < rag.UpperArms.Length; i++) TryAddCandidate(rag.UpperArms[i], centre, scanRadius); }
                    TryAddCandidate(rag.Head, centre, scanRadius);

                    if (candidateScratch.Count == 0) continue;

                    candidateScratch.Sort((a, b) => a.Distance.CompareTo(b.Distance));

                    FleshDamage fd = rag.GetComponent<FleshDamage>();
                    WoundBleeding wb = TacticalReflectionCache.TargetBleedingRef != null
                        ? TacticalReflectionCache.TargetBleedingRef(target)
                        : rag.GetComponent<WoundBleeding>();

                    int victimSeverCount = 0;
                    Vector3 losOrigin = centre + Vector3.up * 0.12f;

                    for (int ci = 0; ci < candidateScratch.Count && victimSeverCount < maxVictimSevers && blastSeverCount < maxBlastSevers; ci++)
                    {
                        LimbCandidate cand = candidateScratch[ci];
                        HitZone zone = cand.Zone;
                        if (zone == null || zone.Lost) continue;

                        bool hasLos = !Physics.Linecast(losOrigin, cand.Point, BlastLosMask, QueryTriggerInteraction.Ignore);
                        bool alreadyDead = rag.Dead;
                        AnatomicalRegion reg = BodyDeformationSystem.MapRegion(zone.Region);

                        BlastDismembermentResult res = DismembermentModel.EvaluateBlastDismemberment(
                            reg, cand.Distance, power, hasLos, alreadyDead, UnityEngine.Random.value);
                        if (!res.ShouldSever) continue;

                        Vector3 cutPoint = zone.Joint != null ? zone.transform.TransformPoint(zone.Joint.anchor) : zone.Body.position;
                        HitZone proximal = (zone.Joint != null && zone.Joint.connectedBody != null)
                            ? zone.Joint.connectedBody.GetComponent<HitZone>()
                            : null;

                        Vector3 away = zone.Body.worldCenterOfMass - centre;
                        if (away.sqrMagnitude < 1e-4f) away = Vector3.up + UnityEngine.Random.insideUnitSphere * 0.25f;
                        away.Normalize();

                        preLostDescScratch.Clear();
                        descScratch.Clear();
                        rag.Descendants(zone, descScratch);
                        for (int d = 0; d < descScratch.Count; d++)
                        {
                            HitZone dz = descScratch[d];
                            if (dz != null && (dz.Lost || dz.Severed))
                            {
                                preLostDescScratch.Add(dz.GetInstanceID());
                            }
                        }

                        DeathPhysicsPatches.RecordBlastOrDismemberContext(target, reg);

                        target.LoseLimb(zone);
                        if (!zone.Severed) continue;

                        if (fd != null)
                        {
                            try
                            {
                                fd.Stump(zone, cutPoint, -away);
                                if (proximal != null) fd.Stump(proximal, cutPoint, away);
                            }
                            catch (Exception ex)
                            {
                                ModDiagnostics.LogCaught("BlastDismember.FleshStump", ex);
                            }
                        }

                        if (wb != null)
                        {
                            try
                            {
                                if (proximal != null)
                                    wb.RegisterHit(proximal, cutPoint, away, Mathf.Clamp(res.ArterialBleedRate * 1.4f, 35f, 90f), arterial: true, venous: true);
                                wb.RegisterHit(zone, cutPoint, -away, Mathf.Clamp(res.ArterialBleedRate * 0.7f, 20f, 55f), arterial: false, venous: true);
                            }
                            catch (Exception ex)
                            {
                                ModDiagnostics.LogCaught("BlastDismember.WoundBleeding", ex);
                            }
                        }

                        if (!alreadyDead && !rag.Dead && target.Vitals != null && res.ArterialBleedRate > 0f)
                        {
                            try { target.Vitals.Bleed(res.ArterialBleedRate * 0.35f); }
                            catch (Exception ex) { ModDiagnostics.LogCaught("BlastDismember.VitalsBleed", ex); }
                        }

                        Vector3 launchVel = away * res.ThrowSpeed + Vector3.up * res.UpwardLift;
                        Vector3 tumbleAxis = Vector3.Cross(Vector3.up, away);
                        if (tumbleAxis.sqrMagnitude < 0.01f) tumbleAxis = Vector3.right;
                        tumbleAxis = (tumbleAxis.normalized + UnityEngine.Random.insideUnitSphere * 0.35f).normalized;
                        Vector3 angVel = tumbleAxis * res.AngularTumble;

                        ApplySeveredVelocity(zone, launchVel, angVel);
                        descScratch.Clear();
                        rag.Descendants(zone, descScratch);
                        for (int d = 0; d < descScratch.Count; d++)
                        {
                            HitZone dz = descScratch[d];
                            if (dz == null || dz.Severed || preLostDescScratch.Contains(dz.GetInstanceID())) continue;
                            ApplySeveredVelocity(dz, launchVel * 0.92f, angVel * 0.85f);
                        }

                        victimSeverCount++;
                        blastSeverCount++;
                    }
                }
            }
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.LoseLimb))]
        private static class Patch_ArenaTarget_LoseLimb_Gore
        {
            private static void Prefix(ArenaTarget __instance, HitZone part, out LoseLimbState __state)
            {
                __state = default;
                if (__instance == null || __instance.Body == null || part == null || part.Lost) return;
                if (PlayerSandboxController.IsProtectedPlayer(__instance)) return;

                Vector3 cutPt = part.Joint != null ? part.transform.TransformPoint(part.Joint.anchor) : part.transform.position;
                Vector3 partCenter = part.Body != null ? part.Body.worldCenterOfMass : part.transform.position;
                HitZone prox = (part.Joint != null && part.Joint.connectedBody != null)
                    ? part.Joint.connectedBody.GetComponent<HitZone>()
                    : null;

                __state = new LoseLimbState
                {
                    Valid = true,
                    WasAlive = !__instance.Body.Dead,
                    WasHead = part == __instance.Body.Head,
                    CutPoint = cutPt,
                    PartCenter = partCenter,
                    Proximal = prox
                };

                DeathPhysicsPatches.RecordBlastOrDismemberContext(__instance, BodyDeformationSystem.MapRegion(part.Region));
            }

            private static void Postfix(ArenaTarget __instance, HitZone part, LoseLimbState __state)
            {
                if (!__state.Valid || __instance == null || __instance.Body == null || part == null || !part.Severed)
                    return;

                RagdollBody rag = __instance.Body;
                TacticalTelemetry.LimbsDismembered++;

                // Gather all detached descendants along this limb chain (zero-alloc scratch list)
                loseLimbDescScratch.Clear();
                rag.Descendants(part, loseLimbDescScratch);

                // 1. Disable AnatomyHitboxRig child trigger colliders on severed limb + descendants
                AnatomyHitboxRig rig = rag.GetComponent<AnatomyHitboxRig>();
                if (rig != null)
                {
                    rig.DisableSegmentZones(part);
                    for (int i = 0; i < loseLimbDescScratch.Count; i++)
                    {
                        rig.DisableSegmentZones(loseLimbDescScratch[i]);
                    }
                }

                // 2. Sync catastrophic arterial stump wound into SoldierTacticalState.Medical so medics/tourniquets react!
                if (__instance.Brain != null && TacticalCombatManager.Instance != null)
                {
                    SoldierTacticalState st = TacticalCombatManager.Instance.GetState(__instance.Brain);
                    if (st != null && st.Medical != null)
                    {
                        st.Medical.InflictWound(MapWoundZone(part.Region), 2.2f, arterial: true, venous: true);
                    }
                }

                // 3. Split severed limb triangles from UniformSkin.Skins[] onto severRoot (zero rubber-taffy, keeps real camo!)
                bool uniformPreserved = BodyDeformationSystem.Instance != null
                    && BodyDeformationSystem.Instance.DetachLimbFromUniformSkin(__instance, part, loseLimbDescScratch);

                // 4. Only re-enable Surface MeshRenderer for bare extremities (Hand/Foot/Head) or non-uniformed targets!
                Material uniformMat = ResolveUniformMaterial(__instance);
                if (!uniformPreserved || !IsClothedLimbRegion(part.Region))
                {
                    RestoreLimbSurfaceRenderer(part, uniformMat);
                }
                for (int i = 0; i < loseLimbDescScratch.Count; i++)
                {
                    HitZone descHz = loseLimbDescScratch[i];
                    if (descHz == null) continue;
                    if (!uniformPreserved || !IsClothedLimbRegion(descHz.Region))
                    {
                        RestoreLimbSurfaceRenderer(descHz, uniformMat);
                    }
                }

                // 5. Spawn 7-layer textured anatomical stumps on BOTH cut faces + initial spray + wall splatter + live arterial pulser!
                Vector3 outProx = __state.PartCenter - __state.CutPoint;
                if (outProx.sqrMagnitude < 1e-5f && __state.Proximal != null)
                {
                    outProx = __state.CutPoint - __state.Proximal.transform.position;
                }
                if (outProx.sqrMagnitude < 1e-5f) outProx = Vector3.up;
                outProx.Normalize();

                if (!DummyWarMod.TestLab.TestLabConfig.IsHeadless && !Application.isBatchMode)
                {
                    if (__state.Proximal != null)
                    {
                        SpawnSeveredStump(__state.Proximal, __state.CutPoint, outProx, part.Region, isProximalSide: true);
                        SeveredStumpBleederSystem.RegisterStump(
                            __instance, __state.Proximal, __state.CutPoint, outProx, part.Region);
                    }
                    SpawnSeveredStump(part, __state.CutPoint, -outProx, part.Region, isProximalSide: false);

                    bool major = part.Region == BodyRegion.Thigh || part.Region == BodyRegion.UpperArm
                        || part.Region == BodyRegion.Head || part.Region == BodyRegion.Shin || part.Region == BodyRegion.Forearm;
                    EmitSeverArterialSpray(__instance, __state.CutPoint, outProx, major);
                }

                // Project wall/floor blood splatter along the amputation vector via WallBloodDecalPool!
                BleedProfile severBleed = new BleedProfile
                {
                    IsArterial = true,
                    IsInternal = false,
                    ArterialPulseFactor = 1.0f,
                    BaseRateMlPerSec = 56f,
                    WallSplatterMultiplier = 2.10f
                };
                WallBloodDecalPool.TrySpawnExitSplatter(
                    __state.Proximal != null ? __state.Proximal : part,
                    __state.CutPoint,
                    outProx,
                    2.6f,
                    in severBleed,
                    hitMajorVessel: true,
                    ignoreBody: rag);

                // 6. Voice reaction: instant vocal cut-off on decapitation, visceral bone-shatter scream on live limb loss!
                if (__instance.Brain != null)
                {
                    if (__state.WasHead)
                    {
                        VoiceSoundManager.Instance?.InterruptSpeaker(__instance.Brain.GetInstanceID());
                    }
                    else if (!rag.Dead)
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance.Brain, VoiceCategory.BoneShatterScream);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Centralized zero-GC live systolic arterial blood-jet manager for amputated proximal limb stumps.
    /// Drives real pulsing arterial jets via DismembermentModel.EvaluateStumpArterialPulse + BloodDroplets.Emit
    /// until the soldier dies, bleeds out, or has a tourniquet applied (tourniquet immediately stops the jets!).
    /// </summary>
    public sealed class SeveredStumpBleederSystem : MonoBehaviour
    {
        public static SeveredStumpBleederSystem Instance { get; private set; }

        private const int MaxActiveBleeders = 24;
        private const float MaxBleedLifetimeSec = 45f;

        private struct ActiveStumpBleed
        {
            public bool Active;
            public ArenaTarget Target;
            public HitZone ProximalZone;
            public Vector3 LocalCutPos;
            public Vector3 LocalOutDir;
            public BodyRegion SeveredRegion;
            public float StartedAt;
            public float DiedAt;
            public float NextSprayAt;
            public float NextDripAt;
        }

        private readonly ActiveStumpBleed[] slots = new ActiveStumpBleed[MaxActiveBleeders];
        private int activeCount;
        private int nextOverwrite;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ClearAll();
            if (Instance == this)
            {
                BlastDismembermentPatches.ReleaseSharedAssets();
                Instance = null;
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                ClearAll();
            }
        }

        public void ClearAll()
        {
            for (int i = 0; i < MaxActiveBleeders; i++) slots[i] = default;
            activeCount = 0;
            nextOverwrite = 0;
        }

        public static void RegisterStump(ArenaTarget target, HitZone proximalZone, Vector3 cutWorld, Vector3 outDirWorld, BodyRegion severedRegion)
        {
            if (Instance == null || target == null || proximalZone == null) return;
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;
            Instance.AddStumpInternal(target, proximalZone, cutWorld, outDirWorld, severedRegion);
        }

        private void AddStumpInternal(ArenaTarget target, HitZone proximalZone, Vector3 cutWorld, Vector3 outDirWorld, BodyRegion severedRegion)
        {
            int slotIdx = -1;
            for (int i = 0; i < MaxActiveBleeders; i++)
            {
                if (!slots[i].Active) { slotIdx = i; break; }
            }
            if (slotIdx < 0)
            {
                slotIdx = nextOverwrite % MaxActiveBleeders;
                nextOverwrite = (slotIdx + 1) % MaxActiveBleeders;
            }
            else
            {
                activeCount++;
            }

            Transform tf = proximalZone.transform;
            Vector3 localPos = tf.InverseTransformPoint(cutWorld);
            Vector3 localDir = tf.InverseTransformDirection(outDirWorld.sqrMagnitude > 1e-6f ? outDirWorld.normalized : Vector3.up);
            if (localDir.sqrMagnitude < 1e-5f) localDir = Vector3.up;
            localDir.Normalize();

            float now = Time.time;
            slots[slotIdx] = new ActiveStumpBleed
            {
                Active = true,
                Target = target,
                ProximalZone = proximalZone,
                LocalCutPos = localPos,
                LocalOutDir = localDir,
                SeveredRegion = severedRegion,
                StartedAt = now,
                DiedAt = -1f,
                NextSprayAt = now + 0.14f,
                NextDripAt = now + 0.20f
            };
        }

        private void Update()
        {
            if (activeCount == 0) return;
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;

            ReconstructionDemo demo = ReconstructionDemo.Instance;
            if (demo == null || demo.Droplets == null) return;

            float now = Time.time;
            int liveSlots = 0;

            for (int i = 0; i < MaxActiveBleeders; i++)
            {
                if (!slots[i].Active) continue;

                ref ActiveStumpBleed s = ref slots[i];
                if (s.Target == null || s.Target.Body == null || s.ProximalZone == null
                    || (now - s.StartedAt) > MaxBleedLifetimeSec)
                {
                    s = default;
                    continue;
                }

                bool dead = s.Target.Body.Dead;
                if (dead && s.DiedAt < 0f) s.DiedAt = now;

                // Stop completely 1.8s after death (only residual passive drips right after heart stops)
                if (dead && (now - s.DiedAt) > 1.8f)
                {
                    s = default;
                    continue;
                }

                // Check tourniquet status in SoldierTacticalState.Medical (applying a tourniquet immediately halts stump jets!)
                bool tourniquetApplied = false;
                if (s.Target.Brain != null && TacticalCombatManager.Instance != null)
                {
                    SoldierTacticalState st = TacticalCombatManager.Instance.GetState(s.Target.Brain);
                    if (st != null && st.Medical != null)
                    {
                        tourniquetApplied = st.Medical.TourniquetApplied;
                    }
                }
                if (tourniquetApplied)
                {
                    s = default;
                    continue;
                }

                float pressure = s.Target.Vitals != null ? Mathf.Clamp01(s.Target.Vitals.Pressure) : 0.72f;
                float pulse = DismembermentModel.EvaluateStumpArterialPulse(
                    now - s.StartedAt, pressure, tourniquetApplied: false, isDead: dead);

                liveSlots++;

                Transform tf = s.ProximalZone.transform;
                Vector3 cutW = tf.TransformPoint(s.LocalCutPos);
                Vector3 outW = tf.TransformDirection(s.LocalOutDir);
                if (outW.sqrMagnitude < 1e-5f) outW = Vector3.up;
                outW.Normalize();

                int srcId = s.Target.Body.GetInstanceID();
                Vector3 bodyVel = s.ProximalZone.Body != null
                    ? Vector3.ClampMagnitude(s.ProximalZone.Body.velocity, 4.5f)
                    : Vector3.zero;

                bool major = s.SeveredRegion == BodyRegion.Thigh || s.SeveredRegion == BodyRegion.UpperArm
                    || s.SeveredRegion == BodyRegion.Head || s.SeveredRegion == BodyRegion.Shin;

                // 1. Live systolic pulsing arterial blood jets while heart beats
                if (!dead && pulse > 0.34f && now >= s.NextSprayAt)
                {
                    s.NextSprayAt = now + (major ? 0.095f : 0.135f);
                    int drops = major ? 3 : 2;
                    Optimization.OptimizationPatches.BypassDropletThrottle = true;
                    try
                    {
                        for (int d = 0; d < drops; d++)
                        {
                            Vector3 spread = UnityEngine.Random.insideUnitSphere * 0.24f;
                            Vector3 jetDir = (outW + Vector3.up * 0.22f + spread).normalized;
                            float spd = UnityEngine.Random.Range(1.8f, major ? 4.8f : 3.4f) * (0.55f + 0.55f * pulse);
                            float vol = UnityEngine.Random.Range(0.18f, 0.42f);
                            float diam = Mathf.Pow(6f * vol * 1e-6f / 3.14159265f, 1f / 3f) * 1.25f;
                            demo.Droplets.Emit(cutW + outW * 0.02f, bodyVel + jetDir * spd, diam, vol, DropKind.Spray, srcId, 3.6f, 0f, 0.98f, 0, -1);
                        }
                    }
                    catch (Exception ex)
                    {
                        ModDiagnostics.LogCaught("SeveredStumpBleeder.Spray", ex);
                    }
                    finally
                    {
                        Optimization.OptimizationPatches.BypassDropletThrottle = false;
                    }
                }

                // 2. Heavy dark dripping ooze pooling beneath the severed stump
                if (now >= s.NextDripAt)
                {
                    s.NextDripAt = now + (dead ? 0.32f : 0.22f);
                    try
                    {
                        Vector3 dripVel = bodyVel + outW * 0.35f + Vector3.down * 0.25f + UnityEngine.Random.insideUnitSphere * 0.12f;
                        float vol = UnityEngine.Random.Range(0.22f, 0.48f);
                        float diam = Mathf.Pow(6f * vol * 1e-6f / 3.14159265f, 1f / 3f) * 1.30f;
                        demo.Droplets.Emit(cutW, dripVel, diam, vol, DropKind.Drip, srcId, 3.2f, 0f, 0.92f, 0, -1);
                    }
                    catch (Exception ex)
                    {
                        ModDiagnostics.LogCaught("SeveredStumpBleeder.Drip", ex);
                    }
                }
            }

            activeCount = liveSlots;
        }
    }
}
