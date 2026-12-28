using System;
using System.Collections.Generic;
using UnityEngine;

namespace DummyWarMod.Maps
{
    /// <summary>
    /// Procedural 64x64 mipmapped tile textures + lightweight modular architectural props
    /// (rooms with doors/frames, framed windows, stepped staircases over smooth NavMesh ramps,
    /// detailed military trucks/pickups, ribbed shipping containers, room furniture, street lamps, trees).
    /// Performance contract: decorative details ALWAYS have withCollider=false so PhysX & NavMesh
    /// stay ultra-fast (250+ FPS, 0 stuck bots) while maps look richly detailed.
    /// </summary>
    public sealed partial class TestRoomBuilder
    {
        private Material matAsphalt;
        private Material matGrass;
        private Material matConcreteTile;
        private Material matBrick;
        private Material matPlaster;
        private Material matPlasterBlue;
        private Material matPlasterSand;
        private Material matWoodPlank;
        private Material matTileFloor;
        private Material matContainer;
        private Material matContainerRed;
        private Material matContainerBlue;
        private Material matRoof;
        private Material matDarkMetal;
        private Material matGlassTint;
        private Material matRoadMark;
        private Material matCurb;
        private Material matFabric;
        private Material matDangerStripe;
        private Material matFoliage;

        private readonly List<Texture2D> extraTextures = new List<Texture2D>(32);
        private Texture2D normBrick, normAsphalt, normGrass, normConcrete, normTile, normPlank, normRibbed, normPlaster, normRoof;
        private Texture2D contactAoTex;
        private Material contactAoMat;
        private Mesh contactAoQuadMesh;
        private DummyWarMod.Optimization.InstancedBatchBucket contactAoBucket;
        private readonly List<Matrix4x4> contactAoMatrices = new List<Matrix4x4>(512);
        private const int MaxContactAoStrips = 512;

        private static readonly Color DayAsphaltColor = new Color(0.30f, 0.31f, 0.33f);
        private static readonly Color DayGrassColor = new Color(0.39f, 0.46f, 0.30f);
        private static readonly Color DayConcreteTileColor = new Color(0.62f, 0.63f, 0.61f);
        private static readonly Color DayBrickColor = new Color(0.66f, 0.42f, 0.33f);
        private static readonly Color DayPlasterColor = new Color(0.84f, 0.81f, 0.74f);
        private static readonly Color DayPlasterBlueColor = new Color(0.64f, 0.69f, 0.75f);
        private static readonly Color DayPlasterSandColor = new Color(0.79f, 0.73f, 0.61f);
        private static readonly Color DayWoodPlankColor = new Color(0.60f, 0.45f, 0.30f);
        private static readonly Color DayTileFloorColor = new Color(0.72f, 0.72f, 0.70f);
        private static readonly Color DayContainerColor = new Color(0.28f, 0.41f, 0.34f);
        private static readonly Color DayContainerRedColor = new Color(0.58f, 0.25f, 0.22f);
        private static readonly Color DayContainerBlueColor = new Color(0.24f, 0.36f, 0.52f);
        private static readonly Color DayRoofColor = new Color(0.32f, 0.34f, 0.37f);
        private static readonly Color DayDarkMetalColor = new Color(0.21f, 0.23f, 0.26f);
        private static readonly Color DayGlassTintColor = new Color(0.18f, 0.27f, 0.35f);
        private static readonly Color DayRoadMarkColor = new Color(0.86f, 0.85f, 0.78f);
        private static readonly Color DayCurbColor = new Color(0.68f, 0.68f, 0.66f);
        private static readonly Color DayFabricColor = new Color(0.42f, 0.27f, 0.24f);
        private static readonly Color DayDangerStripeColor = new Color(0.88f, 0.88f, 0.86f);
        private static readonly Color DayFoliageColor = new Color(0.27f, 0.39f, 0.22f);

        private void EnsureExtraMissionMaterials(Shader std)
        {
            if (std == null || matAsphalt != null) return;

            Texture2D texBrick = BuildBrickTex(out normBrick);
            Texture2D texAsphalt = BuildNoiseTex(0.84f, 1.0f, 17, out normAsphalt, 1.85f);
            Texture2D texGrass = BuildGrassTex(out normGrass);
            Texture2D texConcrete = BuildTileGridTex(0.96f, 0.78f, 64, 31, out normConcrete);
            Texture2D texTile = BuildTileGridTex(0.98f, 0.82f, 32, 47, out normTile);
            Texture2D texPlank = BuildWoodPlankTex(out normPlank);
            Texture2D texRibbed = BuildRibbedMetalTex(out normRibbed);
            Texture2D texPlaster = BuildNoiseTex(0.92f, 1.0f, 73, out normPlaster, 1.15f);
            Texture2D texFabric = BuildFabricTex(out Texture2D normFabric);
            Texture2D texDanger = BuildDangerStripeTex();
            Texture2D texRoof = BuildRoofShingleTex(out normRoof);

            static void BindNormal(Material m, Texture2D norm, float bumpScale)
            {
                if (m == null || norm == null || !m.HasProperty("_BumpMap")) return;
                if (ModConfig.EnablePbrArenaMaterials != null && !ModConfig.EnablePbrArenaMaterials.Value) return;
                m.SetTexture("_BumpMap", norm);
                m.SetTextureScale("_BumpMap", m.mainTextureScale);
                if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", bumpScale);
                m.EnableKeyword("_NORMALMAP");
            }

            Material Make(string name, Color c, Texture2D tex, Texture2D norm, float bumpScale = 0.8f, float tileX = 1f, float tileY = 1f, float gloss = 0.08f, float metal = 0f)
            {
                Material m = new Material(std) { name = name, color = c, enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
                if (tex != null)
                {
                    m.mainTexture = tex;
                    m.mainTextureScale = new Vector2(tileX, tileY);
                }
                if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
                BindNormal(m, norm, bumpScale);
                return m;
            }

            matAsphalt = Make("Map_Asphalt", DayAsphaltColor, texAsphalt, normAsphalt, 0.85f, 6f, 6f, 0.12f);
            matGrass = Make("Map_Grass", DayGrassColor, texGrass, normGrass, 0.72f, 10f, 10f, 0.04f);
            matConcreteTile = Make("Map_ConcreteTile", DayConcreteTileColor, texConcrete, normConcrete, 0.90f, 6f, 6f, 0.12f);
            matBrick = Make("Map_Brick", DayBrickColor, texBrick, normBrick, 1.15f, 2.5f, 1.5f, 0.07f);
            matPlaster = Make("Map_Plaster", DayPlasterColor, texPlaster, normPlaster, 0.65f, 2f, 2f, 0.06f);
            matPlasterBlue = Make("Map_PlasterBlue", DayPlasterBlueColor, texPlaster, normPlaster, 0.65f, 2f, 2f, 0.07f);
            matPlasterSand = Make("Map_PlasterSand", DayPlasterSandColor, texPlaster, normPlaster, 0.65f, 2f, 2f, 0.06f);
            matWoodPlank = Make("Map_WoodPlank", DayWoodPlankColor, texPlank, normPlank, 0.95f, 3f, 3f, 0.15f);
            matTileFloor = Make("Map_TileFloor", DayTileFloorColor, texTile, normTile, 0.78f, 5f, 5f, 0.18f);
            matContainer = Make("Map_ContainerGreen", DayContainerColor, texRibbed, normRibbed, 1.10f, 2f, 1f, 0.20f, 0.16f);
            matContainerRed = Make("Map_ContainerRed", DayContainerRedColor, texRibbed, normRibbed, 1.10f, 2f, 1f, 0.20f, 0.16f);
            matContainerBlue = Make("Map_ContainerBlue", DayContainerBlueColor, texRibbed, normRibbed, 1.10f, 2f, 1f, 0.20f, 0.16f);
            matRoof = Make("Map_Roof", DayRoofColor, texRoof, normRoof, 0.95f, 4f, 4f, 0.10f);
            matDarkMetal = Make("Map_DarkMetal", DayDarkMetalColor, texPlaster, normPlaster, 0.45f, 1f, 1f, 0.28f, 0.30f);
            matGlassTint = Make("Map_GlassTint", DayGlassTintColor, null, null, 0f, 1f, 1f, 0.68f, 0.15f);
            matRoadMark = Make("Map_RoadMark", DayRoadMarkColor, texPlaster, normPlaster, 0.45f, 1f, 1f, 0.05f);
            matCurb = Make("Map_Curb", DayCurbColor, texPlaster, normConcrete, 0.70f, 2f, 1f, 0.09f);
            matFabric = Make("Map_Fabric", DayFabricColor, texFabric, normFabric, 0.55f, 2f, 2f, 0.04f);
            matDangerStripe = Make("Map_DangerStripe", DayDangerStripeColor, texDanger, normPlaster, 0.40f, 2f, 1f, 0.12f);
            matFoliage = Make("Map_Foliage", DayFoliageColor, texGrass, normGrass, 0.65f, 2f, 2f, 0.04f);

            // Also enrich base materials with matching PBR textures + normal relief
            if (matSandbag != null && matSandbag.mainTexture == null)
            {
                matSandbag.mainTexture = texBrick;
                matSandbag.mainTextureScale = new Vector2(2f, 1.5f);
                BindNormal(matSandbag, normBrick, 1.05f);
            }
            if (matCrate != null && matCrate.mainTexture == null)
            {
                matCrate.mainTexture = texPlank;
                matCrate.mainTextureScale = new Vector2(1.5f, 1.5f);
                BindNormal(matCrate, normPlank, 0.90f);
            }
            if (matOuterWall != null && matOuterWall.mainTexture == null)
            {
                matOuterWall.mainTexture = texConcrete;
                matOuterWall.mainTextureScale = new Vector2(4f, 1.5f);
                BindNormal(matOuterWall, normConcrete, 0.85f);
            }
            if (matInnerWall != null && matInnerWall.mainTexture == null)
            {
                matInnerWall.mainTexture = texPlaster;
                matInnerWall.mainTextureScale = new Vector2(3f, 1.5f);
                BindNormal(matInnerWall, normPlaster, 0.65f);
            }
            if (matBarricade != null && matBarricade.mainTexture == null)
            {
                matBarricade.mainTexture = texConcrete;
                matBarricade.mainTextureScale = new Vector2(2f, 1f);
                BindNormal(matBarricade, normConcrete, 0.85f);
            }
            if (matWood != null && matWood.mainTexture == null)
            {
                matWood.mainTexture = texPlank;
                matWood.mainTextureScale = new Vector2(2f, 1f);
                BindNormal(matWood, normPlank, 0.85f);
            }
            if (matTrenchEarth != null && matTrenchEarth.mainTexture == null)
            {
                matTrenchEarth.mainTexture = texAsphalt;
                matTrenchEarth.mainTextureScale = new Vector2(6f, 6f);
                BindNormal(matTrenchEarth, normAsphalt, 1.15f);
            }
            if (matTrenchBerm != null && matTrenchBerm.mainTexture == null)
            {
                matTrenchBerm.mainTexture = texGrass;
                matTrenchBerm.mainTextureScale = new Vector2(4f, 4f);
                BindNormal(matTrenchBerm, normGrass, 0.95f);
            }
            if (matFloor != null && matFloor.mainTexture == null)
            {
                matFloor.mainTexture = texConcrete;
                matFloor.mainTextureScale = new Vector2(5f, 5f);
                BindNormal(matFloor, normConcrete, 0.80f);
            }

            EnsureContactAoAssets();
        }

        private void DestroyExtraMissionMaterials()
        {
            DestroyMaterial(ref matAsphalt);
            DestroyMaterial(ref matGrass);
            DestroyMaterial(ref matConcreteTile);
            DestroyMaterial(ref matBrick);
            DestroyMaterial(ref matPlaster);
            DestroyMaterial(ref matPlasterBlue);
            DestroyMaterial(ref matPlasterSand);
            DestroyMaterial(ref matWoodPlank);
            DestroyMaterial(ref matTileFloor);
            DestroyMaterial(ref matContainer);
            DestroyMaterial(ref matContainerRed);
            DestroyMaterial(ref matContainerBlue);
            DestroyMaterial(ref matRoof);
            DestroyMaterial(ref matDarkMetal);
            DestroyMaterial(ref matGlassTint);
            DestroyMaterial(ref matRoadMark);
            DestroyMaterial(ref matCurb);
            DestroyMaterial(ref matFabric);
            DestroyMaterial(ref matDangerStripe);
            DestroyMaterial(ref matFoliage);

            for (int i = 0; i < extraTextures.Count; i++)
            {
                if (extraTextures[i] != null) Destroy(extraTextures[i]);
            }
            extraTextures.Clear();
            normBrick = normAsphalt = normGrass = normConcrete = normTile = normPlank = normRibbed = normPlaster = normRoof = null;
            if (contactAoMat != null) { Destroy(contactAoMat); contactAoMat = null; }
            if (contactAoTex != null) { Destroy(contactAoTex); contactAoTex = null; }
            if (contactAoQuadMesh != null) { Destroy(contactAoQuadMesh); contactAoQuadMesh = null; }
            contactAoBucket = null;
            contactAoMatrices.Clear();
        }

        private void EnsureContactAoAssets()
        {
            if (contactAoBucket != null) return;
            const int S = 32;
            contactAoTex = new Texture2D(S, S, TextureFormat.RGBA32, true)
            {
                name = "Map_ContactAoStrip",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                float v = y / (float)(S - 1);
                float a = (1f - v) * (1f - v) * 0.42f;
                byte ab = (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                for (int x = 0; x < S; x++)
                    px[y * S + x] = new Color32(0, 0, 0, ab);
            }
            contactAoTex.SetPixels32(px);
            contactAoTex.Apply(true, true);

            contactAoQuadMesh = new Mesh { name = "Map_ContactAoQuad", hideFlags = HideFlags.HideAndDontSave };
            contactAoQuadMesh.vertices = new[]
            {
                new Vector3(-0.5f, 0f, 0f),
                new Vector3( 0.5f, 0f, 0f),
                new Vector3( 0.5f, 0f, 1f),
                new Vector3(-0.5f, 0f, 1f)
            };
            contactAoQuadMesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            };
            contactAoQuadMesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            contactAoQuadMesh.RecalculateNormals();

            Shader sh = Shader.Find("Legacy Shaders/Particles/Alpha Blended") ?? Shader.Find("Sprites/Default");
            if (sh != null)
            {
                contactAoMat = new Material(sh)
                {
                    name = "Map_ContactAoMat",
                    mainTexture = contactAoTex,
                    color = Color.white,
                    enableInstancing = true,
                    renderQueue = 2460,
                    hideFlags = HideFlags.HideAndDontSave
                };
                contactAoBucket = new DummyWarMod.Optimization.InstancedBatchBucket(
                    contactAoQuadMesh, contactAoMat, MaxContactAoStrips, UnityEngine.Rendering.ShadowCastingMode.Off, false);
            }
        }

        private void RecordContactAoForBox(Vector3 localPos, Vector3 size, float yawDeg)
        {
            if (contactAoMatrices.Count >= MaxContactAoStrips - 4) return;
            if (ModConfig.EnablePbrArenaMaterials != null && !ModConfig.EnablePbrArenaMaterials.Value) return;
            float bottomY = localPos.y - size.y * 0.5f;
            if (size.y < 0.65f || Mathf.Abs(bottomY) > 0.14f) return;
            if (size.x < 0.45f && size.z < 0.45f) return;
            if (size.x > 30f && size.z > 20f) return;

            Vector3 worldBase = RoomOrigin + new Vector3(localPos.x, 0.008f, localPos.z);
            Quaternion qYaw = Quaternion.Euler(0f, yawDeg, 0f);
            float skirtW = 0.36f;

            void PushEdge(Vector3 localOffset, float edgeLen, float edgeYaw)
            {
                if (edgeLen < 0.40f || contactAoMatrices.Count >= MaxContactAoStrips) return;
                Vector3 wp = worldBase + qYaw * localOffset;
                Quaternion rot = qYaw * Quaternion.Euler(0f, edgeYaw, 0f);
                contactAoMatrices.Add(Matrix4x4.TRS(wp, rot, new Vector3(edgeLen, 1f, skirtW)));
            }

            PushEdge(new Vector3(0f, 0f, size.z * 0.5f), size.x, 0f);
            PushEdge(new Vector3(0f, 0f, -size.z * 0.5f), size.x, 180f);
            PushEdge(new Vector3(size.x * 0.5f, 0f, 0f), size.z, 90f);
            PushEdge(new Vector3(-size.x * 0.5f, 0f, 0f), size.z, -90f);
        }

        private void ApplyExtraMissionLighting(float s)
        {
            var weather = DummyWarMod.Tactics.DynamicWeatherAndAcousticsSystem.Instance != null
                ? DummyWarMod.Tactics.DynamicWeatherAndAcousticsSystem.Instance.CurrentWeather
                : DummyWarMod.Simulation.WeatherMode.Clear;
            bool pbrWet = ModConfig.EnablePbrArenaMaterials == null || ModConfig.EnablePbrArenaMaterials.Value;

            void S(Material m, Color c, float k, DummyWarMod.Simulation.PbrSurfaceClass surf, float baseGloss)
            {
                if (m == null) return;
                float dark = k;
                float gloss = baseGloss;
                if (pbrWet)
                {
                    var w = DummyWarMod.Simulation.GraphicsVfxModel.EvaluateSurfaceWetness(surf, weather, baseGloss);
                    dark *= w.AlbedoDarkenMult;
                    gloss = w.WetGlossiness;
                }
                float floor = k < 0.55f ? 0.045f : 0f;
                m.color = new Color(
                    Mathf.Clamp(c.r * dark, floor, 1f),
                    Mathf.Clamp(c.g * dark, floor, 1f),
                    Mathf.Clamp(c.b * dark, floor, 1f),
                    1f);
                if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
            }
            S(matAsphalt, DayAsphaltColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Asphalt, 0.12f);
            S(matGrass, DayGrassColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Earth, 0.04f);
            S(matConcreteTile, DayConcreteTileColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Concrete, 0.12f);
            S(matBrick, DayBrickColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Brick, 0.07f);
            S(matPlaster, DayPlasterColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Plaster, 0.06f);
            S(matPlasterBlue, DayPlasterBlueColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Plaster, 0.07f);
            S(matPlasterSand, DayPlasterSandColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Plaster, 0.06f);
            S(matWoodPlank, DayWoodPlankColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Wood, 0.15f);
            S(matTileFloor, DayTileFloorColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Concrete, 0.18f);
            S(matContainer, DayContainerColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Metal, 0.20f);
            S(matContainerRed, DayContainerRedColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Metal, 0.20f);
            S(matContainerBlue, DayContainerBlueColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Metal, 0.20f);
            S(matRoof, DayRoofColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Roof, 0.10f);
            S(matDarkMetal, DayDarkMetalColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Metal, 0.28f);
            S(matGlassTint, DayGlassTintColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Metal, 0.68f);
            S(matRoadMark, DayRoadMarkColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Asphalt, 0.05f);
            S(matCurb, DayCurbColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Concrete, 0.09f);
            S(matFabric, DayFabricColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Fabric, 0.04f);
            S(matDangerStripe, DayDangerStripeColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Concrete, 0.12f);
            S(matFoliage, DayFoliageColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Earth, 0.04f);
            S(matFloor, DayFloorColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Concrete, 0.12f);
            S(matOuterWall, DayOuterWallColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Concrete, 0.06f);
            S(matInnerWall, DayInnerWallColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Plaster, 0.06f);
            S(matBarricade, DayBarricadeColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Concrete, 0.08f);
            S(matWood, DayWoodColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Wood, 0.10f);
            S(matCrate, DayCrateColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Wood, 0.12f);
            S(matTrenchEarth, DayTrenchEarthColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Earth, 0.05f);
            S(matTrenchBerm, DayTrenchBermColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Earth, 0.04f);
            S(matSandbag, DaySandbagColor, s, DummyWarMod.Simulation.PbrSurfaceClass.Fabric, 0.05f);
        }

        // ---------------- PROCEDURAL 128x128 PBR TEXTURE + NORMAL MAP GENERATORS ----------------

        private Texture2D FinalizeTex(string name, Color32[] px, int size, bool linear = false)
        {
            Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, true, linear)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            t.SetPixels32(px);
            t.Apply(true, true);
            extraTextures.Add(t);
            return t;
        }

        private Texture2D BuildNormalFromHeight(string name, float[] h, int size, float strength)
        {
            var px = new Color32[size * size];
            int mask = size - 1;
            for (int y = 0; y < size; y++)
            {
                int ym = (y - 1) & mask;
                int yp = (y + 1) & mask;
                for (int x = 0; x < size; x++)
                {
                    int xm = (x - 1) & mask;
                    int xp = (x + 1) & mask;
                    float dx = (h[y * size + xm] - h[y * size + xp]) * strength;
                    float dy = (h[ym * size + x] - h[yp * size + x]) * strength;
                    Vector3 n = new Vector3(dx, dy, 1f).normalized;
                    px[y * size + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255);
                }
            }
            return FinalizeTex(name, px, size, linear: true);
        }

        private static float Hash01(int x, int y, int seed)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + seed * 1442695041;
                h = (h ^ (h >> 13)) * 1274126177;
                h ^= h >> 16;
                return (h & 0xFFFF) / 65535f;
            }
        }

        // Periodic value noise on a lattice whose cells divide the texture size.
        // Smooth interpolation removes the square blocks from the old coarse hashes.
        private static float PeriodicNoise01(int x, int y, int size, int stepX, int stepY, int seed)
        {
            x = ((x % size) + size) % size;
            y = ((y % size) + size) % size;
            int cellsX = size / stepX, cellsY = size / stepY;
            int x0 = x / stepX, y0 = y / stepY;
            int x1 = (x0 + 1) % cellsX, y1 = (y0 + 1) % cellsY;
            float u = (x % stepX) / (float)stepX, v = (y % stepY) / (float)stepY;
            u = u * u * (3f - 2f * u);
            v = v * v * (3f - 2f * v);
            float a = Mathf.Lerp(Hash01(x0, y0, seed), Hash01(x1, y0, seed), u);
            float b = Mathf.Lerp(Hash01(x0, y1, seed), Hash01(x1, y1, seed), u);
            return Mathf.Lerp(a, b, v);
        }

        private Texture2D BuildNoiseTex(float minV, float maxV, int seed, out Texture2D normalMap, float bumpStrength)
        {
            const int S = 128;
            var px = new Color32[S * S];
            var h = new float[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float n = Hash01(x, y, seed) * 0.50f
                        + PeriodicNoise01(x, y, S, 4, 4, seed + 5) * 0.30f
                        + PeriodicNoise01(x, y, S, 16, 16, seed + 13) * 0.20f;
                    h[y * S + x] = n;
                    byte v = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(minV, maxV, n) * 255f), 0, 255);
                    px[y * S + x] = new Color32(v, v, v, 255);
                }
            }
            normalMap = BuildNormalFromHeight("MapNorm_Noise_" + seed, h, S, bumpStrength);
            return FinalizeTex("MapTex_Noise_" + seed, px, S);
        }

        // A restrained interlaced weave for upholstery and blankets, not stone grit.
        // A single shared pair is allocated with mipmaps and freed by extraTextures.
        private Texture2D BuildFabricTex(out Texture2D normalMap)
        {
            const int S = 128;
            const float ThreadAngle = 6.2831853f / 4f;
            var px = new Color32[S * S];
            var h = new float[S * S];
            for (int y = 0; y < S; y++)
            {
                float weft = 0.5f + 0.5f * Mathf.Cos(y * ThreadAngle);
                float row = Mathf.Cos(y * ThreadAngle * 0.5f);
                for (int x = 0; x < S; x++)
                {
                    float warp = 0.5f + 0.5f * Mathf.Cos(x * ThreadAngle);
                    float crossing = 0.5f + 0.5f * Mathf.Cos(x * ThreadAngle * 0.5f) * row;
                    float weave = Mathf.Lerp(weft, warp, crossing);
                    float shade = PeriodicNoise01(x, y, S, 32, 32, 137) - 0.5f;
                    float lint = Hash01(x, y, 151) - 0.5f;
                    float value = Mathf.Clamp(0.925f + weave * 0.045f + shade * 0.025f + lint * 0.012f, 0.89f, 1.0f);
                    h[y * S + x] = 0.50f + weave * 0.08f + (warp + weft) * 0.015f + lint * 0.008f;
                    byte c = (byte)Mathf.RoundToInt(value * 255f);
                    px[y * S + x] = new Color32(c, c, c, 255);
                }
            }
            normalMap = BuildNormalFromHeight("MapNorm_Fabric", h, S, 1.4f);
            return FinalizeTex("MapTex_Fabric", px, S);
        }

        private Texture2D BuildGrassTex(out Texture2D normalMap)
        {
            const int S = 128;
            var px = new Color32[S * S];
            var h = new float[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float macro = Hash01(x >> 3, y >> 3, 11);
                    float mid = Hash01(x >> 1, y >> 1, 19);
                    float micro = Hash01(x, y, 29);
                    h[y * S + x] = macro * 0.25f + mid * 0.35f + micro * 0.40f;
                    float r = Mathf.Lerp(0.75f, 1.00f, macro * 0.50f + micro * 0.50f);
                    float g = Mathf.Lerp(0.80f, 1.04f, macro * 0.40f + mid * 0.30f + micro * 0.30f);
                    float b = Mathf.Lerp(0.68f, 0.90f, macro * 0.60f + micro * 0.40f);
                    px[y * S + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(r * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(g * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(b * 255f), 0, 255),
                        255);
                }
            }
            normalMap = BuildNormalFromHeight("MapNorm_Grass", h, S, 1.65f);
            return FinalizeTex("MapTex_Grass", px, S);
        }

        private Texture2D BuildBrickTex(out Texture2D normalMap)
        {
            const int S = 128;
            var px = new Color32[S * S];
            var h = new float[S * S];
            for (int y = 0; y < S; y++)
            {
                int row = y / 16;
                int ry = y % 16;
                int offset = (row & 1) == 0 ? 0 : 16;
                for (int x = 0; x < S; x++)
                {
                    int bx = (x + offset) % 32;
                    bool mortar = (ry < 2) || (bx < 2);
                    float v;
                    if (mortar)
                    {
                        float grit = Hash01(x, y, 3) * 0.08f;
                        v = 0.64f + grit;
                        h[y * S + x] = 0.12f + grit;
                    }
                    else
                    {
                        int colId = ((x + offset) / 32) & 3;
                        float brickShade = 0.84f + Hash01(colId, row, 9) * 0.18f;
                        float grit = (Hash01(x, y, 13) - 0.5f) * 0.08f;
                        float bevel = (ry == 2 || ry == 15 || bx == 2 || bx == 31) ? 0.62f : 0.88f;
                        v = Mathf.Clamp(brickShade + grit, 0.70f, 1.0f);
                        h[y * S + x] = bevel + grit * 0.8f;
                    }
                    byte c = (byte)Mathf.RoundToInt(v * 255f);
                    px[y * S + x] = new Color32(c, c, c, 255);
                }
            }
            normalMap = BuildNormalFromHeight("MapNorm_Brick", h, S, 2.8f);
            return FinalizeTex("MapTex_Brick", px, S);
        }

        private Texture2D BuildTileGridTex(float faceV, float seamV, int step, int seed, out Texture2D normalMap)
        {
            const int S = 128;
            var px = new Color32[S * S];
            var h = new float[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    int mx = x % step;
                    int my = y % step;
                    bool seam = (mx < 2) || (my < 2);
                    float tileVar = (Hash01(x / step, y / step, seed) - 0.5f) * 0.08f;
                    float grain = (Hash01(x, y, seed + 2) - 0.5f) * 0.06f;
                    float v = seam ? seamV : Mathf.Clamp(faceV + tileVar + grain, 0.65f, 1.0f);
                    h[y * S + x] = seam ? 0.18f : (0.82f + grain * 1.4f);
                    byte c = (byte)Mathf.RoundToInt(v * 255f);
                    px[y * S + x] = new Color32(c, c, c, 255);
                }
            }
            normalMap = BuildNormalFromHeight("MapNorm_Grid_" + seed, h, S, 2.2f);
            return FinalizeTex("MapTex_Grid_" + seed, px, S);
        }

        private Texture2D BuildWoodPlankTex(out Texture2D normalMap)
        {
            const int S = 128;
            var px = new Color32[S * S];
            var h = new float[S * S];
            for (int y = 0; y < S; y++)
            {
                int plank = y / 16;
                bool seamH = (y % 16) < 2;
                int jointX = (plank * 47) % S;
                float plankTone = 0.84f + Hash01(plank, 1, 55) * 0.16f;
                for (int x = 0; x < S; x++)
                {
                    bool seamV = (x == jointX || x == (jointX + 1) % S);
                    // Whole cycles per tile keep the grain continuous across the X wrap.
                    float drift = PeriodicNoise01(x, y, S, 32, 4, 61) - 0.5f;
                    float fibre = PeriodicNoise01(x, y, S, 16, 1, 67) - 0.5f;
                    float phase = (x * (12.5663706f / S)) + plank * 1.7f + drift * 0.7f;
                    float streak = Mathf.Sin(phase) * 0.03f + fibre * 0.07f;
                    float v = (seamH || seamV) ? 0.56f : Mathf.Clamp(plankTone + streak, 0.70f, 1.0f);
                    h[y * S + x] = (seamH || seamV) ? 0.10f : (0.80f + streak * 1.8f);
                    byte c = (byte)Mathf.RoundToInt(v * 255f);
                    px[y * S + x] = new Color32(c, c, c, 255);
                }
            }
            normalMap = BuildNormalFromHeight("MapNorm_WoodPlank", h, S, 2.4f);
            return FinalizeTex("MapTex_WoodPlank", px, S);
        }

        private Texture2D BuildRibbedMetalTex(out Texture2D normalMap)
        {
            const int S = 128;
            var px = new Color32[S * S];
            var h = new float[S * S];
            for (int y = 0; y < S; y++)
            {
                bool border = y < 6 || y >= S - 6;
                for (int x = 0; x < S; x++)
                {
                    float rib = 0.85f + 0.15f * Mathf.Sin((x % 16) / 16f * 6.283185f);
                    float v = border ? 0.72f : rib;
                    h[y * S + x] = border ? 0.88f : rib;
                    byte c = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
                    px[y * S + x] = new Color32(c, c, c, 255);
                }
            }
            normalMap = BuildNormalFromHeight("MapNorm_RibbedMetal", h, S, 3.2f);
            return FinalizeTex("MapTex_RibbedMetal", px, S);
        }

        private Texture2D BuildRoofShingleTex(out Texture2D normalMap)
        {
            const int S = 128;
            var px = new Color32[S * S];
            var h = new float[S * S];
            for (int y = 0; y < S; y++)
            {
                int row = y / 16;
                int ry = y % 16;
                bool ridge = ry < 2;
                for (int x = 0; x < S; x++)
                {
                    float n = (Hash01(x >> 1, row, 91) - 0.5f) * 0.12f;
                    float v = ridge ? 0.66f : (0.85f + n);
                    h[y * S + x] = ridge ? 0.14f : (0.55f + (ry / 16f) * 0.35f + n * 0.4f);
                    byte c = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
                    px[y * S + x] = new Color32(c, c, c, 255);
                }
            }
            normalMap = BuildNormalFromHeight("MapNorm_RoofShingle", h, S, 2.6f);
            return FinalizeTex("MapTex_RoofShingle", px, S);
        }

        private Texture2D BuildDangerStripeTex()
        {
            const int S = 128;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    bool red = (((x + y) / 20) & 1) == 0;
                    px[y * S + x] = red ? new Color32(215, 58, 46, 255) : new Color32(236, 234, 226, 255);
                }
            }
            return FinalizeTex("MapTex_DangerStripe", px, S);
        }

        // ---------------- ARCHITECTURAL WALLS, DOORS, WINDOWS & STAIRS ----------------

        private GameObject AddRoofBox(string name, Vector3 localPos, Vector3 size, Material mat)
        {
            GameObject go = AddBox(name, localPos, size, mat, withCollider: true);
            Collider col = go.GetComponent<Collider>();
            if (col != null) navIgnoredColliders.Add(col);
            return go;
        }

        private void AddLowWindowX(string prefix, float x, float zCenter, float width, float thickness, float floorY, float wallH, Material mat)
        {
            const float sillH = 1.04f;
            AddBox(prefix + "_Sill", new Vector3(x, floorY + sillH * 0.5f, zCenter), new Vector3(thickness, sillH, width), mat);
            // Projecting stone sill + thin dark window frame (decorative, zero NavMesh cost)
            AddBox(prefix + "_Ledge", new Vector3(x, floorY + sillH + 0.03f, zCenter), new Vector3(thickness + 0.14f, 0.07f, width + 0.14f), matCurb, withCollider: false);
            AddBox(prefix + "_FrameN", new Vector3(x, floorY + 1.56f, zCenter + width * 0.5f - 0.04f), new Vector3(thickness + 0.05f, 1.06f, 0.08f), matDarkMetal, withCollider: false);
            AddBox(prefix + "_FrameS", new Vector3(x, floorY + 1.56f, zCenter - width * 0.5f + 0.04f), new Vector3(thickness + 0.05f, 1.06f, 0.08f), matDarkMetal, withCollider: false);
            float topH = wallH - 2.08f;
            if (topH > 0.14f)
            {
                AddBox(prefix + "_Top", new Vector3(x, floorY + wallH - topH * 0.5f, zCenter), new Vector3(thickness, topH, width), mat);
            }
        }

        private void AddLowWindowZ(string prefix, float xCenter, float z, float width, float thickness, float floorY, float wallH, Material mat)
        {
            const float sillH = 1.04f;
            AddBox(prefix + "_Sill", new Vector3(xCenter, floorY + sillH * 0.5f, z), new Vector3(width, sillH, thickness), mat);
            AddBox(prefix + "_Ledge", new Vector3(xCenter, floorY + sillH + 0.03f, z), new Vector3(width + 0.14f, 0.07f, thickness + 0.14f), matCurb, withCollider: false);
            AddBox(prefix + "_FrameW", new Vector3(xCenter - width * 0.5f + 0.04f, floorY + 1.56f, z), new Vector3(0.08f, 1.06f, thickness + 0.05f), matDarkMetal, withCollider: false);
            AddBox(prefix + "_FrameE", new Vector3(xCenter + width * 0.5f - 0.04f, floorY + 1.56f, z), new Vector3(0.08f, 1.06f, thickness + 0.05f), matDarkMetal, withCollider: false);
            float topH = wallH - 2.08f;
            if (topH > 0.14f)
            {
                AddBox(prefix + "_Top", new Vector3(xCenter, floorY + wallH - topH * 0.5f, z), new Vector3(width, topH, thickness), mat);
            }
        }

        /// <summary>Wall running along Z at fixed X, with a clean wide doorway (doorW >= 2.8m) and decorative wooden jamb/lintel.</summary>
        private void AddWallWithDoorX(string prefix, float x, float zMin, float zMax, float doorCenterZ, float doorW, float floorY, float wallH, float thick, Material mat)
        {
            float dMin = doorCenterZ - doorW * 0.5f;
            float dMax = doorCenterZ + doorW * 0.5f;
            if (dMin - zMin > 0.15f)
            {
                float len = dMin - zMin;
                AddBox(prefix + "_S", new Vector3(x, floorY + wallH * 0.5f, zMin + len * 0.5f), new Vector3(thick, wallH, len), mat);
            }
            if (zMax - dMax > 0.15f)
            {
                float len = zMax - dMax;
                AddBox(prefix + "_N", new Vector3(x, floorY + wallH * 0.5f, dMax + len * 0.5f), new Vector3(thick, wallH, len), mat);
            }
            // Decorative door jambs & top lintel (>=2.12m clearance for NavMesh agentHeight 1.80m!)
            float clearH = Mathf.Min(2.14f, wallH - 0.12f);
            AddBox(prefix + "_JambS", new Vector3(x, floorY + clearH * 0.5f, dMin + 0.04f), new Vector3(thick + 0.06f, clearH, 0.09f), matDarkWood, withCollider: false);
            AddBox(prefix + "_JambN", new Vector3(x, floorY + clearH * 0.5f, dMax - 0.04f), new Vector3(thick + 0.06f, clearH, 0.09f), matDarkWood, withCollider: false);
            float lintelH = wallH - clearH;
            if (lintelH > 0.10f)
            {
                AddRoofBox(prefix + "_Lintel", new Vector3(x, floorY + wallH - lintelH * 0.5f, doorCenterZ), new Vector3(thick, lintelH, doorW), mat);
            }
        }

        /// <summary>Wall running along X at fixed Z, with a clean wide doorway (doorW >= 2.8m) and decorative wooden jamb/lintel.</summary>
        private void AddWallWithDoorZ(string prefix, float z, float xMin, float xMax, float doorCenterX, float doorW, float floorY, float wallH, float thick, Material mat)
        {
            float dMin = doorCenterX - doorW * 0.5f;
            float dMax = doorCenterX + doorW * 0.5f;
            if (dMin - xMin > 0.15f)
            {
                float len = dMin - xMin;
                AddBox(prefix + "_W", new Vector3(xMin + len * 0.5f, floorY + wallH * 0.5f, z), new Vector3(len, wallH, thick), mat);
            }
            if (xMax - dMax > 0.15f)
            {
                float len = xMax - dMax;
                AddBox(prefix + "_E", new Vector3(dMax + len * 0.5f, floorY + wallH * 0.5f, z), new Vector3(len, wallH, thick), mat);
            }
            float clearH = Mathf.Min(2.14f, wallH - 0.12f);
            AddBox(prefix + "_JambW", new Vector3(dMin + 0.04f, floorY + clearH * 0.5f, z), new Vector3(0.09f, clearH, thick + 0.06f), matDarkWood, withCollider: false);
            AddBox(prefix + "_JambE", new Vector3(dMax - 0.04f, floorY + clearH * 0.5f, z), new Vector3(0.09f, clearH, thick + 0.06f), matDarkWood, withCollider: false);
            float lintelH = wallH - clearH;
            if (lintelH > 0.10f)
            {
                AddRoofBox(prefix + "_Lintel", new Vector3(doorCenterX, floorY + wallH - lintelH * 0.5f, z), new Vector3(doorW, lintelH, thick), mat);
            }
        }

        /// <summary>
        /// Smooth NavMesh-verified ramp PLUS decorative architectural steps & side handrails!
        /// Bots walk smoothly up the ramp collider while players see real stairs.
        /// </summary>
        private void AddStaircaseRamp(string name, Vector3 bottomCenter, Vector3 topCenter, float width, Material stepMat)
        {
            AddRamp(name + "_NavRamp", bottomCenter, topCenter, width, 0.34f, matConcreteTile);

            Vector3 delta = topCenter - bottomCenter;
            Vector3 flat = new Vector3(delta.x, 0f, delta.z);
            float run = flat.magnitude;
            if (run < 0.5f) return;
            Vector3 fwd = flat / run;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            float yaw = Mathf.Atan2(fwd.x, fwd.z) * 57.29578f;

            int steps = Mathf.Clamp(Mathf.RoundToInt(delta.y / 0.20f), 6, 15);
            float stepDepth = run / steps;
            float stepRise = delta.y / steps;
            for (int i = 0; i < steps; i++)
            {
                float t = (i + 0.5f) / steps;
                Vector3 p = bottomCenter + fwd * (t * run) + Vector3.up * ((i + 0.5f) * stepRise - 0.02f);
                AddBox($"{name}_Step{i}", p, new Vector3(width - 0.12f, stepRise + 0.06f, stepDepth + 0.06f), stepMat, withCollider: false, yawDeg: yaw);
            }

            // Side metal handrail posts & angled top rails (visual only)
            float railOffset = width * 0.5f - 0.08f;
            float railLen = delta.magnitude;
            float pitchDeg = -Mathf.Atan2(delta.y, run) * 57.29578f;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 sideVec = right * (side * railOffset);
                Vector3 midRail = (bottomCenter + topCenter) * 0.5f + sideVec + Vector3.up * 0.92f;
                GameObject rail = GameObject.CreatePrimitive(PrimitiveType.Cube);
                rail.name = name + (side < 0 ? "_RailL" : "_RailR");
                rail.transform.SetParent(roomRoot.transform, false);
                rail.transform.localPosition = midRail;
                rail.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(pitchDeg, 0f, 0f);
                rail.transform.localScale = new Vector3(0.07f, 0.07f, railLen);
                Renderer r = rail.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = matDarkMetal;
                Collider c = rail.GetComponent<Collider>();
                if (c != null) Destroy(c);

                for (int pIdx = 0; pIdx < 4; pIdx++)
                {
                    float u = pIdx / 3f;
                    Vector3 postPos = Vector3.Lerp(bottomCenter, topCenter, u) + sideVec + Vector3.up * 0.46f;
                    AddBox($"{name}_Post_{side}_{pIdx}", postPos, new Vector3(0.07f, 0.92f, 0.07f), matDarkMetal, withCollider: false);
                }
            }
        }

        // ---------------- DETAILED MODULAR VEHICLES & CONTAINERS ----------------

        /// <summary>
        /// Military cargo truck (Ural/Kamaz silhouette): single clean collider + decorative cab, hood,
        /// tinted windshield, bumper, 4 wheels, cargo bed & canvas canopy!
        /// </summary>
        private void AddDetailedTruck(string name, Vector3 pos, float yawDeg, Material cabMat)
        {
            Quaternion rot = Quaternion.Euler(0f, yawDeg, 0f);
            // Single clean bullet/movement collider matching full footprint (X=5.6m along local +X front, Z=2.3m width)
            GameObject colGo = AddRoofBox(name + "_Hull", pos + rot * new Vector3(0f, 1.18f, 0f), new Vector3(5.6f, 2.36f, 2.28f), cabMat);
            colGo.transform.localRotation = rot;
            Renderer hullR = colGo.GetComponent<Renderer>();
            if (hullR != null) hullR.enabled = false;

            var vis = new GameObject(name + "_Vis").transform;
            vis.SetParent(roomRoot.transform, false);
            vis.localPosition = pos;
            vis.localRotation = rot;
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(vis, "Body",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("MapTruckBody", DummyWarMod.Simulation.WorldModelBuilder.MapTruckBody), cabMat);
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(vis, "Dark",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("MapTruckDarkMetal", DummyWarMod.Simulation.WorldModelBuilder.MapTruckDarkMetal), matDarkMetal);
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(vis, "Glass",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("MapTruckGlass", DummyWarMod.Simulation.WorldModelBuilder.MapTruckGlass), matGlassTint);
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(vis, "Canopy",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("MapTruckCanopy", DummyWarMod.Simulation.WorldModelBuilder.MapTruckCanopy), matSandbag);
        }

        /// <summary>Detailed civilian/tactical pickup truck (1 collider + 3 combined sculpted meshes).</summary>
        private void AddDetailedPickup(string name, Vector3 pos, float yawDeg, Material bodyMat)
        {
            Quaternion rot = Quaternion.Euler(0f, yawDeg, 0f);
            GameObject colGo = AddRoofBox(name + "_Hull", pos + rot * new Vector3(0f, 0.85f, 0f), new Vector3(4.5f, 1.70f, 1.95f), bodyMat);
            colGo.transform.localRotation = rot;
            Renderer hullR = colGo.GetComponent<Renderer>();
            if (hullR != null) hullR.enabled = false;

            var vis = new GameObject(name + "_Vis").transform;
            vis.SetParent(roomRoot.transform, false);
            vis.localPosition = pos;
            vis.localRotation = rot;
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(vis, "Body",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("MapPickupBody", DummyWarMod.Simulation.WorldModelBuilder.MapPickupBody), bodyMat);
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(vis, "Dark",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("MapPickupDarkMetal", DummyWarMod.Simulation.WorldModelBuilder.MapPickupDarkMetal), matDarkMetal);
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(vis, "Glass",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("MapPickupGlass", DummyWarMod.Simulation.WorldModelBuilder.MapPickupGlass), matGlassTint);
        }

        /// <summary>Detailed corrugated shipping container (1 collider + 2 combined sculpted meshes).</summary>
        private void AddDetailedContainer(string name, Vector3 centerPos, float lenX, float widthZ, Material mat)
        {
            const float H = 2.48f;
            GameObject colGo = AddRoofBox(name + "_Body", new Vector3(centerPos.x, centerPos.y + H * 0.5f, centerPos.z), new Vector3(lenX, H, widthZ), mat);
            Renderer colR = colGo.GetComponent<Renderer>();
            if (colR != null) colR.enabled = false;

            var vis = new GameObject(name + "_Vis").transform;
            vis.SetParent(roomRoot.transform, false);
            vis.localPosition = centerPos;
            vis.localScale = new Vector3(lenX, H, widthZ);
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(vis, "Shell",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("UnitContainerBody", DummyWarMod.Simulation.WorldModelBuilder.UnitContainerBody), mat);
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(vis, "Trim",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("UnitContainerTrim", DummyWarMod.Simulation.WorldModelBuilder.UnitContainerTrim), matDarkMetal);
        }

        // ---------------- ROOM FURNITURE & TACTICAL PROPS ----------------

        private void AddDesk(string name, Vector3 floorPos, float sizeX, float sizeZ, Material topMat)
        {
            // Single waist-high tactical cover box + decorative tabletop overhang & monitor/radio
            AddBox(name + "_Body", floorPos + new Vector3(0f, 0.45f, 0f), new Vector3(sizeX, 0.90f, sizeZ), matDarkWood);
            AddBox(name + "_Top", floorPos + new Vector3(0f, 0.93f, 0f), new Vector3(sizeX + 0.10f, 0.07f, sizeZ + 0.10f), topMat, withCollider: false);
            AddBox(name + "_Radio", floorPos + new Vector3(sizeX * 0.22f, 1.10f, 0f), new Vector3(0.32f, 0.26f, 0.44f), matDarkMetal, withCollider: false);
        }

        private void AddSofa(string name, Vector3 floorPos, float yawDeg)
        {
            Quaternion rot = Quaternion.Euler(0f, yawDeg, 0f);
            Vector3 W(float lx, float ly, float lz) => floorPos + rot * new Vector3(lx, ly, lz);
            AddBox(name + "_Seat", W(0f, 0.40f, 0f), new Vector3(2.2f, 0.80f, 0.95f), matFabric, withCollider: true, yawDeg: yawDeg);
            AddBox(name + "_Back", W(0f, 0.72f, -0.38f), new Vector3(2.2f, 0.65f, 0.22f), matFabric, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_ArmL", W(-1.02f, 0.55f, 0f), new Vector3(0.20f, 0.50f, 0.96f), matDarkWood, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_ArmR", W(1.02f, 0.55f, 0f), new Vector3(0.20f, 0.50f, 0.96f), matDarkWood, withCollider: false, yawDeg: yawDeg);
        }

        private void AddBed(string name, Vector3 floorPos, float yawDeg)
        {
            Quaternion rot = Quaternion.Euler(0f, yawDeg, 0f);
            Vector3 W(float lx, float ly, float lz) => floorPos + rot * new Vector3(lx, ly, lz);
            AddBox(name + "_Frame", W(0f, 0.34f, 0f), new Vector3(1.25f, 0.68f, 2.15f), matDarkWood, withCollider: true, yawDeg: yawDeg);
            AddBox(name + "_Mattress", W(0f, 0.64f, 0.04f), new Vector3(1.16f, 0.20f, 2.02f), matPlaster, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_Blanket", W(0f, 0.68f, -0.28f), new Vector3(1.18f, 0.16f, 1.32f), matFabric, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_Headboard", W(0f, 0.78f, 1.04f), new Vector3(1.26f, 0.95f, 0.12f), matDarkWood, withCollider: false, yawDeg: yawDeg);
        }

        private void AddShelfRack(string name, Vector3 floorPos, float lenX, float widthZ, float height = 1.85f)
        {
            // Solid lower cover + visual upper frame/cargo boxes
            AddBox(name + "_Base", floorPos + new Vector3(0f, 0.58f, 0f), new Vector3(lenX, 1.16f, widthZ), matCrate);
            AddBox(name + "_ShelfMid", floorPos + new Vector3(0f, 1.20f, 0f), new Vector3(lenX + 0.06f, 0.06f, widthZ + 0.06f), matDarkMetal, withCollider: false);
            AddBox(name + "_TopCargo", floorPos + new Vector3(-lenX * 0.22f, 1.52f, 0f), new Vector3(lenX * 0.42f, 0.58f, widthZ * 0.85f), matSandbag, withCollider: false);
            AddBox(name + "_ShelfTop", floorPos + new Vector3(0f, height, 0f), new Vector3(lenX + 0.06f, 0.06f, widthZ + 0.06f), matDarkMetal, withCollider: false);
        }

        private void AddServerRack(string name, Vector3 floorPos, float widthX, float depthZ)
        {
            AddBox(name + "_Cab", floorPos + new Vector3(0f, 0.96f, 0f), new Vector3(widthX, 1.92f, depthZ), matDarkMetal);
            AddBox(name + "_Panel", floorPos + new Vector3(0f, 1.25f, depthZ * 0.5f + 0.02f), new Vector3(widthX * 0.78f, 0.55f, 0.04f), matGlassTint, withCollider: false);
        }

        private void AddSandbagEmplacement(string name, Vector3 floorPos, float sizeX, float sizeZ)
        {
            const float h = 1.22f;
            GameObject colGo = AddBox(name + "_Core", floorPos + new Vector3(0f, h * 0.5f, 0f), new Vector3(sizeX, h, sizeZ), matSandbag);
            Renderer colR = colGo.GetComponent<Renderer>();
            if (colR != null) colR.enabled = false;
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(roomRoot.transform, name + "_Sandbags",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("UnitSandbagWall", DummyWarMod.Simulation.WorldModelBuilder.UnitSandbagWall),
                matSandbag, floorPos, Vector3.zero, new Vector3(sizeX, h, sizeZ));
        }

        private void AddJerseyBarrier(string name, Vector3 floorPos, float sizeX, float sizeZ)
        {
            const float h = 1.16f;
            GameObject colGo = AddBox(name + "_Base", floorPos + new Vector3(0f, h * 0.5f, 0f), new Vector3(sizeX, h, sizeZ), matCurb);
            Renderer colR = colGo.GetComponent<Renderer>();
            if (colR != null) colR.enabled = false;
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(roomRoot.transform, name + "_Jersey",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("UnitJerseyBarrier", DummyWarMod.Simulation.WorldModelBuilder.UnitJerseyBarrier),
                matCurb, floorPos, Vector3.zero, new Vector3(sizeX, h, sizeZ));
            AddBox(name + "_Stripe", floorPos + new Vector3(0f, h - 0.14f, 0f), new Vector3(sizeX + 0.02f, 0.18f, sizeZ * 0.37f), matDangerStripe, withCollider: false);
        }

        private void AddStreetLamp(string name, Vector3 floorPos, float armDirX, float armDirZ)
        {
            float yaw = Mathf.Atan2(-armDirZ, armDirX) * 57.29578f;
            var lamp = new GameObject(name).transform;
            lamp.SetParent(roomRoot.transform, false);
            lamp.localPosition = floorPos;
            lamp.localRotation = Quaternion.Euler(0f, yaw, 0f);
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(lamp, "Pole",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("MapStreetLampPole", DummyWarMod.Simulation.WorldModelBuilder.MapStreetLampPole),
                matDarkMetal, Vector3.zero, Vector3.zero, null, UnityEngine.Rendering.ShadowCastingMode.Off, true);
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(lamp, "Glow",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("MapStreetLampGlow", DummyWarMod.Simulation.WorldModelBuilder.MapStreetLampGlow),
                matRoadMark, Vector3.zero, Vector3.zero, null, UnityEngine.Rendering.ShadowCastingMode.Off, false);
        }

        private void AddTreeProp(string name, Vector3 floorPos, float scale = 1.0f)
        {
            // Tapered 8-sided trunk + branches + multi-tier faceted organic canopy (2 meshes instead of 9 cubes)
            var tree = new GameObject(name).transform;
            tree.SetParent(roomRoot.transform, false);
            tree.localPosition = floorPos;
            tree.localRotation = Quaternion.Euler(0f, (floorPos.x * 37f + floorPos.z * 17f) % 360f, 0f);
            tree.localScale = Vector3.one * scale;
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(tree, "Trunk",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("MapTreeTrunk", DummyWarMod.Simulation.WorldModelBuilder.MapTreeTrunk), matDarkWood);
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(tree, "Canopy",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("MapTreeCanopy", DummyWarMod.Simulation.WorldModelBuilder.MapTreeCanopy), matFoliage);
            AddBushCluster(name + "_Underbrush", floorPos + new Vector3(0.55f * scale, 0f, -0.45f * scale), 0.72f * scale);
        }

        private void AddBushCluster(string name, Vector3 floorPos, float scale = 1.0f)
        {
            // Organic multi-lobe concealment shrub (2 meshes instead of 3 cubes, zero collider)
            var bush = new GameObject(name).transform;
            bush.SetParent(roomRoot.transform, false);
            bush.localPosition = floorPos;
            bush.localRotation = Quaternion.Euler(0f, (floorPos.x * 53f + floorPos.z * 29f) % 360f, 0f);
            bush.localScale = Vector3.one * scale;
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(bush, "Primary",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("MapBushPrimary", DummyWarMod.Simulation.WorldModelBuilder.MapBushPrimary),
                matFoliage, Vector3.zero, Vector3.zero, null, UnityEngine.Rendering.ShadowCastingMode.Off, true);
            DummyWarMod.Tactics.ProceduralMeshCache.AddMeshObject(bush, "Accent",
                DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("MapBushAccent", DummyWarMod.Simulation.WorldModelBuilder.MapBushAccent),
                matGrass, Vector3.zero, Vector3.zero, null, UnityEngine.Rendering.ShadowCastingMode.Off, true);
        }

        private void AddGrassPatch(string name, Vector3 floorPos, float radius = 2.8f, int tufts = 6)
        {
            int count = Mathf.Clamp(tufts, 2, 10);
            for (int i = 0; i < count; i++)
            {
                float angle = (i * 2.39996f); // golden-angle scatter
                float r = radius * Mathf.Sqrt((i + 0.5f) / count);
                float gx = Mathf.Cos(angle) * r;
                float gz = Mathf.Sin(angle) * r;
                float h = 0.24f + (i % 3) * 0.11f;
                float w = 0.45f + (i % 2) * 0.22f;
                float yaw = (i * 47f) % 180f;
                AddBox(name + "_Tuft" + i, floorPos + new Vector3(gx, h * 0.45f, gz), new Vector3(w, h, 0.14f), matGrass, withCollider: false, yawDeg: yaw);
                AddBox(name + "_TuftX" + i, floorPos + new Vector3(gx, h * 0.45f, gz), new Vector3(w, h, 0.14f), matFoliage, withCollider: false, yawDeg: yaw + 62f);
            }
        }

        private void AddPillar(string name, Vector3 floorPos, float h, float w = 0.46f, Material mat = null)
        {
            AddBox(name, floorPos + new Vector3(0f, h * 0.5f, 0f), new Vector3(w, h, w), mat ?? matCurb, withCollider: true);
            AddBox(name + "_Cap", floorPos + new Vector3(0f, h - 0.10f, 0f), new Vector3(w + 0.14f, 0.20f, w + 0.14f), matCurb, withCollider: false);
        }
    }
}
