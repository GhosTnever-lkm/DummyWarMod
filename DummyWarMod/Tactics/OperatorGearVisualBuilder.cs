using System.Collections.Generic;
using DummyWarMod.Simulation;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.Rendering;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Shared zero-collider modular 3D tactical gear builder used identically by BOTH
    /// OperatorPreviewStudio (3D preview + isolated gear inspection) and OperatorLoadoutSystem
    /// (live in-battle CombatBrain RagdollBody attachment).
    /// All created materials are appended to ownedMaterials so callers destroy them cleanly.
    /// </summary>
    public static class OperatorGearVisualBuilder
    {
        public const string GearRootTag = "DW_OpGear";

        private static Mesh cachedCube;
        private static Mesh cachedCylinder;
        private static Mesh cachedSphere;
        private static Shader cachedStandard;
        private static Texture2D cachedCorduraBump;

        private static Texture2D EnsureCorduraBump()
        {
            if (cachedCorduraBump != null) return cachedCorduraBump;
            const int S = 64;
            var h = new float[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    // Ripstop woven Cordura fabric grid
                    float warp = Mathf.Sin(x * 1.570796f) * 0.25f;
                    float weft = Mathf.Sin(y * 1.570796f) * 0.25f;
                    float rip = (x % 8 == 0 || y % 8 == 0) ? 0.35f : 0f;
                    h[y * S + x] = warp + weft + rip;
                }
            }
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                int ym = (y - 1 + S) & (S - 1);
                int yp = (y + 1) & (S - 1);
                for (int x = 0; x < S; x++)
                {
                    int xm = (x - 1 + S) & (S - 1);
                    int xp = (x + 1) & (S - 1);
                    Vector3 n = new Vector3((h[y * S + xm] - h[y * S + xp]) * 1.8f, (h[ym * S + x] - h[yp * S + x]) * 1.8f, 1f).normalized;
                    px[y * S + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255);
                }
            }
            cachedCorduraBump = new Texture2D(S, S, TextureFormat.RGBA32, true, true)
            {
                name = "DW_CorduraMicroBump64",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            cachedCorduraBump.SetPixels32(px);
            cachedCorduraBump.Apply(true, true);
            return cachedCorduraBump;
        }

        private static Mesh GetMesh(PrimitiveType kind)
        {
            // Avoid Resources.GetBuiltinResource("Sphere.fbx") because legacy FBX sphere has diameter 2.0m (2x oversized helmet!).
            // GameObject.CreatePrimitive always yields exact unit-diameter (1.0m) meshes matching Unity collider/world math.
            switch (kind)
            {
                case PrimitiveType.Cube:
                    if (cachedCube != null) return cachedCube;
                    break;
                case PrimitiveType.Cylinder:
                    if (cachedCylinder != null) return cachedCylinder;
                    break;
                case PrimitiveType.Sphere:
                    if (cachedSphere != null) return cachedSphere;
                    break;
            }
            GameObject tmp = GameObject.CreatePrimitive(kind);
            Mesh m = tmp.GetComponent<MeshFilter>()?.sharedMesh;
            Object.DestroyImmediate(tmp);
            if (kind == PrimitiveType.Cube) cachedCube = m;
            else if (kind == PrimitiveType.Cylinder) cachedCylinder = m;
            else if (kind == PrimitiveType.Sphere) cachedSphere = m;
            return m;
        }

        private static Material MakeMat(string name, Color col, float metallic, float gloss, List<Material> owned, Texture2D tex = null, float texScale = 2.4f, Color? emission = null)
        {
            if (cachedStandard == null)
                cachedStandard = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            var m = new Material(cachedStandard)
            {
                name = name,
                color = col,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", Mathf.Clamp01(metallic));
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", Mathf.Clamp01(gloss));
            if (tex != null && m.HasProperty("_MainTex"))
            {
                m.mainTexture = tex;
                m.mainTextureScale = new Vector2(texScale, texScale);
                m.color = new Color(
                    Mathf.Lerp(0.84f, col.r, 0.35f),
                    Mathf.Lerp(0.84f, col.g, 0.35f),
                    Mathf.Lerp(0.84f, col.b, 0.35f), 1f);
                if (m.HasProperty("_BumpMap") && metallic < 0.30f)
                {
                    m.SetTexture("_BumpMap", EnsureCorduraBump());
                    m.SetTextureScale("_BumpMap", new Vector2(texScale * 2f, texScale * 2f));
                    if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 0.55f);
                    m.EnableKeyword("_NORMALMAP");
                }
            }
            if (emission.HasValue && m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
            }
            owned?.Add(m);
            return m;
        }

        private static GameObject AddPart(Transform parent, string name, PrimitiveType kind, Vector3 pos, Vector3 euler, Vector3 scale, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = GetMesh(kind);
            var mr = go.AddComponent<MeshRenderer>();
            if (mat != null) mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        public static void ClearExistingGear(Transform root)
        {
            if (root == null) return;
            var toDestroy = new List<GameObject>(16);
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (t != null && t.name.StartsWith(GearRootTag, System.StringComparison.Ordinal))
                    toDestroy.Add(t.gameObject);
            }
            for (int i = 0; i < toDestroy.Count; i++)
            {
                if (toDestroy[i] != null) Object.Destroy(toDestroy[i]);
            }
        }

        private static Transform MakeBoneAnchor(Transform bone, string suffix)
        {
            if (bone == null) return null;
            var go = new GameObject(GearRootTag + "_" + suffix);
            go.transform.SetParent(bone, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            return go.transform;
        }

        public static void AttachGearToRig(
            Transform headBone,
            Transform chestBone,
            Transform pelvisBone,
            OperatorProfile p,
            List<Material> ownedMaterials,
            bool isStudio)
        {
            if (p == null) return;

            Color hColor = OperatorLoadoutSystem.GetCamoPreviewColor(p.HelmetColor);
            Texture2D hTex = OperatorLoadoutSystem.GetCamoTexture(p.HelmetColor);
            Color vColor = OperatorLoadoutSystem.GetCamoPreviewColor(p.VestColor);
            Texture2D vTex = OperatorLoadoutSystem.GetCamoTexture(p.VestColor);
            Color darkTrim = new Color(0.11f, 0.115f, 0.11f, 1f);
            Color coyote = new Color(0.56f, 0.46f, 0.33f, 1f);
            Color iffCol = p.Team == 0 ? new Color(0.16f, 0.56f, 0.96f, 1f) : new Color(0.92f, 0.24f, 0.20f, 1f);
            Color screenCol = new Color(0.08f, 0.26f, 0.22f, 1f);

            Material matHelmet = MakeMat("OpGear_Helmet", hColor, 0.16f, 0.28f, ownedMaterials, hTex, 2.0f);
            Material matVest = MakeMat("OpGear_Vest", vColor, 0.10f, 0.24f, ownedMaterials, vTex, 2.2f);
            Material matDark = MakeMat("OpGear_Dark", darkTrim, 0.20f, 0.34f, ownedMaterials);
            Material matPouch = MakeMat("OpGear_Pouch", Color.Lerp(vColor, coyote, 0.28f) * 0.72f, 0.08f, 0.22f, ownedMaterials);
            Material matVisor = MakeMat("OpGear_Visor", new Color(0.08f, 0.12f, 0.16f, 1f), 0.35f, 0.85f, ownedMaterials);
            Material matIff = MakeMat("OpGear_IFF", iffCol, 0.06f, 0.25f, ownedMaterials, emission: iffCol * 0.08f);
            Material matScreen = MakeMat("OpGear_Atak", screenCol, 0.12f, 0.72f, ownedMaterials, emission: screenCol * 0.22f);
            Material matMedWhite = MakeMat("OpGear_MedW", new Color(0.78f, 0.80f, 0.78f, 1f), 0.05f, 0.22f, ownedMaterials);
            Material matMedRed = MakeMat("OpGear_MedR", new Color(0.84f, 0.14f, 0.14f, 1f), 0.06f, 0.30f, ownedMaterials);
            Material matBrass = MakeMat("OpGear_Brass", new Color(0.74f, 0.58f, 0.24f, 1f), 0.45f, 0.62f, ownedMaterials);
            Material matOlive = MakeMat("OpGear_Olive", new Color(0.24f, 0.29f, 0.19f, 1f), 0.08f, 0.24f, ownedMaterials);

            // Studio RealSoldierRig headBone sits at y=1.675; keep helmet low so eyes/face/earpro remain cleanly visible.
            float hy = isStudio ? 0.015f : 0.030f;
            Transform headAnchor = MakeBoneAnchor(headBone, "Head");
            if (headAnchor != null)
            {
                BuildHeadGear(headAnchor, new Vector3(0f, hy, 0f), p, matHelmet, matDark, matVisor, ownedMaterials);
            }

            float cy = isStudio ? 0.02f : 0.02f;
            float cz = isStudio ? 0.135f : 0.125f;
            Transform chestAnchor = MakeBoneAnchor(chestBone, "Chest");
            if (chestAnchor != null)
            {
                BuildTorsoGear(chestAnchor, new Vector3(0f, cy, 0f), cz, p, matVest, matPouch, matDark, matIff, matScreen, matMedWhite, matMedRed, matBrass, matOlive, ownedMaterials);
            }

            Transform pelvisAnchor = MakeBoneAnchor(pelvisBone, "Pelvis");
            if (pelvisAnchor != null && p.BeltStyle < 2)
            {
                BuildBeltGear(pelvisAnchor, p, matDark, matPouch, matOlive, matBrass);
            }
        }

        private static void BuildHeadGear(
            Transform parent,
            Vector3 c,
            OperatorProfile p,
            Material matHelmet,
            Material matDark,
            Material matVisor,
            List<Material> ownedMaterials,
            OperatorSlotId? isolatedSlot = null)
        {
            bool showHelmet = !isolatedSlot.HasValue || isolatedSlot.Value == OperatorSlotId.Helmet;
            bool showEyewear = !isolatedSlot.HasValue || isolatedSlot.Value == OperatorSlotId.Eyewear;
            bool showEarpro = !isolatedSlot.HasValue || isolatedSlot.Value == OperatorSlotId.Earpro;
            bool showFace = !isolatedSlot.HasValue || isolatedSlot.Value == OperatorSlotId.Face;

            // 01 Helmet
            if (showHelmet && (p.HelmetStyle == 0 || p.HelmetStyle == 1))
            {
                // FAST XP / OPS-CORE High-Cut with ARC rails, rear counterweight & NVG shroud
                AddPart(parent, "HelmetShell", PrimitiveType.Sphere, c + new Vector3(0f, 0.036f, -0.006f), Vector3.zero, new Vector3(0.218f, 0.178f, 0.236f), matHelmet);
                AddPart(parent, "ArcRailL", PrimitiveType.Cube, c + new Vector3(-0.106f, 0.028f, 0.006f), new Vector3(0f, 8f, -10f), new Vector3(0.012f, 0.022f, 0.104f), matDark);
                AddPart(parent, "ArcRailR", PrimitiveType.Cube, c + new Vector3(0.106f, 0.028f, 0.006f), new Vector3(0f, -8f, 10f), new Vector3(0.012f, 0.022f, 0.104f), matDark);
                AddPart(parent, "NvgShroud", PrimitiveType.Cube, c + new Vector3(0f, 0.056f, 0.106f), new Vector3(-16f, 0f, 0f), new Vector3(0.048f, 0.042f, 0.016f), matDark);
                AddPart(parent, "Counterweight", PrimitiveType.Cube, c + new Vector3(0f, 0.026f, -0.114f), new Vector3(12f, 0f, 0f), new Vector3(0.068f, 0.032f, 0.018f), matDark);
                if (p.HelmetStyle == 1)
                {
                    // OPS-CORE Ballistic Visor
                    AddPart(parent, "OpsVisor", PrimitiveType.Cube, c + new Vector3(0f, 0.004f, 0.112f), new Vector3(8f, 0f, 0f), new Vector3(0.172f, 0.060f, 0.014f), matVisor);
                }
            }
            else if (showHelmet && p.HelmetStyle == 2)
            {
                // 6B47 / Altyn heavy dome + armored face shield
                AddPart(parent, "AltynDome", PrimitiveType.Sphere, c + new Vector3(0f, 0.038f, -0.008f), Vector3.zero, new Vector3(0.232f, 0.184f, 0.244f), matHelmet);
                AddPart(parent, "AltynShield", PrimitiveType.Cube, c + new Vector3(0f, -0.008f, 0.114f), new Vector3(5f, 0f, 0f), new Vector3(0.186f, 0.112f, 0.020f), matHelmet);
                AddPart(parent, "AltynSlit", PrimitiveType.Cube, c + new Vector3(0f, 0.010f, 0.126f), new Vector3(5f, 0f, 0f), new Vector3(0.132f, 0.026f, 0.008f), matVisor);
            }
            else if (showHelmet && p.HelmetStyle == 3)
            {
                // Tactical Cap / Boonie
                AddPart(parent, "CapCrown", PrimitiveType.Sphere, c + new Vector3(0f, 0.046f, -0.006f), Vector3.zero, new Vector3(0.205f, 0.122f, 0.218f), matHelmet);
                AddPart(parent, "CapBrim", PrimitiveType.Cube, c + new Vector3(0f, 0.032f, 0.106f), new Vector3(8f, 0f, 0f), new Vector3(0.162f, 0.012f, 0.080f), matHelmet);
            }

            // 02 Eyewear
            if (showEyewear && (p.EyewearStyle == 0 || p.EyewearStyle == 1))
            {
                float h = p.EyewearStyle == 0 ? 0.034f : 0.028f;
                AddPart(parent, "GlassesFrame", PrimitiveType.Cube, c + new Vector3(0f, 0.002f, 0.106f), Vector3.zero, new Vector3(0.146f, h, 0.020f), matVisor);
                AddPart(parent, "GlassesBridge", PrimitiveType.Cube, c + new Vector3(0f, 0.017f, 0.108f), Vector3.zero, new Vector3(0.150f, 0.008f, 0.022f), matDark);
            }
            else if (showEyewear && p.EyewearStyle == 2)
            {
                AddPart(parent, "Goggles", PrimitiveType.Cube, c + new Vector3(0f, 0.004f, 0.106f), Vector3.zero, new Vector3(0.160f, 0.054f, 0.030f), matDark);
                AddPart(parent, "GogglesLens", PrimitiveType.Cube, c + new Vector3(0f, 0.004f, 0.120f), Vector3.zero, new Vector3(0.140f, 0.038f, 0.010f), matVisor);
            }

            // 03 Earpro (Peltor ComTac / Helmet Headset — suppress top headband when wearing a helmet so it never floats above shell!)
            if (showEarpro && p.EarproStyle < 2)
            {
                float ex = 0.108f;
                AddPart(parent, "EarCupL", PrimitiveType.Cylinder, c + new Vector3(-ex, -0.004f, -0.004f), new Vector3(0f, 0f, 90f), new Vector3(0.072f, 0.018f, 0.064f), matDark);
                AddPart(parent, "EarCupR", PrimitiveType.Cylinder, c + new Vector3(ex, -0.004f, -0.004f), new Vector3(0f, 0f, 90f), new Vector3(0.072f, 0.018f, 0.064f), matDark);
                AddPart(parent, "BoomMic", PrimitiveType.Cylinder, c + new Vector3(-0.066f, -0.042f, 0.072f), new Vector3(72f, -38f, 0f), new Vector3(0.009f, 0.048f, 0.009f), matDark);
                if (p.EarproStyle == 0 && (p.HelmetStyle >= 4 || isolatedSlot == OperatorSlotId.Earpro))
                {
                    AddPart(parent, "Headband", PrimitiveType.Cube, c + new Vector3(0f, 0.112f, -0.004f), Vector3.zero, new Vector3(0.214f, 0.012f, 0.024f), matDark);
                }
            }

            // 04 Face Cover
            if (showFace && p.FaceStyle == 0)
            {
                AddPart(parent, "Balaclava", PrimitiveType.Cube, c + new Vector3(0f, -0.054f, 0.044f), Vector3.zero, new Vector3(0.140f, 0.056f, 0.098f), matDark);
            }
            else if (showFace && p.FaceStyle == 1)
            {
                AddPart(parent, "HalfMask", PrimitiveType.Cube, c + new Vector3(0f, -0.052f, 0.074f), new Vector3(6f, 0f, 0f), new Vector3(0.152f, 0.062f, 0.068f), matHelmet);
            }
            else if (showFace && p.FaceStyle == 2)
            {
                AddPart(parent, "RespiratorBase", PrimitiveType.Cube, c + new Vector3(0f, -0.048f, 0.088f), Vector3.zero, new Vector3(0.124f, 0.066f, 0.052f), matDark);
                AddPart(parent, "FilterL", PrimitiveType.Cylinder, c + new Vector3(-0.054f, -0.056f, 0.112f), new Vector3(90f, 18f, 0f), new Vector3(0.044f, 0.022f, 0.044f), matDark);
                AddPart(parent, "FilterR", PrimitiveType.Cylinder, c + new Vector3(0.054f, -0.056f, 0.112f), new Vector3(90f, -18f, 0f), new Vector3(0.044f, 0.022f, 0.044f), matDark);
            }

            // Level-3 Helmet NVG mount
            if (showHelmet && p.HasNvg && p.HelmetStyle < 4)
            {
                GameObject nvg = ExternalWeaponMeshLoader.TryAttachGearModel(
                    parent, "gear_nvg",
                    c + new Vector3(0f, 0.048f, 0.118f),
                    new Vector3(8f, 0f, 0f), 0.78f, ownedMaterials);
                if (nvg == null)
                {
                    Material matNvgGlow = MakeMat("OpGear_NvgGlow", new Color(0.14f, 0.88f, 0.48f, 1f), 0.10f, 0.85f, ownedMaterials, emission: new Color(0.12f, 0.72f, 0.36f, 1f));
                    AddPart(parent, "NvgL", PrimitiveType.Cylinder, c + new Vector3(-0.032f, 0.036f, 0.130f), new Vector3(88f, 0f, 0f), new Vector3(0.026f, 0.036f, 0.026f), matDark);
                    AddPart(parent, "NvgR", PrimitiveType.Cylinder, c + new Vector3(0.032f, 0.036f, 0.130f), new Vector3(88f, 0f, 0f), new Vector3(0.026f, 0.036f, 0.026f), matDark);
                    AddPart(parent, "NvgLensL", PrimitiveType.Cylinder, c + new Vector3(-0.032f, 0.036f, 0.166f), new Vector3(88f, 0f, 0f), new Vector3(0.018f, 0.004f, 0.018f), matNvgGlow);
                    AddPart(parent, "NvgLensR", PrimitiveType.Cylinder, c + new Vector3(0.032f, 0.036f, 0.166f), new Vector3(88f, 0f, 0f), new Vector3(0.018f, 0.004f, 0.018f), matNvgGlow);
                }
            }
        }

        private static void BuildTorsoGear(
            Transform parent,
            Vector3 c,
            float frontZ,
            OperatorProfile p,
            Material matVest,
            Material matPouch,
            Material matDark,
            Material matIff,
            Material matScreen,
            Material matMedWhite,
            Material matMedRed,
            Material matBrass,
            Material matOlive,
            List<Material> ownedMaterials)
        {
            float vestW = 0.315f + p.VestStyle * 0.028f;
            float vestH = p.VestStyle == 0 ? 0.19f : (0.31f + p.VestStyle * 0.025f);
            float vestD = 0.235f + p.VestStyle * 0.024f;
            float fz = Mathf.Max(frontZ, vestD * 0.5f + 0.008f);

            // 07 Plate Carrier / Vest Shell
            if (p.VestStyle == 0)
            {
                AddPart(parent, "ChestRigPanel", PrimitiveType.Cube, c + new Vector3(0f, -0.04f, fz - 0.008f), Vector3.zero, new Vector3(0.30f, 0.15f, 0.042f), matVest);
            }
            else
            {
                AddPart(parent, "PlateFront", PrimitiveType.Cube, c + new Vector3(0f, 0.01f, fz - 0.014f), Vector3.zero, new Vector3(vestW, vestH, 0.046f), matVest);
                AddPart(parent, "PlateBack", PrimitiveType.Cube, c + new Vector3(0f, 0.01f, -(fz - 0.014f)), Vector3.zero, new Vector3(vestW, vestH, 0.042f), matVest);
                AddPart(parent, "CummerL", PrimitiveType.Cube, c + new Vector3(-vestW * 0.52f, -0.03f, 0f), Vector3.zero, new Vector3(0.032f, 0.16f, fz * 1.72f), matVest);
                AddPart(parent, "CummerR", PrimitiveType.Cube, c + new Vector3(vestW * 0.52f, -0.03f, 0f), Vector3.zero, new Vector3(0.032f, 0.16f, fz * 1.72f), matVest);
                AddPart(parent, "ShoulderL", PrimitiveType.Cube, c + new Vector3(-0.115f, vestH * 0.52f + 0.012f, 0f), Vector3.zero, new Vector3(0.068f, 0.024f, fz * 1.55f), matDark);
                AddPart(parent, "ShoulderR", PrimitiveType.Cube, c + new Vector3(0.115f, vestH * 0.52f + 0.012f, 0f), Vector3.zero, new Vector3(0.068f, 0.024f, fz * 1.55f), matDark);
            }
            if (p.VestStyle >= 2)
            {
                AddPart(parent, "GroinFlap", PrimitiveType.Cube, c + new Vector3(0f, -0.20f, fz + 0.008f), new Vector3(8f, 0f, 0f), new Vector3(0.18f, 0.13f, 0.026f), matVest);
            }
            if (p.VestStyle >= 3)
            {
                AddPart(parent, "PauldronL", PrimitiveType.Cube, c + new Vector3(-0.225f, 0.12f, 0f), new Vector3(0f, 0f, 14f), new Vector3(0.095f, 0.13f, 0.155f), matVest);
                AddPart(parent, "PauldronR", PrimitiveType.Cube, c + new Vector3(0.225f, 0.12f, 0f), new Vector3(0f, 0f, -14f), new Vector3(0.095f, 0.13f, 0.155f), matVest);
                AddPart(parent, "NeckCollar", PrimitiveType.Cylinder, c + new Vector3(0f, 0.21f, 0f), Vector3.zero, new Vector3(0.225f, 0.036f, 0.215f), matVest);
            }

            // Level-3 Vest Pouches
            int magCount = p.VestPouchPreset == 1 ? 4 : (p.VestPouchPreset == 2 ? 2 : 3);
            if (p.VestPouchPreset == 3)
            {
                // MG Box pouch
                AddPart(parent, "MgBoxL", PrimitiveType.Cube, c + new Vector3(-0.088f, -0.08f, fz + 0.032f), Vector3.zero, new Vector3(0.118f, 0.125f, 0.068f), matOlive);
                AddPart(parent, "MgBoxR", PrimitiveType.Cube, c + new Vector3(0.088f, -0.08f, fz + 0.032f), Vector3.zero, new Vector3(0.118f, 0.125f, 0.068f), matOlive);
            }
            else
            {
                float spacing = magCount == 4 ? 0.064f : 0.074f;
                float startX = -(magCount - 1) * spacing * 0.5f;
                float pw = p.VestPouchPreset == 2 ? 0.062f : 0.052f;
                for (int m = 0; m < magCount; m++)
                {
                    AddPart(parent, "MagPouch_" + m, PrimitiveType.Cube,
                        c + new Vector3(startX + m * spacing, -0.082f, fz + 0.024f), Vector3.zero,
                        new Vector3(pw, p.VestPouchPreset == 1 ? 0.132f : 0.115f, p.VestPouchPreset == 1 ? 0.048f : 0.036f), matPouch);
                }
            }

            // Level-3 ATAK Chest Phone (muted tactical olive-teal inside thicker dark bezel)
            if (p.HasChestPhone)
            {
                AddPart(parent, "AtakCase", PrimitiveType.Cube, c + new Vector3(0.004f, 0.072f, fz + 0.024f), new Vector3(-16f, 0f, 0f), new Vector3(0.128f, 0.078f, 0.020f), matDark);
                AddPart(parent, "AtakScreen", PrimitiveType.Cube, c + new Vector3(0.004f, 0.073f, fz + 0.035f), new Vector3(-16f, 0f, 0f), new Vector3(0.104f, 0.052f, 0.005f), matScreen);
            }

            // Level-3 PRC-152 Radio + Whip Antenna
            if (p.HasChestRadio)
            {
                AddPart(parent, "RadioBody", PrimitiveType.Cube, c + new Vector3(-0.138f, 0.045f, fz + 0.026f), Vector3.zero, new Vector3(0.054f, 0.128f, 0.038f), matDark);
                AddPart(parent, "RadioAnt", PrimitiveType.Cylinder, c + new Vector3(-0.146f, 0.215f, fz + 0.024f), new Vector3(0f, 0f, 8f), new Vector3(0.009f, 0.145f, 0.009f), matDark);
            }

            // Level-3 IFAK Medical Pouch (staggered cross Z prevents z-fighting with pouch or itself!)
            if (p.HasIfakPouch)
            {
                AddPart(parent, "IfakBox", PrimitiveType.Cube, c + new Vector3(0.136f, 0.035f, fz + 0.032f), Vector3.zero, new Vector3(0.072f, 0.088f, 0.032f), matMedWhite);
                AddPart(parent, "IfakV", PrimitiveType.Cube, c + new Vector3(0.136f, 0.035f, fz + 0.049f), Vector3.zero, new Vector3(0.016f, 0.046f, 0.004f), matMedRed);
                AddPart(parent, "IfakH", PrimitiveType.Cube, c + new Vector3(0.136f, 0.035f, fz + 0.0505f), Vector3.zero, new Vector3(0.046f, 0.016f, 0.004f), matMedRed);
            }

            // 06 Chest Patch (velcro backing frame + subdued team/callsign patch)
            if (p.PatchStyle < 3)
            {
                Material pMat = p.PatchStyle == 2 ? matMedRed : (p.PatchStyle == 1 ? matBrass : matIff);
                AddPart(parent, "PatchVelcro", PrimitiveType.Cube, c + new Vector3(0f, 0.132f, fz + 0.013f), Vector3.zero, new Vector3(0.094f, 0.038f, 0.006f), matDark);
                AddPart(parent, "Patch", PrimitiveType.Cube, c + new Vector3(0f, 0.132f, fz + 0.018f), Vector3.zero, new Vector3(0.086f, 0.030f, 0.006f), pMat);
            }

            // 08 Backpack
            if (p.BackpackStyle > 0)
            {
                Material bpMat = p.BackpackStyle == 2 ? matMedWhite : (p.BackpackStyle == 3 ? matDark : matVest);
                float bz = -(fz + 0.068f);
                AddPart(parent, "BackpackMain", PrimitiveType.Cube, c + new Vector3(0f, 0.005f, bz), Vector3.zero, new Vector3(0.28f, 0.34f, 0.135f), bpMat);
                AddPart(parent, "BackpackPocket", PrimitiveType.Cube, c + new Vector3(0f, -0.06f, bz - 0.074f), Vector3.zero, new Vector3(0.22f, 0.17f, 0.040f), matPouch);
                if (p.BackpackStyle == 2)
                {
                    AddPart(parent, "MedCrossV", PrimitiveType.Cube, c + new Vector3(0f, 0.06f, bz - 0.074f), Vector3.zero, new Vector3(0.036f, 0.12f, 0.012f), matMedRed);
                    AddPart(parent, "MedCrossH", PrimitiveType.Cube, c + new Vector3(0f, 0.06f, bz - 0.074f), Vector3.zero, new Vector3(0.12f, 0.036f, 0.012f), matMedRed);
                }
                else if (p.BackpackStyle == 3)
                {
                    AddPart(parent, "EwAntL", PrimitiveType.Cylinder, c + new Vector3(-0.085f, 0.29f, bz), new Vector3(-6f, 0f, 6f), new Vector3(0.012f, 0.22f, 0.012f), matDark);
                    AddPart(parent, "EwAntR", PrimitiveType.Cylinder, c + new Vector3(0.085f, 0.27f, bz), new Vector3(-6f, 0f, -6f), new Vector3(0.012f, 0.19f, 0.012f), matDark);
                }
            }
        }

        private static void BuildBeltGear(Transform parent, OperatorProfile p, Material matDark, Material matPouch, Material matOlive, Material matBrass)
        {
            float beltW = p.BeltStyle == 0 ? 0.375f : 0.355f;
            float beltH = p.BeltStyle == 0 ? 0.064f : 0.046f;
            AddPart(parent, "BeltBand", PrimitiveType.Cube, new Vector3(0f, 0.055f, 0f), Vector3.zero, new Vector3(beltW, beltH, 0.245f), matDark);
            if (p.BeltStyle == 0)
            {
                AddPart(parent, "HolsterR", PrimitiveType.Cube, new Vector3(0.198f, -0.025f, 0.015f), new Vector3(4f, 0f, -6f), new Vector3(0.054f, 0.145f, 0.085f), matPouch);
            }
            int visGrenades = Mathf.Clamp(p.GrenadeCount, 0, 4);
            for (int g = 0; g < visGrenades; g++)
            {
                float gx = -0.135f + g * 0.09f;
                AddPart(parent, "BeltGren_" + g, PrimitiveType.Sphere, new Vector3(gx, 0.048f, 0.138f), Vector3.zero, new Vector3(0.048f, 0.064f, 0.048f), matOlive);
                AddPart(parent, "BeltFuze_" + g, PrimitiveType.Cylinder, new Vector3(gx, 0.088f, 0.138f), Vector3.zero, new Vector3(0.016f, 0.016f, 0.016f), matBrass);
            }
        }

        public static void BuildIsolatedGearPreview(Transform parent, OperatorSlotId slot, OperatorProfile p, List<Material> ownedMaterials)
        {
            if (parent == null || p == null) return;
            Color hColor = OperatorLoadoutSystem.GetCamoPreviewColor(p.HelmetColor);
            Texture2D hTex = OperatorLoadoutSystem.GetCamoTexture(p.HelmetColor);
            Color vColor = OperatorLoadoutSystem.GetCamoPreviewColor(p.VestColor);
            Texture2D vTex = OperatorLoadoutSystem.GetCamoTexture(p.VestColor);
            Color darkTrim = new Color(0.11f, 0.115f, 0.11f, 1f);
            Color coyote = new Color(0.56f, 0.46f, 0.33f, 1f);
            Color iffCol = p.Team == 0 ? new Color(0.16f, 0.56f, 0.96f, 1f) : new Color(0.92f, 0.24f, 0.20f, 1f);
            Color screenCol = new Color(0.08f, 0.26f, 0.22f, 1f);

            Material matHelmet = MakeMat("Iso_Helmet", hColor, 0.16f, 0.28f, ownedMaterials, hTex, 2.0f);
            Material matVest = MakeMat("Iso_Vest", vColor, 0.10f, 0.24f, ownedMaterials, vTex, 2.2f);
            Material matDark = MakeMat("Iso_Dark", darkTrim, 0.20f, 0.34f, ownedMaterials);
            Material matPouch = MakeMat("Iso_Pouch", Color.Lerp(vColor, coyote, 0.28f) * 0.72f, 0.08f, 0.22f, ownedMaterials);
            Material matVisor = MakeMat("Iso_Visor", new Color(0.08f, 0.12f, 0.16f, 1f), 0.35f, 0.85f, ownedMaterials);
            Material matIff = MakeMat("Iso_IFF", iffCol, 0.06f, 0.25f, ownedMaterials, emission: iffCol * 0.08f);
            Material matScreen = MakeMat("Iso_Atak", screenCol, 0.12f, 0.72f, ownedMaterials, emission: screenCol * 0.22f);
            Material matMedWhite = MakeMat("Iso_MedW", new Color(0.78f, 0.80f, 0.78f, 1f), 0.05f, 0.22f, ownedMaterials);
            Material matMedRed = MakeMat("Iso_MedR", new Color(0.84f, 0.14f, 0.14f, 1f), 0.06f, 0.30f, ownedMaterials);
            Material matBrass = MakeMat("Iso_Brass", new Color(0.74f, 0.58f, 0.24f, 1f), 0.45f, 0.62f, ownedMaterials);
            Material matOlive = MakeMat("Iso_Olive", new Color(0.24f, 0.29f, 0.19f, 1f), 0.08f, 0.24f, ownedMaterials);

            GameObject holder = new GameObject(GearRootTag + "_Isolated");
            holder.transform.SetParent(parent, false);
            holder.transform.localPosition = new Vector3(0f, 1.06f, 0f);
            holder.transform.localScale = Vector3.one * (slot <= OperatorSlotId.Face ? 1.55f : 1.30f);

            switch (slot)
            {
                case OperatorSlotId.Helmet:
                case OperatorSlotId.Eyewear:
                case OperatorSlotId.Earpro:
                case OperatorSlotId.Face:
                    BuildHeadGear(holder.transform, Vector3.zero, p, matHelmet, matDark, matVisor, ownedMaterials, slot);
                    break;
                case OperatorSlotId.Belt:
                    BuildBeltGear(holder.transform, p, matDark, matPouch, matOlive, matBrass);
                    break;
                case OperatorSlotId.Backpack:
                    holder.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                    BuildTorsoGear(holder.transform, Vector3.zero, 0.135f, p, matVest, matPouch, matDark, matIff, matScreen, matMedWhite, matMedRed, matBrass, matOlive, ownedMaterials);
                    break;
                default:
                    BuildTorsoGear(holder.transform, Vector3.zero, 0.135f, p, matVest, matPouch, matDark, matIff, matScreen, matMedWhite, matMedRed, matBrass, matOlive, ownedMaterials);
                    break;
            }
        }
    }
}
