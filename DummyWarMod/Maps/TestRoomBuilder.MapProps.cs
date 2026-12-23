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

        private readonly List<Texture2D> extraTextures = new List<Texture2D>(16);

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

            Texture2D texBrick = BuildBrickTex();
            Texture2D texAsphalt = BuildNoiseTex(0.84f, 1.0f, 17);
            Texture2D texGrass = BuildGrassTex();
            Texture2D texConcrete = BuildTileGridTex(0.96f, 0.78f, 32, 31);
            Texture2D texTile = BuildTileGridTex(0.98f, 0.82f, 16, 47);
            Texture2D texPlank = BuildWoodPlankTex();
            Texture2D texRibbed = BuildRibbedMetalTex();
            Texture2D texPlaster = BuildNoiseTex(0.92f, 1.0f, 73);
            Texture2D texDanger = BuildDangerStripeTex();
            Texture2D texRoof = BuildRoofShingleTex();

            Material Make(string name, Color c, Texture2D tex, float tileX = 1f, float tileY = 1f, float gloss = 0.08f, float metal = 0f)
            {
                Material m = new Material(std) { name = name, color = c, hideFlags = HideFlags.HideAndDontSave };
                if (tex != null)
                {
                    m.mainTexture = tex;
                    m.mainTextureScale = new Vector2(tileX, tileY);
                }
                if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
                return m;
            }

            matAsphalt = Make("Map_Asphalt", DayAsphaltColor, texAsphalt, 6f, 6f, 0.10f);
            matGrass = Make("Map_Grass", DayGrassColor, texGrass, 10f, 10f, 0.04f);
            matConcreteTile = Make("Map_ConcreteTile", DayConcreteTileColor, texConcrete, 6f, 6f, 0.10f);
            matBrick = Make("Map_Brick", DayBrickColor, texBrick, 2.5f, 1.5f, 0.06f);
            matPlaster = Make("Map_Plaster", DayPlasterColor, texPlaster, 2f, 2f, 0.05f);
            matPlasterBlue = Make("Map_PlasterBlue", DayPlasterBlueColor, texPlaster, 2f, 2f, 0.06f);
            matPlasterSand = Make("Map_PlasterSand", DayPlasterSandColor, texPlaster, 2f, 2f, 0.05f);
            matWoodPlank = Make("Map_WoodPlank", DayWoodPlankColor, texPlank, 3f, 3f, 0.14f);
            matTileFloor = Make("Map_TileFloor", DayTileFloorColor, texTile, 5f, 5f, 0.16f);
            matContainer = Make("Map_ContainerGreen", DayContainerColor, texRibbed, 2f, 1f, 0.18f, 0.15f);
            matContainerRed = Make("Map_ContainerRed", DayContainerRedColor, texRibbed, 2f, 1f, 0.18f, 0.15f);
            matContainerBlue = Make("Map_ContainerBlue", DayContainerBlueColor, texRibbed, 2f, 1f, 0.18f, 0.15f);
            matRoof = Make("Map_Roof", DayRoofColor, texRoof, 4f, 4f, 0.08f);
            matDarkMetal = Make("Map_DarkMetal", DayDarkMetalColor, texPlaster, 1f, 1f, 0.25f, 0.30f);
            matGlassTint = Make("Map_GlassTint", DayGlassTintColor, null, 1f, 1f, 0.65f, 0.15f);
            matRoadMark = Make("Map_RoadMark", DayRoadMarkColor, texPlaster, 1f, 1f, 0.05f);
            matCurb = Make("Map_Curb", DayCurbColor, texPlaster, 2f, 1f, 0.08f);
            matFabric = Make("Map_Fabric", DayFabricColor, texPlaster, 2f, 2f, 0.04f);
            matDangerStripe = Make("Map_DangerStripe", DayDangerStripeColor, texDanger, 2f, 1f, 0.12f);
            matFoliage = Make("Map_Foliage", DayFoliageColor, texGrass, 2f, 2f, 0.04f);

            // Also enrich base materials slightly with matching procedural textures
            if (matSandbag != null && matSandbag.mainTexture == null)
            {
                matSandbag.mainTexture = texBrick;
                matSandbag.mainTextureScale = new Vector2(2f, 1.5f);
            }
            if (matCrate != null && matCrate.mainTexture == null)
            {
                matCrate.mainTexture = texPlank;
                matCrate.mainTextureScale = new Vector2(1.5f, 1.5f);
            }
            if (matOuterWall != null && matOuterWall.mainTexture == null)
            {
                matOuterWall.mainTexture = texConcrete;
                matOuterWall.mainTextureScale = new Vector2(4f, 1.5f);
            }
            if (matFloor != null && matFloor.mainTexture == null)
            {
                matFloor.mainTexture = texConcrete;
                matFloor.mainTextureScale = new Vector2(5f, 5f);
            }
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
        }

        private void ApplyExtraMissionLighting(float s)
        {
            static void S(Material m, Color c, float k)
            {
                if (m == null) return;
                // Keep a tiny linear-safe floor on dusk/night scale so dark metals & glass never collapse to pure black.
                float floor = k < 0.55f ? 0.045f : 0f;
                m.color = new Color(
                    Mathf.Clamp(c.r * k, floor, 1f),
                    Mathf.Clamp(c.g * k, floor, 1f),
                    Mathf.Clamp(c.b * k, floor, 1f),
                    1f);
            }
            S(matAsphalt, DayAsphaltColor, s);
            S(matGrass, DayGrassColor, s);
            S(matConcreteTile, DayConcreteTileColor, s);
            S(matBrick, DayBrickColor, s);
            S(matPlaster, DayPlasterColor, s);
            S(matPlasterBlue, DayPlasterBlueColor, s);
            S(matPlasterSand, DayPlasterSandColor, s);
            S(matWoodPlank, DayWoodPlankColor, s);
            S(matTileFloor, DayTileFloorColor, s);
            S(matContainer, DayContainerColor, s);
            S(matContainerRed, DayContainerRedColor, s);
            S(matContainerBlue, DayContainerBlueColor, s);
            S(matRoof, DayRoofColor, s);
            S(matDarkMetal, DayDarkMetalColor, s);
            S(matGlassTint, DayGlassTintColor, s);
            S(matRoadMark, DayRoadMarkColor, s);
            S(matCurb, DayCurbColor, s);
            S(matFabric, DayFabricColor, s);
            S(matDangerStripe, DayDangerStripeColor, s);
            S(matFoliage, DayFoliageColor, s);
        }

        // ---------------- PROCEDURAL 64x64 TEXTURE GENERATORS ----------------

        private Texture2D FinalizeTex(string name, Color32[] px, int size)
        {
            Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            t.SetPixels32(px);
            t.Apply(true, false);
            extraTextures.Add(t);
            return t;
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

        private Texture2D BuildNoiseTex(float minV, float maxV, int seed)
        {
            const int S = 64;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float n = Hash01(x, y, seed) * 0.65f + Hash01(x >> 1, y >> 1, seed + 5) * 0.35f;
                    byte v = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(minV, maxV, n) * 255f), 0, 255);
                    px[y * S + x] = new Color32(v, v, v, 255);
                }
            }
            return FinalizeTex("MapTex_Noise_" + seed, px, S);
        }

        private Texture2D BuildGrassTex()
        {
            const int S = 64;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float macro = Hash01(x >> 2, y >> 2, 11);
                    float micro = Hash01(x, y, 29);
                    float r = Mathf.Lerp(0.76f, 1.00f, macro * 0.55f + micro * 0.45f);
                    float g = Mathf.Lerp(0.80f, 1.04f, macro * 0.45f + micro * 0.55f);
                    float b = Mathf.Lerp(0.68f, 0.90f, macro * 0.6f + micro * 0.4f);
                    px[y * S + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(r * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(g * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(b * 255f), 0, 255),
                        255);
                }
            }
            return FinalizeTex("MapTex_Grass", px, S);
        }

        private Texture2D BuildBrickTex()
        {
            const int S = 64;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                int row = y / 8;
                int ry = y % 8;
                int offset = (row & 1) == 0 ? 0 : 8;
                for (int x = 0; x < S; x++)
                {
                    int bx = (x + offset) % 16;
                    bool mortar = (ry == 0) || (bx == 0);
                    float v;
                    if (mortar)
                    {
                        v = 0.66f + Hash01(x, y, 3) * 0.06f;
                    }
                    else
                    {
                        int colId = ((x + offset) / 16) & 3;
                        float brickShade = 0.84f + Hash01(colId, row, 9) * 0.18f;
                        float grit = (Hash01(x, y, 13) - 0.5f) * 0.07f;
                        v = Mathf.Clamp(brickShade + grit, 0.70f, 1.0f);
                    }
                    byte c = (byte)Mathf.RoundToInt(v * 255f);
                    px[y * S + x] = new Color32(c, c, c, 255);
                }
            }
            return FinalizeTex("MapTex_Brick", px, S);
        }

        private Texture2D BuildTileGridTex(float faceV, float seamV, int step, int seed)
        {
            const int S = 64;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    bool seam = (x % step == 0) || (y % step == 0);
                    float tileVar = (Hash01(x / step, y / step, seed) - 0.5f) * 0.07f;
                    float grain = (Hash01(x, y, seed + 2) - 0.5f) * 0.05f;
                    float v = seam ? seamV : Mathf.Clamp(faceV + tileVar + grain, 0.65f, 1.0f);
                    byte c = (byte)Mathf.RoundToInt(v * 255f);
                    px[y * S + x] = new Color32(c, c, c, 255);
                }
            }
            return FinalizeTex("MapTex_Grid_" + seed, px, S);
        }

        private Texture2D BuildWoodPlankTex()
        {
            const int S = 64;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                int plank = y / 8;
                bool seamH = (y % 8) == 0;
                int jointX = (plank * 23) % S;
                float plankTone = 0.84f + Hash01(plank, 1, 55) * 0.16f;
                for (int x = 0; x < S; x++)
                {
                    bool seamV = (x == jointX);
                    float streak = Mathf.Sin((x * 0.18f + plank * 1.7f)) * 0.025f + (Hash01(x >> 1, y, 61) - 0.5f) * 0.06f;
                    float v = (seamH || seamV) ? 0.58f : Mathf.Clamp(plankTone + streak, 0.70f, 1.0f);
                    byte c = (byte)Mathf.RoundToInt(v * 255f);
                    px[y * S + x] = new Color32(c, c, c, 255);
                }
            }
            return FinalizeTex("MapTex_WoodPlank", px, S);
        }

        private Texture2D BuildRibbedMetalTex()
        {
            const int S = 64;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                bool border = y < 3 || y >= S - 3;
                for (int x = 0; x < S; x++)
                {
                    float rib = 0.86f + 0.14f * Mathf.Sin((x % 8) / 8f * 6.283185f);
                    float v = border ? 0.72f : rib;
                    byte c = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
                    px[y * S + x] = new Color32(c, c, c, 255);
                }
            }
            return FinalizeTex("MapTex_RibbedMetal", px, S);
        }

        private Texture2D BuildRoofShingleTex()
        {
            const int S = 64;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                int row = y / 8;
                bool ridge = (y % 8) == 0;
                for (int x = 0; x < S; x++)
                {
                    float v = ridge ? 0.68f : (0.85f + (Hash01(x >> 1, row, 91) - 0.5f) * 0.12f);
                    byte c = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
                    px[y * S + x] = new Color32(c, c, c, 255);
                }
            }
            return FinalizeTex("MapTex_RoofShingle", px, S);
        }

        private Texture2D BuildDangerStripeTex()
        {
            const int S = 64;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    bool red = (((x + y) / 10) & 1) == 0;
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
            Vector3 W(float lx, float ly, float lz) => pos + rot * new Vector3(lx, ly, lz);

            // Single clean bullet/movement collider matching full footprint (X=5.6m along local +X front, Z=2.3m width)
            GameObject colGo = AddRoofBox(name + "_Hull", W(0f, 1.18f, 0f), new Vector3(5.6f, 2.36f, 2.28f), cabMat);
            colGo.transform.localRotation = rot;
            // Make hull box invisible so the multi-part detailed silhouette renders cleanly!
            Renderer hullR = colGo.GetComponent<Renderer>();
            if (hullR != null) hullR.enabled = false;

            // Chassis frame + steel bumper
            AddBox(name + "_Chassis", W(0f, 0.56f, 0f), new Vector3(5.5f, 0.24f, 1.92f), matDarkMetal, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_BumperF", W(2.80f, 0.52f, 0f), new Vector3(0.18f, 0.26f, 2.26f), matDarkMetal, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_BumperR", W(-2.78f, 0.52f, 0f), new Vector3(0.16f, 0.24f, 2.20f), matDarkMetal, withCollider: false, yawDeg: yawDeg);

            // Engine hood + cab + windshield + roof
            AddBox(name + "_Hood", W(2.15f, 1.05f, 0f), new Vector3(1.25f, 0.78f, 1.88f), cabMat, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_Cab", W(1.05f, 1.38f, 0f), new Vector3(1.35f, 1.48f, 2.16f), cabMat, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_Windshield", W(1.74f, 1.66f, 0f), new Vector3(0.08f, 0.56f, 1.92f), matGlassTint, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_SideGlassL", W(1.10f, 1.66f, 1.09f), new Vector3(0.95f, 0.52f, 0.06f), matGlassTint, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_SideGlassR", W(1.10f, 1.66f, -1.09f), new Vector3(0.95f, 0.52f, 0.06f), matGlassTint, withCollider: false, yawDeg: yawDeg);

            // Cargo wooden bed + canvas troop canopy
            AddBox(name + "_Bed", W(-1.18f, 0.96f, 0f), new Vector3(3.15f, 0.68f, 2.24f), cabMat, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_Canopy", W(-1.18f, 1.80f, 0f), new Vector3(3.10f, 1.06f, 2.20f), matSandbag, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_CanopyTop", W(-1.18f, 2.36f, 0f), new Vector3(3.04f, 0.14f, 1.86f), matSandbag, withCollider: false, yawDeg: yawDeg);

            // 4 chunky off-road wheels
            float[] wx = { 1.85f, -0.85f, -2.05f };
            for (int i = 0; i < wx.Length; i++)
            {
                AddBox($"{name}_WheelL{i}", W(wx[i], 0.44f, 1.04f), new Vector3(0.86f, 0.86f, 0.32f), matDarkMetal, withCollider: false, yawDeg: yawDeg);
                AddBox($"{name}_WheelR{i}", W(wx[i], 0.44f, -1.04f), new Vector3(0.86f, 0.86f, 0.32f), matDarkMetal, withCollider: false, yawDeg: yawDeg);
            }
        }

        /// <summary>Detailed civilian/tactical pickup truck (1 collider + multi-part body/wheels/glass).</summary>
        private void AddDetailedPickup(string name, Vector3 pos, float yawDeg, Material bodyMat)
        {
            Quaternion rot = Quaternion.Euler(0f, yawDeg, 0f);
            Vector3 W(float lx, float ly, float lz) => pos + rot * new Vector3(lx, ly, lz);

            GameObject colGo = AddRoofBox(name + "_Hull", W(0f, 0.85f, 0f), new Vector3(4.5f, 1.70f, 1.95f), bodyMat);
            colGo.transform.localRotation = rot;
            Renderer hullR = colGo.GetComponent<Renderer>();
            if (hullR != null) hullR.enabled = false;

            AddBox(name + "_Body", W(0f, 0.68f, 0f), new Vector3(4.45f, 0.62f, 1.92f), bodyMat, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_Cab", W(0.25f, 1.32f, 0f), new Vector3(1.65f, 0.72f, 1.80f), bodyMat, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_GlassF", W(1.09f, 1.34f, 0f), new Vector3(0.08f, 0.50f, 1.62f), matGlassTint, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_GlassR", W(-0.59f, 1.34f, 0f), new Vector3(0.08f, 0.48f, 1.62f), matGlassTint, withCollider: false, yawDeg: yawDeg);
            AddBox(name + "_BedFloor", W(-1.40f, 0.80f, 0f), new Vector3(1.55f, 0.14f, 1.72f), matDarkMetal, withCollider: false, yawDeg: yawDeg);

            float[] wx = { 1.35f, -1.35f };
            for (int i = 0; i < wx.Length; i++)
            {
                AddBox($"{name}_WL{i}", W(wx[i], 0.36f, 0.92f), new Vector3(0.70f, 0.70f, 0.26f), matDarkMetal, withCollider: false, yawDeg: yawDeg);
                AddBox($"{name}_WR{i}", W(wx[i], 0.36f, -0.92f), new Vector3(0.70f, 0.70f, 0.26f), matDarkMetal, withCollider: false, yawDeg: yawDeg);
            }
        }

        /// <summary>Detailed corrugated shipping container with corner posts, top rails & cargo doors.</summary>
        private void AddDetailedContainer(string name, Vector3 centerPos, float lenX, float widthZ, Material mat)
        {
            const float H = 2.48f;
            AddRoofBox(name + "_Body", new Vector3(centerPos.x, centerPos.y + H * 0.5f, centerPos.z), new Vector3(lenX, H, widthZ), mat);
            // Corner steel frame & roof trim (visual only)
            float hx = lenX * 0.5f, hz = widthZ * 0.5f;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    AddBox($"{name}_P_{sx}_{sz}", new Vector3(centerPos.x + sx * (hx - 0.04f), centerPos.y + H * 0.5f, centerPos.z + sz * (hz - 0.04f)),
                        new Vector3(0.14f, H + 0.04f, 0.14f), matDarkMetal, withCollider: false);
                }
            }
            AddBox(name + "_TopRail", new Vector3(centerPos.x, centerPos.y + H + 0.03f, centerPos.z), new Vector3(lenX + 0.06f, 0.08f, widthZ + 0.06f), matDarkMetal, withCollider: false);
            AddBox(name + "_DoorSeam", new Vector3(centerPos.x + hx + 0.02f, centerPos.y + H * 0.5f, centerPos.z), new Vector3(0.05f, H - 0.24f, 0.07f), matDarkMetal, withCollider: false);
            AddBox(name + "_Lock1", new Vector3(centerPos.x + hx + 0.03f, centerPos.y + H * 0.5f, centerPos.z - 0.24f), new Vector3(0.06f, H - 0.34f, 0.05f), matCurb, withCollider: false);
            AddBox(name + "_Lock2", new Vector3(centerPos.x + hx + 0.03f, centerPos.y + H * 0.5f, centerPos.z + 0.24f), new Vector3(0.06f, H - 0.34f, 0.05f), matCurb, withCollider: false);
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
            AddBox(name + "_Core", floorPos + new Vector3(0f, h * 0.5f, 0f), new Vector3(sizeX, h, sizeZ), matSandbag);
            // Layered top row for unmistakable sandbag silhouette (visual only)
            AddBox(name + "_TierTop", floorPos + new Vector3(0f, h + 0.06f, 0f), new Vector3(sizeX * 0.94f, 0.14f, sizeZ * 0.82f), matSandbag, withCollider: false);
        }

        private void AddJerseyBarrier(string name, Vector3 floorPos, float sizeX, float sizeZ)
        {
            const float h = 1.16f;
            AddBox(name + "_Base", floorPos + new Vector3(0f, h * 0.5f, 0f), new Vector3(sizeX, h, sizeZ), matCurb);
            AddBox(name + "_Stripe", floorPos + new Vector3(0f, h - 0.14f, 0f), new Vector3(sizeX + 0.04f, 0.22f, sizeZ + 0.04f), matDangerStripe, withCollider: false);
        }

        private void AddStreetLamp(string name, Vector3 floorPos, float armDirX, float armDirZ)
        {
            AddBox(name + "_Pole", floorPos + new Vector3(0f, 2.6f, 0f), new Vector3(0.16f, 5.2f, 0.16f), matDarkMetal, withCollider: false);
            AddBox(name + "_Base", floorPos + new Vector3(0f, 0.22f, 0f), new Vector3(0.42f, 0.44f, 0.42f), matCurb, withCollider: false);
            AddBox(name + "_Arm", floorPos + new Vector3(armDirX * 0.7f, 5.1f, armDirZ * 0.7f), new Vector3(Mathf.Abs(armDirX) > 0.1f ? 1.5f : 0.14f, 0.12f, Mathf.Abs(armDirZ) > 0.1f ? 1.5f : 0.14f), matDarkMetal, withCollider: false);
            AddBox(name + "_LampHead", floorPos + new Vector3(armDirX * 1.3f, 4.98f, armDirZ * 1.3f), new Vector3(0.42f, 0.12f, 0.28f), matRoadMark, withCollider: false);
        }

        private void AddTreeProp(string name, Vector3 floorPos, float scale = 1.0f)
        {
            // Layered natural tree with tapered trunk, multi-tier foliage canopy & base grass/shrub ring (zero NavMesh blocking)
            AddBox(name + "_TrunkBase", floorPos + new Vector3(0f, 0.85f * scale, 0f), new Vector3(0.36f * scale, 1.7f * scale, 0.36f * scale), matDarkWood, withCollider: false, yawDeg: 12f);
            AddBox(name + "_TrunkTop", floorPos + new Vector3(0.04f * scale, 2.05f * scale, -0.02f * scale), new Vector3(0.24f * scale, 1.4f * scale, 0.24f * scale), matDarkWood, withCollider: false, yawDeg: 35f);
            AddBox(name + "_CrownLow", floorPos + new Vector3(0f, 2.65f * scale, 0f), new Vector3(2.55f * scale, 1.15f * scale, 2.55f * scale), matFoliage, withCollider: false, yawDeg: 18f);
            AddBox(name + "_CrownMid", floorPos + new Vector3(0.16f * scale, 3.45f * scale, -0.10f * scale), new Vector3(2.05f * scale, 1.05f * scale, 1.95f * scale), matFoliage, withCollider: false, yawDeg: 52f);
            AddBox(name + "_CrownTop", floorPos + new Vector3(-0.08f * scale, 4.20f * scale, 0.08f * scale), new Vector3(1.25f * scale, 0.90f * scale, 1.25f * scale), matFoliage, withCollider: false, yawDeg: 28f);
            AddBushCluster(name + "_Underbrush", floorPos + new Vector3(0.55f * scale, 0f, -0.45f * scale), 0.72f * scale);
        }

        private void AddBushCluster(string name, Vector3 floorPos, float scale = 1.0f)
        {
            // Multi-part tactical concealment shrub & tall grass cluster (zero collider so soldiers & rounds move cleanly through foliage)
            AddBox(name + "_Core", floorPos + new Vector3(0f, 0.42f * scale, 0f), new Vector3(1.35f * scale, 0.84f * scale, 1.25f * scale), matFoliage, withCollider: false, yawDeg: 22f);
            AddBox(name + "_LobeA", floorPos + new Vector3(0.45f * scale, 0.34f * scale, 0.30f * scale), new Vector3(0.92f * scale, 0.68f * scale, 0.88f * scale), matGrass, withCollider: false, yawDeg: 58f);
            AddBox(name + "_LobeB", floorPos + new Vector3(-0.42f * scale, 0.30f * scale, -0.26f * scale), new Vector3(0.84f * scale, 0.60f * scale, 0.90f * scale), matFoliage, withCollider: false, yawDeg: -34f);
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
