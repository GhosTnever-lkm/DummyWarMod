using System;
using System.Collections.Generic;
using CombatSandbox;
using UnityEngine;
using UnityEngine.Rendering;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// High-craftsmanship multi-material PBR 3D mesh builder for all tactical weapon attachments (v2.4.0 Overhaul):
    /// - Uses CNC-chamfered FleshMeshes.RoundedBox housings + brushed anodized metal & polymer micro-textures.
    /// - Smooth 12-segment precision hollow ocular & collimator tubes keeping 100% unobstructed interior apertures
    ///   (`innerRadius >= spec.LensRadius * 1.04f`) so ScopeSight PiP quads and reflex windows NEVER clip or occlude ADS!
    /// - Adds QD throw-levers, cross-bolts, knurled turret caps, magnification throw-levers, suppressor QD collars,
    ///   DTK side blast ports, and textured foregrip ribs.
    /// </summary>
    public static class AttachmentMeshFactory
    {
        private static Material matAnodizedBlack;
        private static Material matGunmetal;
        private static Material matFdeTan;
        private static Material matOlive;
        private static Material matSteel;
        private static Material matGlassBlue;
        private static Material matGlassThermal;
        private static Material matGlassNvg;
        private static Material matGlowRed;
        private static Material matGlowGreen;
        private static Material matGlowLamp;
        private static Shader spriteShader;

        private readonly struct ReticleMatKey : IEquatable<ReticleMatKey>
        {
            public readonly int TexId;
            public readonly Color32 Color;

            public ReticleMatKey(int texId, Color32 color)
            {
                TexId = texId;
                Color = color;
            }

            public bool Equals(ReticleMatKey other)
            {
                return TexId == other.TexId
                    && Color.r == other.Color.r
                    && Color.g == other.Color.g
                    && Color.b == other.Color.b
                    && Color.a == other.Color.a;
            }

            public override bool Equals(object obj) => obj is ReticleMatKey other && Equals(other);

            public override int GetHashCode()
            {
                return (TexId * 397) ^ (Color.r | (Color.g << 8) | (Color.b << 16) | (Color.a << 24));
            }
        }

        private static readonly Dictionary<ReticleMatKey, Material> reticleMatCache = new Dictionary<ReticleMatKey, Material>(8);

        private static Texture2D texAnodized;
        private static Texture2D texPolymer;
        private static Texture2D texRedDot;
        private static Texture2D texEotech;
        private static Texture2D texOkp7;
        private static Texture2D texRmr;

        private static Mesh softBoxMesh;
        private static Mesh sharpCubeMesh;
        private static Mesh cylMesh;
        private static Mesh quadMesh;
        private static Mesh discMesh;
        private static readonly Dictionary<int, Mesh> hollowRingMeshCache = new Dictionary<int, Mesh>(8);

        private const float TwoPi = 6.28318530718f;

        private static Texture2D MakeMicroTex(string name, bool metal)
        {
            const int S = 128;
            Texture2D t = new Texture2D(S, S, TextureFormat.RGBA32, true)
            {
                name = "AttTex_" + name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            Color32[] px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                float brush = Mathf.Sin(y * 1.35f) * 0.042f + Mathf.Sin(y * 0.43f) * 0.020f;
                for (int x = 0; x < S; x++)
                {
                    float h = (((x * 73856093) ^ (y * 19349663)) & 1023) / 1023f;
                    float h2 = ((((x >> 1) * 83492791) ^ ((y >> 1) * 297121507)) & 1023) / 1023f;
                    float v = metal
                        ? (0.91f + brush + (h - 0.5f) * 0.075f + (h2 - 0.5f) * 0.045f)
                        : (0.89f + (h - 0.5f) * 0.14f + (h2 - 0.5f) * 0.07f);
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 160, 255);
                    px[y * S + x] = new Color32(b, b, b, 255);
                }
            }
            t.SetPixels32(px);
            t.Apply(true, false);
            return t;
        }

        private static void AssignBoxUv(Mesh m)
        {
            Vector3[] verts = m.vertices;
            Vector3[] norms = m.normals;
            Vector2[] uvs = new Vector2[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 v = verts[i];
                Vector3 n = i < norms.Length ? norms[i] : Vector3.forward;
                float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
                if (ax >= ay && ax >= az) uvs[i] = new Vector2(v.z + 0.5f, v.y + 0.5f);
                else if (ay >= ax && ay >= az) uvs[i] = new Vector2(v.x + 0.5f, v.z + 0.5f);
                else uvs[i] = new Vector2(v.x + 0.5f, v.y + 0.5f);
            }
            m.uv = uvs;
        }

        private static void EnsureAssets()
        {
            if (matAnodizedBlack != null) return;

            sharpCubeMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            softBoxMesh = FleshMeshes.RoundedBox(Vector3.one, 0.13f, 5);
            if (softBoxMesh != null)
            {
                AssignBoxUv(softBoxMesh);
                softBoxMesh.hideFlags = HideFlags.HideAndDontSave;
            }
            else
            {
                softBoxMesh = sharpCubeMesh;
            }

            cylMesh = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
            quadMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            discMesh = CreateDiscMesh(24);

            texAnodized = MakeMicroTex("Anodized", metal: true);
            texPolymer = MakeMicroTex("Polymer", metal: false);

            Shader std = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            spriteShader = Shader.Find("Sprites/Default") ?? std;
            Shader sprite = spriteShader;

            matAnodizedBlack = MakeStd(std, new Color(0.11f, 0.115f, 0.125f), 0.36f, 0.44f, texAnodized);
            matGunmetal = MakeStd(std, new Color(0.19f, 0.20f, 0.215f), 0.46f, 0.46f, texAnodized);
            matFdeTan = MakeStd(std, new Color(0.46f, 0.38f, 0.27f), 0.10f, 0.30f, texPolymer);
            matOlive = MakeStd(std, new Color(0.22f, 0.26f, 0.18f), 0.12f, 0.32f, texPolymer);
            matSteel = MakeStd(std, new Color(0.36f, 0.38f, 0.40f), 0.56f, 0.52f, texAnodized);

            // CRITICAL: NEVER use Standard+_ALPHABLEND_ON for optic glass! Sprites/Default stays 100% crystal-clear!
            matGlassBlue = new Material(sprite)
            {
                color = new Color(0.32f, 0.78f, 1.0f, 0.032f),
                renderQueue = 3050,
                hideFlags = HideFlags.HideAndDontSave
            };
            matGlassThermal = MakeStd(std, new Color(0.16f, 0.12f, 0.19f), 0.95f, 0.88f, null);
            matGlassNvg = MakeStd(std, new Color(0.06f, 0.22f, 0.10f), 0.85f, 0.85f, null);

            matGlowRed = new Material(sprite) { color = new Color(1f, 0.15f, 0.08f, 0.95f), hideFlags = HideFlags.HideAndDontSave };
            matGlowGreen = new Material(sprite) { color = new Color(0.18f, 1f, 0.32f, 0.95f), hideFlags = HideFlags.HideAndDontSave };
            matGlowLamp = new Material(sprite) { color = new Color(1f, 0.96f, 0.85f, 0.95f), hideFlags = HideFlags.HideAndDontSave };

            texRedDot = CreateReticleTexture(128, 0);
            texEotech = CreateReticleTexture(128, 1);
            texOkp7 = CreateReticleTexture(128, 2);
            texRmr = CreateReticleTexture(128, 3);
        }

        private static Material MakeStd(Shader s, Color c, float metallic, float gloss, Texture2D tex)
        {
            Material m = new Material(s)
            {
                color = c,
                mainTexture = tex,
                enableInstancing = true,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (tex != null) m.mainTextureScale = new Vector2(2f, 2f);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Glossiness", gloss);
            return m;
        }

        private static Material GetOrCreateReticleMaterial(Texture2D tex, Color color)
        {
            int texId = tex != null ? tex.GetInstanceID() : 0;
            Color32 c32 = color;
            var key = new ReticleMatKey(texId, c32);
            if (reticleMatCache.TryGetValue(key, out Material cached) && cached != null)
            {
                return cached;
            }

            Shader sh = spriteShader != null ? spriteShader : (Shader.Find("Sprites/Default") ?? Shader.Find("Standard"));
            Material m = new Material(sh)
            {
                mainTexture = tex,
                color = color,
                renderQueue = 3150,
                hideFlags = HideFlags.HideAndDontSave
            };
            reticleMatCache[key] = m;
            return m;
        }

        private static bool IsEmissiveMat(Material mat)
        {
            return mat == matGlowRed || mat == matGlowGreen || mat == matGlowLamp;
        }

        private static float SmoothEdge(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(1e-5f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static Texture2D CreateReticleTexture(int size, int style)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };

            Color32[] pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                float dy = (y - half) / half;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = 0f;

                    if (style == 0 || style == 3) // Crisp 2-MOA Red Dot (Micro T2 / RMR)
                    {
                        float dotR = style == 0 ? 0.068f : 0.088f;
                        float core = 1f - SmoothEdge(dotR * 0.45f, dotR, r);
                        float halo = Mathf.Clamp01(1f - r / (dotR * 2.1f)) * 0.32f;
                        a = Mathf.Clamp01(Mathf.Max(core, halo));
                    }
                    else if (style == 1) // EOTech 65-MOA Ring + 4 anti-aliased ticks + crisp center dot
                    {
                        float dot = 1f - SmoothEdge(0.028f, 0.058f, r);
                        float ring = 1f - SmoothEdge(0.022f, 0.048f, Mathf.Abs(r - 0.56f));
                        float ax = Mathf.Abs(dx);
                        float ay = Mathf.Abs(dy);
                        float hTick = (1f - SmoothEdge(0.018f, 0.036f, ay))
                            * SmoothEdge(0.45f, 0.475f, ax)
                            * (1f - SmoothEdge(0.705f, 0.73f, ax)) * 0.95f;
                        float vTick = (1f - SmoothEdge(0.018f, 0.036f, ax))
                            * SmoothEdge(0.45f, 0.475f, ay)
                            * (1f - SmoothEdge(0.705f, 0.73f, ay)) * 0.95f;
                        a = Mathf.Max(dot, Mathf.Max(ring * 0.92f, Mathf.Max(hTick, vTick)));
                    }
                    else if (style == 2) // OKP-7 Green Upward Chevron + center dot + anti-aliased side wings
                    {
                        float dot = 1f - SmoothEdge(0.024f, 0.052f, r);
                        float ax = Mathf.Abs(dx);
                        float ay = Mathf.Abs(dy);
                        float chevDist = Mathf.Abs(dy + ax * 0.85f + 0.03f);
                        float chevMask = (1f - SmoothEdge(0.37f, 0.415f, ax)) * (1f - SmoothEdge(-0.005f, 0.018f, dy));
                        float chev = (1f - SmoothEdge(0.020f, 0.048f, chevDist)) * chevMask;
                        float wings = (1f - SmoothEdge(0.016f, 0.034f, ay))
                            * SmoothEdge(0.49f, 0.515f, ax)
                            * (1f - SmoothEdge(0.765f, 0.79f, ax)) * 0.90f;
                        a = Mathf.Max(dot, Mathf.Max(chev, wings));
                    }

                    // Strict zero alpha outside reticle strokes so glass stays 100% crystal-clear!
                    byte alphaByte = a < 0.015f ? (byte)0 : (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                    pixels[row + x] = new Color32(255, 255, 255, alphaByte);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private sealed class PartBuilder
        {
            private readonly Transform root;
            public PartBuilder(Transform root) { this.root = root; }

            public GameObject Box(string name, Vector3 pos, Vector3 size, Material mat, Vector3 euler = default, bool sharp = false)
            {
                GameObject go = new GameObject(name);
                go.transform.SetParent(root, false);
                go.transform.localPosition = pos;
                go.transform.localRotation = Quaternion.Euler(euler);
                go.transform.localScale = size;
                go.AddComponent<MeshFilter>().sharedMesh = sharp ? sharpCubeMesh : softBoxMesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                if (IsEmissiveMat(mat))
                {
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
                else
                {
                    mr.shadowCastingMode = ShadowCastingMode.On;
                }
                return go;
            }

            public GameObject TubeZ(string name, Vector3 pos, float diameter, float length, Material mat)
            {
                float dScale = (cylMesh != null && cylMesh.bounds.size.x > 0.1f) ? (diameter / cylMesh.bounds.size.x) : (diameter * 0.5f);
                float lScale = (cylMesh != null && cylMesh.bounds.size.y > 0.1f) ? (length / cylMesh.bounds.size.y) : (length * 0.5f);
                GameObject go = new GameObject(name);
                go.transform.SetParent(root, false);
                go.transform.localPosition = pos;
                go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                go.transform.localScale = new Vector3(dScale, lScale, dScale);
                go.AddComponent<MeshFilter>().sharedMesh = cylMesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                if (IsEmissiveMat(mat))
                {
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
                return go;
            }

            public GameObject TubeY(string name, Vector3 pos, float diameter, float height, Material mat, Vector3 euler = default)
            {
                float dScale = (cylMesh != null && cylMesh.bounds.size.x > 0.1f) ? (diameter / cylMesh.bounds.size.x) : (diameter * 0.5f);
                float hScale = (cylMesh != null && cylMesh.bounds.size.y > 0.1f) ? (height / cylMesh.bounds.size.y) : (height * 0.5f);
                GameObject go = new GameObject(name);
                go.transform.SetParent(root, false);
                go.transform.localPosition = pos;
                go.transform.localRotation = Quaternion.Euler(euler);
                go.transform.localScale = new Vector3(dScale, hScale, dScale);
                go.AddComponent<MeshFilter>().sharedMesh = cylMesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                return go;
            }

            public GameObject TubeX(string name, Vector3 pos, float diameter, float width, Material mat)
            {
                float dScale = (cylMesh != null && cylMesh.bounds.size.x > 0.1f) ? (diameter / cylMesh.bounds.size.x) : (diameter * 0.5f);
                float wScale = (cylMesh != null && cylMesh.bounds.size.y > 0.1f) ? (width / cylMesh.bounds.size.y) : (width * 0.5f);
                GameObject go = new GameObject(name);
                go.transform.SetParent(root, false);
                go.transform.localPosition = pos;
                go.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                go.transform.localScale = new Vector3(dScale, wScale, dScale);
                go.AddComponent<MeshFilter>().sharedMesh = cylMesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                return go;
            }

            public void QdClampDetails(Vector3 baseCenter, float width, float zSpan)
            {
                TubeX("CrossBolt", baseCenter + new Vector3(0f, 0f, zSpan * 0.25f), 0.0055f, width + 0.006f, matSteel);
                Box("QdLever", baseCenter + new Vector3(-width * 0.54f, 0f, -zSpan * 0.12f), new Vector3(0.0035f, 0.0065f, zSpan * 0.45f), matGunmetal);
            }

            public void GlassQuad(string name, Vector3 pos, float width, float height, Material mat)
            {
                GameObject go = new GameObject(name);
                go.transform.SetParent(root, false);
                go.transform.localPosition = pos;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = new Vector3(width, height, 1f);
                go.AddComponent<MeshFilter>().sharedMesh = quadMesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }

            public void GlassDisc(string name, Vector3 pos, float diameter, Material mat)
            {
                GameObject go = new GameObject(name);
                go.transform.SetParent(root, false);
                go.transform.localPosition = pos;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = new Vector3(diameter, diameter, 1f);
                go.AddComponent<MeshFilter>().sharedMesh = discMesh != null ? discMesh : quadMesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }

            public void MeshPart(string name, Vector3 pos, Vector3 scale, Mesh mesh, Material mat)
            {
                GameObject go = new GameObject(name);
                go.transform.SetParent(root, false);
                go.transform.localPosition = pos;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = scale;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.On;
            }

            public void ReticleQuad(string name, Vector3 pos, float size, Texture2D tex, Color color)
            {
                GameObject go = new GameObject(name);
                go.transform.SetParent(root, false);
                go.transform.localPosition = pos;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = Vector3.one * size;
                go.AddComponent<MeshFilter>().sharedMesh = quadMesh;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = GetOrCreateReticleMaterial(tex, color);
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
        }

        private static bool TryAttachObj(Transform root, string key, Material mat)
        {
            Mesh custom = ObjMeshLoader.TryLoad(key);
            if (custom == null) return false;
            GameObject go = new GameObject("CustomObj_" + key);
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = custom;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return true;
        }

        public static GameObject BuildOptic(Transform parent, OpticSpec spec, Vector3 railPos)
        {
            EnsureAssets();
            if (spec.Type == OpticType.Stock) return null;

            GameObject root = new GameObject("ModOptic_" + spec.Type);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = railPos;
            root.transform.localRotation = Quaternion.identity;

            if (TryAttachObj(root.transform, spec.ModelKey, matAnodizedBlack))
            {
                if (spec.IsReflex)
                {
                    var rb = new PartBuilder(root.transform);
                    rb.ReticleQuad("Reticle", new Vector3(0f, spec.SightRiseY, 0.005f), spec.LensRadius * 1.55f, GetReflexTex(spec.Type), spec.ReticleColor);
                }
                return root;
            }

            // Use real 3D pack `.dwmesh` housings for open-window reflex sights with exact TopRail pivot & physical size clamping.
            // Note: Trijicon_RMR intentionally uses our sleek low-profile procedural RMR Type 2 (avoiding the oversized riser mesh).
            string extOpticKey = null;
            float extOpticLen = 0f;
            float extOpticMaxH = 0f;
            switch (spec.Type)
            {
                case OpticType.EOTech_Holo:
                    extOpticKey = "att_eotech";
                    extOpticLen = 0.078f;
                    extOpticMaxH = 0.052f;
                    break;
                case OpticType.MicroT2_RedDot:
                    extOpticKey = "att_reddot";
                    extOpticLen = 0.062f;
                    extOpticMaxH = 0.044f;
                    break;
                case OpticType.OKP7_Green:
                    extOpticKey = "att_sight_reflex";
                    extOpticLen = 0.068f;
                    extOpticMaxH = 0.046f;
                    break;
            }
            if (extOpticKey != null && ExternalWeaponMeshLoader.TryAttachExternalAttachment(
                root.transform, extOpticKey, new Vector3(0f, -0.001f, 0f), 1.0f,
                ExternalWeaponMeshLoader.AttachmentMountMode.TopRail, extOpticLen, 0f, extOpticMaxH))
            {
                if (spec.IsReflex)
                {
                    var rb = new PartBuilder(root.transform);
                    rb.ReticleQuad("Reticle", new Vector3(0f, spec.SightRiseY, 0.004f), spec.LensRadius * 1.45f, GetReflexTex(spec.Type), spec.ReticleColor);
                }
                return root;
            }

            var b = new PartBuilder(root.transform);
            float cy = spec.SightRiseY;

            switch (spec.Type)
            {
                case OpticType.IronTritium:
                    b.Box("RearBase", new Vector3(0f, 0.006f, -0.02f), new Vector3(0.022f, 0.010f, 0.022f), matAnodizedBlack);
                    b.QdClampDetails(new Vector3(0f, 0.005f, -0.02f), 0.022f, 0.020f);
                    b.Box("RearLeft", new Vector3(-0.007f, 0.016f, -0.02f), new Vector3(0.005f, 0.014f, 0.010f), matGunmetal);
                    b.Box("RearRight", new Vector3(0.007f, 0.016f, -0.02f), new Vector3(0.005f, 0.014f, 0.010f), matGunmetal);
                    b.Box("TritiumL", new Vector3(-0.006f, 0.018f, -0.0255f), new Vector3(0.0025f, 0.0025f, 0.002f), matGlowGreen, sharp: true);
                    b.Box("TritiumR", new Vector3(0.006f, 0.018f, -0.0255f), new Vector3(0.0025f, 0.0025f, 0.002f), matGlowGreen, sharp: true);
                    break;

                case OpticType.MicroT2_RedDot:
                    // Scalarworks/LRP skeletonized lower-1/3 riser + smooth 24-segment Aimpoint Micro T-2 hollow body + turret caps + red dot!
                    b.Box("RailClamp", new Vector3(0f, 0.004f, 0f), new Vector3(0.026f, 0.008f, 0.044f), matGunmetal);
                    b.QdClampDetails(new Vector3(0f, 0.004f, 0f), 0.026f, 0.040f);
                    b.Box("RiserRear", new Vector3(0f, 0.012f, -0.012f), new Vector3(0.018f, 0.011f, 0.012f), matAnodizedBlack, new Vector3(12f, 0f, 0f));
                    b.Box("RiserFront", new Vector3(0f, 0.012f, 0.012f), new Vector3(0.018f, 0.011f, 0.012f), matAnodizedBlack, new Vector3(-12f, 0f, 0f));
                    BuildHollowCircularRing(b, "Tube", new Vector3(0f, cy, 0f), 0.0175f, 0.0030f, 0.062f, matAnodizedBlack);
                    b.TubeY("TopTurret", new Vector3(0f, cy + 0.023f, 0.004f), 0.011f, 0.007f, matGunmetal);
                    b.TubeX("WindTurret", new Vector3(0.022f, cy + 0.002f, 0.004f), 0.011f, 0.006f, matGunmetal);
                    b.TubeX("RotarySwitch", new Vector3(0.021f, cy + 0.011f, -0.008f), 0.013f, 0.008f, matAnodizedBlack);
                    b.Box("EmitterLed", new Vector3(0f, cy - 0.014f, -0.008f), new Vector3(0.004f, 0.003f, 0.006f), matGlowRed, sharp: true);
                    b.GlassDisc("LensGlass", new Vector3(0f, cy, 0.018f), 0.0344f, matGlassBlue);
                    b.ReticleQuad("RedDot", new Vector3(0f, cy, 0.006f), 0.028f, texRedDot, spec.ReticleColor);
                    break;

                case OpticType.EOTech_Holo:
                    // Sculpted EOTech EXPS3-0: QD base, lower receiver deck, transverse CR123 battery cap, FDE protective hood, completely open wide window!
                    b.Box("Base", new Vector3(0f, 0.005f, 0.004f), new Vector3(0.032f, 0.010f, 0.086f), matAnodizedBlack);
                    b.QdClampDetails(new Vector3(0f, 0.005f, 0.004f), 0.032f, 0.072f);
                    b.Box("HoodDeck", new Vector3(0f, 0.0155f, -0.004f), new Vector3(0.044f, 0.0125f, 0.052f), matAnodizedBlack);
                    b.Box("BatteryFront", new Vector3(0f, 0.014f, 0.032f), new Vector3(0.032f, 0.013f, 0.036f), matFdeTan);
                    b.TubeX("CR123Cap", new Vector3(0.018f, 0.014f, 0.036f), 0.016f, 0.010f, matAnodizedBlack); // transverse CR123 cap!
                    b.Box("SideLeft", new Vector3(-0.0205f, cy, -0.004f), new Vector3(0.0034f, 0.036f, 0.052f), matFdeTan);
                    b.Box("SideRight", new Vector3(0.0205f, cy, -0.004f), new Vector3(0.0034f, 0.036f, 0.052f), matFdeTan);
                    b.Box("HoodTop", new Vector3(0f, cy + 0.0195f, -0.004f), new Vector3(0.044f, 0.0038f, 0.052f), matFdeTan);
                    b.Box("InnerLeft", new Vector3(-0.018f, cy, -0.004f), new Vector3(0.0024f, 0.031f, 0.040f), matAnodizedBlack);
                    b.Box("InnerRight", new Vector3(0.018f, cy, -0.004f), new Vector3(0.0024f, 0.031f, 0.040f), matAnodizedBlack);
                    b.Box("InnerTop", new Vector3(0f, cy + 0.017f, -0.004f), new Vector3(0.037f, 0.0026f, 0.040f), matAnodizedBlack);
                    b.Box("HoloEmitter", new Vector3(0f, cy - 0.014f, -0.010f), new Vector3(0.008f, 0.0035f, 0.010f), matSteel);
                    b.Box("HoloLaserDot", new Vector3(0f, cy - 0.012f, -0.007f), new Vector3(0.003f, 0.002f, 0.003f), matGlowRed, sharp: true);
                    b.GlassQuad("LensGlass", new Vector3(0f, cy, 0.012f), 0.033f, 0.030f, matGlassBlue);
                    b.ReticleQuad("HoloReticle", new Vector3(0f, cy, 0.003f), 0.030f, texEotech, spec.ReticleColor);
                    break;

                case OpticType.OKP7_Green:
                    // Open-top Russian OKP-7 reflex sight with protective visor beak & single side arm (100% open unobstructed window!)
                    b.Box("RailMount", new Vector3(0f, 0.005f, -0.005f), new Vector3(0.026f, 0.010f, 0.068f), matAnodizedBlack);
                    b.QdClampDetails(new Vector3(0f, 0.005f, -0.005f), 0.026f, 0.056f);
                    b.Box("EmitterPod", new Vector3(-0.013f, 0.014f, -0.014f), new Vector3(0.014f, 0.013f, 0.042f), matGunmetal);
                    b.Box("FrontNeck", new Vector3(-0.011f, 0.0135f, 0.012f), new Vector3(0.016f, 0.009f, 0.014f), matAnodizedBlack);
                    b.TubeZ("BatteryCap", new Vector3(0.008f, 0.012f, -0.016f), 0.012f, 0.032f, matGunmetal);
                    b.Box("LeftPillar", new Vector3(-0.0195f, cy - 0.002f, 0.012f), new Vector3(0.0034f, 0.028f, 0.012f), matAnodizedBlack);
                    b.Box("BottomBar", new Vector3(0f, cy - 0.0165f, 0.012f), new Vector3(0.039f, 0.0034f, 0.014f), matAnodizedBlack);
                    b.GlassQuad("LensGlass", new Vector3(0f, cy, 0.014f), 0.033f, 0.028f, matGlassBlue);
                    b.ReticleQuad("OkpChevron", new Vector3(0f, cy, 0.009f), 0.028f, texOkp7, spec.ReticleColor);
                    break;

                case OpticType.Trijicon_RMR:
                    // Sleek low-profile Trijicon RMR Type 2 with compact Picatinny base & open window
                    b.Box("Base", new Vector3(0f, 0.0032f, 0f), new Vector3(0.022f, 0.0065f, 0.040f), matAnodizedBlack);
                    b.QdClampDetails(new Vector3(0f, 0.0032f, 0f), 0.022f, 0.032f);
                    b.Box("Deck", new Vector3(0f, 0.0095f, 0.001f), new Vector3(0.025f, 0.0075f, 0.028f), matAnodizedBlack);
                    b.Box("SideL", new Vector3(-0.0115f, cy, 0.003f), new Vector3(0.0026f, 0.019f, 0.015f), matAnodizedBlack);
                    b.Box("SideR", new Vector3(0.0115f, cy, 0.003f), new Vector3(0.0026f, 0.019f, 0.015f), matAnodizedBlack);
                    b.Box("ArchTop", new Vector3(0f, cy + 0.0095f, 0.003f), new Vector3(0.025f, 0.0024f, 0.015f), matAnodizedBlack);
                    b.GlassQuad("LensGlass", new Vector3(0f, cy, 0.005f), 0.020f, 0.016f, matGlassBlue);
                    b.ReticleQuad("RmrDot", new Vector3(0f, cy, 0.002f), 0.017f, texRmr, spec.ReticleColor);
                    break;

                case OpticType.ACOG_4x:
                    // Compact proportional Trijicon ACOG TA31: QD mount, streamlined body, hollow eyepiece & red fiber tube
                    b.Box("Mount", new Vector3(0f, 0.010f, -0.004f), new Vector3(0.021f, 0.020f, 0.064f), matGunmetal);
                    b.QdClampDetails(new Vector3(0f, 0.0055f, -0.004f), 0.022f, 0.052f);
                    b.TubeZ("MainBody", new Vector3(0f, cy, 0.007f), 0.027f, 0.094f, matAnodizedBlack);
                    b.TubeZ("ObjectiveBell", new Vector3(0f, cy, 0.052f), 0.033f, 0.034f, matAnodizedBlack);
                    BuildHollowCircularRing(b, "Eyepiece", new Vector3(0f, cy, -0.056f), spec.LensRadius * 1.04f, 0.0030f, 0.032f, matGunmetal);
                    b.TubeZ("FiberStrip", new Vector3(0f, cy + 0.016f, 0.014f), 0.0045f, 0.054f, matGlowRed);
                    b.TubeY("TopTurret", new Vector3(0f, cy + 0.018f, -0.010f), 0.011f, 0.009f, matGunmetal);
                    b.TubeX("WindTurret", new Vector3(0.017f, cy, -0.010f), 0.011f, 0.009f, matGunmetal);
                    break;

                case OpticType.Vortex_Razor_1_6x:
                case OpticType.Leupold_3_12x:
                case OpticType.Nightforce_4_16x:
                    {
                        bool isRazor = spec.Type == OpticType.Vortex_Razor_1_6x;
                        bool isLong = spec.Type == OpticType.Nightforce_4_16x;
                        Material bodyMat = isRazor ? matFdeTan : matAnodizedBlack;
                        float len = spec.Length;
                        float objD = isRazor ? 0.030f : (isLong ? 0.042f : 0.036f);
                        float rearZ = -len * 0.48f;

                        // Geissele/Badger cantilever dual-ring mount with cross-bolts!
                        b.Box("RailBase", new Vector3(0f, 0.0055f, 0.004f), new Vector3(0.021f, 0.011f, 0.102f), matGunmetal);
                        b.QdClampDetails(new Vector3(0f, 0.005f, 0.004f), 0.022f, 0.082f);
                        b.Box("RingRearPost", new Vector3(0f, cy * 0.50f, -0.034f), new Vector3(0.018f, cy, 0.015f), matGunmetal, new Vector3(-8f, 0f, 0f));
                        b.Box("RingFrontPost", new Vector3(0f, cy * 0.50f, 0.042f), new Vector3(0.018f, cy, 0.015f), matGunmetal, new Vector3(-8f, 0f, 0f));
                        b.TubeZ("RingRear", new Vector3(0f, cy, -0.036f), 0.031f, 0.017f, matGunmetal);
                        b.TubeZ("RingFront", new Vector3(0f, cy, 0.042f), 0.031f, 0.017f, matGunmetal);

                        float solidRearEnd = rearZ + 0.025f;
                        float solidFrontEnd = len * 0.36f;
                        float solidLen = Mathf.Max(0.07f, solidFrontEnd - solidRearEnd);
                        b.TubeZ("MainTube", new Vector3(0f, cy, (solidRearEnd + solidFrontEnd) * 0.5f), 0.025f, solidLen, bodyMat);
                        b.Box("TurretSaddle", new Vector3(0f, cy, 0.004f), new Vector3(0.030f, 0.030f, 0.028f), bodyMat);
                        BuildHollowCircularRing(b, "Eyepiece", new Vector3(0f, cy, rearZ + 0.011f), spec.LensRadius * 1.04f, 0.0030f, 0.038f, bodyMat);
                        b.TubeZ("MagRing", new Vector3(0f, cy, solidRearEnd + 0.013f), 0.033f, 0.014f, matAnodizedBlack);
                        b.Box("ThrowLever", new Vector3(-0.017f, cy + 0.012f, solidRearEnd + 0.013f), new Vector3(0.013f, 0.004f, 0.005f), matAnodizedBlack, new Vector3(0f, 0f, -38f));
                        b.TubeZ("ObjectiveBell", new Vector3(0f, cy, len * 0.36f), objD, len * 0.28f, bodyMat);

                        b.TubeY("ElevTurret", new Vector3(0f, cy + 0.020f, 0.004f), 0.015f, 0.014f, matGunmetal);
                        b.TubeX("WindTurret", new Vector3(0.020f, cy, 0.004f), 0.014f, 0.013f, matGunmetal);
                        b.TubeX("ParallaxTurret", new Vector3(-0.018f, cy, 0.004f), 0.014f, 0.011f, matGunmetal);
                    }
                    break;

                case OpticType.PSO1_4x:
                    b.Box("SideBracket", new Vector3(-0.012f, 0.013f, -0.012f), new Vector3(0.008f, 0.027f, 0.076f), matGunmetal);
                    b.Box("TopBracket", new Vector3(0f, 0.024f, -0.012f), new Vector3(0.021f, 0.008f, 0.064f), matGunmetal);
                    b.TubeZ("MainTube", new Vector3(0f, cy, 0.004f), 0.023f, 0.165f, matGunmetal);
                    BuildHollowCircularRing(b, "RubberEyeCup", new Vector3(0f, cy, -0.094f), spec.LensRadius * 1.04f, 0.0028f, 0.034f, matAnodizedBlack);
                    b.TubeZ("Sunshade", new Vector3(0f, cy, 0.090f), 0.028f, 0.038f, matGunmetal);
                    b.TubeY("ElevDrum", new Vector3(0f, cy + 0.016f, -0.006f), 0.013f, 0.011f, matAnodizedBlack);
                    b.TubeX("WindDrum", new Vector3(0.016f, cy, -0.006f), 0.012f, 0.010f, matAnodizedBlack);
                    b.TubeY("BatteryCap", new Vector3(-0.008f, cy - 0.014f, 0.016f), 0.010f, 0.013f, matGunmetal);
                    break;

                case OpticType.FLIR_Thermal_2_8x:
                    b.Box("RailClamp", new Vector3(0f, 0.0055f, 0f), new Vector3(0.024f, 0.011f, 0.096f), matGunmetal);
                    b.QdClampDetails(new Vector3(0f, 0.005f, 0f), 0.024f, 0.076f);
                    b.Box("MountRiser", new Vector3(0f, 0.0155f, 0f), new Vector3(0.026f, 0.010f, 0.082f), matGunmetal);
                    b.Box("MainHousing", new Vector3(0f, cy, 0.002f), new Vector3(0.036f, 0.035f, 0.118f), matAnodizedBlack);
                    b.Box("SideBattery", new Vector3(0.021f, cy - 0.003f, -0.006f), new Vector3(0.011f, 0.026f, 0.064f), matGunmetal);
                    b.Box("ControlPad", new Vector3(0f, cy + 0.019f, -0.014f), new Vector3(0.025f, 0.005f, 0.042f), matGunmetal);
                    for (int btn = 0; btn < 3; btn++)
                    {
                        b.TubeY("Btn" + btn, new Vector3(0f, cy + 0.0225f, -0.024f + btn * 0.012f), 0.0055f, 0.0025f, matAnodizedBlack);
                    }
                    b.Box("StatusLed", new Vector3(0.009f, cy + 0.022f, -0.030f), new Vector3(0.003f, 0.0025f, 0.003f), matGlowRed, sharp: true);
                    b.TubeZ("GermaniumHousing", new Vector3(0f, cy, 0.070f), 0.038f, 0.036f, matGunmetal);
                    b.TubeZ("FocusRing", new Vector3(0f, cy, 0.064f), 0.040f, 0.012f, matAnodizedBlack);
                    b.TubeZ("GermaniumLens", new Vector3(0f, cy, 0.088f), 0.032f, 0.004f, matGlassThermal);
                    BuildHollowCircularRing(b, "EyepieceCup", new Vector3(0f, cy, -0.078f), spec.LensRadius * 1.04f, 0.0032f, 0.042f, matAnodizedBlack);
                    break;

                case OpticType.NVG_1PN93_1_6x:
                    b.Box("Mount", new Vector3(0f, 0.006f, -0.004f), new Vector3(0.021f, 0.012f, 0.078f), matOlive);
                    b.QdClampDetails(new Vector3(0f, 0.0055f, -0.004f), 0.022f, 0.060f);
                    b.Box("MountRiser", new Vector3(0f, 0.016f, -0.003f), new Vector3(0.020f, 0.011f, 0.068f), matOlive);
                    b.TubeZ("IntensifierBody", new Vector3(0f, cy, 0.004f), 0.031f, 0.114f, matOlive);
                    b.Box("BatteryTube", new Vector3(-0.019f, cy - 0.005f, -0.005f), new Vector3(0.011f, 0.014f, 0.068f), matAnodizedBlack);
                    b.TubeZ("FrontObjective", new Vector3(0f, cy, 0.070f), 0.035f, 0.028f, matAnodizedBlack);
                    b.TubeZ("NvgLens", new Vector3(0f, cy, 0.084f), 0.030f, 0.004f, matGlassNvg);
                    BuildHollowCircularRing(b, "EyepieceCup", new Vector3(0f, cy, -0.073f), spec.LensRadius * 1.04f, 0.0028f, 0.040f, matAnodizedBlack);
                    b.Box("NvgLed", new Vector3(0.011f, cy + 0.015f, -0.034f), new Vector3(0.003f, 0.003f, 0.003f), matGlowGreen, sharp: true);
                    break;
            }

            return root;
        }

        private static Mesh CreateDiscMesh(int segs)
        {
            Mesh m = new Mesh { name = "AttDisc_" + segs, hideFlags = HideFlags.HideAndDontSave };
            Vector3[] verts = new Vector3[segs + 1];
            Vector3[] norms = new Vector3[segs + 1];
            Vector2[] uvs = new Vector2[segs + 1];
            int[] tris = new int[segs * 3];

            verts[0] = Vector3.zero;
            norms[0] = Vector3.back;
            uvs[0] = new Vector2(0.5f, 0.5f);

            for (int i = 0; i < segs; i++)
            {
                float a = TwoPi * i / segs;
                float c = Mathf.Cos(a);
                float s = Mathf.Sin(a);
                verts[i + 1] = new Vector3(c * 0.5f, s * 0.5f, 0f);
                norms[i + 1] = Vector3.back;
                uvs[i + 1] = new Vector2(0.5f + c * 0.5f, 0.5f + s * 0.5f);

                int next = (i + 1) % segs;
                int t = i * 3;
                tris[t] = 0;
                tris[t + 1] = next + 1;
                tris[t + 2] = i + 1;
            }

            m.vertices = verts;
            m.normals = norms;
            m.uv = uvs;
            m.triangles = tris;
            m.RecalculateBounds();
            return m;
        }

        private static Mesh GetOrCreateHollowCylinderMesh(float innerFrac)
        {
            float clampedFrac = Mathf.Clamp(innerFrac, 0.30f, 0.96f);
            int key = Mathf.RoundToInt(clampedFrac * 200f);
            if (hollowRingMeshCache.TryGetValue(key, out Mesh cached) && cached != null)
            {
                return cached;
            }

            const int Segs = 24;
            // Compensate inscribed polygon apothem cos(pi/24) ~= 0.991445 so the flat chord NEVER intrudes inside innerRadius!
            float rIn = Mathf.Min(0.975f, clampedFrac / 0.991445f);
            float rOut = 1.0f;

            // 4 separate vertex rings (outer wall, inner bore, rear cap, front cap) for crisp machined edges & smooth cylindrical walls
            int ringVerts = Segs + 1;
            int totalVerts = ringVerts * 8;
            Vector3[] verts = new Vector3[totalVerts];
            Vector3[] norms = new Vector3[totalVerts];
            Vector2[] uvs = new Vector2[totalVerts];
            int[] tris = new int[Segs * 24];

            int oRear = 0;
            int oFront = ringVerts;
            int iRear = ringVerts * 2;
            int iFront = ringVerts * 3;
            int rcIn = ringVerts * 4;
            int rcOut = ringVerts * 5;
            int fcIn = ringVerts * 6;
            int fcOut = ringVerts * 7;

            for (int i = 0; i <= Segs; i++)
            {
                float u = (float)i / Segs;
                float a = TwoPi * u;
                float c = Mathf.Cos(a);
                float s = Mathf.Sin(a);
                Vector3 outN = new Vector3(c, s, 0f);
                Vector3 inN = new Vector3(-c, -s, 0f);

                verts[oRear + i] = new Vector3(c * rOut, s * rOut, -0.5f);
                norms[oRear + i] = outN;
                uvs[oRear + i] = new Vector2(u * 2f, 0f);

                verts[oFront + i] = new Vector3(c * rOut, s * rOut, 0.5f);
                norms[oFront + i] = outN;
                uvs[oFront + i] = new Vector2(u * 2f, 1f);

                verts[iRear + i] = new Vector3(c * rIn, s * rIn, -0.5f);
                norms[iRear + i] = inN;
                uvs[iRear + i] = new Vector2(u * 2f, 0f);

                verts[iFront + i] = new Vector3(c * rIn, s * rIn, 0.5f);
                norms[iFront + i] = inN;
                uvs[iFront + i] = new Vector2(u * 2f, 1f);

                verts[rcIn + i] = new Vector3(c * rIn, s * rIn, -0.5f);
                norms[rcIn + i] = Vector3.back;
                uvs[rcIn + i] = new Vector2(0.5f + c * rIn * 0.5f, 0.5f + s * rIn * 0.5f);

                verts[rcOut + i] = new Vector3(c * rOut, s * rOut, -0.5f);
                norms[rcOut + i] = Vector3.back;
                uvs[rcOut + i] = new Vector2(0.5f + c * 0.5f, 0.5f + s * 0.5f);

                verts[fcIn + i] = new Vector3(c * rIn, s * rIn, 0.5f);
                norms[fcIn + i] = Vector3.forward;
                uvs[fcIn + i] = new Vector2(0.5f + c * rIn * 0.5f, 0.5f + s * rIn * 0.5f);

                verts[fcOut + i] = new Vector3(c * rOut, s * rOut, 0.5f);
                norms[fcOut + i] = Vector3.forward;
                uvs[fcOut + i] = new Vector2(0.5f + c * 0.5f, 0.5f + s * 0.5f);
            }

            int ti = 0;
            for (int i = 0; i < Segs; i++)
            {
                // Outer wall (normal +radial)
                tris[ti++] = oRear + i;
                tris[ti++] = oRear + i + 1;
                tris[ti++] = oFront + i;
                tris[ti++] = oRear + i + 1;
                tris[ti++] = oFront + i + 1;
                tris[ti++] = oFront + i;

                // Inner bore wall (normal -radial)
                tris[ti++] = iRear + i;
                tris[ti++] = iFront + i;
                tris[ti++] = iRear + i + 1;
                tris[ti++] = iRear + i + 1;
                tris[ti++] = iFront + i;
                tris[ti++] = iFront + i + 1;

                // Rear annular rim (normal -Z, facing eye)
                tris[ti++] = rcIn + i;
                tris[ti++] = rcIn + i + 1;
                tris[ti++] = rcOut + i;
                tris[ti++] = rcIn + i + 1;
                tris[ti++] = rcOut + i + 1;
                tris[ti++] = rcOut + i;

                // Front annular rim (normal +Z)
                tris[ti++] = fcIn + i;
                tris[ti++] = fcOut + i;
                tris[ti++] = fcIn + i + 1;
                tris[ti++] = fcIn + i + 1;
                tris[ti++] = fcOut + i;
                tris[ti++] = fcOut + i + 1;
            }

            Mesh m = new Mesh { name = "AttHollowCyl_" + key, hideFlags = HideFlags.HideAndDontSave };
            m.vertices = verts;
            m.normals = norms;
            m.uv = uvs;
            m.triangles = tris;
            m.RecalculateBounds();
            hollowRingMeshCache[key] = m;
            return m;
        }

        private static void BuildHollowCircularRing(PartBuilder b, string prefix, Vector3 center, float innerRadius, float wall, float len, Material mat)
        {
            // Single cached 24-segment smooth hollow cylinder mesh (1 draw call vs 12 boxes, 100% unobstructed interior aperture!)
            float outerRadius = innerRadius + wall;
            float innerFrac = innerRadius / Mathf.Max(1e-5f, outerRadius);
            Mesh ringMesh = GetOrCreateHollowCylinderMesh(innerFrac);
            b.MeshPart(prefix, center, new Vector3(outerRadius, outerRadius, len), ringMesh, mat);
        }

        private static Texture2D GetReflexTex(OpticType t)
        {
            switch (t)
            {
                case OpticType.EOTech_Holo: return texEotech;
                case OpticType.OKP7_Green: return texOkp7;
                case OpticType.Trijicon_RMR: return texRmr;
                default: return texRedDot;
            }
        }

        public static GameObject BuildMuzzle(Transform parent, MuzzleType type, Vector3 muzzlePos, bool isPistol, out float addedLength)
        {
            EnsureAssets();
            addedLength = 0f;
            if (type == MuzzleType.Stock) return null;

            GameObject root = new GameObject("ModMuzzle_" + type);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = muzzlePos;
            root.transform.localRotation = Quaternion.identity;

            string objKey = "muzzle_" + type.ToString().ToLowerInvariant();
            if (TryAttachObj(root.transform, objKey, matAnodizedBlack))
            {
                addedLength = type == MuzzleType.Suppressor_Heavy ? 0.22f : (type == MuzzleType.Suppressor_SOCOM ? 0.165f : 0.055f);
                return root;
            }

            float scale = isPistol ? 0.78f : 1.0f;
            string extMuzzleKey = null;
            float extAddedLen = 0.055f;
            float extMaxDiam = 0.032f;
            switch (type)
            {
                case MuzzleType.Suppressor_SOCOM:
                    extMuzzleKey = "att_silencer_tac";
                    extAddedLen = 0.160f * scale;
                    extMaxDiam = 0.032f * scale;
                    break;
                case MuzzleType.Suppressor_Heavy:
                    extMuzzleKey = "att_silencer_fat";
                    extAddedLen = 0.195f * scale;
                    extMaxDiam = 0.040f * scale;
                    break;
                case MuzzleType.Compensator_DTK:
                    extMuzzleKey = "att_comp1";
                    extAddedLen = 0.058f * scale;
                    extMaxDiam = 0.023f * scale;
                    break;
                case MuzzleType.FlashHider:
                    extMuzzleKey = "att_flashhider";
                    extAddedLen = 0.052f * scale;
                    extMaxDiam = 0.021f * scale;
                    break;
            }
            if (extMuzzleKey != null && ExternalWeaponMeshLoader.TryAttachExternalAttachment(
                root.transform, extMuzzleKey, Vector3.zero, 1.0f,
                ExternalWeaponMeshLoader.AttachmentMountMode.MuzzleCoaxial, extAddedLen, extMaxDiam))
            {
                addedLength = extAddedLen;
                return root;
            }

            var b = new PartBuilder(root.transform);

            switch (type)
            {
                case MuzzleType.Suppressor_SOCOM:
                    addedLength = 0.165f * scale;
                    b.TubeZ("QdCollar", new Vector3(0f, 0f, 0.014f * scale), 0.038f * scale, 0.028f * scale, matGunmetal);
                    b.Box("QdLatch", new Vector3(0f, -0.019f * scale, 0.014f * scale), new Vector3(0.012f * scale, 0.006f * scale, 0.020f * scale), matSteel);
                    b.TubeZ("Can", new Vector3(0f, 0f, addedLength * 0.55f), 0.035f * scale, addedLength * 0.84f, matFdeTan);
                    b.TubeZ("WeldRing1", new Vector3(0f, 0f, addedLength * 0.35f), 0.036f * scale, 0.008f * scale, matAnodizedBlack);
                    b.TubeZ("WeldRing2", new Vector3(0f, 0f, addedLength * 0.72f), 0.036f * scale, 0.008f * scale, matAnodizedBlack);
                    BuildHollowCircularRing(b, "EndCapHollow", new Vector3(0f, 0f, addedLength - 0.004f * scale), 0.006f * scale, 0.010f * scale, 0.012f * scale, matGunmetal);
                    BuildHollowCircularRing(b, "InnerBaffle", new Vector3(0f, 0f, addedLength - 0.016f * scale), 0.0055f * scale, 0.008f * scale, 0.006f * scale, matSteel);
                    break;

                case MuzzleType.Suppressor_Heavy:
                    addedLength = 0.225f * scale;
                    b.TubeZ("BaseMount", new Vector3(0f, 0f, 0.015f * scale), 0.042f * scale, 0.032f * scale, matGunmetal);
                    b.TubeZ("MainCan", new Vector3(0f, 0f, addedLength * 0.52f), 0.041f * scale, addedLength * 0.86f, matOlive);
                    for (int i = 0; i < 4; i++)
                    {
                        b.TubeZ("Band" + i, new Vector3(0f, 0f, (0.048f + i * 0.044f) * scale), 0.0435f * scale, 0.010f * scale, matAnodizedBlack);
                    }
                    BuildHollowCircularRing(b, "TipHollow", new Vector3(0f, 0f, addedLength - 0.004f * scale), 0.0065f * scale, 0.0115f * scale, 0.014f * scale, matSteel);
                    BuildHollowCircularRing(b, "TipBaffle", new Vector3(0f, 0f, addedLength - 0.018f * scale), 0.0060f * scale, 0.009f * scale, 0.006f * scale, matGunmetal);
                    break;

                case MuzzleType.Compensator_DTK:
                    addedLength = 0.068f * scale;
                    b.TubeZ("Nut", new Vector3(0f, 0f, 0.010f * scale), 0.026f * scale, 0.020f * scale, matGunmetal);
                    b.Box("BaffleRear", new Vector3(0f, 0f, 0.026f * scale), new Vector3(0.028f * scale, 0.024f * scale, 0.010f * scale), matAnodizedBlack);
                    b.Box("BaffleMid", new Vector3(0f, 0f, 0.045f * scale), new Vector3(0.028f * scale, 0.024f * scale, 0.010f * scale), matAnodizedBlack);
                    b.Box("BaffleFront", new Vector3(0f, 0f, 0.063f * scale), new Vector3(0.028f * scale, 0.024f * scale, 0.010f * scale), matAnodizedBlack);
                    b.Box("TopSpine", new Vector3(0f, 0.010f * scale, 0.044f * scale), new Vector3(0.014f * scale, 0.005f * scale, 0.046f * scale), matAnodizedBlack);
                    b.Box("BotSpine", new Vector3(0f, -0.010f * scale, 0.044f * scale), new Vector3(0.014f * scale, 0.005f * scale, 0.046f * scale), matAnodizedBlack);
                    b.TubeZ("Core", new Vector3(0f, 0f, 0.036f * scale), 0.017f * scale, 0.058f * scale, matSteel);
                    break;

                case MuzzleType.FlashHider:
                    addedLength = 0.055f * scale;
                    b.TubeZ("Base", new Vector3(0f, 0f, 0.012f * scale), 0.023f * scale, 0.024f * scale, matAnodizedBlack);
                    for (int i = 0; i < 4; i++)
                    {
                        float ang = (45f + i * 90f) * 0.017453292f;
                        b.Box("Prong" + i, new Vector3(Mathf.Cos(ang) * 0.0085f * scale, Mathf.Sin(ang) * 0.0085f * scale, 0.038f * scale),
                            new Vector3(0.0045f * scale, 0.0045f * scale, 0.032f * scale), matGunmetal);
                    }
                    break;
            }

            return root;
        }

        public static GameObject BuildLaserUnit(Transform parent, LaserType type, Vector3 railPos, out Transform emitterPoint)
        {
            EnsureAssets();
            emitterPoint = null;
            if (type == LaserType.None) return null;

            GameObject root = new GameObject("ModLaser_" + type);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = railPos;
            root.transform.localRotation = Quaternion.identity;

            var b = new PartBuilder(root.transform);
            Material bodyMat = type == LaserType.Red_PEQ15 ? matFdeTan : matAnodizedBlack;
            // Clamp hugs rail at X=0; compact PEQ-15 / Perst-4 housing extends cleanly outward (+X)
            b.Box("Clamp", new Vector3(0.002f, 0f, 0f), new Vector3(0.007f, 0.013f, 0.042f), matGunmetal);
            b.Box("PEQBody", new Vector3(0.013f, 0f, 0f), new Vector3(0.022f, 0.016f, 0.066f), bodyMat);
            b.Box("TopFireButton", new Vector3(0.013f, 0.009f, -0.005f), new Vector3(0.012f, 0.0025f, 0.020f), matAnodizedBlack);
            b.TubeY("ModeSelector", new Vector3(0.013f, 0.010f, -0.020f), 0.010f, 0.004f, matGunmetal);
            b.TubeZ("EmitterBezel", new Vector3(0.018f, 0.0015f, 0.035f), 0.009f, 0.008f, matGunmetal);
            b.TubeZ("IlluminatorBezel", new Vector3(0.008f, 0.0015f, 0.035f), 0.008f, 0.008f, matGunmetal);

            Material ledMat = type == LaserType.Green_Perst4 ? matGlowGreen : matGlowRed;
            b.Box("StatusLed", new Vector3(0.019f, 0.009f, -0.026f), new Vector3(0.003f, 0.002f, 0.003f), ledMat, sharp: true);

            GameObject em = new GameObject("LaserEmitter");
            em.transform.SetParent(root.transform, false);
            em.transform.localPosition = new Vector3(0.018f, 0.0015f, 0.041f);
            emitterPoint = em.transform;
            return root;
        }

        public static GameObject BuildFlashlightUnit(Transform parent, FlashlightType type, Vector3 railPos, out Transform lensPoint)
        {
            EnsureAssets();
            lensPoint = null;
            if (type == FlashlightType.None) return null;

            GameObject root = new GameObject("ModFlashlight_" + type);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = railPos;
            root.transform.localRotation = Quaternion.identity;

            var b = new PartBuilder(root.transform);
            bool big = type == FlashlightType.HighPower_Flood;
            // Realistic SureFire Scout Mini (18mm) & Tactical Floodlight (24mm) proportions — never oversized
            float d = big ? 0.021f : 0.016f;
            float len = big ? 0.094f : 0.076f;
            float ox = -(d * 0.56f + 0.003f);

            b.Box("Mount", new Vector3(-0.002f, 0f, -0.008f), new Vector3(0.008f, 0.011f, 0.036f), matGunmetal);
            b.TubeZ("Body", new Vector3(ox, 0f, 0f), d * 0.85f, len * 0.72f, matAnodizedBlack);
            b.TubeZ("CoolingRib1", new Vector3(ox, 0f, len * 0.22f), d * 1.00f, 0.005f, matGunmetal);
            b.TubeZ("CoolingRib2", new Vector3(ox, 0f, len * 0.28f), d * 1.06f, 0.005f, matGunmetal);
            b.TubeZ("HeadBezel", new Vector3(ox, 0f, len * 0.38f), d * 1.15f, len * 0.25f, matGunmetal);
            b.TubeZ("TailCap", new Vector3(ox, 0f, -len * 0.38f), d * 0.90f, 0.014f, matGunmetal);
            b.TubeZ("Lens", new Vector3(ox, 0f, len * 0.505f), d * 0.90f, 0.003f, matGlowLamp);

            GameObject lp = new GameObject("FlashlightOrigin");
            lp.transform.SetParent(root.transform, false);
            lp.transform.localPosition = new Vector3(ox, 0f, len * 0.53f);
            lensPoint = lp.transform;
            return root;
        }

        public static GameObject BuildGripUnit(Transform parent, GripType type, Vector3 underPos)
        {
            EnsureAssets();
            if (type == GripType.None) return null;

            GameObject root = new GameObject("ModGrip_" + type);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = underPos;
            root.transform.localRotation = Quaternion.identity;

            var b = new PartBuilder(root.transform);
            switch (type)
            {
                case GripType.Vertical_Grip:
                    b.Box("RailClamp", new Vector3(0f, -0.003f, 0f), new Vector3(0.023f, 0.010f, 0.040f), matGunmetal);
                    b.TubeY("Handle", new Vector3(0f, -0.044f, 0f), 0.022f, 0.078f, matAnodizedBlack);
                    for (int r = 0; r < 4; r++)
                    {
                        b.TubeY("GripRib" + r, new Vector3(0f, -0.020f - r * 0.015f, 0f), 0.024f, 0.0055f, matAnodizedBlack);
                    }
                    b.TubeY("Cap", new Vector3(0f, -0.085f, 0f), 0.0235f, 0.008f, matGunmetal);
                    break;

                case GripType.Angled_AFG:
                    b.Box("RailClamp", new Vector3(0f, -0.003f, 0f), new Vector3(0.025f, 0.010f, 0.098f), matFdeTan);
                    b.Box("AngledBody", new Vector3(0f, -0.020f, 0.007f), new Vector3(0.024f, 0.022f, 0.076f), matFdeTan, new Vector3(-22f, 0f, 0f));
                    b.Box("FingerShelf", new Vector3(0f, -0.017f, 0.020f), new Vector3(0.026f, 0.008f, 0.010f), matAnodizedBlack, new Vector3(-10f, 0f, 0f));
                    b.Box("FrontStop", new Vector3(0f, -0.025f, 0.043f), new Vector3(0.024f, 0.028f, 0.012f), matAnodizedBlack);
                    break;

                case GripType.Bipod:
                    b.Box("Pivot", new Vector3(0f, -0.007f, 0.030f), new Vector3(0.032f, 0.015f, 0.038f), matGunmetal);
                    b.TubeZ("SpringL", new Vector3(-0.013f, -0.012f, 0.004f), 0.006f, 0.034f, matSteel);
                    b.TubeZ("SpringR", new Vector3(0.013f, -0.012f, 0.004f), 0.006f, 0.034f, matSteel);
                    b.TubeZ("LegL", new Vector3(-0.018f, -0.018f, -0.030f), 0.010f, 0.130f, matAnodizedBlack);
                    b.TubeZ("LegR", new Vector3(0.018f, -0.018f, -0.030f), 0.010f, 0.130f, matAnodizedBlack);
                    b.TubeZ("FootL", new Vector3(-0.018f, -0.018f, -0.098f), 0.015f, 0.014f, matSteel);
                    b.TubeZ("FootR", new Vector3(0.018f, -0.018f, -0.098f), 0.015f, 0.014f, matSteel);
                    break;
            }

            return root;
        }

        public static GameObject BuildBarrelUnit(Transform parent, BarrelType type, Vector3 muzzlePos, bool isPistol, out float addedLength)
        {
            EnsureAssets();
            addedLength = 0f;
            if (type == BarrelType.Stock) return null;

            GameObject root = new GameObject("ModBarrel_" + type);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = muzzlePos;
            root.transform.localRotation = Quaternion.identity;

            var b = new PartBuilder(root.transform);
            float sc = isPistol ? 0.65f : 1.0f;

            switch (type)
            {
                case BarrelType.Short_CQB:
                    // Compact CQB gas block + short fluted shroud right at muzzle collar
                    b.TubeZ("CqbCollar", new Vector3(0f, 0f, -0.035f * sc), 0.025f * sc, 0.068f * sc, matGunmetal);
                    b.Box("GasBlock", new Vector3(0f, 0.011f * sc, -0.045f * sc), new Vector3(0.018f * sc, 0.020f * sc, 0.026f * sc), matAnodizedBlack);
                    b.TubeZ("ThreadProtector", new Vector3(0f, 0f, 0.004f * sc), 0.020f * sc, 0.014f * sc, matSteel);
                    break;

                case BarrelType.Heavy_Long:
                    addedLength = 0.092f * sc;
                    b.TubeZ("HeavyCollar", new Vector3(0f, 0f, -0.020f * sc), 0.024f * sc, 0.045f * sc, matAnodizedBlack);
                    b.TubeZ("LongTube", new Vector3(0f, 0f, addedLength * 0.48f), 0.0215f * sc, addedLength + 0.015f * sc, matGunmetal);
                    b.TubeZ("HarmonicRing", new Vector3(0f, 0f, addedLength * 0.72f), 0.0245f * sc, 0.012f * sc, matSteel);
                    b.TubeZ("Crown", new Vector3(0f, 0f, addedLength), 0.0195f * sc, 0.010f * sc, matSteel);
                    break;

                case BarrelType.Fluted_Match:
                    addedLength = 0.048f * sc;
                    b.TubeZ("MatchBase", new Vector3(0f, 0f, -0.022f * sc), 0.022f * sc, 0.055f * sc, matSteel);
                    b.TubeZ("MatchExt", new Vector3(0f, 0f, addedLength * 0.50f), 0.0195f * sc, addedLength + 0.010f * sc, matSteel);
                    for (int i = 0; i < 4; i++)
                    {
                        float ang = i * 90f * 0.017453292f;
                        b.Box("FluteRib" + i, new Vector3(Mathf.Cos(ang) * 0.0095f * sc, Mathf.Sin(ang) * 0.0095f * sc, addedLength * 0.35f),
                            new Vector3(0.003f * sc, 0.003f * sc, (addedLength + 0.02f) * 0.85f), matAnodizedBlack);
                    }
                    break;
            }

            return root;
        }

        public static GameObject BuildStockUnit(Transform parent, StockType type, Vector3 stockAnchor)
        {
            EnsureAssets();
            if (type == StockType.Stock) return null;

            GameObject root = new GameObject("ModStock_" + type);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = stockAnchor;
            root.transform.localRotation = Quaternion.identity;

            var b = new PartBuilder(root.transform);
            switch (type)
            {
                case StockType.Skeleton_Folded:
                    b.Box("HingeBlock", new Vector3(0f, 0.005f, 0.02f), new Vector3(0.036f, 0.044f, 0.024f), matGunmetal);
                    b.Box("TopStrut", new Vector3(0f, 0.020f, -0.055f), new Vector3(0.016f, 0.014f, 0.145f), matAnodizedBlack);
                    b.Box("BotStrut", new Vector3(0f, -0.024f, -0.058f), new Vector3(0.014f, 0.012f, 0.140f), matAnodizedBlack, new Vector3(-8f, 0f, 0f));
                    b.Box("MinimalButtpad", new Vector3(0f, -0.004f, -0.128f), new Vector3(0.026f, 0.088f, 0.016f), matGunmetal);
                    break;

                case StockType.Tactical_Buffer:
                    b.TubeZ("BufferTube", new Vector3(0f, 0.012f, -0.045f), 0.032f, 0.145f, matGunmetal);
                    b.Box("StockBody", new Vector3(0f, -0.005f, -0.072f), new Vector3(0.040f, 0.072f, 0.115f), matFdeTan);
                    b.Box("CheekSaddle", new Vector3(0f, 0.030f, -0.068f), new Vector3(0.044f, 0.016f, 0.095f), matAnodizedBlack);
                    b.Box("RecoilPad", new Vector3(0f, -0.008f, -0.132f), new Vector3(0.042f, 0.112f, 0.022f), matAnodizedBlack);
                    break;

                case StockType.Sniper_CheekRest:
                    b.Box("PrecisionFrame", new Vector3(0f, -0.006f, -0.065f), new Vector3(0.040f, 0.084f, 0.142f), matOlive);
                    b.Box("CheekRiser", new Vector3(0f, 0.044f, -0.052f), new Vector3(0.044f, 0.026f, 0.092f), matAnodizedBlack);
                    b.TubeY("RiserDial", new Vector3(0.022f, 0.016f, -0.052f), 0.016f, 0.012f, matSteel);
                    b.TubeY("MonoPod", new Vector3(0f, -0.058f, -0.105f), 0.016f, 0.036f, matSteel);
                    b.Box("HeavyPad", new Vector3(0f, -0.006f, -0.140f), new Vector3(0.044f, 0.120f, 0.026f), matAnodizedBlack);
                    break;
            }

            return root;
        }

        public static GameObject BuildHandguardUnit(Transform parent, HandguardType type, Vector3 handguardCenter)
        {
            EnsureAssets();
            if (type == HandguardType.Stock) return null;

            GameObject root = new GameObject("ModHandguard_" + type);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = handguardCenter;
            root.transform.localRotation = Quaternion.identity;

            var b = new PartBuilder(root.transform);
            switch (type)
            {
                case HandguardType.Lightweight_MLOK:
                    b.Box("MLokShellL", new Vector3(-0.024f, 0f, 0f), new Vector3(0.006f, 0.036f, 0.165f), matAnodizedBlack);
                    b.Box("MLokShellR", new Vector3(0.024f, 0f, 0f), new Vector3(0.006f, 0.036f, 0.165f), matAnodizedBlack);
                    b.Box("TopRail", new Vector3(0f, 0.022f, 0f), new Vector3(0.022f, 0.007f, 0.168f), matGunmetal);
                    for (int i = -2; i <= 2; i++)
                    {
                        b.Box("SlotL" + i, new Vector3(-0.0275f, 0f, i * 0.030f), new Vector3(0.002f, 0.008f, 0.018f), matSteel);
                        b.Box("SlotR" + i, new Vector3(0.0275f, 0f, i * 0.030f), new Vector3(0.002f, 0.008f, 0.018f), matSteel);
                    }
                    break;

                case HandguardType.Tactical_QuadRail:
                    b.Box("RailTop", new Vector3(0f, 0.024f, 0f), new Vector3(0.024f, 0.009f, 0.178f), matFdeTan);
                    b.Box("RailBot", new Vector3(0f, -0.024f, 0f), new Vector3(0.024f, 0.009f, 0.178f), matFdeTan);
                    b.Box("RailL", new Vector3(-0.026f, 0f, 0f), new Vector3(0.009f, 0.026f, 0.178f), matFdeTan);
                    b.Box("RailR", new Vector3(0.026f, 0f, 0f), new Vector3(0.009f, 0.026f, 0.178f), matFdeTan);
                    b.Box("ClampRing", new Vector3(0f, 0f, -0.082f), new Vector3(0.056f, 0.052f, 0.018f), matAnodizedBlack);
                    break;

                case HandguardType.Carbon_FreeFloat:
                    b.TubeZ("CarbonTube", new Vector3(0f, 0f, 0.010f), 0.048f, 0.188f, matGunmetal);
                    b.TubeZ("RearLock", new Vector3(0f, 0f, -0.082f), 0.052f, 0.020f, matSteel);
                    b.Box("TopMiniRail", new Vector3(0f, 0.025f, 0.055f), new Vector3(0.020f, 0.006f, 0.072f), matAnodizedBlack);
                    break;
            }

            return root;
        }

        /// <summary>
        /// Standalone 3D magazine/ammo box mesh used for Gunsmith 3D thumbnail previews.
        /// </summary>
        public static GameObject BuildMagazinePreviewMesh(Transform parent, MagAmmoType type)
        {
            EnsureAssets();
            GameObject root = new GameObject("PreviewMag_" + type);
            root.transform.SetParent(parent, false);
            var b = new PartBuilder(root.transform);

            Material bodyMat = type == MagAmmoType.ExtendedMag ? matFdeTan
                : (type == MagAmmoType.Subsonic_Stealth ? matOlive : matAnodizedBlack);
            float h = type == MagAmmoType.ExtendedMag ? 0.165f : 0.118f;
            b.Box("MagBody", new Vector3(0f, 0f, 0f), new Vector3(0.026f, h, 0.062f), bodyMat, new Vector3(10f, 0f, 0f));
            b.Box("FloorPlate", new Vector3(0f, -h * 0.52f, -0.010f), new Vector3(0.030f, 0.012f, 0.068f), matGunmetal, new Vector3(10f, 0f, 0f));
            b.Box("FeedLips", new Vector3(0f, h * 0.50f, 0.008f), new Vector3(0.022f, 0.014f, 0.056f), matSteel);

            if (type == MagAmmoType.Tracers_Red || type == MagAmmoType.Tracers_Green)
            {
                Material tipMat = type == MagAmmoType.Tracers_Red ? matGlowRed : matGlowGreen;
                b.Box("TracerBand", new Vector3(0f, -h * 0.18f, 0f), new Vector3(0.029f, 0.014f, 0.065f), tipMat, new Vector3(10f, 0f, 0f));
            }
            else if (type == MagAmmoType.Subsonic_Stealth)
            {
                b.Box("SubsonicBand", new Vector3(0f, -h * 0.18f, 0f), new Vector3(0.029f, 0.012f, 0.065f), matSteel, new Vector3(10f, 0f, 0f));
            }

            return root;
        }
    }
}
