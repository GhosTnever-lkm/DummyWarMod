using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// High-detail DummyWar-compatible procedural RifleKit 3D model builder (v2.4.0 Craftsmanship Overhaul):
    /// - Replaces raw razor-edged cubes with CNC-chamfered FleshMeshes.RoundedBox geometry + world-space triplanar UVs!
    /// - Procedural PBR surface textures: laminated wood grain, phenolic bakelite swirl, brushed gunmetal steel, and polymer micro-stippling.
    /// - Full firearm mechanical details: trigger guards, curved triggers, magazine release paddles, fire selectors,
    ///   machined Picatinny rail teeth, ventilated handguards, ribbed magazines with floorplates, and 12-segment
    ///   smooth hollow sniper scope eyepieces so ADS remains 100% crystal-clear!
    /// </summary>
    public static class CustomWeaponMeshBuilder
    {
        private static Mesh softBox;
        private static Mesh sharpBox;
        private static Mesh cyl;

        private static Texture2D texBrushedMetal;
        private static Texture2D texWoodGrain;
        private static Texture2D texBakelite;
        private static Texture2D texPolymer;

        private static Material matBlackMetal;
        private static Material matDarkSteel;
        private static Material matGunmetal;
        private static Material matChromeSteel;
        private static Material matWoodClassic;
        private static Material matWoodDark;
        private static Material matBakelite;
        private static Material matFdeTan;
        private static Material matOliveDrab;
        private static Material matPolymer;
        private static Material matMatteBore;
        private static Material matTritiumGreen;
        private static Material matBrass;
        private static Material matCopperJacket;
        private static Material matMachinedSteel;

        private sealed class MeshComposer
        {
            private readonly List<CombineInstance> list = new List<CombineInstance>(96);
            public bool HasGeometry => list.Count > 0;

            public void Box(Vector3 pos, Vector3 size, Vector3 euler = default)
            {
                list.Add(new CombineInstance
                {
                    mesh = softBox,
                    transform = Matrix4x4.TRS(pos, Quaternion.Euler(euler), size)
                });
            }

            public void SharpBox(Vector3 pos, Vector3 size, Vector3 euler = default)
            {
                list.Add(new CombineInstance
                {
                    mesh = sharpBox,
                    transform = Matrix4x4.TRS(pos, Quaternion.Euler(euler), size)
                });
            }

            public void TubeZ(Vector3 pos, float diameter, float length)
            {
                list.Add(new CombineInstance
                {
                    mesh = cyl,
                    transform = Matrix4x4.TRS(pos, Quaternion.Euler(90f, 0f, 0f), new Vector3(diameter, length * 0.5f, diameter))
                });
            }

            public void TubeY(Vector3 pos, float diameter, float height, Vector3 euler = default)
            {
                list.Add(new CombineInstance
                {
                    mesh = cyl,
                    transform = Matrix4x4.TRS(pos, Quaternion.Euler(euler), new Vector3(diameter, height * 0.5f, diameter))
                });
            }

            public void TubeX(Vector3 pos, float diameter, float width)
            {
                list.Add(new CombineInstance
                {
                    mesh = cyl,
                    transform = Matrix4x4.TRS(pos, Quaternion.Euler(0f, 0f, 90f), new Vector3(diameter, width * 0.5f, diameter))
                });
            }

            /// <summary>
            /// Smooth 12-segment precision hollow ocular housing — 100% clear interior aperture for ScopeSight!
            /// </summary>
            public void HollowRingZ(Vector3 center, float innerR, float wall, float len)
            {
                const int Segs = 12;
                float midR = innerR + wall * 0.5f;
                float segW = 2f * midR * 0.26794919f + wall * 0.42f; // 2*r*tan(15 deg)
                for (int i = 0; i < Segs; i++)
                {
                    float deg = i * (360f / Segs);
                    float rad = deg * 0.017453292f;
                    SharpBox(center + new Vector3(Mathf.Cos(rad) * midR, Mathf.Sin(rad) * midR, 0f),
                        new Vector3(wall, segW, len), new Vector3(0f, 0f, deg));
                }
            }

            /// <summary>
            /// Adds machined trigger guard loop, curved trigger blade, mag-catch paddle, and AK/AR selector detail.
            /// </summary>
            public void TriggerGroup(float zCenter = 0.036f, float yBottom = -0.008f, bool akSelector = false, float recvHalfW = 0.017f)
            {
                // Trigger guard bottom + front vertical strut
                Box(new Vector3(0f, yBottom, zCenter), new Vector3(0.009f, 0.0045f, 0.056f));
                Box(new Vector3(0f, yBottom + 0.011f, zCenter + 0.026f), new Vector3(0.009f, 0.022f, 0.005f), new Vector3(-14f, 0f, 0f));
                // Curved trigger blade inside guard
                Box(new Vector3(0f, yBottom + 0.014f, zCenter - 0.004f), new Vector3(0.0045f, 0.020f, 0.0055f), new Vector3(22f, 0f, 0f));
                // Magazine catch paddle in front of guard
                Box(new Vector3(0f, yBottom + 0.010f, zCenter + 0.038f), new Vector3(0.011f, 0.014f, 0.005f), new Vector3(-18f, 0f, 0f));

                if (akSelector)
                {
                    // Stamped AK right-side fire selector lever
                    Box(new Vector3(recvHalfW + 0.002f, 0.042f, zCenter + 0.025f), new Vector3(0.003f, 0.012f, 0.095f), new Vector3(-4f, 0f, 0f));
                    TubeX(new Vector3(0f, 0.038f, zCenter - 0.015f), 0.008f, recvHalfW * 2.25f);
                }
                else
                {
                    // Ambidextrous rotary safety drum & takedown pins
                    TubeX(new Vector3(0f, 0.026f, zCenter - 0.018f), 0.008f, recvHalfW * 2.3f);
                    Box(new Vector3(-recvHalfW - 0.002f, 0.026f, zCenter - 0.012f), new Vector3(0.0035f, 0.007f, 0.020f), new Vector3(15f, 0f, 0f));
                }
            }

            /// <summary>
            /// Machined MIL-STD-1913 Picatinny rail spine + cross-slot recoil lugs.
            /// </summary>
            public void PicatinnyRail(Vector3 center, float length, float width = 0.022f, float baseH = 0.006f)
            {
                SharpBox(center, new Vector3(width * 0.84f, baseH, length));
                int teeth = Mathf.Clamp(Mathf.FloorToInt(length / 0.012f), 3, 36);
                float startZ = center.z - length * 0.46f;
                float step = (length * 0.92f) / Mathf.Max(1, teeth - 1);
                float ty = center.y + baseH * 0.5f + 0.0018f;
                for (int i = 0; i < teeth; i++)
                {
                    SharpBox(new Vector3(center.x, ty, startZ + i * step), new Vector3(width, 0.0036f, 0.0058f));
                }
            }

            // Open rear notch, front blade and protective ears. Keep the centreline clear.
            public void RailSights(RifleKit kit, float railY, float rearZ, float frontZ)
            {
                float eyeY = railY + 0.020f;
                kit.RearSight = new Vector3(0f, eyeY, rearZ);
                kit.FrontSight = new Vector3(0f, eyeY, frontZ);
                Box(new Vector3(0f, railY + 0.006f, rearZ), new Vector3(0.019f, 0.014f, 0.016f));
                Box(new Vector3(0f, railY + 0.003f, frontZ), new Vector3(0.019f, 0.008f, 0.016f));
                for (int side = -1; side <= 1; side += 2)
                {
                    SharpBox(kit.RearSight + new Vector3(side * 0.0055f, -0.004f, 0f), new Vector3(0.005f, 0.010f, 0.004f));
                    Box(kit.FrontSight + new Vector3(side * 0.008f, -0.006f, 0f), new Vector3(0.003f, 0.017f, 0.009f));
                }
                SharpBox(kit.FrontSight + new Vector3(0f, -0.0075f, 0f), new Vector3(0.003f, 0.014f, 0.005f));
            }

            /// <summary>
            /// Ribbed / stamped curved magazine with horizontal reinforcement ribs and flared floorplate!
            /// </summary>
            public void CurvedMag(Vector3 start, int segments, float stepY, float curveDegPerSeg, Vector3 segSize)
            {
                // Subdivide curve for smooth continuous contour (no two-box staircase kink!)
                int subSegs = Mathf.Max(6, segments * 2);
                float subStep = stepY * (segments / (float)subSegs);
                float subDeg = curveDegPerSeg * (segments / (float)subSegs);
                Vector3 subSize = new Vector3(segSize.x, Mathf.Max(segSize.y * 0.56f, subStep * 1.35f), segSize.z);
                // Start 16mm higher so top of magazine seats snugly up inside the receiver magwell with zero gap!
                Vector3 cur = start + new Vector3(0f, 0.016f, -0.002f);
                float lastAng = 0f;
                for (int i = 0; i < subSegs; i++)
                {
                    float ang = i * subDeg;
                    lastAng = ang;
                    float rad = ang * 0.017453292f;
                    Vector3 dir = new Vector3(0f, -Mathf.Cos(rad), Mathf.Sin(rad));
                    Vector3 mid = cur + dir * (subStep * 0.5f);
                    Box(mid, subSize, new Vector3(-ang, 0f, 0f));
                    if (i > 1 && i < subSegs - 1 && (i % 2) == 0)
                    {
                        SharpBox(mid, new Vector3(subSize.x * 1.04f, 0.0026f, subSize.z * 0.80f), new Vector3(-ang, 0f, 0f));
                    }
                    cur += dir * subStep;
                }
                // Flared magazine floorplate at bottom
                Box(cur, new Vector3(segSize.x * 1.12f, 0.008f, segSize.z * 1.06f), new Vector3(-lastAng, 0f, 0f));
            }

            public Mesh Bake(string name)
            {
                Mesh m = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
                if (list.Count > 0)
                {
                    m.CombineMeshes(list.ToArray(), mergeSubMeshes: true, useMatrices: true);
                    m.RecalculateNormals();
                    m.RecalculateBounds();

                    // Generate clean world-scale triplanar UVs (1 repeat per 12cm) so wood grain & brushed steel never stretch!
                    Vector3[] verts = m.vertices;
                    Vector3[] norms = m.normals;
                    Vector2[] uvs = new Vector2[verts.Length];
                    const float UvScale = 7.5f;
                    for (int i = 0; i < verts.Length; i++)
                    {
                        Vector3 v = verts[i];
                        Vector3 n = i < norms.Length ? norms[i] : Vector3.right;
                        float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
                        if (ax >= ay && ax >= az) uvs[i] = new Vector2(v.z * UvScale, v.y * UvScale);
                        else if (ay >= ax && ay >= az) uvs[i] = new Vector2(v.x * UvScale, v.z * UvScale);
                        else uvs[i] = new Vector2(v.x * UvScale, v.y * UvScale);
                    }
                    m.uv = uvs;
                }
                list.Clear();
                return m;
            }
        }

        private static Texture2D MakeSurfaceTex(string name, int mode)
        {
            const int S = 64;
            Texture2D t = new Texture2D(S, S, TextureFormat.RGBA32, true)
            {
                name = "WepTex_" + name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            Color32[] px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float v = 1f;
                    float h = (((x * 73856093) ^ (y * 19349663)) & 1023) / 1023f;
                    if (mode == 0) // Brushed gunmetal / steel (fine longitudinal machining lines)
                    {
                        float streak = Mathf.Sin(y * 1.45f + Mathf.Sin(x * 0.2f)) * 0.045f;
                        v = 0.96f + streak + (h - 0.5f) * 0.04f;
                    }
                    else if (mode == 1) // Laminated walnut / birch wood grain along +Z (mapped to U)
                    {
                        float grain = Mathf.Sin(y * 0.62f + Mathf.Sin(x * 0.14f) * 2.1f) * 0.09f;
                        float fine = Mathf.Sin(y * 2.3f + x * 0.08f) * 0.035f;
                        v = 0.95f + grain + fine + (h - 0.5f) * 0.03f;
                    }
                    else if (mode == 2) // Phenolic fiberglass bakelite swirl
                    {
                        float swirl = Mathf.Sin(x * 0.35f + Mathf.Cos(y * 0.42f) * 2.4f) * 0.075f;
                        float fiber = ((x + y * 2) % 7 == 0) ? 0.045f : 0f;
                        v = 0.94f + swirl + fiber + (h - 0.5f) * 0.04f;
                    }
                    else // Matte tactical polymer micro-stippling
                    {
                        v = 0.95f + (h - 0.5f) * 0.085f;
                    }
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 175, 255);
                    px[y * S + x] = new Color32(b, b, b, 255);
                }
            }
            t.SetPixels32(px);
            t.Apply(true, false);
            return t;
        }

        private static void DestroyObj(UnityEngine.Object obj)
        {
            if (obj != null) UnityEngine.Object.Destroy(obj);
        }

        /// <summary>
        /// Releases procedural cached textures, materials, and non-builtin meshes.
        /// Call only on full reset/unload when no active RifleKit uses them.
        /// </summary>
        public static void ClearCaches()
        {
            DestroyObj(softBox); softBox = null;
            sharpBox = null; // builtin Cube.fbx
            cyl = null;      // builtin Cylinder.fbx

            DestroyObj(texBrushedMetal); texBrushedMetal = null;
            DestroyObj(texWoodGrain); texWoodGrain = null;
            DestroyObj(texBakelite); texBakelite = null;
            DestroyObj(texPolymer); texPolymer = null;

            DestroyObj(matBlackMetal); matBlackMetal = null;
            DestroyObj(matDarkSteel); matDarkSteel = null;
            DestroyObj(matGunmetal); matGunmetal = null;
            DestroyObj(matChromeSteel); matChromeSteel = null;
            DestroyObj(matWoodClassic); matWoodClassic = null;
            DestroyObj(matWoodDark); matWoodDark = null;
            DestroyObj(matBakelite); matBakelite = null;
            DestroyObj(matFdeTan); matFdeTan = null;
            DestroyObj(matOliveDrab); matOliveDrab = null;
            DestroyObj(matPolymer); matPolymer = null;
            DestroyObj(matMatteBore); matMatteBore = null;
            DestroyObj(matTritiumGreen); matTritiumGreen = null;
            DestroyObj(matBrass); matBrass = null;
            DestroyObj(matCopperJacket); matCopperJacket = null;
            DestroyObj(matMachinedSteel); matMachinedSteel = null;
        }

        private static void EnsureAssets()
        {
            if (matBlackMetal != null) return;

            sharpBox = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            softBox = FleshMeshes.RoundedBox(Vector3.one, 0.115f, 5);
            softBox.hideFlags = HideFlags.HideAndDontSave;
            cyl = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");

            texBrushedMetal = MakeSurfaceTex("BrushedMetal", 0);
            texWoodGrain = MakeSurfaceTex("WoodGrain", 1);
            texBakelite = MakeSurfaceTex("Bakelite", 2);
            texPolymer = MakeSurfaceTex("Polymer", 3);

            Shader std = Shader.Find("Standard") ?? Shader.Find("Diffuse") ?? Shader.Find("Unlit/Color");
            if (std == null) return;
            // Linear ColorSpace calibrated dark floors: keep anodized/parkerized metal and matte polymer
            // clearly readable on shadow/back34/close angles with distinct tonal separation from attachments.
            matBlackMetal = MakeMat(std, new Color(0.185f, 0.194f, 0.212f), 0.50f, 0.40f, texBrushedMetal);
            matDarkSteel = MakeMat(std, new Color(0.228f, 0.240f, 0.260f), 0.62f, 0.44f, texBrushedMetal);
            matGunmetal = MakeMat(std, new Color(0.295f, 0.312f, 0.334f), 0.64f, 0.44f, texBrushedMetal);
            matChromeSteel = MakeMat(std, new Color(0.64f, 0.67f, 0.70f), 0.90f, 0.74f, texBrushedMetal);
            matWoodClassic = MakeMat(std, new Color(0.39f, 0.21f, 0.105f), 0.06f, 0.36f, texWoodGrain);
            matWoodDark = MakeMat(std, new Color(0.31f, 0.185f, 0.108f), 0.06f, 0.26f, texWoodGrain);
            matBakelite = MakeMat(std, new Color(0.48f, 0.215f, 0.082f), 0.10f, 0.42f, texBakelite);
            matFdeTan = MakeMat(std, new Color(0.51f, 0.43f, 0.31f), 0.14f, 0.30f, texPolymer);
            matOliveDrab = MakeMat(std, new Color(0.24f, 0.29f, 0.20f), 0.12f, 0.28f, texPolymer);
            matPolymer = MakeMat(std, new Color(0.205f, 0.212f, 0.224f), 0.06f, 0.22f, texPolymer);
            matMatteBore = MakeMat(std, new Color(0.035f, 0.037f, 0.042f), 0.08f, 0.06f, null);
            matTritiumGreen = MakeMat(std, new Color(0.26f, 0.98f, 0.44f), 0.0f, 0.85f, null);
            matTritiumGreen.EnableKeyword("_EMISSION");
            matBrass = MakeMat(std, new Color(0.82f, 0.66f, 0.24f), 0.92f, 0.78f, texBrushedMetal);
            matCopperJacket = MakeMat(std, new Color(0.76f, 0.40f, 0.20f), 0.88f, 0.72f, texBrushedMetal);
            matMachinedSteel = MakeMat(std, new Color(0.52f, 0.55f, 0.59f), 0.90f, 0.72f, texBrushedMetal);
            matTritiumGreen.SetColor("_EmissionColor", new Color(0.22f, 0.95f, 0.42f) * 1.35f);
        }

        private static Material MakeMat(Shader s, Color c, float metallic, float gloss, Texture2D tex)
        {
            Material m = new Material(s)
            {
                color = c,
                mainTexture = tex,
                enableInstancing = true,
                hideFlags = HideFlags.HideAndDontSave
            };
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Glossiness", gloss);
            return m;
        }

        public static RifleKit BuildKit(string id)
        {
            EnsureAssets();

            RifleKit kit = ScriptableObject.CreateInstance<RifleKit>();
            kit.name = "CustomKit_" + id;
            kit.hideFlags = HideFlags.HideAndDontSave;
            kit.Measured = true;
            kit.BoltTravel = 0.075f;

            var recv = new MeshComposer();
            var furn = new MeshComposer();
            var mag = new MeshComposer();
            var bolt = new MeshComposer();
            var scope = new MeshComposer();

            Material recvMat = matBlackMetal;
            Material furnMat = matPolymer;
            Material magMat = matDarkSteel;

            Vector3 magPos = new Vector3(0f, 0.005f, 0.13f);
            Vector3 boltPos = new Vector3(0.018f, 0.056f, 0.11f);

            switch (id)
            {
                case "x95":
                    {
                        furnMat = matOliveDrab;
                        magMat = matPolymer;
                        // Continuous polymer butt and cheek rest, with the action behind the trigger.
                        furn.Box(new Vector3(0f, 0.044f, -0.116f), new Vector3(0.046f, 0.074f, 0.405f));
                        furn.Box(new Vector3(0f, 0.078f, -0.209f), new Vector3(0.048f, 0.018f, 0.216f));
                        furn.Box(new Vector3(0f, 0.005f, -0.263f), new Vector3(0.044f, 0.038f, 0.114f), new Vector3(-15f, 0f, 0f));
                        recv.Box(new Vector3(0f, 0.031f, -0.323f), new Vector3(0.050f, 0.112f, 0.014f));
                        recv.TubeX(new Vector3(0f, 0.033f, -0.288f), 0.012f, 0.049f);
                        furn.Box(new Vector3(0f, -0.035f, -0.008f), new Vector3(0.031f, 0.099f, 0.046f), new Vector3(12f, 0f, 0f));
                        // Full hand guard closed at the heel, not a second conventional trigger loop.
                        furn.Box(new Vector3(0f, -0.079f, 0.021f), new Vector3(0.019f, 0.012f, 0.095f));
                        furn.Box(new Vector3(0f, -0.033f, 0.071f), new Vector3(0.018f, 0.102f, 0.015f), new Vector3(10f, 0f, 0f));
                        recv.Box(new Vector3(0f, -0.003f, 0.034f), new Vector3(0.006f, 0.026f, 0.007f), new Vector3(20f, 0f, 0f));
                        recv.TubeX(new Vector3(0f, 0.022f, 0.011f), 0.012f, 0.051f);
                        furn.Box(new Vector3(0f, 0.052f, 0.151f), new Vector3(0.049f, 0.059f, 0.158f));
                        recv.SharpBox(new Vector3(0f, 0.021f, 0.162f), new Vector3(0.022f, 0.006f, 0.136f));
                        for (int i = 0; i < 5; i++)
                            recv.Box(new Vector3(0f, 0.061f, 0.111f + i * 0.024f), new Vector3(0.050f, 0.010f, 0.016f));
                        recv.PicatinnyRail(new Vector3(0f, 0.083f, 0.063f), 0.338f);
                        recv.RailSights(kit, 0.0896f, -0.091f, 0.218f);
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.260f), 0.018f, 0.080f);
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.296f), 0.025f, 0.038f);
                        magPos = new Vector3(0f, 0.004f, -0.149f);
                        furn.Box(magPos, new Vector3(0.040f, 0.028f, 0.080f));
                        mag.CurvedMag(Vector3.zero, 5, 0.029f, 3.2f, new Vector3(0.025f, 0.034f, 0.064f));
                        boltPos = new Vector3(0.023f, 0.056f, -0.145f);
                        bolt.Box(Vector3.zero, new Vector3(0.004f, 0.013f, 0.054f));
                        kit.Muzzle = new Vector3(0f, 0.056f, 0.315f);
                        kit.EjectionPort = boltPos;
                        kit.Support = new Vector3(0f, 0.022f, 0.165f);
                    }
                    break;

                case "m110":
                    {
                        recvMat = matFdeTan;
                        furnMat = matDarkSteel;
                        magMat = matGunmetal;
                        // Fixed wedge stock, adjustable butt pad and wide straight magazine well.
                        recv.TubeZ(new Vector3(0f, 0.056f, -0.179f), 0.043f, 0.269f);
                        recv.Box(new Vector3(0f, 0.035f, -0.226f), new Vector3(0.037f, 0.060f, 0.169f));
                        recv.Box(new Vector3(0f, 0.006f, -0.240f), new Vector3(0.036f, 0.042f, 0.152f), new Vector3(-14f, 0f, 0f));
                        furn.Box(new Vector3(0f, 0.022f, -0.319f), new Vector3(0.041f, 0.114f, 0.020f));
                        recv.Box(new Vector3(0f, 0.043f, 0.067f), new Vector3(0.038f, 0.058f, 0.252f));
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.067f), 0.043f, 0.248f);
                        recv.Box(new Vector3(0f, 0.009f, 0.123f), new Vector3(0.036f, 0.044f, 0.091f));
                        recv.TriggerGroup(0.040f, -0.007f, false, 0.019f);
                        furn.Box(new Vector3(0f, -0.031f, -0.011f), new Vector3(0.031f, 0.106f, 0.040f), new Vector3(18f, 0f, 0f));
                        magPos = new Vector3(0f, -0.041f, 0.123f);
                        mag.Box(Vector3.zero, new Vector3(0.027f, 0.127f, 0.078f));
                        mag.Box(new Vector3(0f, -0.063f, 0f), new Vector3(0.031f, 0.007f, 0.081f));
                        for (int i = -1; i <= 1; i++)
                            mag.SharpBox(new Vector3(0f, -0.015f, i * 0.021f), new Vector3(0.029f, 0.081f, 0.006f));
                        // Long ventilated handguard with exposed stepped barrel and collar.
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.345f), 0.049f, 0.320f);
                        recv.PicatinnyRail(new Vector3(0f, 0.080f, 0.230f), 0.550f);
                        recv.RailSights(kit, 0.0866f, -0.020f, 0.480f);
                        recv.SharpBox(new Vector3(0f, 0.029f, 0.350f), new Vector3(0.022f, 0.008f, 0.310f));
                        for (int i = 0; i < 10; i++)
                            furn.Box(new Vector3(0f, 0.056f, 0.217f + i * 0.029f), new Vector3(0.050f, 0.009f, 0.019f));
                        furn.TubeZ(new Vector3(0f, 0.056f, 0.594f), 0.022f, 0.190f);
                        furn.TubeZ(new Vector3(0f, 0.056f, 0.523f), 0.032f, 0.038f);
                        furn.TubeZ(new Vector3(0f, 0.056f, 0.672f), 0.028f, 0.050f);
                        boltPos = new Vector3(0.021f, 0.056f, 0.110f);
                        bolt.Box(Vector3.zero, new Vector3(0.004f, 0.013f, 0.053f));
                        kit.Muzzle = new Vector3(0f, 0.056f, 0.697f);
                        kit.EjectionPort = boltPos;
                        kit.Support = new Vector3(0f, 0.029f, 0.345f);
                        kit.BoltTravel = 0.090f;
                    }
                    break;

                case "asval":
                case "vss":
                    {
                        bool isVss = id == "vss";
                        recvMat = matDarkSteel;
                        furnMat = isVss ? matWoodDark : matPolymer;
                        magMat = matPolymer;

                        // Ribbed stamped dust cover + compact 9x39 receiver + side dovetail mount plate
                        recv.Box(new Vector3(0f, 0.042f, 0.06f), new Vector3(0.032f, 0.050f, 0.24f));
                        recv.Box(new Vector3(0f, 0.070f, 0.05f), new Vector3(0.028f, 0.018f, 0.21f));
                        recv.SharpBox(new Vector3(-0.017f, 0.044f, 0.04f), new Vector3(0.003f, 0.020f, 0.10f)); // Warsaw side rail
                        // Signature thick integral cylindrical suppressor with machined locking collar & endcap!
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.185f), 0.039f, 0.028f);
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.36f), 0.036f, 0.39f);
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.552f), 0.033f, 0.014f);
                        // Tangent rear sight + hooded front sight post on suppressor
                        recv.Box(new Vector3(0f, 0.082f, 0.20f), new Vector3(0.014f, 0.016f, 0.032f));
                        recv.Box(new Vector3(0f, 0.084f, 0.51f), new Vector3(0.010f, 0.017f, 0.014f));
                        recv.TriggerGroup(0.040f, -0.006f, akSelector: true, 0.016f);

                        if (isVss)
                        {
                            // Integral PSO-1M2 scope built as a separate "Scope" piece so WeaponModSystem can cleanly hide it when mounting custom optics!
                            scope.Box(new Vector3(-0.015f, 0.080f, 0.04f), new Vector3(0.009f, 0.048f, 0.082f));
                            scope.TubeZ(new Vector3(0f, 0.122f, 0.075f), 0.030f, 0.17f);
                            scope.TubeZ(new Vector3(0f, 0.122f, 0.168f), 0.034f, 0.032f);
                            scope.TubeY(new Vector3(0f, 0.141f, 0.065f), 0.014f, 0.012f);
                            scope.TubeX(new Vector3(0.019f, 0.122f, 0.065f), 0.014f, 0.012f);
                            scope.HollowRingZ(new Vector3(0f, 0.122f, -0.028f), 0.0165f, 0.0034f, 0.036f);
                            kit.LensRear = new Vector3(0f, 0.122f, -0.036f);
                            kit.LensFront = new Vector3(0f, 0.122f, 0.185f);
                            kit.LensRadius = 0.016f;

                            // Ergonomic sculpted wooden thumbhole VSS stock + rubber recoil buttpad
                            furn.Box(new Vector3(0f, -0.034f, -0.01f), new Vector3(0.026f, 0.096f, 0.040f), new Vector3(16f, 0f, 0f));
                            furn.Box(new Vector3(0f, 0.024f, -0.17f), new Vector3(0.028f, 0.028f, 0.27f));
                            furn.Box(new Vector3(0f, -0.046f, -0.17f), new Vector3(0.026f, 0.022f, 0.25f), new Vector3(-8f, 0f, 0f));
                            furn.Box(new Vector3(0f, -0.016f, -0.282f), new Vector3(0.030f, 0.110f, 0.032f));
                            recv.Box(new Vector3(0f, -0.016f, -0.300f), new Vector3(0.031f, 0.114f, 0.012f)); // rubber pad
                        }
                        else
                        {
                            // Folding tubular skeleton steel stock + hinge block (AS Val)
                            recv.Box(new Vector3(0f, 0.036f, -0.055f), new Vector3(0.024f, 0.038f, 0.018f));
                            recv.TubeZ(new Vector3(0f, 0.030f, -0.175f), 0.0115f, 0.25f);
                            recv.TubeZ(new Vector3(0f, -0.018f, -0.175f), 0.0115f, 0.25f);
                            recv.Box(new Vector3(0f, 0.002f, -0.298f), new Vector3(0.028f, 0.102f, 0.016f));
                            furn.Box(new Vector3(0f, -0.034f, -0.01f), new Vector3(0.026f, 0.095f, 0.038f), new Vector3(16f, 0f, 0f));
                        }

                        // Ribbed polymer handguard under suppressor
                        furn.Box(new Vector3(0f, 0.040f, 0.225f), new Vector3(0.040f, 0.036f, 0.135f));
                        for (int r = 0; r < 4; r++)
                        {
                            furn.SharpBox(new Vector3(0f, 0.038f, 0.180f + r * 0.028f), new Vector3(0.043f, 0.028f, 0.006f));
                        }

                        // Checkered 9x39 polymer magazine (10-rd VSS / 20-rd AS Val) seated snugly up inside receiver (+0.017f bottom)!
                        magPos = new Vector3(0f, 0.024f, 0.125f);
                        float mH = isVss ? 0.105f : 0.185f;
                        float mY = isVss ? -0.052f : -0.092f;
                        mag.Box(new Vector3(0f, mY, 0.006f), new Vector3(0.024f, mH, 0.046f), new Vector3(-7f, 0f, 0f));
                        mag.Box(new Vector3(0f, mY - mH * 0.5f, 0.012f), new Vector3(0.027f, 0.009f, 0.050f), new Vector3(-7f, 0f, 0f));

                        boltPos = new Vector3(0.017f, 0.054f, 0.11f);
                        bolt.Box(Vector3.zero, new Vector3(0.014f, 0.011f, 0.046f));
                        bolt.TubeX(new Vector3(0.010f, 0.002f, 0.012f), 0.008f, 0.018f);

                        kit.Muzzle = new Vector3(0f, 0.056f, 0.56f);
                        kit.Support = new Vector3(0f, 0.028f, 0.24f);
                        kit.EjectionPort = new Vector3(0.018f, 0.062f, 0.12f);
                        kit.RearSight = new Vector3(0f, 0.094f, 0.20f);
                        kit.FrontSight = new Vector3(0f, 0.096f, 0.51f);
                    }
                    break;

                case "akm":
                    {
                        recvMat = matDarkSteel;
                        furnMat = matWoodClassic;
                        magMat = matDarkSteel;

                        // Stamped AKM receiver with magazine dimples + ribbed dust cover + cleaning rod!
                        recv.Box(new Vector3(0f, 0.038f, 0.07f), new Vector3(0.034f, 0.054f, 0.28f));
                        recv.Box(new Vector3(0f, 0.072f, 0.06f), new Vector3(0.030f, 0.022f, 0.24f));
                        recv.Box(new Vector3(0f, 0.085f, 0.20f), new Vector3(0.018f, 0.014f, 0.048f)); // rear sight block
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.405f), 0.018f, 0.43f); // overlaps receiver trunnion at z=0.19!
                        recv.TubeZ(new Vector3(0f, 0.043f, 0.46f), 0.0055f, 0.30f); // under-barrel cleaning rod!
                        recv.TubeZ(new Vector3(0f, 0.080f, 0.32f), 0.0145f, 0.24f); // gas tube bridges rear sight to gas block!
                        recv.Box(new Vector3(0f, 0.076f, 0.435f), new Vector3(0.018f, 0.036f, 0.028f), new Vector3(16f, 0f, 0f)); // angled AKM gas block
                        recv.Box(new Vector3(0f, 0.086f, 0.565f), new Vector3(0.014f, 0.030f, 0.018f)); // front sight ears
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.625f), 0.021f, 0.042f); // slant compensator
                        recv.Box(new Vector3(0f, 0.002f, -0.318f), new Vector3(0.034f, 0.094f, 0.010f)); // steel buttplate
                        recv.TriggerGroup(0.042f, -0.008f, akSelector: true, 0.017f);

                        // Laminated wood palm-swell handguard + upper gas cover + pistol grip + wooden stock (flush against receiver z=0.20!)
                        furn.Box(new Vector3(0f, 0.049f, 0.305f), new Vector3(0.042f, 0.044f, 0.21f));
                        furn.Box(new Vector3(0f, 0.052f, 0.300f), new Vector3(0.046f, 0.022f, 0.14f)); // palm-swell bulge
                        furn.Box(new Vector3(0f, 0.080f, 0.305f), new Vector3(0.031f, 0.022f, 0.16f));
                        furn.Box(new Vector3(0f, -0.035f, -0.01f), new Vector3(0.028f, 0.10f, 0.040f), new Vector3(18f, 0f, 0f));
                        furn.Box(new Vector3(0f, 0.002f, -0.19f), new Vector3(0.034f, 0.086f, 0.255f), new Vector3(-7f, 0f, 0f));

                        // Ribbed steel 7.62x39 curved magazine
                        magPos = new Vector3(0f, 0.008f, 0.145f);
                        mag.CurvedMag(Vector3.zero, 6, 0.033f, 5.8f, new Vector3(0.026f, 0.038f, 0.056f));

                        boltPos = new Vector3(0.019f, 0.054f, 0.12f);
                        bolt.Box(Vector3.zero, new Vector3(0.014f, 0.012f, 0.050f));
                        bolt.TubeX(new Vector3(0.011f, 0.002f, 0.014f), 0.008f, 0.020f);

                        kit.Muzzle = new Vector3(0f, 0.056f, 0.65f);
                        kit.Support = new Vector3(0f, 0.032f, 0.31f);
                        kit.EjectionPort = new Vector3(0.019f, 0.062f, 0.13f);
                        kit.RearSight = new Vector3(0f, 0.098f, 0.20f);
                        kit.FrontSight = new Vector3(0f, 0.102f, 0.565f);
                    }
                    break;

                case "aks74u":
                    {
                        recvMat = matBlackMetal;
                        furnMat = matWoodClassic;
                        magMat = matBakelite;

                        // Hinged Krinkov receiver + rear notch pivot + conical 4P26 muzzle booster!
                        recv.Box(new Vector3(0f, 0.038f, 0.06f), new Vector3(0.034f, 0.052f, 0.26f));
                        recv.Box(new Vector3(0f, 0.070f, 0.05f), new Vector3(0.030f, 0.020f, 0.22f));
                        recv.Box(new Vector3(0f, 0.086f, 0.12f), new Vector3(0.018f, 0.015f, 0.026f)); // hinged Krinkov rear sight
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.29f), 0.018f, 0.23f);
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.402f), 0.025f, 0.032f); // booster base
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.432f), 0.029f, 0.036f); // booster expansion bell
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.453f), 0.023f, 0.012f); // booster cone lip
                        recv.Box(new Vector3(0f, 0.086f, 0.365f), new Vector3(0.016f, 0.028f, 0.020f));
                        recv.TriggerGroup(0.038f, -0.008f, akSelector: true, 0.017f);

                        // Triangle skeleton steel folding stock with rolled struts & reinforcement gusset
                        recv.Box(new Vector3(0f, 0.036f, -0.17f), new Vector3(0.011f, 0.013f, 0.24f));
                        recv.Box(new Vector3(0f, -0.014f, -0.17f), new Vector3(0.011f, 0.013f, 0.25f), new Vector3(-11f, 0f, 0f));
                        recv.Box(new Vector3(0f, 0.012f, -0.22f), new Vector3(0.008f, 0.052f, 0.010f));
                        recv.Box(new Vector3(0f, 0.002f, -0.285f), new Vector3(0.028f, 0.105f, 0.016f));

                        // Vented laminated wood Krinkov handguard
                        furn.Box(new Vector3(0f, 0.054f, 0.25f), new Vector3(0.042f, 0.050f, 0.145f));
                        furn.Box(new Vector3(0f, 0.078f, 0.25f), new Vector3(0.032f, 0.018f, 0.135f));
                        furn.Box(new Vector3(0f, -0.034f, -0.01f), new Vector3(0.026f, 0.095f, 0.038f), new Vector3(18f, 0f, 0f));

                        magPos = new Vector3(0f, 0.005f, 0.14f);
                        mag.CurvedMag(Vector3.zero, 6, 0.031f, 4.4f, new Vector3(0.025f, 0.034f, 0.050f));

                        boltPos = new Vector3(0.018f, 0.054f, 0.11f);
                        bolt.Box(Vector3.zero, new Vector3(0.014f, 0.011f, 0.044f));
                        bolt.TubeX(new Vector3(0.010f, 0.002f, 0.012f), 0.008f, 0.018f);

                        kit.Muzzle = new Vector3(0f, 0.056f, 0.458f);
                        kit.Support = new Vector3(0f, 0.035f, 0.26f);
                        kit.EjectionPort = new Vector3(0.018f, 0.062f, 0.12f);
                        kit.RearSight = new Vector3(0f, 0.094f, 0.12f);
                        kit.FrontSight = new Vector3(0f, 0.100f, 0.365f);
                    }
                    break;

                case "scarh":
                    {
                        recvMat = matFdeTan;
                        furnMat = matPolymer;
                        magMat = matFdeTan;

                        // Extruded monolithic FDE upper + machined full-length top & side Picatinny rails!
                        recv.Box(new Vector3(0f, 0.052f, 0.16f), new Vector3(0.042f, 0.062f, 0.44f));
                        recv.PicatinnyRail(new Vector3(0f, 0.086f, 0.16f), 0.42f, 0.023f, 0.006f);
                        recv.PicatinnyRail(new Vector3(0f, 0.020f, 0.29f), 0.16f, 0.021f, 0.005f); // bottom rail
                        for (int s = -1; s <= 1; s += 2)
                        {
                            recv.SharpBox(new Vector3(s * 0.023f, 0.052f, 0.31f), new Vector3(0.005f, 0.016f, 0.12f)); // side rails
                        }
                        // Signature UGG-boot FDE multi-position stock + adjustable cheek riser
                        recv.Box(new Vector3(0f, 0.030f, -0.17f), new Vector3(0.036f, 0.064f, 0.25f));
                        recv.Box(new Vector3(0f, 0.056f, -0.16f), new Vector3(0.038f, 0.024f, 0.18f)); // raised cheekpiece
                        recv.Box(new Vector3(0f, 0.002f, -0.27f), new Vector3(0.038f, 0.115f, 0.055f));
                        // Flip-up iron sights
                        recv.Box(new Vector3(0f, 0.104f, -0.02f), new Vector3(0.016f, 0.024f, 0.016f));
                        recv.Box(new Vector3(0f, 0.105f, 0.38f), new Vector3(0.014f, 0.026f, 0.014f));

                        // Black polymer lower receiver, magwell flare, trigger group, barrel & PWS muzzle brake
                        furn.Box(new Vector3(0f, 0.016f, 0.085f), new Vector3(0.038f, 0.038f, 0.22f));
                        furn.Box(new Vector3(0f, -0.002f, 0.145f), new Vector3(0.041f, 0.022f, 0.084f)); // flared magwell
                        furn.Box(new Vector3(0f, -0.036f, -0.005f), new Vector3(0.028f, 0.098f, 0.040f), new Vector3(16f, 0f, 0f));
                        furn.Box(new Vector3(0f, 0.002f, -0.298f), new Vector3(0.039f, 0.116f, 0.014f)); // black rubber buttpad
                        furn.TubeZ(new Vector3(0f, 0.056f, 0.50f), 0.019f, 0.26f);
                        furn.Box(new Vector3(0f, 0.056f, 0.635f), new Vector3(0.026f, 0.024f, 0.046f)); // PWS FSC30 brake
                        furn.TriggerGroup(0.036f, -0.008f, akSelector: false, 0.019f);

                        // Ribbed 7.62x51 20-round FAL-pattern SCAR-H box magazine + FDE ranger baseplate
                        magPos = new Vector3(0f, 0.005f, 0.145f);
                        mag.Box(new Vector3(0f, -0.072f, 0f), new Vector3(0.026f, 0.145f, 0.070f));
                        for (int r = 0; r < 3; r++)
                        {
                            mag.SharpBox(new Vector3(0f, -0.040f - r * 0.032f, 0f), new Vector3(0.0285f, 0.006f, 0.062f));
                        }
                        mag.Box(new Vector3(0f, -0.146f, 0f), new Vector3(0.030f, 0.012f, 0.075f));

                        boltPos = new Vector3(-0.024f, 0.064f, 0.20f);
                        bolt.TubeX(Vector3.zero, 0.010f, 0.032f); // reciprocating SCAR charging handle

                        kit.Muzzle = new Vector3(0f, 0.056f, 0.66f);
                        kit.Support = new Vector3(0f, 0.030f, 0.31f);
                        kit.EjectionPort = new Vector3(0.023f, 0.058f, 0.14f);
                        kit.RearSight = new Vector3(0f, 0.116f, -0.02f);
                        kit.FrontSight = new Vector3(0f, 0.118f, 0.38f);
                    }
                    break;

                case "mp5sd":
                    {
                        recvMat = matBlackMetal;
                        furnMat = matPolymer;
                        magMat = matDarkSteel;

                        // Stamped HK roller-delayed MP5 upper + cocking tube + diopter drum sight + integral SD suppressor
                        recv.Box(new Vector3(0f, 0.044f, 0.06f), new Vector3(0.032f, 0.048f, 0.24f));
                        recv.TubeZ(new Vector3(0f, 0.072f, 0.12f), 0.022f, 0.26f);
                        recv.TubeZ(new Vector3(0f, 0.054f, 0.35f), 0.040f, 0.35f); // integral SD suppressor can
                        recv.TubeY(new Vector3(0f, 0.088f, 0.00f), 0.018f, 0.016f, new Vector3(15f, 0f, 0f)); // HK rotary drum sight
                        recv.HollowRingZ(new Vector3(0f, 0.088f, 0.355f), 0.0085f, 0.0028f, 0.014f); // iconic HK circular hooded front sight!
                        recv.SharpBox(new Vector3(0f, 0.085f, 0.355f), new Vector3(0.0025f, 0.009f, 0.004f));
                        // Collapsible HK A3 twin-rail stock
                        recv.SharpBox(new Vector3(-0.017f, 0.038f, -0.155f), new Vector3(0.005f, 0.010f, 0.24f));
                        recv.SharpBox(new Vector3(0.017f, 0.038f, -0.155f), new Vector3(0.005f, 0.010f, 0.24f));
                        recv.Box(new Vector3(0f, 0.016f, -0.275f), new Vector3(0.034f, 0.095f, 0.024f));

                        // Navy polymer SEF lower trigger pack + ribbed cylindrical rubber SD handguard!
                        furn.Box(new Vector3(0f, 0.016f, 0.035f), new Vector3(0.033f, 0.032f, 0.14f));
                        furn.Box(new Vector3(0f, -0.034f, -0.005f), new Vector3(0.028f, 0.092f, 0.038f), new Vector3(16f, 0f, 0f));
                        furn.TriggerGroup(0.034f, -0.008f, akSelector: false, 0.017f);
                        furn.TubeZ(new Vector3(0f, 0.054f, 0.255f), 0.046f, 0.17f);
                        for (int r = 0; r < 7; r++)
                        {
                            furn.TubeZ(new Vector3(0f, 0.054f, 0.200f + r * 0.021f), 0.0485f, 0.008f); // classic MP5SD rubber ribs!
                        }

                        magPos = new Vector3(0f, 0.005f, 0.135f);
                        mag.CurvedMag(Vector3.zero, 6, 0.029f, 3.8f, new Vector3(0.020f, 0.032f, 0.034f));

                        boltPos = new Vector3(-0.018f, 0.072f, 0.22f);
                        bolt.TubeX(Vector3.zero, 0.009f, 0.026f); // HK slap charging handle!

                        kit.Muzzle = new Vector3(0f, 0.054f, 0.525f);
                        kit.Support = new Vector3(0f, 0.032f, 0.27f);
                        kit.EjectionPort = new Vector3(0.018f, 0.054f, 0.11f);
                        kit.RearSight = new Vector3(0f, 0.098f, 0.00f);
                        kit.FrontSight = new Vector3(0f, 0.090f, 0.355f);
                    }
                    break;

                case "vityaz":
                    {
                        recvMat = matBlackMetal;
                        furnMat = matPolymer;
                        magMat = matPolymer;

                        // PP-19-01 Vityaz-SN with top hinged Picatinny dust-cover rail!
                        recv.Box(new Vector3(0f, 0.038f, 0.06f), new Vector3(0.034f, 0.052f, 0.25f));
                        recv.Box(new Vector3(0f, 0.072f, 0.05f), new Vector3(0.028f, 0.018f, 0.22f));
                        recv.PicatinnyRail(new Vector3(0f, 0.083f, 0.05f), 0.20f, 0.020f, 0.005f);
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.295f), 0.019f, 0.25f);
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.43f), 0.026f, 0.048f); // slotted 9mm compensator
                        recv.Box(new Vector3(0f, 0.088f, 0.37f), new Vector3(0.014f, 0.024f, 0.014f));
                        recv.TriggerGroup(0.038f, -0.008f, akSelector: true, 0.017f);
                        // Triangle folding stock
                        recv.Box(new Vector3(0f, 0.034f, -0.17f), new Vector3(0.011f, 0.013f, 0.23f));
                        recv.Box(new Vector3(0f, -0.012f, -0.17f), new Vector3(0.011f, 0.013f, 0.24f), new Vector3(-10f, 0f, 0f));
                        recv.Box(new Vector3(0f, 0.004f, -0.28f), new Vector3(0.028f, 0.10f, 0.016f));

                        // Flared 9x19 polymer magwell adapter + ribbed AK-9 handguard
                        furn.Box(new Vector3(0f, 0.004f, 0.145f), new Vector3(0.036f, 0.026f, 0.058f));
                        furn.Box(new Vector3(0f, 0.050f, 0.25f), new Vector3(0.043f, 0.046f, 0.15f));
                        furn.Box(new Vector3(0f, 0.076f, 0.245f), new Vector3(0.031f, 0.020f, 0.135f));
                        furn.Box(new Vector3(0f, -0.034f, -0.01f), new Vector3(0.026f, 0.095f, 0.038f), new Vector3(18f, 0f, 0f));

                        magPos = new Vector3(0f, 0.004f, 0.145f);
                        mag.CurvedMag(Vector3.zero, 6, 0.030f, 3.5f, new Vector3(0.020f, 0.033f, 0.034f));

                        boltPos = new Vector3(0.018f, 0.054f, 0.11f);
                        bolt.Box(Vector3.zero, new Vector3(0.014f, 0.011f, 0.042f));
                        bolt.TubeX(new Vector3(0.010f, 0.002f, 0.012f), 0.008f, 0.018f);

                        kit.Muzzle = new Vector3(0f, 0.056f, 0.455f);
                        kit.Support = new Vector3(0f, 0.032f, 0.25f);
                        kit.EjectionPort = new Vector3(0.018f, 0.060f, 0.12f);
                        kit.RearSight = new Vector3(0f, 0.094f, 0.16f);
                        kit.FrontSight = new Vector3(0f, 0.100f, 0.37f);
                    }
                    break;

                case "vector":
                    {
                        recvMat = matFdeTan;
                        furnMat = matPolymer;
                        magMat = matBlackMetal;

                        // Iconic two-tone FDE/Black KRISS Vector Super-V downward-recoil chassis + integral hand-stop + full top rail!
                        recv.Box(new Vector3(0f, 0.052f, 0.12f), new Vector3(0.042f, 0.056f, 0.34f));
                        recv.Box(new Vector3(0f, -0.006f, 0.18f), new Vector3(0.040f, 0.088f, 0.125f), new Vector3(14f, 0f, 0f));
                        recv.Box(new Vector3(0f, 0.050f, 0.055f), new Vector3(0.038f, 0.012f, 0.11f)); // bridge above trigger hand
                        recv.PicatinnyRail(new Vector3(0f, 0.083f, 0.12f), 0.32f, 0.022f, 0.006f);
                        recv.PicatinnyRail(new Vector3(0f, -0.046f, 0.24f), 0.08f, 0.020f, 0.005f);
                        recv.Box(new Vector3(0f, 0.098f, -0.02f), new Vector3(0.016f, 0.018f, 0.014f));
                        recv.Box(new Vector3(0f, 0.098f, 0.26f), new Vector3(0.014f, 0.018f, 0.014f));

                        // Black barrel, folding skeletonized polymer stock, integrated pistol grip & trigger guard
                        furn.TubeZ(new Vector3(0f, 0.034f, 0.34f), 0.020f, 0.14f);
                        furn.TubeZ(new Vector3(0f, 0.034f, 0.402f), 0.024f, 0.028f); // thread protector / brake
                        furn.Box(new Vector3(0f, 0.040f, -0.15f), new Vector3(0.024f, 0.024f, 0.22f));
                        furn.Box(new Vector3(0f, 0.002f, -0.15f), new Vector3(0.020f, 0.016f, 0.21f), new Vector3(-9f, 0f, 0f));
                        furn.Box(new Vector3(0f, 0.008f, -0.255f), new Vector3(0.032f, 0.102f, 0.024f));
                        furn.Box(new Vector3(0f, -0.034f, -0.01f), new Vector3(0.028f, 0.092f, 0.042f), new Vector3(14f, 0f, 0f));
                        furn.Box(new Vector3(0f, -0.075f, 0.065f), new Vector3(0.024f, 0.008f, 0.14f), new Vector3(12f, 0f, 0f)); // Vector knuckle guard!
                        furn.Box(new Vector3(0f, 0.012f, 0.042f), new Vector3(0.006f, 0.020f, 0.008f), new Vector3(16f, 0f, 0f)); // Vector trigger

                        // Extended 33-round KRISS MagEx2 .45 ACP stick magazine
                        magPos = new Vector3(0f, -0.035f, 0.175f);
                        mag.Box(new Vector3(0f, -0.075f, 0.025f), new Vector3(0.022f, 0.175f, 0.036f), new Vector3(18f, 0f, 0f));
                        mag.Box(new Vector3(0f, -0.135f, 0.045f), new Vector3(0.026f, 0.055f, 0.040f), new Vector3(18f, 0f, 0f)); // MagEx2 sleeve

                        boltPos = new Vector3(-0.024f, 0.058f, 0.16f);
                        bolt.Box(Vector3.zero, new Vector3(0.016f, 0.014f, 0.028f));

                        kit.Muzzle = new Vector3(0f, 0.034f, 0.418f);
                        kit.Support = new Vector3(0f, -0.015f, 0.21f);
                        kit.EjectionPort = new Vector3(0.024f, 0.052f, 0.14f);
                        kit.RearSight = new Vector3(0f, 0.106f, -0.02f);
                        kit.FrontSight = new Vector3(0f, 0.106f, 0.26f);
                    }
                    break;

                case "m249":
                    {
                        recvMat = matDarkSteel;
                        furnMat = matOliveDrab;
                        magMat = matOliveDrab;

                        // Wide M249 SAW receiver + railed feed tray cover + perforated barrel heatshield + carry handle + bipod!
                        recv.Box(new Vector3(0f, 0.048f, 0.14f), new Vector3(0.062f, 0.076f, 0.40f));
                        recv.Box(new Vector3(0f, 0.090f, 0.11f), new Vector3(0.054f, 0.016f, 0.28f));
                        recv.PicatinnyRail(new Vector3(0f, 0.101f, 0.09f), 0.22f, 0.022f, 0.005f);
                        // Perforated upper barrel heatshield
                        recv.Box(new Vector3(0f, 0.076f, 0.41f), new Vector3(0.046f, 0.028f, 0.18f));
                        recv.TubeZ(new Vector3(0f, 0.058f, 0.51f), 0.023f, 0.38f);
                        recv.TubeZ(new Vector3(0f, 0.058f, 0.688f), 0.026f, 0.038f); // birdcage flash hider
                        recv.TubeZ(new Vector3(0f, 0.030f, 0.46f), 0.018f, 0.26f); // gas regulator tube
                        recv.Box(new Vector3(0f, 0.098f, 0.58f), new Vector3(0.018f, 0.032f, 0.018f));
                        // Side-cantilevered quick-change barrel carry handle!
                        recv.TubeZ(new Vector3(0.038f, 0.102f, 0.30f), 0.016f, 0.095f);
                        recv.Box(new Vector3(0.022f, 0.088f, 0.32f), new Vector3(0.028f, 0.010f, 0.016f), new Vector3(0f, 0f, 32f));
                        // Folded steel bipod legs
                        recv.TubeZ(new Vector3(-0.032f, 0.010f, 0.44f), 0.011f, 0.26f);
                        recv.TubeZ(new Vector3(0.032f, 0.010f, 0.44f), 0.011f, 0.26f);
                        // Tubular Para sliding stock + rotating shoulder rest
                        recv.TubeZ(new Vector3(0f, 0.044f, -0.18f), 0.016f, 0.24f);
                        recv.TubeZ(new Vector3(0f, 0.010f, -0.18f), 0.016f, 0.24f);
                        recv.Box(new Vector3(0f, 0.016f, -0.30f), new Vector3(0.044f, 0.12f, 0.026f));
                        recv.TriggerGroup(0.038f, -0.008f, akSelector: false, 0.030f);

                        furn.Box(new Vector3(0f, 0.032f, 0.39f), new Vector3(0.056f, 0.042f, 0.21f));
                        furn.Box(new Vector3(0f, -0.036f, -0.01f), new Vector3(0.030f, 0.10f, 0.042f), new Vector3(16f, 0f, 0f));

                        // Sculpted 200-round olive SAW ammo box with side ribs & brass cartridge belt feed chute!
                        magPos = new Vector3(0f, -0.035f, 0.16f);
                        mag.Box(new Vector3(0f, -0.038f, 0f), new Vector3(0.096f, 0.122f, 0.122f));
                        mag.Box(new Vector3(0f, 0.026f, 0f), new Vector3(0.100f, 0.014f, 0.126f)); // box lid rim
                        mag.Box(new Vector3(-0.038f, 0.052f, 0f), new Vector3(0.018f, 0.068f, 0.048f), new Vector3(0f, 0f, -18f)); // belt feed neck

                        boltPos = new Vector3(0.036f, 0.058f, 0.18f);
                        bolt.Box(Vector3.zero, new Vector3(0.020f, 0.016f, 0.046f));

                        kit.Muzzle = new Vector3(0f, 0.058f, 0.705f);
                        kit.Support = new Vector3(0f, 0.020f, 0.39f);
                        kit.EjectionPort = new Vector3(0.034f, 0.046f, 0.16f);
                        kit.RearSight = new Vector3(0f, 0.114f, -0.02f);
                        kit.FrontSight = new Vector3(0f, 0.115f, 0.58f);
                    }
                    break;

                case "rpk74":
                    {
                        recvMat = matBlackMetal;
                        furnMat = matPolymer;
                        magMat = matBakelite;

                        // Bulged-trunnion RPK-74M receiver + heavy long barrel + cleaning rod + muzzle bipod!
                        recv.Box(new Vector3(0f, 0.038f, 0.07f), new Vector3(0.036f, 0.056f, 0.29f));
                        recv.Box(new Vector3(0f, 0.044f, 0.18f), new Vector3(0.042f, 0.042f, 0.065f)); // RPK bulged front trunnion!
                        recv.Box(new Vector3(0f, 0.072f, 0.06f), new Vector3(0.032f, 0.022f, 0.25f));
                        recv.Box(new Vector3(0f, 0.086f, 0.20f), new Vector3(0.018f, 0.015f, 0.048f));
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.48f), 0.021f, 0.56f);
                        recv.TubeZ(new Vector3(0f, 0.042f, 0.50f), 0.0055f, 0.42f); // long cleaning rod
                        recv.TubeZ(new Vector3(0f, 0.080f, 0.34f), 0.015f, 0.28f);
                        recv.Box(new Vector3(0f, 0.076f, 0.48f), new Vector3(0.019f, 0.036f, 0.028f));
                        recv.Box(new Vector3(0f, 0.088f, 0.70f), new Vector3(0.014f, 0.028f, 0.018f));
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.752f), 0.023f, 0.038f); // RPK slotted flash hider
                        // Folded RPK bipod with foot pads
                        recv.TubeZ(new Vector3(-0.022f, 0.026f, 0.56f), 0.010f, 0.26f);
                        recv.TubeZ(new Vector3(0.022f, 0.026f, 0.56f), 0.010f, 0.26f);
                        recv.Box(new Vector3(-0.026f, 0.022f, 0.43f), new Vector3(0.016f, 0.006f, 0.024f));
                        recv.Box(new Vector3(0.026f, 0.022f, 0.43f), new Vector3(0.016f, 0.006f, 0.024f));
                        recv.TriggerGroup(0.042f, -0.008f, akSelector: true, 0.018f);

                        // Ribbed RPK-74M polymer handguard + iconic clubfoot support stock!
                        furn.Box(new Vector3(0f, 0.050f, 0.315f), new Vector3(0.046f, 0.050f, 0.22f));
                        furn.Box(new Vector3(0f, 0.080f, 0.310f), new Vector3(0.032f, 0.020f, 0.17f));
                        furn.Box(new Vector3(0f, -0.035f, -0.01f), new Vector3(0.028f, 0.10f, 0.040f), new Vector3(18f, 0f, 0f));
                        furn.Box(new Vector3(0f, 0.010f, -0.18f), new Vector3(0.036f, 0.072f, 0.24f), new Vector3(-5f, 0f, 0f));
                        furn.Box(new Vector3(0f, -0.012f, -0.285f), new Vector3(0.038f, 0.118f, 0.075f)); // clubfoot support hook!

                        // Long 45-round orange bakelite RPK magazine!
                        magPos = new Vector3(0f, 0.005f, 0.145f);
                        mag.CurvedMag(Vector3.zero, 9, 0.031f, 4.2f, new Vector3(0.026f, 0.034f, 0.052f));

                        boltPos = new Vector3(0.020f, 0.054f, 0.12f);
                        bolt.Box(Vector3.zero, new Vector3(0.015f, 0.012f, 0.048f));
                        bolt.TubeX(new Vector3(0.011f, 0.002f, 0.014f), 0.008f, 0.020f);

                        kit.Muzzle = new Vector3(0f, 0.056f, 0.772f);
                        kit.Support = new Vector3(0f, 0.032f, 0.33f);
                        kit.EjectionPort = new Vector3(0.020f, 0.062f, 0.13f);
                        kit.RearSight = new Vector3(0f, 0.098f, 0.20f);
                        kit.FrontSight = new Vector3(0f, 0.102f, 0.70f);
                    }
                    break;

                case "awm":
                    {
                        recvMat = matDarkSteel;
                        furnMat = matOliveDrab;
                        magMat = matBlackMetal;

                        // Precision bolt-action receiver + Picatinny bridge + fluted free-floated .338 barrel + dual-chamber brake!
                        recv.Box(new Vector3(0f, 0.052f, 0.11f), new Vector3(0.038f, 0.042f, 0.28f));
                        recv.PicatinnyRail(new Vector3(0f, 0.075f, 0.11f), 0.22f, 0.021f, 0.005f);
                        recv.TubeZ(new Vector3(0f, 0.058f, 0.52f), 0.024f, 0.56f);
                        recv.Box(new Vector3(0f, 0.058f, 0.815f), new Vector3(0.034f, 0.026f, 0.060f)); // 2-chamber .338 brake
                        recv.TubeZ(new Vector3(-0.022f, 0.008f, 0.39f), 0.011f, 0.22f); // folded Harris bipod
                        recv.TubeZ(new Vector3(0.022f, 0.008f, 0.39f), 0.011f, 0.22f);
                        recv.TriggerGroup(0.036f, -0.006f, akSelector: false, 0.018f);

                        // Integrated Schmidt & Bender 3-12x50 PM II scope as separate "Scope" piece so custom optics sit flush on the Picatinny rail without clipping!
                        scope.Box(new Vector3(0f, 0.092f, 0.06f), new Vector3(0.024f, 0.032f, 0.022f));
                        scope.Box(new Vector3(0f, 0.092f, 0.16f), new Vector3(0.024f, 0.032f, 0.022f));
                        scope.TubeZ(new Vector3(0f, 0.116f, 0.16f), 0.034f, 0.22f);
                        scope.TubeZ(new Vector3(0f, 0.116f, 0.275f), 0.050f, 0.075f);
                        scope.TubeY(new Vector3(0f, 0.138f, 0.115f), 0.018f, 0.016f);
                        scope.TubeX(new Vector3(0.022f, 0.116f, 0.115f), 0.017f, 0.014f);
                        scope.TubeX(new Vector3(-0.021f, 0.116f, 0.115f), 0.016f, 0.012f);
                        scope.HollowRingZ(new Vector3(0f, 0.116f, 0.028f), 0.0195f, 0.0036f, 0.040f);
                        kit.LensRear = new Vector3(0f, 0.116f, 0.018f);
                        kit.LensFront = new Vector3(0f, 0.116f, 0.315f);
                        kit.LensRadius = 0.019f;

                        // Iconic Accuracy International L115A3 olive thumbhole chassis + cheek riser + monopod
                        furn.Box(new Vector3(0f, 0.028f, 0.21f), new Vector3(0.044f, 0.044f, 0.48f));
                        furn.Box(new Vector3(0f, -0.032f, -0.005f), new Vector3(0.030f, 0.095f, 0.042f), new Vector3(14f, 0f, 0f));
                        furn.Box(new Vector3(0f, 0.026f, -0.19f), new Vector3(0.036f, 0.032f, 0.28f));
                        furn.Box(new Vector3(0f, 0.048f, -0.18f), new Vector3(0.038f, 0.022f, 0.14f)); // cheekpiece
                        furn.Box(new Vector3(0f, -0.042f, -0.19f), new Vector3(0.030f, 0.024f, 0.26f));
                        furn.Box(new Vector3(0f, -0.008f, -0.32f), new Vector3(0.038f, 0.12f, 0.034f));

                        magPos = new Vector3(0f, 0.005f, 0.14f);
                        mag.Box(new Vector3(0f, -0.038f, 0f), new Vector3(0.028f, 0.088f, 0.086f));
                        mag.Box(new Vector3(0f, -0.083f, 0f), new Vector3(0.031f, 0.008f, 0.090f));

                        // Turned-down bolt handle with spherical tactical bolt knob!
                        boltPos = new Vector3(0.024f, 0.056f, 0.04f);
                        bolt.TubeX(Vector3.zero, 0.010f, 0.042f);
                        bolt.Box(new Vector3(0.022f, -0.008f, -0.004f), new Vector3(0.016f, 0.016f, 0.016f));

                        kit.Muzzle = new Vector3(0f, 0.058f, 0.85f);
                        kit.Support = new Vector3(0f, 0.022f, 0.35f);
                        kit.EjectionPort = new Vector3(0.022f, 0.058f, 0.13f);
                        kit.RearSight = new Vector3(0f, 0.084f, 0.04f);
                        kit.FrontSight = new Vector3(0f, 0.084f, 0.21f);
                    }
                    break;

                case "m82":
                    {
                        recvMat = matBlackMetal;
                        furnMat = matGunmetal;
                        magMat = matDarkSteel;

                        // Massive Barrett M82A1 .50 BMG ventilated upper + full top rail + fluted barrel + V-shaped arrowhead brake!
                        recv.Box(new Vector3(0f, 0.048f, 0.10f), new Vector3(0.054f, 0.076f, 0.56f));
                        recv.PicatinnyRail(new Vector3(0f, 0.090f, 0.14f), 0.48f, 0.026f, 0.007f);
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.66f), 0.032f, 0.64f);
                        // Sculpted angled dual-baffle Barrett arrowhead .50 BMG muzzle brake!
                        recv.Box(new Vector3(0f, 0.056f, 0.995f), new Vector3(0.042f, 0.044f, 0.105f));
                        recv.Box(new Vector3(-0.026f, 0.056f, 0.985f), new Vector3(0.036f, 0.042f, 0.088f), new Vector3(0f, -26f, 0f));
                        recv.Box(new Vector3(0.026f, 0.056f, 0.985f), new Vector3(0.036f, 0.042f, 0.088f), new Vector3(0f, 26f, 0f));
                        // Carry handle + heavy buttstock + rubber recoil pad + heavy bipod
                        recv.TubeZ(new Vector3(0.034f, 0.102f, 0.28f), 0.015f, 0.09f);
                        recv.Box(new Vector3(0f, 0.032f, -0.25f), new Vector3(0.052f, 0.095f, 0.18f));
                        recv.Box(new Vector3(0f, 0.022f, -0.345f), new Vector3(0.054f, 0.125f, 0.026f));
                        recv.TubeZ(new Vector3(-0.038f, 0.008f, 0.46f), 0.015f, 0.32f);
                        recv.TubeZ(new Vector3(0.038f, 0.008f, 0.46f), 0.015f, 0.32f);
                        recv.TriggerGroup(0.036f, -0.008f, akSelector: false, 0.026f);

                        // Long-range 4-16x56 Nightforce scope as separate "Scope" piece so custom optics sit flush on the M82 rail without clipping!
                        scope.Box(new Vector3(0f, 0.110f, 0.07f), new Vector3(0.026f, 0.032f, 0.024f));
                        scope.Box(new Vector3(0f, 0.110f, 0.18f), new Vector3(0.026f, 0.032f, 0.024f));
                        scope.TubeZ(new Vector3(0f, 0.136f, 0.18f), 0.034f, 0.26f);
                        scope.TubeZ(new Vector3(0f, 0.136f, 0.325f), 0.056f, 0.085f);
                        scope.TubeY(new Vector3(0f, 0.160f, 0.13f), 0.020f, 0.018f);
                        scope.TubeX(new Vector3(0.024f, 0.136f, 0.13f), 0.018f, 0.016f);
                        scope.HollowRingZ(new Vector3(0f, 0.136f, 0.025f), 0.0205f, 0.0038f, 0.042f);
                        kit.LensRear = new Vector3(0f, 0.136f, 0.014f);
                        kit.LensFront = new Vector3(0f, 0.136f, 0.375f);
                        kit.LensRadius = 0.020f;

                        // Lower gunmetal chassis vents + AR pistol grip
                        for (int v = 0; v < 5; v++)
                        {
                            furn.SharpBox(new Vector3(0f, 0.052f, 0.24f + v * 0.028f), new Vector3(0.057f, 0.016f, 0.014f));
                        }
                        furn.Box(new Vector3(0f, -0.036f, -0.01f), new Vector3(0.030f, 0.10f, 0.044f), new Vector3(16f, 0f, 0f));

                        // Ribbed 10-round .50 BMG angled-floorplate box magazine!
                        magPos = new Vector3(0f, 0.002f, 0.18f);
                        mag.Box(new Vector3(0f, -0.068f, 0f), new Vector3(0.034f, 0.155f, 0.145f));
                        for (int r = 0; r < 3; r++)
                        {
                            mag.SharpBox(new Vector3(0f, -0.035f - r * 0.035f, 0f), new Vector3(0.037f, 0.007f, 0.130f));
                        }
                        mag.Box(new Vector3(0f, -0.145f, 0.005f), new Vector3(0.038f, 0.012f, 0.152f), new Vector3(6f, 0f, 0f));

                        boltPos = new Vector3(0.030f, 0.058f, 0.15f);
                        bolt.Box(Vector3.zero, new Vector3(0.022f, 0.016f, 0.060f));

                        kit.Muzzle = new Vector3(0f, 0.056f, 1.06f);
                        kit.Support = new Vector3(0f, 0.020f, 0.34f);
                        kit.EjectionPort = new Vector3(0.030f, 0.056f, 0.18f);
                        kit.RearSight = new Vector3(0f, 0.098f, 0.05f);
                        kit.FrontSight = new Vector3(0f, 0.098f, 0.36f);
                    }
                    break;

                case "ks23":
                    {
                        recvMat = matDarkSteel;
                        furnMat = matWoodClassic;
                        magMat = matDarkSteel;

                        // Heavy 23mm (4-gauge!) KS-23 receiver + thick anti-aircraft barrel + barrel clamp + trigger guard!
                        recv.Box(new Vector3(0f, 0.044f, 0.09f), new Vector3(0.044f, 0.062f, 0.22f));
                        recv.TubeZ(new Vector3(0f, 0.060f, 0.40f), 0.034f, 0.48f);
                        recv.TubeZ(new Vector3(0f, 0.024f, 0.35f), 0.031f, 0.34f);
                        recv.Box(new Vector3(0f, 0.042f, 0.50f), new Vector3(0.036f, 0.068f, 0.018f)); // figure-8 barrel clamp
                        recv.Box(new Vector3(0f, 0.080f, 0.14f), new Vector3(0.016f, 0.010f, 0.022f));
                        recv.Box(new Vector3(0f, 0.084f, 0.61f), new Vector3(0.008f, 0.016f, 0.012f));
                        recv.Box(new Vector3(0f, -0.012f, -0.298f), new Vector3(0.038f, 0.104f, 0.014f)); // rubber recoil pad
                        recv.TriggerGroup(0.028f, -0.006f, akSelector: false, 0.020f);

                        // Ribbed corn-cob pump forend + ergonomic Monte-Carlo wooden shotgun stock!
                        furn.TubeZ(new Vector3(0f, 0.024f, 0.34f), 0.046f, 0.18f);
                        for (int r = 0; r < 6; r++)
                        {
                            furn.TubeZ(new Vector3(0f, 0.024f, 0.265f + r * 0.028f), 0.049f, 0.010f);
                        }
                        furn.Box(new Vector3(0f, -0.020f, -0.02f), new Vector3(0.034f, 0.066f, 0.08f), new Vector3(-26f, 0f, 0f));
                        furn.Box(new Vector3(0f, -0.010f, -0.175f), new Vector3(0.038f, 0.098f, 0.24f), new Vector3(-8f, 0f, 0f));

                        magPos = new Vector3(0f, 0.024f, 0.28f);
                        mag.Box(Vector3.zero, new Vector3(0.01f, 0.01f, 0.01f));

                        boltPos = new Vector3(0.024f, 0.050f, 0.10f);
                        bolt.Box(Vector3.zero, new Vector3(0.006f, 0.020f, 0.068f));

                        kit.Muzzle = new Vector3(0f, 0.060f, 0.645f);
                        kit.Support = new Vector3(0f, 0.020f, 0.34f);
                        kit.EjectionPort = new Vector3(0.024f, 0.052f, 0.11f);
                        kit.RearSight = new Vector3(0f, 0.086f, 0.14f);
                        kit.FrontSight = new Vector3(0f, 0.092f, 0.61f);
                    }
                    break;

                case "deagle":
                    {
                        recvMat = matChromeSteel;
                        furnMat = matPolymer;
                        magMat = matDarkSteel;

                        // Sculpted triangular-profile chrome Desert Eagle Mark XIX .50 AE + top Picatinny barrel rib + trigger guard + hammer!
                        recv.Box(new Vector3(0f, 0.044f, 0.065f), new Vector3(0.035f, 0.038f, 0.245f));
                        recv.Box(new Vector3(0f, 0.056f, 0.115f), new Vector3(0.026f, 0.020f, 0.145f)); // tapered triangular barrel top
                        recv.PicatinnyRail(new Vector3(0f, 0.068f, 0.115f), 0.11f, 0.020f, 0.004f);
                        recv.Box(new Vector3(0f, 0.022f, 0.090f), new Vector3(0.032f, 0.022f, 0.195f)); // frame dust cover
                        recv.Box(new Vector3(0f, 0.028f, -0.056f), new Vector3(0.028f, 0.014f, 0.026f), new Vector3(18f, 0f, 0f)); // beavertail
                        recv.Box(new Vector3(0f, 0.048f, -0.062f), new Vector3(0.008f, 0.018f, 0.014f), new Vector3(-28f, 0f, 0f)); // external hammer
                        recv.Box(new Vector3(0f, -0.004f, 0.046f), new Vector3(0.014f, 0.006f, 0.054f)); // trigger guard bottom
                        recv.Box(new Vector3(0f, 0.008f, 0.072f), new Vector3(0.014f, 0.026f, 0.006f), new Vector3(-12f, 0f, 0f)); // squared guard front
                        recv.Box(new Vector3(0f, 0.008f, 0.042f), new Vector3(0.005f, 0.018f, 0.006f), new Vector3(20f, 0f, 0f)); // trigger
                        recv.Box(new Vector3(0f, 0.070f, -0.045f), new Vector3(0.018f, 0.016f, 0.014f));
                        recv.Box(new Vector3(0f, 0.072f, 0.178f), new Vector3(0.006f, 0.016f, 0.016f));

                        // Wrap-around stippled black Hogue rubber grip panels
                        furn.Box(new Vector3(0f, -0.026f, -0.005f), new Vector3(0.035f, 0.098f, 0.052f), new Vector3(16f, 0f, 0f));

                        magPos = new Vector3(0f, -0.024f, -0.005f);
                        mag.Box(Vector3.zero, new Vector3(0.024f, 0.090f, 0.042f), new Vector3(16f, 0f, 0f));
                        mag.Box(new Vector3(0f, -0.046f, -0.013f), new Vector3(0.028f, 0.008f, 0.048f), new Vector3(16f, 0f, 0f));

                        // Rear serrated slide assembly
                        boltPos = new Vector3(0f, 0.050f, 0.005f);
                        bolt.Box(Vector3.zero, new Vector3(0.0365f, 0.032f, 0.115f));
                        for (int s = 0; s < 5; s++)
                        {
                            bolt.SharpBox(new Vector3(0f, 0f, -0.038f + s * 0.007f), new Vector3(0.0385f, 0.024f, 0.003f)); // slide serrations!
                        }

                        kit.Muzzle = new Vector3(0f, 0.048f, 0.192f);
                        kit.Support = new Vector3(0f, -0.025f, 0.01f);
                        kit.EjectionPort = new Vector3(0.018f, 0.054f, 0.055f);
                        kit.RearSight = new Vector3(0f, 0.078f, -0.045f);
                        kit.FrontSight = new Vector3(0f, 0.080f, 0.178f);
                        kit.BoltTravel = 0.055f;
                    }
                    break;

                case "ak12":
                    {
                        recvMat = matBlackMetal;
                        furnMat = matPolymer;
                        magMat = matPolymer;

                        // AK-12 (2023): modern railed dust cover, free-float ventilated handguard, ergonomic telescoping stock
                        recv.Box(new Vector3(0f, 0.042f, 0.075f), new Vector3(0.035f, 0.058f, 0.245f));
                        recv.PicatinnyRail(new Vector3(0f, 0.076f, 0.175f), 0.40f, 0.022f, 0.006f);
                        recv.TubeZ(new Vector3(0f, 0.052f, 0.405f), 0.017f, 0.42f); // free-float barrel
                        recv.TubeZ(new Vector3(0f, 0.068f, 0.31f), 0.014f, 0.22f); // gas tube
                        recv.Box(new Vector3(0f, 0.058f, 0.425f), new Vector3(0.024f, 0.040f, 0.030f)); // gas block + front sight base
                        recv.TubeZ(new Vector3(0f, 0.052f, 0.625f), 0.024f, 0.062f); // bayonet/compensator brake
                        recv.Box(new Vector3(0f, 0.092f, 0.425f), new Vector3(0.008f, 0.020f, 0.012f)); // front sight post
                        recv.Box(new Vector3(0f, 0.088f, -0.025f), new Vector3(0.018f, 0.014f, 0.018f)); // rear diopter
                        recv.TriggerGroup(0.036f, -0.008f, akSelector: true, recvHalfW: 0.0175f);

                        // Modern polymer ventilated handguard + ergonomic pistol grip + telescoping stock
                        furn.Box(new Vector3(0f, 0.048f, 0.305f), new Vector3(0.044f, 0.052f, 0.220f));
                        furn.PicatinnyRail(new Vector3(0f, 0.019f, 0.305f), 0.18f, 0.020f, 0.005f);
                        furn.Box(new Vector3(0f, -0.034f, -0.012f), new Vector3(0.030f, 0.098f, 0.038f), new Vector3(20f, 0f, 0f));
                        furn.TubeZ(new Vector3(0f, 0.040f, -0.145f), 0.026f, 0.21f); // buffer/folding tube
                        furn.Box(new Vector3(0f, 0.024f, -0.225f), new Vector3(0.034f, 0.112f, 0.085f)); // L-stock cheek & buttpad

                        magPos = new Vector3(0f, -0.012f, 0.142f);
                        mag.CurvedMag(Vector3.zero, 5, 0.036f, 6.2f, new Vector3(0.026f, 0.042f, 0.062f));

                        boltPos = new Vector3(0.020f, 0.054f, 0.105f);
                        bolt.Box(Vector3.zero, new Vector3(0.007f, 0.016f, 0.072f));
                        bolt.TubeX(new Vector3(0.012f, 0f, 0.022f), 0.009f, 0.024f); // AK charging handle

                        kit.Muzzle = new Vector3(0f, 0.052f, 0.660f);
                        kit.Support = new Vector3(0f, 0.018f, 0.31f);
                        kit.EjectionPort = new Vector3(0.019f, 0.054f, 0.112f);
                        kit.RearSight = new Vector3(0f, 0.095f, -0.025f);
                        kit.FrontSight = new Vector3(0f, 0.096f, 0.425f);
                        kit.BoltTravel = 0.088f;
                    }
                    break;

                case "hk416":
                    {
                        recvMat = matDarkSteel;
                        furnMat = matFdeTan;
                        magMat = matPolymer;

                        // HK416A5: taller piston upper receiver, quad-rail handguard, angled magwell, HK slimline stock
                        recv.Box(new Vector3(0f, 0.046f, 0.065f), new Vector3(0.036f, 0.064f, 0.225f));
                        recv.PicatinnyRail(new Vector3(0f, 0.082f, 0.175f), 0.43f, 0.022f, 0.006f);
                        recv.Box(new Vector3(0f, 0.014f, 0.125f), new Vector3(0.034f, 0.042f, 0.070f)); // flared magwell
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.39f), 0.017f, 0.38f); // cold-hammer forged barrel
                        recv.Box(new Vector3(0f, 0.066f, 0.39f), new Vector3(0.022f, 0.028f, 0.028f)); // piston gas block
                        recv.TubeZ(new Vector3(0f, 0.056f, 0.590f), 0.022f, 0.048f); // birdcage flash hider
                        recv.Box(new Vector3(0f, 0.096f, 0.385f), new Vector3(0.008f, 0.018f, 0.012f)); // flip-up front
                        recv.Box(new Vector3(0f, 0.094f, -0.025f), new Vector3(0.016f, 0.016f, 0.016f)); // flip-up rear
                        recv.TriggerGroup(0.036f, -0.008f, akSelector: false, recvHalfW: 0.018f);

                        furn.Box(new Vector3(0f, 0.052f, 0.295f), new Vector3(0.046f, 0.056f, 0.225f)); // FDE quad-rail
                        furn.PicatinnyRail(new Vector3(0f, 0.021f, 0.295f), 0.20f, 0.020f, 0.005f);
                        furn.Box(new Vector3(0f, -0.034f, -0.010f), new Vector3(0.030f, 0.098f, 0.038f), new Vector3(22f, 0f, 0f));
                        furn.TubeZ(new Vector3(0f, 0.048f, -0.145f), 0.028f, 0.21f);
                        furn.Box(new Vector3(0f, 0.030f, -0.220f), new Vector3(0.038f, 0.112f, 0.098f)); // HK stock

                        magPos = new Vector3(0f, -0.018f, 0.125f);
                        mag.CurvedMag(Vector3.zero, 4, 0.038f, 3.8f, new Vector3(0.025f, 0.044f, 0.062f));

                        boltPos = new Vector3(0.019f, 0.058f, 0.095f);
                        bolt.Box(Vector3.zero, new Vector3(0.006f, 0.016f, 0.068f));

                        kit.Muzzle = new Vector3(0f, 0.056f, 0.618f);
                        kit.Support = new Vector3(0f, 0.020f, 0.295f);
                        kit.EjectionPort = new Vector3(0.019f, 0.058f, 0.098f);
                        kit.RearSight = new Vector3(0f, 0.100f, -0.025f);
                        kit.FrontSight = new Vector3(0f, 0.100f, 0.385f);
                        kit.BoltTravel = 0.082f;
                    }
                    break;

                case "m4a1":
                    {
                        recvMat = matBlackMetal;
                        furnMat = matFdeTan;
                        magMat = matGunmetal;

                        // M4A1 SOPMOD Block II: RIS II bronze/tan rail, SOPMOD crane stock, classic AR upper/lower
                        recv.Box(new Vector3(0f, 0.042f, 0.062f), new Vector3(0.035f, 0.058f, 0.220f));
                        recv.PicatinnyRail(new Vector3(0f, 0.075f, 0.185f), 0.45f, 0.022f, 0.006f);
                        recv.Box(new Vector3(0f, 0.012f, 0.122f), new Vector3(0.033f, 0.040f, 0.066f));
                        recv.TubeZ(new Vector3(0f, 0.052f, 0.395f), 0.016f, 0.40f);
                        recv.TubeZ(new Vector3(0f, 0.052f, 0.605f), 0.022f, 0.050f); // SureFire 3-prong flash hider
                        recv.Box(new Vector3(0f, 0.090f, 0.415f), new Vector3(0.008f, 0.018f, 0.012f));
                        recv.Box(new Vector3(0f, 0.088f, -0.025f), new Vector3(0.016f, 0.015f, 0.016f));
                        recv.TriggerGroup(0.036f, -0.008f, akSelector: false, recvHalfW: 0.0175f);

                        furn.Box(new Vector3(0f, 0.048f, 0.310f), new Vector3(0.044f, 0.050f, 0.255f)); // RIS II rail
                        furn.PicatinnyRail(new Vector3(0f, 0.020f, 0.310f), 0.22f, 0.020f, 0.005f);
                        furn.Box(new Vector3(0f, -0.034f, -0.012f), new Vector3(0.029f, 0.096f, 0.038f), new Vector3(24f, 0f, 0f));
                        furn.TubeZ(new Vector3(0f, 0.044f, -0.145f), 0.028f, 0.21f);
                        furn.Box(new Vector3(0f, 0.034f, -0.210f), new Vector3(0.048f, 0.105f, 0.110f)); // SOPMOD Crane battery-tube stock

                        magPos = new Vector3(0f, -0.020f, 0.122f);
                        mag.CurvedMag(Vector3.zero, 4, 0.038f, 3.6f, new Vector3(0.024f, 0.044f, 0.060f));

                        boltPos = new Vector3(0.018f, 0.054f, 0.092f);
                        bolt.Box(Vector3.zero, new Vector3(0.006f, 0.015f, 0.066f));

                        kit.Muzzle = new Vector3(0f, 0.052f, 0.635f);
                        kit.Support = new Vector3(0f, 0.018f, 0.305f);
                        kit.EjectionPort = new Vector3(0.018f, 0.054f, 0.096f);
                        kit.RearSight = new Vector3(0f, 0.095f, -0.025f);
                        kit.FrontSight = new Vector3(0f, 0.095f, 0.415f);
                        kit.BoltTravel = 0.080f;
                    }
                    break;

                case "mp7":
                    {
                        recvMat = matPolymer;
                        furnMat = matDarkSteel;
                        magMat = matDarkSteel;

                        // HK MP7A2: ultra-compact monolithic PDW, magazine in grip, folding front grip, collapsible wire stock
                        recv.Box(new Vector3(0f, 0.044f, 0.095f), new Vector3(0.036f, 0.062f, 0.305f));
                        recv.PicatinnyRail(new Vector3(0f, 0.079f, 0.095f), 0.28f, 0.021f, 0.005f);
                        recv.TubeZ(new Vector3(0f, 0.048f, 0.275f), 0.015f, 0.095f); // barrel + flash hider
                        recv.Box(new Vector3(0f, 0.090f, 0.220f), new Vector3(0.008f, 0.014f, 0.012f));
                        recv.Box(new Vector3(0f, 0.089f, -0.025f), new Vector3(0.014f, 0.013f, 0.014f));
                        recv.TriggerGroup(0.038f, -0.008f, akSelector: false, recvHalfW: 0.018f);

                        // Grip + folded/deployed front grip + twin sliding stock rails
                        furn.Box(new Vector3(0f, -0.032f, -0.004f), new Vector3(0.031f, 0.096f, 0.044f), new Vector3(12f, 0f, 0f));
                        furn.Box(new Vector3(0f, -0.020f, 0.195f), new Vector3(0.024f, 0.082f, 0.026f), new Vector3(8f, 0f, 0f)); // front vertical grip
                        furn.Box(new Vector3(-0.019f, 0.042f, -0.125f), new Vector3(0.005f, 0.010f, 0.19f));
                        furn.Box(new Vector3(0.019f, 0.042f, -0.125f), new Vector3(0.005f, 0.010f, 0.19f));
                        furn.Box(new Vector3(0f, 0.032f, -0.218f), new Vector3(0.042f, 0.088f, 0.016f)); // collapsible buttplate

                        magPos = new Vector3(0f, -0.068f, -0.010f);
                        mag.Box(Vector3.zero, new Vector3(0.022f, 0.135f, 0.034f), new Vector3(12f, 0f, 0f));

                        boltPos = new Vector3(0.019f, 0.052f, 0.090f);
                        bolt.Box(Vector3.zero, new Vector3(0.005f, 0.014f, 0.048f));

                        kit.Muzzle = new Vector3(0f, 0.048f, 0.325f);
                        kit.Support = new Vector3(0f, -0.020f, 0.195f);
                        kit.EjectionPort = new Vector3(0.019f, 0.052f, 0.090f);
                        kit.RearSight = new Vector3(0f, 0.094f, -0.025f);
                        kit.FrontSight = new Vector3(0f, 0.094f, 0.220f);
                        kit.BoltTravel = 0.052f;
                    }
                    break;

                case "p90":
                    {
                        recvMat = matPolymer;
                        furnMat = matDarkSteel;
                        magMat = matGunmetal;

                        // FN P90: iconic bullpup thumbhole ergonomic shell + top horizontal 50-rd magazine!
                        recv.Box(new Vector3(0f, 0.038f, 0.025f), new Vector3(0.046f, 0.072f, 0.425f)); // bullpup body
                        recv.Box(new Vector3(0f, -0.026f, -0.115f), new Vector3(0.044f, 0.078f, 0.145f)); // rear buttstock
                        recv.Box(new Vector3(0f, -0.024f, 0.005f), new Vector3(0.034f, 0.088f, 0.046f), new Vector3(-24f, 0f, 0f)); // thumbhole grip
                        recv.Box(new Vector3(0f, -0.022f, 0.155f), new Vector3(0.036f, 0.084f, 0.052f), new Vector3(16f, 0f, 0f)); // front thumbhole bridge
                        recv.Box(new Vector3(0f, -0.056f, 0.068f), new Vector3(0.032f, 0.018f, 0.175f)); // lower bridge
                        recv.Box(new Vector3(0f, 0.088f, 0.155f), new Vector3(0.034f, 0.032f, 0.115f)); // high sight tower
                        recv.PicatinnyRail(new Vector3(0f, 0.108f, 0.155f), 0.11f, 0.020f, 0.005f);
                        recv.TriggerGroup(0.058f, -0.012f, akSelector: false, recvHalfW: 0.022f);

                        furn.TubeZ(new Vector3(0f, 0.042f, 0.265f), 0.018f, 0.085f); // recessed barrel + compensator
                        furn.Box(new Vector3(0f, 0.116f, 0.200f), new Vector3(0.008f, 0.012f, 0.010f));
                        furn.Box(new Vector3(0f, 0.116f, 0.105f), new Vector3(0.014f, 0.012f, 0.012f));

                        // Top-mounted horizontal translucent-style 50-rd magazine!
                        magPos = new Vector3(0f, 0.084f, -0.045f);
                        mag.Box(Vector3.zero, new Vector3(0.038f, 0.024f, 0.245f));

                        boltPos = new Vector3(0.024f, 0.044f, 0.125f);
                        bolt.Box(Vector3.zero, new Vector3(0.006f, 0.012f, 0.034f));

                        kit.Muzzle = new Vector3(0f, 0.042f, 0.312f);
                        kit.Support = new Vector3(0f, -0.016f, 0.155f);
                        kit.EjectionPort = new Vector3(0f, -0.012f, -0.095f); // downward ejection
                        kit.RearSight = new Vector3(0f, 0.120f, 0.105f);
                        kit.FrontSight = new Vector3(0f, 0.120f, 0.200f);
                        kit.BoltTravel = 0.048f;
                    }
                    break;

                case "saiga12":
                    {
                        recvMat = matBlackMetal;
                        furnMat = matPolymer;
                        magMat = matPolymer;

                        // Saiga-12K Tactical: wide 12-gauge AK receiver, heavy fluted barrel, quad-rail forend, huge box mag
                        recv.Box(new Vector3(0f, 0.044f, 0.080f), new Vector3(0.042f, 0.062f, 0.260f));
                        recv.PicatinnyRail(new Vector3(0f, 0.078f, 0.165f), 0.36f, 0.022f, 0.006f);
                        recv.TubeZ(new Vector3(0f, 0.052f, 0.395f), 0.024f, 0.38f); // heavy 12ga barrel
                        recv.TubeZ(new Vector3(0f, 0.072f, 0.300f), 0.022f, 0.21f); // oversized gas tube
                        recv.TubeZ(new Vector3(0f, 0.052f, 0.605f), 0.032f, 0.072f); // aggressive GK-03 shotgun brake
                        recv.Box(new Vector3(0f, 0.090f, 0.420f), new Vector3(0.010f, 0.018f, 0.014f));
                        recv.Box(new Vector3(0f, 0.088f, -0.015f), new Vector3(0.018f, 0.014f, 0.016f));
                        recv.TriggerGroup(0.036f, -0.008f, akSelector: true, recvHalfW: 0.021f);

                        furn.Box(new Vector3(0f, 0.048f, 0.300f), new Vector3(0.052f, 0.058f, 0.215f));
                        furn.Box(new Vector3(0f, -0.034f, -0.012f), new Vector3(0.032f, 0.098f, 0.040f), new Vector3(20f, 0f, 0f));
                        furn.Box(new Vector3(0f, 0.032f, -0.155f), new Vector3(0.036f, 0.095f, 0.205f)); // folding polymer stock

                        magPos = new Vector3(0f, -0.022f, 0.145f);
                        mag.Box(new Vector3(0f, -0.075f, 0.010f), new Vector3(0.034f, 0.195f, 0.084f), new Vector3(-7f, 0f, 0f));

                        boltPos = new Vector3(0.023f, 0.056f, 0.115f);
                        bolt.Box(Vector3.zero, new Vector3(0.008f, 0.018f, 0.078f));
                        bolt.TubeX(new Vector3(0.012f, 0f, 0.024f), 0.010f, 0.026f);

                        kit.Muzzle = new Vector3(0f, 0.052f, 0.645f);
                        kit.Support = new Vector3(0f, 0.016f, 0.300f);
                        kit.EjectionPort = new Vector3(0.022f, 0.056f, 0.118f);
                        kit.RearSight = new Vector3(0f, 0.095f, -0.015f);
                        kit.FrontSight = new Vector3(0f, 0.096f, 0.420f);
                        kit.BoltTravel = 0.095f;
                    }
                    break;

                case "pkp":
                    {
                        recvMat = matDarkSteel;
                        furnMat = matPolymer;
                        magMat = matOliveDrab;

                        // PKP Pecheneg: heavy belt-fed GPMG, forced-air cooling jacket with ribs, carry handle, top feed cover, bipod
                        recv.Box(new Vector3(0f, 0.052f, 0.085f), new Vector3(0.058f, 0.074f, 0.310f));
                        recv.Box(new Vector3(0f, 0.094f, 0.085f), new Vector3(0.052f, 0.018f, 0.255f)); // top feed tray cover
                        recv.PicatinnyRail(new Vector3(0f, 0.106f, 0.065f), 0.18f, 0.022f, 0.005f);
                        recv.TubeZ(new Vector3(0f, 0.062f, 0.505f), 0.036f, 0.54f); // forced-air cooling jacket
                        for (int r = 0; r < 8; r++)
                        {
                            recv.TubeZ(new Vector3(0f, 0.062f, 0.28f + r * 0.056f), 0.041f, 0.012f); // cooling fins!
                        }
                        recv.TubeZ(new Vector3(0f, 0.032f, 0.450f), 0.022f, 0.42f); // under-barrel gas cylinder
                        recv.TubeZ(new Vector3(0f, 0.062f, 0.805f), 0.026f, 0.078f); // long flash hider
                        // Fixed carry handle bridge above cooling jacket
                        recv.Box(new Vector3(0f, 0.118f, 0.355f), new Vector3(0.020f, 0.014f, 0.175f));
                        recv.Box(new Vector3(0f, 0.096f, 0.275f), new Vector3(0.018f, 0.042f, 0.016f));
                        recv.Box(new Vector3(0f, 0.096f, 0.435f), new Vector3(0.018f, 0.042f, 0.016f));
                        // Folded front bipod legs near muzzle
                        recv.TubeZ(new Vector3(-0.028f, 0.020f, 0.61f), 0.011f, 0.22f);
                        recv.TubeZ(new Vector3(0.028f, 0.020f, 0.61f), 0.011f, 0.22f);
                        recv.Box(new Vector3(0f, 0.108f, 0.740f), new Vector3(0.010f, 0.026f, 0.016f));
                        recv.Box(new Vector3(0f, 0.106f, -0.020f), new Vector3(0.022f, 0.016f, 0.020f));
                        recv.TriggerGroup(0.036f, -0.008f, akSelector: true, recvHalfW: 0.029f);

                        furn.Box(new Vector3(0f, -0.034f, -0.015f), new Vector3(0.034f, 0.102f, 0.042f), new Vector3(18f, 0f, 0f));
                        furn.Box(new Vector3(0f, 0.038f, -0.185f), new Vector3(0.042f, 0.112f, 0.235f)); // skeletonized polymer stock

                        // 100-round olive steel ammo box under receiver
                        magPos = new Vector3(0.018f, -0.042f, 0.145f);
                        mag.Box(Vector3.zero, new Vector3(0.092f, 0.132f, 0.128f));

                        boltPos = new Vector3(0.031f, 0.064f, 0.115f);
                        bolt.Box(Vector3.zero, new Vector3(0.008f, 0.018f, 0.088f));
                        bolt.TubeX(new Vector3(0.014f, 0f, 0.025f), 0.012f, 0.028f);

                        kit.Muzzle = new Vector3(0f, 0.062f, 0.848f);
                        kit.Support = new Vector3(0f, 0.016f, 0.360f);
                        kit.EjectionPort = new Vector3(-0.030f, 0.064f, 0.115f);
                        kit.RearSight = new Vector3(0f, 0.116f, -0.020f);
                        kit.FrontSight = new Vector3(0f, 0.118f, 0.740f);
                        kit.BoltTravel = 0.110f;
                    }
                    break;

                case "dvl10":
                    {
                        recvMat = matBlackMetal;
                        furnMat = matOliveDrab;
                        magMat = matPolymer;

                        // DVL-10 "Saboteur": integral suppressed carbon-shroud Lobaev sniper + folding skeleton chassis + 6x scope
                        recv.Box(new Vector3(0f, 0.044f, 0.085f), new Vector3(0.038f, 0.056f, 0.265f));
                        recv.PicatinnyRail(new Vector3(0f, 0.076f, 0.195f), 0.42f, 0.022f, 0.006f);
                        recv.TubeZ(new Vector3(0f, 0.054f, 0.525f), 0.042f, 0.62f); // thick integral suppressor shroud!
                        recv.TriggerGroup(0.034f, -0.008f, akSelector: false, recvHalfW: 0.019f);

                        furn.Box(new Vector3(0f, 0.042f, 0.320f), new Vector3(0.048f, 0.054f, 0.240f)); // keymod/m-lok chassis forend
                        furn.Box(new Vector3(0f, -0.034f, -0.014f), new Vector3(0.030f, 0.098f, 0.038f), new Vector3(16f, 0f, 0f));
                        furn.Box(new Vector3(0f, 0.044f, -0.175f), new Vector3(0.030f, 0.024f, 0.240f)); // top stock beam
                        furn.Box(new Vector3(0f, -0.004f, -0.175f), new Vector3(0.024f, 0.018f, 0.220f)); // lower strut
                        furn.Box(new Vector3(0f, 0.022f, -0.285f), new Vector3(0.038f, 0.118f, 0.030f)); // adjustable buttpad
                        furn.Box(new Vector3(0f, 0.068f, -0.165f), new Vector3(0.036f, 0.026f, 0.105f)); // cheek riser

                        // Built-in 6x sniper scope with 16-seg hollow aperture
                        scope.TubeZ(new Vector3(0f, 0.114f, 0.125f), 0.032f, 0.285f);
                        scope.HollowRingZ(new Vector3(0f, 0.114f, -0.012f), 0.019f, 0.005f, 0.055f);
                        scope.HollowRingZ(new Vector3(0f, 0.114f, 0.265f), 0.024f, 0.005f, 0.068f);
                        scope.Box(new Vector3(0f, 0.092f, 0.055f), new Vector3(0.028f, 0.026f, 0.024f));
                        scope.Box(new Vector3(0f, 0.092f, 0.185f), new Vector3(0.028f, 0.026f, 0.024f));

                        magPos = new Vector3(0f, -0.018f, 0.135f);
                        mag.Box(new Vector3(0f, -0.048f, 0f), new Vector3(0.026f, 0.108f, 0.076f));

                        boltPos = new Vector3(0.021f, 0.052f, 0.075f);
                        bolt.TubeZ(Vector3.zero, 0.016f, 0.088f);
                        bolt.TubeX(new Vector3(0.018f, -0.008f, -0.022f), 0.009f, 0.034f); // bolt-action handle!

                        kit.Muzzle = new Vector3(0f, 0.054f, 0.840f);
                        kit.Support = new Vector3(0f, 0.016f, 0.320f);
                        kit.EjectionPort = new Vector3(0.020f, 0.054f, 0.095f);
                        kit.RearSight = new Vector3(0f, 0.114f, -0.035f);
                        kit.FrontSight = new Vector3(0f, 0.114f, 0.280f);
                        kit.LensRear = new Vector3(0f, 0.114f, -0.036f);
                        kit.LensFront = new Vector3(0f, 0.114f, 0.285f);
                        kit.LensRadius = 0.018f;
                        kit.BoltTravel = 0.095f;
                    }
                    break;

                case "g19":
                    {
                        recvMat = matDarkSteel;
                        furnMat = matFdeTan;
                        magMat = matPolymer;

                        // Glock 19 Tactical: FDE polymer frame, lightened serrations slide, threaded barrel, suppressor-height sights
                        recv.Box(new Vector3(0f, 0.040f, 0.050f), new Vector3(0.026f, 0.026f, 0.182f));
                        recv.TubeZ(new Vector3(0f, 0.042f, 0.148f), 0.014f, 0.024f); // threaded muzzle extension
                        recv.Box(new Vector3(0f, 0.061f, -0.032f), new Vector3(0.015f, 0.013f, 0.010f));
                        recv.Box(new Vector3(0f, 0.061f, 0.132f), new Vector3(0.005f, 0.016f, 0.012f));

                        furn.Box(new Vector3(0f, 0.020f, 0.052f), new Vector3(0.025f, 0.018f, 0.170f)); // FDE lower frame
                        furn.Box(new Vector3(0f, -0.024f, -0.004f), new Vector3(0.028f, 0.088f, 0.044f), new Vector3(20f, 0f, 0f));
                        furn.Box(new Vector3(0f, -0.002f, 0.038f), new Vector3(0.010f, 0.005f, 0.044f)); // trigger guard
                        furn.Box(new Vector3(0f, 0.008f, 0.058f), new Vector3(0.010f, 0.020f, 0.005f));
                        furn.Box(new Vector3(0f, 0.008f, 0.034f), new Vector3(0.004f, 0.015f, 0.005f), new Vector3(20f, 0f, 0f));

                        magPos = new Vector3(0f, -0.022f, -0.004f);
                        mag.Box(Vector3.zero, new Vector3(0.021f, 0.088f, 0.034f), new Vector3(20f, 0f, 0f));
                        mag.Box(new Vector3(0f, -0.046f, -0.014f), new Vector3(0.024f, 0.007f, 0.038f), new Vector3(20f, 0f, 0f));

                        boltPos = new Vector3(0f, 0.044f, 0.048f);
                        bolt.Box(Vector3.zero, new Vector3(0.027f, 0.024f, 0.176f));
                        for (int s = 0; s < 4; s++)
                        {
                            bolt.SharpBox(new Vector3(0f, 0f, -0.068f + s * 0.006f), new Vector3(0.0285f, 0.018f, 0.0025f));
                            bolt.SharpBox(new Vector3(0f, 0f, 0.052f + s * 0.006f), new Vector3(0.0285f, 0.018f, 0.0025f)); // front serrations
                        }

                        kit.Muzzle = new Vector3(0f, 0.042f, 0.162f);
                        kit.Support = new Vector3(0f, -0.022f, 0.01f);
                        kit.EjectionPort = new Vector3(0.014f, 0.048f, 0.042f);
                        kit.RearSight = new Vector3(0f, 0.068f, -0.032f);
                        kit.FrontSight = new Vector3(0f, 0.069f, 0.132f);
                        kit.BoltTravel = 0.044f;
                    }
                    break;

                case "aps":
                default:
                    {
                        recvMat = matDarkSteel;
                        furnMat = matBakelite;
                        magMat = matDarkSteel;

                        // Stechkin APS automatic machine pistol with rounded trigger guard, beavertail, hammer & bakelite grips!
                        recv.Box(new Vector3(0f, 0.040f, 0.055f), new Vector3(0.027f, 0.030f, 0.215f));
                        recv.Box(new Vector3(0f, 0.020f, 0.055f), new Vector3(0.024f, 0.018f, 0.165f));
                        recv.Box(new Vector3(0f, 0.024f, -0.048f), new Vector3(0.022f, 0.010f, 0.022f), new Vector3(16f, 0f, 0f));
                        recv.Box(new Vector3(0f, 0.042f, -0.052f), new Vector3(0.006f, 0.014f, 0.012f), new Vector3(-26f, 0f, 0f)); // hammer
                        recv.Box(new Vector3(0f, -0.002f, 0.038f), new Vector3(0.010f, 0.005f, 0.046f)); // trigger guard
                        recv.Box(new Vector3(0f, 0.008f, 0.060f), new Vector3(0.010f, 0.022f, 0.005f), new Vector3(-18f, 0f, 0f));
                        recv.Box(new Vector3(0f, 0.008f, 0.035f), new Vector3(0.004f, 0.016f, 0.005f), new Vector3(20f, 0f, 0f)); // trigger
                        recv.Box(new Vector3(0f, 0.061f, -0.040f), new Vector3(0.014f, 0.016f, 0.014f));
                        recv.Box(new Vector3(0f, 0.062f, 0.155f), new Vector3(0.005f, 0.016f, 0.012f));

                        // Diamond-checkered reddish-brown bakelite grip panels
                        furn.Box(new Vector3(0f, -0.026f, -0.004f), new Vector3(0.030f, 0.095f, 0.044f), new Vector3(14f, 0f, 0f));

                        magPos = new Vector3(0f, -0.024f, -0.004f);
                        mag.Box(Vector3.zero, new Vector3(0.020f, 0.094f, 0.034f), new Vector3(14f, 0f, 0f));
                        mag.Box(new Vector3(0f, -0.048f, -0.012f), new Vector3(0.024f, 0.007f, 0.038f), new Vector3(14f, 0f, 0f));

                        boltPos = new Vector3(0f, 0.046f, 0.03f);
                        bolt.Box(Vector3.zero, new Vector3(0.0285f, 0.026f, 0.165f));
                        for (int s = 0; s < 5; s++)
                        {
                            bolt.SharpBox(new Vector3(0f, 0f, -0.064f + s * 0.006f), new Vector3(0.030f, 0.020f, 0.0025f));
                        }

                        kit.Muzzle = new Vector3(0f, 0.044f, 0.165f);
                        kit.Support = new Vector3(0f, -0.025f, 0.01f);
                        kit.EjectionPort = new Vector3(0.015f, 0.048f, 0.045f);
                        kit.RearSight = new Vector3(0f, 0.070f, -0.040f);
                        kit.FrontSight = new Vector3(0f, 0.071f, 0.155f);
                        kit.BoltTravel = 0.045f;
                    }
                    break;
            }

            // Borrow brass casing mesh/material from vanilla AK-74M kit if available
            try
            {
                RifleKit refKit = Resources.Load<RifleKit>("CombatSandbox/Weapons/ak74m/ak74m");
                if (refKit != null)
                {
                    kit.Case = refKit.Case;
                    kit.CaseMaterial = refKit.CaseMaterial;
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("CustomWeaponMesh.BorrowAkCase", ex);
            }

            // Block 6 + Wave 3 Deep Mechanical Internals:
            // - Recessed dark rifled bore cavity & ejection port
            // - Visible brass chambered cartridge + copper-jacketed bullet inside the ejection port (revealed on bolt blowback!)
            // - Coiled recoil spring on guide rod & internal steel gas piston / extractor rail
            // - Visible brass top round in magazine / P90 top 50-rd ammo row / PKP brass ammo belt!
            // - Glowing 3-dot tritium iron sights + optional external .OBJ overrides
            bool isPistol = id == "deagle" || id == "aps" || id == "g19";
            var boreAndPort = new MeshComposer();
            var tritium = new MeshComposer();
            var internals = new MeshComposer();
            var brass = new MeshComposer();
            var copper = new MeshComposer();

            // Dark recessed muzzle bore cavity + crowned barrel lip at kit.Muzzle
            float boreDiam = (id == "m82" || id == "ks23") ? 0.016f : (id == "saiga12") ? 0.015f : (id == "asval" || id == "vss" || id == "mp5sd" || id == "dvl10") ? 0.012f : 0.0085f;
            boreAndPort.TubeZ(kit.Muzzle + new Vector3(0f, 0f, -0.002f), boreDiam, 0.014f);
            recv.TubeZ(kit.Muzzle + new Vector3(0f, 0f, -0.004f), boreDiam + 0.0055f, 0.007f);

            // Recessed dark ejection port cavity + angled brass deflector lip
            Vector3 portCenter = kit.EjectionPort;
            boreAndPort.SharpBox(portCenter + new Vector3(-0.0025f, 0f, 0f), new Vector3(0.006f, 0.014f, isPistol ? 0.032f : 0.058f));

            // Visible chambered brass cartridge + copper bullet seated inside the breech (visible when bolt cycles!)
            float caseDiam = (id == "m82") ? 0.013f : (id == "ks23" || id == "saiga12") ? 0.014f : isPistol ? 0.0085f : 0.0095f;
            float caseLen = (id == "m82") ? 0.068f : isPistol ? 0.018f : 0.034f;
            Vector3 chamberPos = new Vector3(0f, portCenter.y, portCenter.z);
            brass.TubeZ(chamberPos + new Vector3(0f, 0f, -0.004f), caseDiam, caseLen);
            copper.TubeZ(chamberPos + new Vector3(0f, 0f, caseLen * 0.5f + 0.004f), caseDiam * 0.72f, caseLen * 0.42f);

            // Internal machined steel guide rod + coiled recoil spring (8 precision coils) behind breech
            if (!isPistol)
            {
                Vector3 springBase = new Vector3(0f, portCenter.y + 0.004f, portCenter.z - 0.042f);
                internals.TubeZ(springBase, 0.0045f, 0.088f); // steel guide rod
                for (int c = 0; c < 8; c++)
                {
                    internals.TubeZ(springBase + new Vector3(0f, 0f, -0.036f + c * 0.010f), 0.0085f, 0.0032f);
                }
                // Internal bolt-carrier gas piston extension rod moving with the bolt
                bolt.TubeZ(new Vector3(-boltPos.x * 0.65f, 0.006f, 0.062f), 0.0065f, 0.095f);

                recv.Box(portCenter + new Vector3(0.001f, -0.001f, -0.032f), new Vector3(0.007f, 0.014f, 0.009f), new Vector3(0f, 24f, 0f));
                // Rear sling swivel loop near receiver/stock junction
                if (id != "x95" && id != "m110")
                    recv.Box(new Vector3(-0.018f, 0.018f, -0.068f), new Vector3(0.004f, 0.016f, 0.012f));
            }

            // Special weapon-specific visible internals: P90 top 50-rd horizontal brass ammo row & PKP visible ammo belt!
            if (id == "p90")
            {
                for (int r = 0; r < 14; r++)
                {
                    float zOff = -0.10f + r * 0.015f;
                    brass.TubeX(new Vector3(0f, 0.086f, -0.045f + zOff), 0.0065f, 0.030f);
                }
            }
            else if (id == "pkp")
            {
                // Visible 7.62x54R linked brass ammo belt feeding from box into right receiver tray!
                for (int r = 0; r < 6; r++)
                {
                    float yOff = 0.004f + r * 0.012f;
                    float xOff = 0.046f - r * 0.003f;
                    brass.TubeZ(new Vector3(xOff, yOff, 0.145f), 0.0095f, 0.048f);
                    copper.TubeZ(new Vector3(xOff, yOff, 0.175f), 0.0068f, 0.022f);
                }
            }

            // Crisp 3-dot glowing tritium iron sights (front center dot + twin rear notch dots)
            if (kit.FrontSight.sqrMagnitude > 1e-4f && kit.RearSight.sqrMagnitude > 1e-4f)
            {
                tritium.SharpBox(kit.FrontSight + new Vector3(0f, -0.0025f, -0.002f), new Vector3(0.0024f, 0.0024f, 0.0028f));
                tritium.SharpBox(kit.RearSight + new Vector3(-0.0052f, -0.0020f, -0.002f), new Vector3(0.0022f, 0.0022f, 0.0024f));
                tritium.SharpBox(kit.RearSight + new Vector3(0.0052f, -0.0020f, -0.002f), new Vector3(0.0022f, 0.0022f, 0.0024f));
            }

            // 1. Real 3D pack / Sculta binary `.dwmesh` model override (Assets/Weapons/weapon_<id>.dwmesh)
            List<RifleKit.Piece> dwPieces = ExternalWeaponMeshLoader.TryLoadWeaponPieces(id);

            // 2. Optional external .OBJ model override:
            //   BepInEx/plugins/DummyWarMod/Models/weapon_<id>.obj (full gun mesh)
            //   or per-part weapon_<id>_recv.obj / _furn.obj / _mag.obj / _bolt.obj
            Mesh fullObj = dwPieces == null ? ObjMeshLoader.TryLoad("weapon_" + id) : null;
            Mesh recvObj = (dwPieces == null && fullObj == null) ? ObjMeshLoader.TryLoad("weapon_" + id + "_recv") : null;
            Mesh furnObj = dwPieces == null ? ObjMeshLoader.TryLoad("weapon_" + id + "_furn") : null;
            Mesh magObj = dwPieces == null ? ObjMeshLoader.TryLoad("weapon_" + id + "_mag") : null;
            Mesh boltObj = dwPieces == null ? ObjMeshLoader.TryLoad("weapon_" + id + "_bolt") : null;

            var pieces = new List<RifleKit.Piece>(10);
            if (dwPieces != null && dwPieces.Count > 0)
            {
                pieces.AddRange(dwPieces);
                CalibrateDwMeshRigPoints(id, dwPieces, kit);
                TryAttachStockDwScope(id, pieces, kit, scope, recvMat);
            }
            else if (fullObj != null)
            {
                pieces.Add(new RifleKit.Piece { Name = "Receiver", Mesh = fullObj, Materials = new[] { recvMat }, Position = Vector3.zero });
                if (furnObj != null) pieces.Add(new RifleKit.Piece { Name = "Furniture", Mesh = furnObj, Materials = new[] { furnMat }, Position = Vector3.zero });
                if (magObj != null) pieces.Add(new RifleKit.Piece { Name = "Magazine", Mesh = magObj, Materials = new[] { magMat }, Position = magPos });
                if (boltObj != null) pieces.Add(new RifleKit.Piece { Name = "Bolt", Mesh = boltObj, Materials = new[] { matGunmetal }, Position = boltPos });
            }
            else
            {
                pieces.Add(new RifleKit.Piece { Name = "Receiver", Mesh = recvObj ?? recv.Bake(id + "_Recv"), Materials = new[] { recvMat }, Position = Vector3.zero });
                pieces.Add(new RifleKit.Piece { Name = "Furniture", Mesh = furnObj ?? furn.Bake(id + "_Furn"), Materials = new[] { furnMat }, Position = Vector3.zero });
                pieces.Add(new RifleKit.Piece { Name = "Magazine", Mesh = magObj ?? mag.Bake(id + "_Mag"), Materials = new[] { magMat }, Position = magPos });
                pieces.Add(new RifleKit.Piece { Name = "Bolt", Mesh = boltObj ?? bolt.Bake(id + "_Bolt"), Materials = new[] { matMachinedSteel ?? matGunmetal }, Position = boltPos });
                if (boreAndPort.HasGeometry && matMatteBore != null)
                {
                    pieces.Add(new RifleKit.Piece { Name = "BoreAndPort", Mesh = boreAndPort.Bake(id + "_Bore"), Materials = new[] { matMatteBore }, Position = Vector3.zero });
                }
                if (internals.HasGeometry && matMachinedSteel != null)
                {
                    pieces.Add(new RifleKit.Piece { Name = "Internals", Mesh = internals.Bake(id + "_Internals"), Materials = new[] { matMachinedSteel }, Position = Vector3.zero });
                }
                if (brass.HasGeometry && matBrass != null)
                {
                    pieces.Add(new RifleKit.Piece { Name = "ChamberBrass", Mesh = brass.Bake(id + "_Brass"), Materials = new[] { matBrass }, Position = Vector3.zero });
                }
                if (copper.HasGeometry && matCopperJacket != null)
                {
                    pieces.Add(new RifleKit.Piece { Name = "ChamberBullet", Mesh = copper.Bake(id + "_Copper"), Materials = new[] { matCopperJacket }, Position = Vector3.zero });
                }
                if (tritium.HasGeometry && matTritiumGreen != null)
                {
                    pieces.Add(new RifleKit.Piece { Name = "TritiumSights", Mesh = tritium.Bake(id + "_Tritium"), Materials = new[] { matTritiumGreen }, Position = Vector3.zero });
                }
                if (scope.HasGeometry)
                {
                    pieces.Add(new RifleKit.Piece { Name = "Scope", Mesh = scope.Bake(id + "_Scope"), Materials = new[] { recvMat }, Position = Vector3.zero });
                }
            }
            kit.Pieces = pieces.ToArray();

            return kit;
        }

        // Native kits also carry case, belt, launcher and animation data. Never modify the Resources asset.
        internal static RifleKit TryFitCatalogKit(string id, RifleKit original)
        {
            var pieces = ExternalWeaponMeshLoader.TryLoadWeaponPieces(id);
            if (pieces == null || ExternalWeaponMeshLoader.AssemblyFor(id, pieces.ToArray()) == null) return null;
            RifleKit kit = UnityEngine.Object.Instantiate(original);
            kit.name = "Fitted_" + id;
            kit.hideFlags = HideFlags.HideAndDontSave;
            if (!kit.Measured)
            {
                kit.Measured = true;
                kit.Muzzle = new Vector3(0f, .055f, .65f);
                kit.Support = new Vector3(0f, .024f, .29f);
                kit.EjectionPort = new Vector3(.019f, .060f, .132f);
                kit.FrontSight = new Vector3(0f, .107f, .556f);
                kit.RearSight = new Vector3(0f, .107f, .132f);
            }
            if (id != "rpg7" && id != "rgm40") CalibrateDwMeshRigPoints(id, pieces, kit);
            if (original.HasOptic && !AttachFittedSight(id, pieces, kit))
            {
                UnityEngine.Object.Destroy(kit);
                return null; // incomplete optional pack: retain the original optic and body together
            }
            kit.Pieces = pieces.ToArray();
            return kit;
        }

        private static bool AttachFittedSight(string id, List<RifleKit.Piece> pieces, RifleKit kit)
        {
            OpticType type;
            switch (id)
            {
                case "ak74m": type = OpticType.Cobra; break;
                case "svd": case "vss": type = OpticType.PSO1_4x; break;
                case "urgi": type = OpticType.Vortex_Razor_1_6x; break;
                case "uar10": case "awm": case "dvl10": type = OpticType.Leupold_3_12x; break;
                case "m82": type = OpticType.Nightforce_4_16x; break;
                default: return false;
            }
            var assembly = ExternalWeaponMeshLoader.AssemblyFor(id, pieces.ToArray());
            if (assembly == null) return false;
            Vector3 pos = new Vector3(kit.Muzzle.x, assembly.RailY, assembly.RailZ);
            var housing = ExternalWeaponMeshLoader.TryLoadAttachmentPieces("att_dw_optic_" + type.ToString().ToLowerInvariant(), "Scope", pos);
            if (housing == null) return false;
            if (type == OpticType.Cobra)
            {
                var spec = AttachmentCatalog.GetOptic(type);
                kit.LensRadius = spec.LensRadius;
                kit.LensRear = kit.LensFront = pos + new Vector3(0f, spec.SightRiseY, .024f);
            }
            else if (OpticCalibrationModel.TryGetScopeCalibration((int)type, out var cal))
            {
                kit.LensRadius = cal.LensRadius;
                kit.LensRear = pos + new Vector3(0f, cal.LensY, cal.LensRearZ);
                kit.LensFront = pos + new Vector3(0f, cal.LensY, cal.LensFrontZ);
            }
            else return false;
            pieces.RemoveAll(p => p.Name != null && p.Name.StartsWith("RearSight_", StringComparison.Ordinal));
            pieces.AddRange(housing);
            return true;
        }

        private static void TryAttachStockDwScope(string id, List<RifleKit.Piece> pieces, RifleKit kit, MeshComposer fallbackScope, Material fallbackMat)
        {
            if (AttachFittedSight(id, pieces, kit)) return;
            string attKey;
            int opticTypeId;
            Vector3 railSeat;
            switch (id)
            {
                case "vss":
                    attKey = "att_mwp_scope_4x";
                    opticTypeId = 8; // PSO1_4x
                    railSeat = new Vector3(kit.Muzzle.x, 0.080f, 0.042f);
                    break;
                case "awm":
                    attKey = "att_mwp_scope_8x";
                    opticTypeId = 9; // Leupold_3_12x
                    railSeat = new Vector3(kit.Muzzle.x, 0.083f, 0.065f);
                    break;
                case "m82":
                    attKey = "att_mwp_scope_8x";
                    opticTypeId = 10; // Nightforce_4_16x
                    railSeat = new Vector3(kit.Muzzle.x, 0.090f, 0.140f);
                    break;
                case "dvl10":
                    attKey = "att_mwp_scope_8x";
                    opticTypeId = 9; // Leupold_3_12x
                    railSeat = new Vector3(kit.Muzzle.x, 0.081f, 0.065f);
                    break;
                default:
                    return;
            }

            if (OpticCalibrationModel.TryGetScopeCalibration(opticTypeId, out var cal))
            {
                Vector3 meshOffset = railSeat + new Vector3(cal.MwpOffsetX, cal.MwpOffsetY, cal.MwpOffsetZ);
                List<RifleKit.Piece> scopePieces = ExternalWeaponMeshLoader.TryLoadAttachmentPieces(attKey, "Scope", meshOffset);
                if (scopePieces != null && scopePieces.Count > 0)
                {
                    pieces.AddRange(scopePieces);
                    kit.LensRadius = cal.LensRadius;
                    kit.LensRear = railSeat + new Vector3(0f, cal.LensY, cal.LensRearZ);
                    kit.LensFront = railSeat + new Vector3(0f, cal.LensY, cal.LensFrontZ);
                    return;
                }
            }

            if (fallbackScope != null && fallbackScope.HasGeometry)
            {
                pieces.Add(new RifleKit.Piece { Name = "Scope", Mesh = fallbackScope.Bake(id + "_Scope"), Materials = new[] { fallbackMat }, Position = Vector3.zero });
            }
        }

        /// <summary>
        /// Calibrates kit.Muzzle, kit.RearSight, and kit.FrontSight directly from loaded .dwmesh vertices
        /// so in-game iron-sight ADS always clears solid low-poly rear peep sights (e.g. HK416, M4A1, SCAR-H)
        /// and muzzle flashes/attachments align with the true barrel bore.
        /// </summary>
        private static void CalibrateDwMeshRigPoints(string id, List<RifleKit.Piece> dwPieces, RifleKit kit)
        {
            if (dwPieces == null || dwPieces.Count == 0 || kit == null) return;

            float minZ = float.MaxValue;
            float maxZ = float.MinValue;
            var allVerts = new List<Vector3>(2048);

            for (int p = 0; p < dwPieces.Count; p++)
            {
                RifleKit.Piece piece = dwPieces[p];
                if (piece == null || piece.Mesh == null) continue;
                Vector3[] verts = piece.Mesh.vertices;
                if (verts == null || verts.Length == 0) continue;
                Vector3 off = piece.Position;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 v = verts[i] + off;
                    allVerts.Add(v);
                    if (v.z < minZ) minZ = v.z;
                    if (v.z > maxZ) maxZ = v.z;
                }
            }
            if (allVerts.Count < 12 || maxZ <= minZ + 0.05f) return;

            float gunLen = maxZ - minZ;
            bool isPistol = id == "deagle" || id == "aps" || id == "g19" || id == "g17" || id == "m1911";
            bool isShotgun = id == "ks23" || id == "saiga12" || id == "vepr12" || id == "mp153" || id == "m4super";

            // 1. Exact barrel bore center from frontmost 8mm slice (prefer narrow centerline to avoid wide muzzle brakes)
            float tipSlice = maxZ - Mathf.Clamp(gunLen * 0.015f, 0.005f, 0.010f);
            float tipMinX = float.MaxValue, tipMaxX = float.MinValue;
            float tipMinY = float.MaxValue, tipMaxY = float.MinValue;
            int tipCount = 0;
            for (int pass = 0; pass < 2 && tipCount < 4; pass++)
            {
                // Include both edges of off-centre imported barrels (AKM, AK-12, VSS).
                float maxAbsX = pass == 0 ? 0.036f : 0.060f;
                tipMinX = float.MaxValue; tipMaxX = float.MinValue;
                tipMinY = float.MaxValue; tipMaxY = float.MinValue;
                tipCount = 0;
                for (int i = 0; i < allVerts.Count; i++)
                {
                    Vector3 v = allVerts[i];
                    if (v.z < tipSlice || Mathf.Abs(v.x) > maxAbsX) continue;
                    if (v.x < tipMinX) tipMinX = v.x;
                    if (v.x > tipMaxX) tipMaxX = v.x;
                    if (v.y < tipMinY) tipMinY = v.y;
                    if (v.y > tipMaxY) tipMaxY = v.y;
                    tipCount++;
                }
            }
            if (tipCount >= 4 && tipMaxY >= tipMinY)
            {
                float boreX = 0.5f * (tipMinX + tipMaxX);
                float boreY = isShotgun && tipMaxY - tipMinY > 0.032f
                    ? Mathf.Lerp(tipMinY, tipMaxY, 0.72f)
                    : (0.5f * (tipMinY + tipMaxY));
                // A slanted tip, wide brake and pistol frame bias the front slice.
                // The authored pack stores the actual axis of its hollow end ring.
                if (ExternalWeaponMeshLoader.TryGetBoreHeight(id, out float axis)) boreY = axis;
                kit.Muzzle = new Vector3(boreX, boreY, maxZ);
            }

            // 2. Unobstructed iron-sight eye line: measure tallest centerline geometry in rear-sight & front-sight zones
            bool isBullpup = id == "p90" || id == "x95";
            float rearZMin = isPistol ? (minZ + gunLen * 0.05f) : isBullpup ? (minZ + gunLen * 0.45f) : (minZ + gunLen * 0.24f);
            float rearZMax = isPistol ? (minZ + gunLen * 0.45f) : isBullpup ? (minZ + gunLen * 0.78f) : (minZ + gunLen * 0.56f);
            float frontZMin = isPistol ? (minZ + gunLen * 0.65f) : isBullpup ? (minZ + gunLen * 0.72f) : (minZ + gunLen * 0.68f);
            float frontZMax = maxZ - 0.004f;

            float rearTopY = float.MinValue;
            float frontTopY = float.MinValue;
            for (int i = 0; i < allVerts.Count; i++)
            {
                Vector3 v = allVerts[i];
                if (Mathf.Abs(v.x) > 0.022f) continue;
                if (v.z >= rearZMin && v.z <= rearZMax && v.y > rearTopY) rearTopY = v.y;
                if (v.z >= frontZMin && v.z <= frontZMax && v.y > frontTopY) frontTopY = v.y;
            }

            if (rearTopY > -1f)
            {
                float eyeY = rearTopY + (isPistol ? 0.0045f : 0.0055f);
                if (frontTopY > -1f && frontTopY > eyeY - 0.002f)
                {
                    eyeY = Mathf.Max(eyeY, frontTopY + 0.003f);
                }
                float rearZ = Mathf.Clamp(kit.RearSight.z, rearZMin, rearZMax);
                float frontZ = Mathf.Clamp(kit.FrontSight.z, frontZMin, frontZMax);
                kit.RearSight = new Vector3(kit.Muzzle.x, eyeY, rearZ);
                kit.FrontSight = new Vector3(kit.Muzzle.x, eyeY, frontZ);
            }

            // 3. Keep left-hand support anchor inside real .dwmesh forend bounds
            if (!isPistol)
            {
                var section = new WeaponForeendModel(id, minZ, gunLen, kit.Muzzle.x, kit.Muzzle.y, kit.Support.z);
                // ExternalWeaponMeshLoader emits one sequential triple per triangle.
                for (int i = 0; i + 2 < allVerts.Count; i += 3)
                {
                    Vector3 a = allVerts[i], b = allVerts[i + 1], c = allVerts[i + 2];
                    if ((a.z < section.Z) == (b.z < section.Z) && (b.z < section.Z) == (c.z < section.Z)) continue;
                    section.Edge(a.x, a.y, a.z, b.x, b.y, b.z);
                    section.Edge(b.x, b.y, b.z, c.x, c.y, c.z);
                    section.Edge(c.x, c.y, c.z, a.x, a.y, a.z);
                }
                kit.Support = new Vector3(kit.Muzzle.x, section.SupportY(kit.Support.y), section.Z);
            }
        }
    }
}
