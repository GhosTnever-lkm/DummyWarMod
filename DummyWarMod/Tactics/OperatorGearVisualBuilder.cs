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
            const float yarnPhase = 1.570796327f;       // 4 texels
            const float crossingPhase = 0.785398163f;  // 8 texels
            const float slowPhase = 0.196349541f;      // 32 texels
            var h = new float[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    // Smooth alternating yarns, with a slight weave variation.
                    // Every period divides 64: repeat the tile without a discontinuity.
                    float u = x + 0.5f, v = y + 0.5f;
                    float warp = Mathf.Cos(u * yarnPhase + 0.22f * Mathf.Sin(v * slowPhase));
                    float weft = Mathf.Cos(v * yarnPhase + 0.22f * Mathf.Sin(u * slowPhase + yarnPhase));
                    float crossing = Mathf.Cos(u * crossingPhase) * Mathf.Cos(v * crossingPhase);
                    h[y * S + x] = (0.10f + 0.022f * crossing) * warp
                        + (0.085f - 0.020f * crossing) * weft;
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
                    Vector3 n = new Vector3((h[y * S + xm] - h[y * S + xp]) * 1.2f, (h[ym * S + x] - h[yp * S + x]) * 1.2f, 1f).normalized;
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
                filterMode = FilterMode.Trilinear,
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
                // A neutral multiplier preserves the relative chosen tint and pattern,
                // while keeping the brightly lit woven surface from looking washed out.
                const float textileTint = 0.90f;
                m.color = new Color(
                    Mathf.Lerp(0.84f, col.r, 0.35f) * textileTint,
                    Mathf.Lerp(0.84f, col.g, 0.35f) * textileTint,
                    Mathf.Lerp(0.84f, col.b, 0.35f) * textileTint, 1f);
                if (m.HasProperty("_BumpMap") && metallic < 0.30f)
                {
                    m.SetTexture("_BumpMap", EnsureCorduraBump());
                    float weaveScale = Mathf.Max(1f, Mathf.Round(texScale * 2f));
                    m.SetTextureScale("_BumpMap", new Vector2(weaveScale, weaveScale));
                    if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 0.45f);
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

        private static readonly Dictionary<string, Material> sharedBattleMats = new Dictionary<string, Material>(32, System.StringComparer.Ordinal);

        private static Material MakeSharedBattleMat(string key, Color col, float metallic, float gloss, Texture2D tex = null, float texScale = 2.4f, Color? emission = null)
        {
            if (sharedBattleMats.TryGetValue(key, out Material cached) && cached != null) return cached;
            Material m = MakeMat(key, col, metallic, gloss, null, tex, texScale, emission);
            m.enableInstancing = true;
            sharedBattleMats[key] = m;
            return m;
        }

        private static Material ResolveMat(bool isStudio, string key, Color col, float metallic, float gloss, List<Material> owned, Texture2D tex = null, float texScale = 2.4f, Color? emission = null)
        {
            if (!isStudio) return MakeSharedBattleMat(key, col, metallic, gloss, tex, texScale, emission);
            Material m = MakeMat(key, col, metallic, gloss, owned, tex, texScale, emission);
            m.enableInstancing = true;
            return m;
        }

        public static void ClearSharedMaterials()
        {
            foreach (var kv in sharedBattleMats)
            {
                if (kv.Value != null) Object.Destroy(kv.Value);
            }
            sharedBattleMats.Clear();
        }

        private static GameObject AddSculpted(Transform parent, string name, Mesh mesh, Vector3 pos, Material mat)
        {
            return ProceduralMeshCache.AddMeshObject(parent, name, mesh, mat, pos, Vector3.zero, null, ShadowCastingMode.Off, false);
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
            string tag = isStudio ? "OpGear" : "DW_SharedOp";

            Material matHelmet = ResolveMat(isStudio, $"{tag}_H_{p.HelmetColor}", hColor, 0.14f, 0.20f, ownedMaterials, hTex, 2.0f);
            Material matVest = ResolveMat(isStudio, $"{tag}_V_{p.VestColor}", vColor, 0.03f, 0.14f, ownedMaterials, vTex, 2.2f);
            Material matDark = ResolveMat(isStudio, $"{tag}_Dark", darkTrim, 0.14f, 0.34f, ownedMaterials);
            Material matPouch = ResolveMat(isStudio, $"{tag}_P_{p.VestColor}", Color.Lerp(vColor, coyote, 0.28f) * 0.72f, 0.02f, 0.12f, ownedMaterials);
            Material matVisor = ResolveMat(isStudio, $"{tag}_Visor", new Color(0.08f, 0.12f, 0.16f, 1f), 0.14f, 0.85f, ownedMaterials);
            Material matIff = ResolveMat(isStudio, $"{tag}_IFF_{p.Team}", iffCol, 0.06f, 0.25f, ownedMaterials, emission: iffCol * 0.08f);
            Material matScreen = ResolveMat(isStudio, $"{tag}_Atak", screenCol, 0.12f, 0.72f, ownedMaterials, emission: screenCol * 0.22f);
            Material matMedWhite = ResolveMat(isStudio, $"{tag}_MedW", new Color(0.78f, 0.80f, 0.78f, 1f), 0.05f, 0.22f, ownedMaterials);
            Material matMedRed = ResolveMat(isStudio, $"{tag}_MedR", new Color(0.84f, 0.14f, 0.14f, 1f), 0.06f, 0.30f, ownedMaterials);
            Material matBrass = ResolveMat(isStudio, $"{tag}_Brass", new Color(0.74f, 0.58f, 0.24f, 1f), 0.14f, 0.62f, ownedMaterials);
            Material matOlive = ResolveMat(isStudio, $"{tag}_Olive", new Color(0.24f, 0.29f, 0.19f, 1f), 0.08f, 0.24f, ownedMaterials);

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

            // 01 Helmet (sculpted combined meshes — 2 draw calls instead of 5-6)
            if (showHelmet && (p.HelmetStyle == 0 || p.HelmetStyle == 1))
            {
                AddSculpted(parent, "FastHelmetShell", ProceduralMeshCache.GetOrBuild("FastHelmetShell", WorldModelBuilder.FastHelmetShell), c, matHelmet);
                AddSculpted(parent, "FastHelmetHardware", ProceduralMeshCache.GetOrBuild("FastHelmetHardware", WorldModelBuilder.FastHelmetHardware), c, matDark);
                if (p.HelmetStyle == 1)
                {
                    AddSculpted(parent, "OpsVisor", ProceduralMeshCache.GetOrBuild("OpsVisor", WorldModelBuilder.OpsVisor), c, matVisor);
                }
            }
            else if (showHelmet && p.HelmetStyle == 2)
            {
                AddSculpted(parent, "AltynDome", ProceduralMeshCache.GetOrBuild("AltynDome", WorldModelBuilder.AltynDome), c, matHelmet);
                AddSculpted(parent, "AltynShield", ProceduralMeshCache.GetOrBuild("AltynShield", WorldModelBuilder.AltynShield), c, matHelmet);
                AddSculpted(parent, "AltynSlit", ProceduralMeshCache.GetOrBuild("AltynSlit", WorldModelBuilder.AltynSlit), c, matVisor);
            }
            else if (showHelmet && p.HelmetStyle == 3)
            {
                AddSculpted(parent, "TacticalCap", ProceduralMeshCache.GetOrBuild("TacticalCap", WorldModelBuilder.TacticalCap), c, matHelmet);
            }

            // 02 Eyewear (curved wraparound frame + lenses)
            if (showEyewear && p.EyewearStyle >= 0 && p.EyewearStyle <= 2)
            {
                int ew = p.EyewearStyle;
                AddSculpted(parent, "EyewearFrame", ProceduralMeshCache.GetOrBuild("EyewearFrame_" + ew, () => WorldModelBuilder.EyewearFrame(ew)), c, matDark);
                AddSculpted(parent, "EyewearLens", ProceduralMeshCache.GetOrBuild("EyewearLens_" + ew, () => WorldModelBuilder.EyewearLens(ew)), c, matVisor);
            }

            // 03 Earpro (contoured Peltor ComTac earcups + boom mic, headband suppressed under helmet)
            if (showEarpro && p.EarproStyle < 2)
            {
                bool withBand = p.EarproStyle == 0 && (p.HelmetStyle >= 4 || isolatedSlot == OperatorSlotId.Earpro);
                string ek = withBand ? "Earpro_Band" : "Earpro_NoBand";
                AddSculpted(parent, "EarproHeadset", ProceduralMeshCache.GetOrBuild(ek, () => WorldModelBuilder.EarproHeadset(withBand)), c, matDark);
            }

            // 04 Face Cover (sculpted balaclava / contoured half-mask / twin-filter respirator)
            if (showFace && p.FaceStyle >= 0 && p.FaceStyle <= 2)
            {
                int fs = p.FaceStyle;
                Material fMat = fs == 1 ? matHelmet : matDark;
                AddSculpted(parent, "FaceGear", ProceduralMeshCache.GetOrBuild("FaceGear_" + fs, () => WorldModelBuilder.FaceGear(fs)), c, fMat);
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
            string fzKey = fz.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);

            // 07 Sculpted Plate Carrier / Vest Shell (1-2 draw calls instead of 8-11!)
            int vs = Mathf.Clamp(p.VestStyle, 0, 3);
            AddSculpted(parent, "VestBody", ProceduralMeshCache.GetOrBuild($"VestBody_{vs}_{fzKey}", () => WorldModelBuilder.VestBody(vs, fz)), c, matVest);
            if (vs >= 1)
            {
                AddSculpted(parent, "VestStraps", ProceduralMeshCache.GetOrBuild($"VestStraps_{vs}_{fzKey}", () => WorldModelBuilder.VestShoulderStraps(vs, fz)), c, matDark);
            }

            // Level-3 Vest Pouches (1 combined mesh instead of 2-4!)
            int pp = Mathf.Clamp(p.VestPouchPreset, 0, 3);
            AddSculpted(parent, "VestPouches", ProceduralMeshCache.GetOrBuild($"VestPouches_{pp}_{fzKey}", () => WorldModelBuilder.VestPouches(pp, fz)),
                c, pp == 3 ? matOlive : matPouch);

            // Level-3 ATAK Chest Phone (muted tactical olive-teal inside thicker dark bezel)
            if (p.HasChestPhone)
            {
                AddPart(parent, "AtakCase", PrimitiveType.Cube, c + new Vector3(0.004f, 0.072f, fz + 0.024f), new Vector3(-16f, 0f, 0f), new Vector3(0.128f, 0.078f, 0.020f), matDark);
                AddPart(parent, "AtakScreen", PrimitiveType.Cube, c + new Vector3(0.004f, 0.073f, fz + 0.035f), new Vector3(-16f, 0f, 0f), new Vector3(0.104f, 0.052f, 0.005f), matScreen);
            }

            // Level-3 PRC-152 Radio + tapered Whip Antenna (1 combined mesh)
            if (p.HasChestRadio)
            {
                AddSculpted(parent, "ChestRadio", ProceduralMeshCache.GetOrBuild("ChestRadio_" + fzKey, () => WorldModelBuilder.ChestRadio(fz)), c, matDark);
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

            // 08 Backpack (sculpted combined shell + pocket with compression straps)
            if (p.BackpackStyle > 0)
            {
                int bs = p.BackpackStyle;
                Material bpMat = bs == 2 ? matMedWhite : (bs == 3 ? matDark : matVest);
                AddSculpted(parent, "BackpackMain", ProceduralMeshCache.GetOrBuild($"BackpackShell_{bs}_{fzKey}", () => WorldModelBuilder.BackpackShell(bs, fz)), c, bpMat);
                AddSculpted(parent, "BackpackPocket", ProceduralMeshCache.GetOrBuild("BackpackPocket_" + fzKey, () => WorldModelBuilder.BackpackPocket(fz)), c, matPouch);
                if (bs == 2)
                {
                    float bz = -(fz + 0.068f);
                    AddPart(parent, "MedCrossV", PrimitiveType.Cube, c + new Vector3(0f, 0.06f, bz - 0.074f), Vector3.zero, new Vector3(0.036f, 0.12f, 0.012f), matMedRed);
                    AddPart(parent, "MedCrossH", PrimitiveType.Cube, c + new Vector3(0f, 0.06f, bz - 0.074f), Vector3.zero, new Vector3(0.12f, 0.036f, 0.012f), matMedRed);
                }
            }
        }

        private static void BuildBeltGear(Transform parent, OperatorProfile p, Material matDark, Material matPouch, Material matOlive, Material matBrass)
        {
            int bs = p.BeltStyle;
            AddSculpted(parent, "WarBelt", ProceduralMeshCache.GetOrBuild("WarBelt_" + bs, () => WorldModelBuilder.WarBelt(bs)), Vector3.zero, matDark);
            if (bs == 0)
            {
                AddSculpted(parent, "BeltHolster", ProceduralMeshCache.GetOrBuild("BeltHolster", WorldModelBuilder.BeltHolster), Vector3.zero, matPouch);
            }
            int visGrenades = Mathf.Clamp(p.GrenadeCount, 0, 4);
            if (visGrenades > 0)
            {
                AddSculpted(parent, "BeltGrenades", ProceduralMeshCache.GetOrBuild("BeltGrenBody_" + visGrenades, () => WorldModelBuilder.BeltGrenadeBodies(visGrenades)), Vector3.zero, matOlive);
                AddSculpted(parent, "BeltFuzes", ProceduralMeshCache.GetOrBuild("BeltGrenFuze_" + visGrenades, () => WorldModelBuilder.BeltGrenadeFuzes(visGrenades)), Vector3.zero, matBrass);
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

            Material matHelmet = MakeMat("Iso_Helmet", hColor, 0.14f, 0.20f, ownedMaterials, hTex, 2.0f);
            Material matVest = MakeMat("Iso_Vest", vColor, 0.03f, 0.14f, ownedMaterials, vTex, 2.2f);
            Material matDark = MakeMat("Iso_Dark", darkTrim, 0.20f, 0.34f, ownedMaterials);
            Material matPouch = MakeMat("Iso_Pouch", Color.Lerp(vColor, coyote, 0.28f) * 0.72f, 0.02f, 0.12f, ownedMaterials);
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
