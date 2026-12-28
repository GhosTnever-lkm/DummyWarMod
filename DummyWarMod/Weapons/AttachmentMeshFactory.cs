using System;
using System.Collections.Generic;
using CombatSandbox;
using UnityEngine;
using UnityEngine.Rendering;
using DummyWarMod.Simulation;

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
        private static Material matTitaniumCollar;
        private static Material matWarmGraphite;
        private static Material matGlassBlue;
        private static Material matGlassThermal;
        private static Material matGlassNvg;
        private static Material matGlowRed;
        private static Material matGlowGreen;
        private static Material matGlowLamp;
        private static Material matGlowBlue;
        private static Material matGlowAmber;
        private static Material matGlowViolet;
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
        private static readonly Dictionary<Color32, Material> studioEyepieceMatCache = new Dictionary<Color32, Material>(4);

        private static Texture2D texAnodized;
        private static Texture2D texPolymer;
        private static Texture2D texRedDot;
        private static Texture2D texEotech;
        private static Texture2D texOkp7;
        private static Texture2D texRmr;
        private static Texture2D texScopeLpvo;
        private static Texture2D texScopeAcog;
        private static Texture2D texScopePso1;
        private static Texture2D texScopeMilDot;
        private static Texture2D texScopeThermal;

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

        private static void DestroyObj(UnityEngine.Object obj)
        {
            if (obj != null) UnityEngine.Object.Destroy(obj);
        }

        /// <summary>
        /// Releases procedural cached textures, materials, reticle/ring caches, and non-builtin meshes.
        /// Call only on full reset/unload when no active attachment renderers use them.
        /// </summary>
        public static void ClearCaches()
        {
            if (softBoxMesh != null && softBoxMesh != sharpCubeMesh) UnityEngine.Object.Destroy(softBoxMesh);
            softBoxMesh = null;
            sharpCubeMesh = null; // builtin Cube.fbx
            cylMesh = null;       // builtin Cylinder.fbx
            quadMesh = null;      // builtin Quad.fbx
            DestroyObj(discMesh); discMesh = null;

            foreach (var kv in hollowRingMeshCache) DestroyObj(kv.Value);
            hollowRingMeshCache.Clear();

            DestroyObj(texAnodized); texAnodized = null;
            DestroyObj(texPolymer); texPolymer = null;
            DestroyObj(texRedDot); texRedDot = null;
            DestroyObj(texEotech); texEotech = null;
            DestroyObj(texOkp7); texOkp7 = null;
            DestroyObj(texRmr); texRmr = null;
            DestroyObj(texScopeLpvo); texScopeLpvo = null;
            DestroyObj(texScopeAcog); texScopeAcog = null;
            DestroyObj(texScopePso1); texScopePso1 = null;
            DestroyObj(texScopeMilDot); texScopeMilDot = null;
            DestroyObj(texScopeThermal); texScopeThermal = null;

            DestroyObj(matAnodizedBlack); matAnodizedBlack = null;
            DestroyObj(matGunmetal); matGunmetal = null;
            DestroyObj(matFdeTan); matFdeTan = null;
            DestroyObj(matOlive); matOlive = null;
            DestroyObj(matSteel); matSteel = null;
            DestroyObj(matGlassBlue); matGlassBlue = null;
            DestroyObj(matGlassThermal); matGlassThermal = null;
            DestroyObj(matGlassNvg); matGlassNvg = null;
            DestroyObj(matGlowRed); matGlowRed = null;
            DestroyObj(matGlowGreen); matGlowGreen = null;
            DestroyObj(matGlowLamp); matGlowLamp = null;
            DestroyObj(matGlowBlue); matGlowBlue = null;
            DestroyObj(matGlowAmber); matGlowAmber = null;
            DestroyObj(matGlowViolet); matGlowViolet = null;
            spriteShader = null;

            foreach (var kv in reticleMatCache) DestroyObj(kv.Value);
            reticleMatCache.Clear();
            foreach (var kv in studioEyepieceMatCache) DestroyObj(kv.Value);
            studioEyepieceMatCache.Clear();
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

            // Distinct Linear-ColorSpace material separation palette so attachments never crush or merge into dark receivers
            matAnodizedBlack = MakeStd(std, new Color(0.20f, 0.21f, 0.23f), 0.38f, 0.44f, texAnodized);
            matGunmetal = MakeStd(std, new Color(0.25f, 0.265f, 0.28f), 0.48f, 0.44f, texAnodized);
            matFdeTan = MakeStd(std, new Color(0.56f, 0.46f, 0.33f), 0.08f, 0.28f, texPolymer);
            matOlive = MakeStd(std, new Color(0.33f, 0.39f, 0.27f), 0.10f, 0.28f, texPolymer);
            matSteel = MakeStd(std, new Color(0.34f, 0.35f, 0.36f), 0.54f, 0.48f, texAnodized);
            matTitaniumCollar = MakeStd(std, new Color(0.39f, 0.40f, 0.41f), 0.65f, 0.51f, texAnodized);
            matWarmGraphite = MakeStd(std, new Color(0.235f, 0.23f, 0.21f), 0.42f, 0.38f, texAnodized);

            // CRITICAL: NEVER use Standard+_ALPHABLEND_ON for optic glass! Sprites/Default stays 100% crystal-clear!
            matGlassBlue = new Material(sprite)
            {
                color = new Color(0.32f, 0.78f, 1.0f, 0.032f),
                renderQueue = 3050,
                hideFlags = HideFlags.HideAndDontSave
            };
            matGlassThermal = MakeStd(std, new Color(0.24f, 0.18f, 0.28f), 0.92f, 0.88f, null);
            matGlassNvg = MakeStd(std, new Color(0.10f, 0.32f, 0.16f), 0.86f, 0.86f, null);

            matGlowRed = new Material(sprite) { color = new Color(1f, 0.15f, 0.08f, 0.95f), hideFlags = HideFlags.HideAndDontSave };
            matGlowGreen = new Material(sprite) { color = new Color(0.18f, 1f, 0.32f, 0.95f), hideFlags = HideFlags.HideAndDontSave };
            matGlowLamp = new Material(sprite) { color = new Color(1f, 0.96f, 0.85f, 0.95f), hideFlags = HideFlags.HideAndDontSave };
            matGlowBlue = new Material(sprite) { color = new Color(0.22f, 0.50f, 1f, 0.95f), hideFlags = HideFlags.HideAndDontSave };
            matGlowAmber = new Material(sprite) { color = new Color(1f, 0.64f, 0.12f, 0.95f), hideFlags = HideFlags.HideAndDontSave };
            matGlowViolet = new Material(sprite) { color = new Color(0.62f, 0.26f, 1f, 0.95f), hideFlags = HideFlags.HideAndDontSave };

            texRedDot = CreateReticleTexture(128, 0);
            texEotech = CreateReticleTexture(128, 1);
            texOkp7 = CreateReticleTexture(128, 2);
            texRmr = CreateReticleTexture(128, 3);
            texScopeLpvo = CreateOpticalCrosshairTexture(256, 0);
            texScopeAcog = CreateOpticalCrosshairTexture(256, 1);
            texScopePso1 = CreateOpticalCrosshairTexture(256, 2);
            texScopeMilDot = CreateOpticalCrosshairTexture(256, 3);
            texScopeThermal = CreateOpticalCrosshairTexture(256, 4);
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
            return mat == matGlowRed || mat == matGlowGreen || mat == matGlowLamp
                || mat == matGlowBlue || mat == matGlowAmber || mat == matGlowViolet;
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
                        float chevDist = Mathf.Abs(dy + ax * 0.85f + 0.135f);
                        float chevMask = (1f - SmoothEdge(0.37f, 0.415f, ax)) * (1f - SmoothEdge(-0.005f, 0.018f, dy));
                        float chev = (1f - SmoothEdge(0.020f, 0.048f, chevDist)) * chevMask;
                        float wings = (1f - SmoothEdge(0.016f, 0.034f, ay))
                            * SmoothEdge(0.49f, 0.515f, ax)
                            * (1f - SmoothEdge(0.765f, 0.79f, ax)) * 0.90f;
                        a = Mathf.Max(dot, Mathf.Max(chev * 0.80f, wings));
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

        // Original art built by ModelArt/attachments.py: authored in millimetres around the mount point, so no fitting is needed.
        // The primitive housings below stay as the fallback when an asset file is missing.
        private static bool TryAttachArt(Transform root, string slot, object type, float scale = 1f)
        {
            return ExternalWeaponMeshLoader.TryAttachExternalAttachment(root, "att_dw_" + slot + "_" + type.ToString().ToLowerInvariant(),
                Vector3.zero, scale, ExternalWeaponMeshLoader.AttachmentMountMode.Raw);
        }

        internal static Vector3 ReflexCenter(Transform housing, OpticSpec spec)
        {
            // Imported windows, procedural housings and OBJ overrides have different pivots.
            // The actual rendered reticle is the sole reference for both ADS cameras.
            Transform dot = housing.Find("Reticle") ?? housing.Find("RedDot") ?? housing.Find("RmrDot")
                ?? housing.Find("HoloReticle") ?? housing.Find("OkpChevron");
            return dot != null ? dot.localPosition : new Vector3(0f, spec.SightRiseY, 0.005f);
        }

        internal static void BuildPistolShoe(Transform parent, WeaponMountLayout fit)
        {
            EnsureAssets();
            var b = new PartBuilder(parent);
            Vector3 center = (fit.Right + fit.Left) * 0.5f;
            b.Box("DustCoverShoe", center + new Vector3(0f, 0.005f, 0f), new Vector3(0.013f, 0.010f, 0.042f), matGunmetal);
            b.TubeX("ShoeLatch", center + new Vector3(0f, 0.003f, -0.015f), 0.004f, 0.016f, matAnodizedBlack);
        }

        internal static void BuildUnderbarrel(Transform parent, Vector3 seat, List<Material> materials)
        {
            EnsureAssets();
            if (ExternalWeaponMeshLoader.TryAttachExternalAttachment(parent, "att_dw_grip_gp25", seat)) return;
            var b = new PartBuilder(parent);
            b.Box("UnderbarrelLatch", seat + new Vector3(0f, -0.004f, 0f), new Vector3(0.024f, 0.012f, 0.068f), matGunmetal);
            Vector3 center = seat + new Vector3(0f, -0.030f, 0.045f);
            if (ExternalWeaponMeshLoader.TryAttachGearModel(parent, "gear_gp25", center, Vector3.zero, 1f, materials) != null) return;
            BuildHollowCircularRing(b, "Gp25Tube", center, 0.018f, 0.005f, 0.19f, matAnodizedBlack);
            BuildHollowCircularRing(b, "Gp25Rim", center + new Vector3(0f, 0f, 0.090f), 0.018f, 0.007f, 0.009f, matSteel);
        }

        public static GameObject BuildOptic(Transform parent, OpticSpec spec, Vector3 railPos, bool preview = false)
        {
            EnsureAssets();
            if (spec.Type == OpticType.Stock) return null;

            GameObject root = new GameObject("ModOptic_" + spec.Type);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = railPos;
            root.transform.localRotation = Quaternion.identity;

            // A shallow dovetailed adapter bridges rounded receiver covers and sparse rail teeth.
            var adapter = new PartBuilder(root.transform);
            bool small = spec.Type == OpticType.IronTritium || spec.Type == OpticType.Trijicon_RMR;
            float span = small ? 0.036f : spec.IsReflex ? 0.051f : 0.081f;
            float centerZ = spec.Type == OpticType.IronTritium ? -0.020f : 0f;
            adapter.Box("ReceiverSaddle", new Vector3(0f, -0.001f, centerZ), new Vector3(0.021f, 0.006f, span), matAnodizedBlack);
            adapter.TubeX("CrossPin", new Vector3(0f, 0f, centerZ - span * 0.27f), 0.0038f, 0.024f, matSteel);
            if (spec.Type >= OpticType.Cobra && TryAttachArt(root.transform, "optic", spec.Type))
            {
                if (spec.IsReflex)
                {
                    var rb = new PartBuilder(root.transform);
                    bool wide = spec.Type == OpticType.Panorama;
                    float z = wide ? 0.014f : 0.024f;
                    rb.GlassQuad("LensGlass", new Vector3(0f, spec.SightRiseY, z + 0.003f), wide ? 0.0415f : 0.028f, wide ? 0.034f : 0.028f, matGlassBlue);
                    rb.ReticleQuad("Reticle", new Vector3(0f, spec.SightRiseY, z), wide ? 0.026f : 0.024f, GetReflexTex(spec.Type), spec.ReticleColor);
                }
                return root;
            }
            if (TryAttachMwpOptic(root.transform, spec.Type)) return root;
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
            // Note: MicroT2_RedDot and Trijicon_RMR use our sleek hollow procedural housings (att_reddot.dwmesh has solid end-caps that block sight-through).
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
                    // The rail pivot and the visible centre are not interchangeable.
                    bool holo = spec.Type == OpticType.EOTech_Holo;
                    float z = holo ? 0.017f : 0.026f;
                    float eye = preview ? ReflexWindow.PreviewDistance : spec.EyeRelief - z;
                    float y = ReflexWindow.CenterHeight(holo, eye);
                    rb.ReticleQuad("Reticle", new Vector3(holo ? 0f : -0.000045f, y, z),
                        holo ? 0.021f : 0.015f, GetReflexTex(spec.Type), spec.ReticleColor);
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
                    b.Box("RearCrossbar", new Vector3(0f, 0.0115f, -0.02f), new Vector3(0.019f, 0.004f, 0.012f), matSteel);
                    b.Box("RearLeft", new Vector3(-0.007f, 0.017f, -0.02f), new Vector3(0.0055f, 0.014f, 0.010f), matGunmetal);
                    b.Box("RearRight", new Vector3(0.007f, 0.017f, -0.02f), new Vector3(0.0055f, 0.014f, 0.010f), matGunmetal);
                    b.TubeX("WindageScrew", new Vector3(0.0115f, 0.012f, -0.02f), 0.0048f, 0.004f, matSteel);
                    b.Box("TritiumL", new Vector3(-0.0052f, 0.0185f, -0.0252f), new Vector3(0.0014f, 0.0014f, 0.0012f), matGlowGreen, sharp: true);
                    b.Box("TritiumR", new Vector3(0.0052f, 0.0185f, -0.0252f), new Vector3(0.0014f, 0.0014f, 0.0012f), matGlowGreen, sharp: true);
                    b.Box("FrontBlade", new Vector3(0f, 0.0145f, 0.062f), new Vector3(0.0018f, 0.0090f, 0.0030f), matAnodizedBlack);
                    b.Box("FrontTritium", new Vector3(0f, 0.0185f, 0.0600f), new Vector3(0.0015f, 0.0015f, 0.0012f), matGlowGreen, sharp: true);
                    break;

                case OpticType.HaloCompact:
                    b.Box("LowSaddle", new Vector3(0, 0.004f, 0), new Vector3(0.026f, 0.008f, 0.042f), matGunmetal);
                    b.QdClampDetails(new Vector3(0, 0.004f, 0), 0.026f, 0.038f);
                    b.Box("Bridge", new Vector3(0, 0.010f, 0), new Vector3(0.020f, 0.009f, 0.031f), matAnodizedBlack);
                    BuildHollowCircularRing(b, "Shell", new Vector3(0, cy, 0), 0.013f, 0.003f, 0.042f, matGunmetal);
                    for (int end = -1; end <= 1; end += 2)
                    {
                        BuildHollowCircularRing(b, "Lip" + end, new Vector3(0, cy, end * 0.021f), 0.013f, 0.004f, 0.007f, matAnodizedBlack);
                        b.TubeX("Button" + end, new Vector3(-0.016f, cy, end * 0.006f), 0.008f, 0.004f, matSteel);
                    }
                    b.TubeX("Cell", new Vector3(0.016f, cy, 0), 0.019f, 0.007f, matAnodizedBlack);
                    b.TubeX("CellCap", new Vector3(0.020f, cy, 0), 0.016f, 0.002f, matSteel);
                    b.GlassDisc("LensGlass", new Vector3(0, cy, 0.015f), 0.026f, matGlassBlue);
                    b.ReticleQuad("Reticle", new Vector3(0, cy, 0.005f), 0.022f, texEotech, spec.ReticleColor);
                    break;

                case OpticType.MicroT2_RedDot:
                    // Scalarworks/LRP skeletonized lower-1/3 riser + smooth 24-segment Aimpoint Micro T-2 hollow body + turret caps + red dot!
                    b.Box("RailClamp", new Vector3(0f, 0.004f, 0f), new Vector3(0.026f, 0.008f, 0.044f), matGunmetal);
                    b.QdClampDetails(new Vector3(0f, 0.004f, 0f), 0.026f, 0.040f);
                    b.Box("RiserRear", new Vector3(0f, 0.009f, -0.012f), new Vector3(0.016f, 0.005f, 0.010f), matAnodizedBlack, new Vector3(12f, 0f, 0f));
                    b.Box("RiserFront", new Vector3(0f, 0.009f, 0.012f), new Vector3(0.016f, 0.005f, 0.010f), matAnodizedBlack, new Vector3(-12f, 0f, 0f));
                    b.Box("RiserBridge", new Vector3(0f, 0.0108f, 0f), new Vector3(0.019f, 0.0034f, 0.032f), matSteel);
                    BuildHollowCircularRing(b, "Tube", new Vector3(0f, cy, 0f), 0.0175f, 0.0030f, 0.062f, matAnodizedBlack);
                    BuildHollowCircularRing(b, "FrontBezel", new Vector3(0f, cy, 0.029f), 0.0172f, 0.0036f, 0.006f, matGunmetal);
                    b.TubeY("TopTurret", new Vector3(0f, cy + 0.023f, 0.004f), 0.0115f, 0.007f, matGunmetal);
                    b.TubeY("TopTurretCap", new Vector3(0f, cy + 0.0265f, 0.004f), 0.0095f, 0.002f, matSteel);
                    b.TubeX("WindTurret", new Vector3(0.022f, cy + 0.002f, 0.004f), 0.0115f, 0.006f, matGunmetal);
                    b.TubeX("WindTurretCap", new Vector3(0.0252f, cy + 0.002f, 0.004f), 0.0095f, 0.002f, matSteel);
                    b.TubeX("RotarySwitch", new Vector3(0.021f, cy + 0.011f, -0.008f), 0.013f, 0.008f, matAnodizedBlack);
                    b.TubeX("RotaryCap", new Vector3(0.0252f, cy + 0.011f, -0.008f), 0.010f, 0.002f, matSteel);
                    b.Box("EmitterLed", new Vector3(0f, cy - 0.019f, -0.025f), new Vector3(0.004f, 0.0015f, 0.006f), matGlowRed, sharp: true);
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
                    // Sleek low-profile Trijicon RMR Type 2 with compact Picatinny base, hex screws & open window
                    b.Box("Base", new Vector3(0f, 0.0032f, 0f), new Vector3(0.022f, 0.0065f, 0.040f), matAnodizedBlack);
                    b.QdClampDetails(new Vector3(0f, 0.0032f, 0f), 0.022f, 0.032f);
                    b.Box("Deck", new Vector3(0f, 0.0095f, 0.001f), new Vector3(0.025f, 0.0075f, 0.028f), matAnodizedBlack);
                    b.TubeY("MountScrewL", new Vector3(-0.007f, 0.0136f, -0.004f), 0.0038f, 0.0016f, matSteel);
                    b.TubeY("MountScrewR", new Vector3(0.007f, 0.0136f, -0.004f), 0.0038f, 0.0016f, matSteel);
                    b.TubeY("ElevScrew", new Vector3(0f, 0.0131f, -0.009f), 0.0034f, 0.0015f, matSteel);
                    b.Box("SideL", new Vector3(-0.0115f, cy, 0.003f), new Vector3(0.0026f, 0.019f, 0.015f), matAnodizedBlack);
                    b.Box("SideR", new Vector3(0.0115f, cy, 0.003f), new Vector3(0.0026f, 0.019f, 0.015f), matAnodizedBlack);
                    b.Box("ArchTop", new Vector3(0f, cy + 0.0095f, 0.003f), new Vector3(0.025f, 0.0024f, 0.015f), matAnodizedBlack);
                    // Mirror the top lip at the same depth. The deck alone sits farther away.
                    b.Box("ArchBottom", new Vector3(0f, cy - 0.0095f, 0.003f), new Vector3(0.025f, 0.0024f, 0.015f), matAnodizedBlack);
                    b.Box("EmitterLed", new Vector3(0f, 0.0134f, -0.005f), new Vector3(0.0026f, 0.0008f, 0.0026f), matGlowRed, sharp: true);
                    b.GlassQuad("LensGlass", new Vector3(0f, cy, 0.005f), 0.020f, 0.016f, matGlassBlue);
                    b.ReticleQuad("RmrDot", new Vector3(0f, cy, 0.002f), 0.020f, texRmr, spec.ReticleColor);
                    break;

                case OpticType.ACOG_4x:
                    // Compact proportional Trijicon ACOG TA31: bright steel QD mount, warm graphite body, hollow eyepiece & red fiber tube
                    b.Box("Mount", new Vector3(0f, 0.010f, -0.004f), new Vector3(0.021f, 0.020f, 0.064f), matGunmetal);
                    b.QdClampDetails(new Vector3(0f, 0.0055f, -0.004f), 0.022f, 0.052f);
                    b.TubeX("ThumbScrewR", new Vector3(0.013f, 0.006f, 0.014f), 0.009f, 0.006f, matTitaniumCollar);
                    b.TubeX("ThumbScrewL", new Vector3(0.013f, 0.006f, -0.020f), 0.009f, 0.006f, matTitaniumCollar);
                    b.TubeZ("MainBody", new Vector3(0f, cy, 0.007f), 0.027f, 0.094f, matWarmGraphite);
                    b.TubeZ("ObjectiveBell", new Vector3(0f, cy, 0.052f), 0.033f, 0.034f, matWarmGraphite);
                    BuildHollowCircularRing(b, "ObjectiveRim", new Vector3(0f, cy, 0.068f), 0.0138f, 0.0032f, 0.006f, matTitaniumCollar);
                    BuildHollowCircularRing(b, "Eyepiece", new Vector3(0f, cy, -0.056f), spec.LensRadius * 1.04f, 0.0030f, 0.032f, matGunmetal);
                    // Raised optic bridge, captive light pipe and protective ears.
                    b.Box("Saddle", new Vector3(0f, cy - 0.013f, 0.004f), new Vector3(0.024f, 0.012f, 0.057f), matAnodizedBlack);
                    b.Box("FiberSeat", new Vector3(0f, cy + 0.013f, 0.023f), new Vector3(0.008f, 0.005f, 0.043f), matAnodizedBlack);
                    b.TubeZ("FiberStrip", new Vector3(0f, cy + 0.0155f, 0.023f), 0.0021f, 0.040f, matGlowRed);
                    b.TubeZ("ObjectiveBand", new Vector3(0f, cy, 0.039f), 0.035f, 0.008f, matAnodizedBlack);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        b.Box("Hood" + side, new Vector3(side * 0.012f, cy - 0.002f, 0.018f), new Vector3(0.004f, 0.015f, 0.038f), matGunmetal);
                        b.TubeX("Cap" + side, new Vector3(side * 0.014f, cy, 0.027f), 0.006f, 0.002f, matAnodizedBlack);
                    }
                    b.TubeY("TopTurret", new Vector3(0f, cy + 0.018f, -0.010f), 0.0115f, 0.009f, matGunmetal);
                    b.TubeY("TopTurretCap", new Vector3(0f, cy + 0.0225f, -0.010f), 0.0095f, 0.002f, matTitaniumCollar);
                    b.TubeX("WindTurret", new Vector3(0.017f, cy, -0.010f), 0.0115f, 0.009f, matGunmetal);
                    b.TubeX("WindTurretCap", new Vector3(0.0218f, cy, -0.010f), 0.0095f, 0.002f, matTitaniumCollar);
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

                        // Geissele/Badger cantilever dual-ring mount with hollow clamping rings & hex bolts!
                        b.Box("RailBase", new Vector3(0f, 0.0055f, 0.004f), new Vector3(0.021f, 0.011f, 0.102f), matGunmetal);
                        b.QdClampDetails(new Vector3(0f, 0.005f, 0.004f), 0.022f, 0.082f);
                        b.Box("RingRearPost", new Vector3(0f, cy * 0.50f, -0.034f), new Vector3(0.018f, cy, 0.015f), matGunmetal, new Vector3(-8f, 0f, 0f));
                        b.Box("RingFrontPost", new Vector3(0f, cy * 0.50f, 0.042f), new Vector3(0.018f, cy, 0.015f), matGunmetal, new Vector3(-8f, 0f, 0f));
                        BuildHollowCircularRing(b, "RingRear", new Vector3(0f, cy, -0.036f), 0.0130f, 0.0036f, 0.018f, matGunmetal);
                        BuildHollowCircularRing(b, "RingFront", new Vector3(0f, cy, 0.042f), 0.0130f, 0.0036f, 0.018f, matGunmetal);
                        // Ring clamp ears & steel bolts
                        b.Box("RingRearEarL", new Vector3(-0.0175f, cy, -0.036f), new Vector3(0.0045f, 0.007f, 0.016f), matSteel);
                        b.Box("RingRearEarR", new Vector3(0.0175f, cy, -0.036f), new Vector3(0.0045f, 0.007f, 0.016f), matSteel);
                        b.Box("RingFrontEarL", new Vector3(-0.0175f, cy, 0.042f), new Vector3(0.0045f, 0.007f, 0.016f), matSteel);
                        b.Box("RingFrontEarR", new Vector3(0.0175f, cy, 0.042f), new Vector3(0.0045f, 0.007f, 0.016f), matSteel);

                        float solidRearEnd = rearZ + 0.025f;
                        float solidFrontEnd = len * 0.36f;
                        float solidLen = Mathf.Max(0.07f, solidFrontEnd - solidRearEnd);
                        b.TubeZ("MainTube", new Vector3(0f, cy, (solidRearEnd + solidFrontEnd) * 0.5f), 0.025f, solidLen, bodyMat);
                        b.Box("TurretSaddle", new Vector3(0f, cy, 0.004f), new Vector3(0.030f, 0.030f, 0.028f), bodyMat);
                        BuildHollowCircularRing(b, "Eyepiece", new Vector3(0f, cy, rearZ + 0.011f), spec.LensRadius * 1.04f, 0.0030f, 0.038f, bodyMat);
                        b.TubeZ("MagRing", new Vector3(0f, cy, solidRearEnd + 0.013f), 0.033f, 0.014f, matAnodizedBlack);
                        b.Box("ThrowLever", new Vector3(-0.017f, cy + 0.012f, solidRearEnd + 0.013f), new Vector3(0.013f, 0.004f, 0.005f), matSteel, new Vector3(0f, 0f, -38f));
                        b.TubeZ("ObjectiveBell", new Vector3(0f, cy, len * 0.36f), objD, len * 0.28f, bodyMat);
                        BuildHollowCircularRing(b, "ObjectiveRim", new Vector3(0f, cy, len * 0.50f - 0.003f), objD * 0.44f, 0.0028f, 0.008f, matGunmetal);

                        b.TubeY("ElevTurret", new Vector3(0f, cy + 0.020f, 0.004f), 0.0155f, 0.014f, matGunmetal);
                        b.TubeY("ElevTurretCap", new Vector3(0f, cy + 0.0275f, 0.004f), 0.0130f, 0.0025f, matSteel);
                        b.TubeX("WindTurret", new Vector3(0.020f, cy, 0.004f), 0.0145f, 0.013f, matGunmetal);
                        b.TubeX("WindTurretCap", new Vector3(0.0270f, cy, 0.004f), 0.0120f, 0.0025f, matSteel);
                        b.TubeX("ParallaxTurret", new Vector3(-0.018f, cy, 0.004f), 0.0145f, 0.011f, matGunmetal);
                        b.TubeX("ParallaxCap", new Vector3(-0.0242f, cy, 0.004f), 0.0120f, 0.0025f, matSteel);
                    }
                    break;

                case OpticType.PSO1_4x:
                    b.Box("SideBracket", new Vector3(-0.012f, 0.013f, -0.012f), new Vector3(0.008f, 0.027f, 0.076f), matGunmetal);
                    b.Box("LockLever", new Vector3(-0.0175f, 0.009f, -0.022f), new Vector3(0.004f, 0.008f, 0.026f), matSteel);
                    b.Box("TopBracket", new Vector3(0f, 0.024f, -0.012f), new Vector3(0.021f, 0.008f, 0.064f), matGunmetal);
                    b.TubeZ("MainTube", new Vector3(0f, cy, 0.004f), 0.023f, 0.165f, matGunmetal);
                    BuildHollowCircularRing(b, "RubberEyeCup", new Vector3(0f, cy, -0.094f), spec.LensRadius * 1.04f, 0.0028f, 0.034f, matAnodizedBlack);
                    b.TubeZ("Sunshade", new Vector3(0f, cy, 0.090f), 0.028f, 0.038f, matGunmetal);
                    BuildHollowCircularRing(b, "SunshadeRim", new Vector3(0f, cy, 0.108f), 0.0120f, 0.0024f, 0.005f, matAnodizedBlack);
                    b.TubeY("ElevDrum", new Vector3(0f, cy + 0.016f, -0.006f), 0.0135f, 0.011f, matAnodizedBlack);
                    b.TubeY("ElevCap", new Vector3(0f, cy + 0.022f, -0.006f), 0.0110f, 0.002f, matSteel);
                    b.TubeX("WindDrum", new Vector3(0.016f, cy, -0.006f), 0.0125f, 0.010f, matAnodizedBlack);
                    b.TubeX("WindCap", new Vector3(0.0215f, cy, -0.006f), 0.0100f, 0.002f, matSteel);
                    b.TubeY("BatteryCap", new Vector3(-0.008f, cy - 0.014f, 0.016f), 0.0105f, 0.013f, matGunmetal);
                    b.Box("IllumLed", new Vector3(-0.013f, cy - 0.006f, 0.016f), new Vector3(0.0025f, 0.0025f, 0.0025f), matGlowRed, sharp: true);
                    break;

                case OpticType.FLIR_Thermal_2_8x:
                    b.Box("RailClamp", new Vector3(0f, 0.0055f, 0f), new Vector3(0.024f, 0.011f, 0.096f), matGunmetal);
                    b.QdClampDetails(new Vector3(0f, 0.005f, 0f), 0.024f, 0.076f);
                    b.Box("MountRiser", new Vector3(0f, 0.0155f, 0f), new Vector3(0.026f, 0.010f, 0.082f), matGunmetal);
                    b.Box("MainHousing", new Vector3(0f, cy, 0.002f), new Vector3(0.036f, 0.035f, 0.118f), matAnodizedBlack);
                    for (int f = 0; f < 3; f++)
                    {
                        b.Box("HeatFin" + f, new Vector3(-0.0185f, cy, 0.022f - f * 0.014f), new Vector3(0.003f, 0.024f, 0.006f), matGunmetal);
                    }
                    b.Box("SideBattery", new Vector3(0.021f, cy - 0.003f, -0.006f), new Vector3(0.011f, 0.026f, 0.064f), matGunmetal);
                    b.Box("BatteryLatch", new Vector3(0.0268f, cy - 0.003f, -0.032f), new Vector3(0.0025f, 0.010f, 0.012f), matSteel);
                    b.Box("ControlPad", new Vector3(0f, cy + 0.019f, -0.014f), new Vector3(0.025f, 0.005f, 0.042f), matGunmetal);
                    for (int btn = 0; btn < 3; btn++)
                    {
                        b.TubeY("Btn" + btn, new Vector3(0f, cy + 0.0225f, -0.024f + btn * 0.012f), 0.0055f, 0.0025f, matAnodizedBlack);
                    }
                    b.Box("StatusLed", new Vector3(0.009f, cy + 0.022f, -0.030f), new Vector3(0.003f, 0.0025f, 0.003f), matGlowRed, sharp: true);
                    b.TubeZ("GermaniumHousing", new Vector3(0f, cy, 0.070f), 0.038f, 0.036f, matGunmetal);
                    b.TubeZ("FocusRing", new Vector3(0f, cy, 0.064f), 0.041f, 0.012f, matAnodizedBlack);
                    b.Box("FlipCapHinge", new Vector3(0f, cy + 0.0205f, 0.084f), new Vector3(0.012f, 0.006f, 0.010f), matSteel);
                    b.TubeZ("GermaniumLens", new Vector3(0f, cy, 0.088f), 0.032f, 0.004f, matGlassThermal);
                    BuildHollowCircularRing(b, "EyepieceCup", new Vector3(0f, cy, -0.078f), spec.LensRadius * 1.04f, 0.0032f, 0.042f, matAnodizedBlack);
                    break;

                case OpticType.NVG_1PN93_1_6x:
                    b.Box("Mount", new Vector3(0f, 0.006f, -0.004f), new Vector3(0.021f, 0.012f, 0.078f), matOlive);
                    b.QdClampDetails(new Vector3(0f, 0.0055f, -0.004f), 0.022f, 0.060f);
                    b.Box("MountRiser", new Vector3(0f, 0.016f, -0.003f), new Vector3(0.020f, 0.011f, 0.068f), matOlive);
                    b.TubeZ("IntensifierBody", new Vector3(0f, cy, 0.004f), 0.031f, 0.114f, matOlive);
                    b.TubeY("GainDial", new Vector3(0f, cy + 0.0185f, -0.016f), 0.012f, 0.007f, matSteel);
                    b.Box("BatteryTube", new Vector3(-0.019f, cy - 0.005f, -0.005f), new Vector3(0.011f, 0.014f, 0.068f), matAnodizedBlack);
                    b.TubeZ("BatteryCap", new Vector3(-0.019f, cy - 0.005f, -0.040f), 0.011f, 0.006f, matSteel);
                    b.TubeZ("FrontObjective", new Vector3(0f, cy, 0.070f), 0.035f, 0.028f, matAnodizedBlack);
                    BuildHollowCircularRing(b, "FrontRing", new Vector3(0f, cy, 0.082f), 0.0148f, 0.0030f, 0.006f, matGunmetal);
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
                case OpticType.HaloCompact:
                case OpticType.Panorama:
                case OpticType.EOTech_Holo: return texEotech;
                case OpticType.Cobra:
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
            if (TryAttachArt(root.transform, "muzzle", type, scale))
            {
                addedLength = scale * (type switch
                {
                    MuzzleType.Suppressor_SOCOM => .171f,
                    MuzzleType.Suppressor_Heavy => .218f,
                    MuzzleType.Suppressor_Box => .177f,
                    MuzzleType.Suppressor_Compact => .105f,
                    MuzzleType.Compensator_DTK => .071f,
                    MuzzleType.FlashHider => .062f,
                    MuzzleType.Brake_ThreePort => .0845f,
                    _ => GunsmithModuleModel.Find(GunsmithModuleModel.Muzzle, (int)type).LengthM
                });
                return root;
            }
            string extMuzzleKey = null;
            float extAddedLen = 0.055f;
            float extMaxDiam = 0.032f;
            switch (type)
            {
                case MuzzleType.Suppressor_SOCOM:
                    extMuzzleKey = isPistol ? "att_mwp_pistol_suppressor" : "att_mwp_rifle_suppressor";
                    extAddedLen = (isPistol ? 0.200f : 0.225f) * scale;
                    extMaxDiam = (isPistol ? 0.042f : 0.047f) * scale;
                    break;
                case MuzzleType.Suppressor_Heavy:
                    extMuzzleKey = isPistol ? "att_mwp_smg_suppressor" : "att_mwp_sniper_suppressor";
                    extAddedLen = (isPistol ? 0.230f : 0.285f) * scale;
                    extMaxDiam = (isPistol ? 0.045f : 0.051f) * scale;
                    break;
                case MuzzleType.Compensator_DTK:
                    extMuzzleKey = isPistol ? "att_mwp_compensator" : "att_mwp_muzzle_brake";
                    extAddedLen = 0.094f * scale;
                    extMaxDiam = 0.035f * scale;
                    break;
                case MuzzleType.FlashHider:
                    extMuzzleKey = "att_mwp_flash_hider";
                    extAddedLen = 0.084f * scale;
                    extMaxDiam = 0.031f * scale;
                    break;
                case MuzzleType.Suppressor_Box:
                    extMuzzleKey = "att_silencer_rect";
                    extAddedLen = 0.200f * scale;
                    extMaxDiam = 0.050f * scale;
                    break;
                case MuzzleType.Suppressor_Compact:
                    extMuzzleKey = "att_silencer_tac";
                    extAddedLen = 0.135f * scale;
                    extMaxDiam = 0.040f * scale;
                    break;
                case MuzzleType.Brake_ThreePort:
                    extMuzzleKey = "att_comp1";
                    extAddedLen = 0.082f * scale;
                    extMaxDiam = 0.038f * scale;
                    break;
            }
            if (extMuzzleKey != null && ExternalWeaponMeshLoader.TryAttachExternalAttachment(
                root.transform, extMuzzleKey, Vector3.zero, 1.0f,
                ExternalWeaponMeshLoader.AttachmentMountMode.MuzzleCoaxial, extAddedLen, extMaxDiam))
            {
                // Distinct machined titanium QD locking collar at the barrel-to-muzzle seam so attachments never visually merge with the barrel
                var mb = new PartBuilder(root.transform);
                float collarInner = Mathf.Max(0.006f * scale, extMaxDiam * 0.28f);
                float collarThick = Mathf.Max(0.0038f * scale, extMaxDiam * 0.23f);
                bool isCan = type == MuzzleType.Suppressor_SOCOM || type == MuzzleType.Suppressor_Heavy
                    || type == MuzzleType.Suppressor_Box || type == MuzzleType.Suppressor_Compact;
                float collarLen = (isCan ? 0.014f : 0.008f) * scale;
                BuildHollowCircularRing(mb, "QdSeamCollar", new Vector3(0f, 0f, collarLen * 0.45f), collarInner, collarThick, collarLen, matTitaniumCollar);
                addedLength = extAddedLen;
                return root;
            }

            var b = new PartBuilder(root.transform);

            switch (type)
            {
                case MuzzleType.Suppressor_SOCOM:
                    addedLength = 0.165f * scale;
                    b.TubeZ("QdCollar", new Vector3(0f, 0f, 0.014f * scale), 0.038f * scale, 0.028f * scale, matGunmetal);
                    b.TubeZ("QdLockRing", new Vector3(0f, 0f, 0.027f * scale), 0.040f * scale, 0.006f * scale, matSteel);
                    b.Box("QdLatch", new Vector3(0f, -0.019f * scale, 0.014f * scale), new Vector3(0.012f * scale, 0.006f * scale, 0.020f * scale), matSteel);
                    b.TubeZ("Can", new Vector3(0f, 0f, addedLength * 0.55f), 0.035f * scale, addedLength * 0.84f, matFdeTan);
                    b.TubeZ("WeldRing1", new Vector3(0f, 0f, addedLength * 0.35f), 0.0365f * scale, 0.008f * scale, matAnodizedBlack);
                    b.TubeZ("WeldRing2", new Vector3(0f, 0f, addedLength * 0.72f), 0.0365f * scale, 0.008f * scale, matAnodizedBlack);
                    BuildHollowCircularRing(b, "EndCapHollow", new Vector3(0f, 0f, addedLength - 0.004f * scale), 0.006f * scale, 0.010f * scale, 0.012f * scale, matGunmetal);
                    BuildHollowCircularRing(b, "InnerBaffle", new Vector3(0f, 0f, addedLength - 0.016f * scale), 0.0055f * scale, 0.008f * scale, 0.006f * scale, matSteel);
                    break;

                case MuzzleType.Suppressor_Heavy:
                    addedLength = 0.225f * scale;
                    b.TubeZ("ThreadCollar", new Vector3(0f, 0f, 0.004f * scale), 0.028f * scale, 0.010f * scale, matSteel);
                    b.TubeZ("BaseMount", new Vector3(0f, 0f, 0.017f * scale), 0.042f * scale, 0.030f * scale, matGunmetal);
                    b.TubeZ("MainCan", new Vector3(0f, 0f, addedLength * 0.52f), 0.041f * scale, addedLength * 0.86f, matOlive);
                    for (int i = 0; i < 4; i++)
                    {
                        b.TubeZ("Band" + i, new Vector3(0f, 0f, (0.048f + i * 0.044f) * scale), 0.0435f * scale, 0.010f * scale, (i & 1) == 0 ? matAnodizedBlack : matGunmetal);
                    }
                    BuildHollowCircularRing(b, "TipHollow", new Vector3(0f, 0f, addedLength - 0.004f * scale), 0.0065f * scale, 0.0115f * scale, 0.014f * scale, matSteel);
                    BuildHollowCircularRing(b, "TipBaffle", new Vector3(0f, 0f, addedLength - 0.018f * scale), 0.0060f * scale, 0.009f * scale, 0.006f * scale, matGunmetal);
                    break;

                case MuzzleType.Compensator_DTK:
                    addedLength = 0.068f * scale;
                    b.TubeZ("JamNut", new Vector3(0f, 0f, 0.002f * scale), 0.024f * scale, 0.006f * scale, matSteel);
                    b.TubeZ("Nut", new Vector3(0f, 0f, 0.011f * scale), 0.026f * scale, 0.018f * scale, matGunmetal);
                    b.Box("BaffleRear", new Vector3(0f, 0f, 0.026f * scale), new Vector3(0.028f * scale, 0.024f * scale, 0.010f * scale), matAnodizedBlack);
                    b.Box("BaffleMid", new Vector3(0f, 0f, 0.045f * scale), new Vector3(0.028f * scale, 0.024f * scale, 0.010f * scale), matAnodizedBlack);
                    b.Box("BaffleFront", new Vector3(0f, 0f, 0.063f * scale), new Vector3(0.028f * scale, 0.024f * scale, 0.010f * scale), matAnodizedBlack);
                    b.Box("TopSpine", new Vector3(0f, 0.010f * scale, 0.044f * scale), new Vector3(0.014f * scale, 0.005f * scale, 0.046f * scale), matAnodizedBlack);
                    b.Box("BotSpine", new Vector3(0f, -0.010f * scale, 0.044f * scale), new Vector3(0.014f * scale, 0.005f * scale, 0.046f * scale), matAnodizedBlack);
                    BuildHollowCircularRing(b, "CoreHollow", new Vector3(0f, 0f, 0.044f * scale), 0.0055f * scale, 0.0040f * scale, 0.048f * scale, matSteel);
                    break;

                case MuzzleType.FlashHider:
                    addedLength = 0.055f * scale;
                    b.TubeZ("CrushWasher", new Vector3(0f, 0f, 0.0015f * scale), 0.021f * scale, 0.004f * scale, matSteel);
                    b.TubeZ("Base", new Vector3(0f, 0f, 0.012f * scale), 0.023f * scale, 0.022f * scale, matAnodizedBlack);
                    b.Box("WrenchFlat", new Vector3(0f, 0f, 0.012f * scale), new Vector3(0.0245f * scale, 0.014f * scale, 0.010f * scale), matGunmetal);
                    for (int i = 0; i < 4; i++)
                    {
                        float ang = (45f + i * 90f) * 0.017453292f;
                        b.Box("Prong" + i, new Vector3(Mathf.Cos(ang) * 0.0085f * scale, Mathf.Sin(ang) * 0.0085f * scale, 0.038f * scale),
                            new Vector3(0.0045f * scale, 0.0045f * scale, 0.032f * scale), matGunmetal);
                    }
                    break;

                default: // imported mesh missing
                    addedLength = extAddedLen;
                    b.TubeZ("Nut", new Vector3(0f, 0f, 0.008f * scale), extMaxDiam * 0.72f, 0.018f * scale, matGunmetal);
                    b.TubeZ("Body", new Vector3(0f, 0f, addedLength * 0.55f), extMaxDiam * 0.92f, addedLength * 0.86f, matAnodizedBlack);
                    BuildHollowCircularRing(b, "Cap", new Vector3(0f, 0f, addedLength - 0.004f), 0.006f * scale, extMaxDiam * 0.24f, 0.010f * scale, matSteel);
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

            if (TryAttachArt(root.transform, "laser", type))
            {
                Vector3 at = LaserEmitterPos(type);
                new PartBuilder(root.transform).TubeZ("EmitterLens", at - new Vector3(0f, 0f, 0.0030f), type == LaserType.Violet_Compact || type == LaserType.Blue_Slim ? 0.0078f : 0.0062f, 0.0012f,
                    type == LaserType.Green_Perst4 ? matGlowGreen : type == LaserType.Blue_Slim ? matGlowBlue : type == LaserType.Amber_Combo ? matGlowAmber
                    : type == LaserType.Violet_Compact ? matGlowViolet : type == LaserType.IR_Tactical ? matGlassThermal : matGlowRed);
                emitterPoint = new GameObject("LaserEmitter").transform;
                emitterPoint.SetParent(root.transform, false);
                emitterPoint.localPosition = at;
                return root;
            }

            var b = new PartBuilder(root.transform);
            // Clamp hugs rail at X=0 with cross-bolt & hex nut
            b.Box("Clamp", new Vector3(0.002f, 0f, 0f), new Vector3(0.007f, 0.013f, 0.042f), matGunmetal);
            b.TubeX("ClampBolt", new Vector3(0.001f, 0f, -0.008f), 0.0045f, 0.010f, matSteel);
            b.TubeX("ClampBolt2", new Vector3(0.001f, 0f, 0.012f), 0.0045f, 0.010f, matSteel);

            if (type == LaserType.Green_Perst4)
            {
                // Russian Perst-4: compact anodized-black CNC slab with gunmetal top hood & green turret ring
                b.Box("PerstBody", new Vector3(0.0125f, 0f, 0.002f), new Vector3(0.020f, 0.014f, 0.056f), matAnodizedBlack);
                b.Box("TopCover", new Vector3(0.0125f, 0.0078f, -0.002f), new Vector3(0.018f, 0.003f, 0.044f), matGunmetal);
                b.TubeY("DialKnob", new Vector3(0.0125f, 0.0105f, -0.016f), 0.009f, 0.0045f, matSteel);
                b.TubeZ("EmitterBezel", new Vector3(0.0155f, 0.001f, 0.032f), 0.0095f, 0.008f, matSteel);
                b.TubeZ("EmitterLens", new Vector3(0.0155f, 0.001f, 0.0365f), 0.0055f, 0.0015f, matGlowGreen);
                b.Box("StatusLed", new Vector3(0.018f, 0.0096f, -0.022f), new Vector3(0.0028f, 0.002f, 0.0028f), matGlowGreen, sharp: true);
            }
            else if (type == LaserType.IR_Tactical)
            {
                // Tactical IR illuminator/laser pod: olive-drab housing, stepped steel shroud & dark-violet IR window
                b.Box("IrBody", new Vector3(0.0135f, 0f, 0f), new Vector3(0.023f, 0.017f, 0.068f), matOlive);
                b.Box("TopPad", new Vector3(0.0135f, 0.0095f, -0.004f), new Vector3(0.014f, 0.003f, 0.024f), matAnodizedBlack);
                b.TubeY("ModeDial", new Vector3(0.0135f, 0.0105f, -0.022f), 0.011f, 0.004f, matSteel);
                b.TubeZ("LaserBezel", new Vector3(0.0185f, 0.002f, 0.036f), 0.009f, 0.009f, matSteel);
                b.TubeZ("IrShroud", new Vector3(0.0075f, 0.001f, 0.038f), 0.0115f, 0.012f, matGunmetal);
                b.TubeZ("IrLens", new Vector3(0.0075f, 0.001f, 0.0442f), 0.0085f, 0.0018f, matGlassThermal);
                b.TubeZ("CableJack", new Vector3(0.0135f, 0.002f, -0.036f), 0.006f, 0.006f, matSteel);
                b.Box("ArmLed", new Vector3(0.020f, 0.0095f, -0.028f), new Vector3(0.0026f, 0.002f, 0.0026f), matGlowRed, sharp: true);
            }
            else if (type == LaserType.Violet_Compact)
            {
                b.Box("Body", new Vector3(0.0115f, 0f, 0.002f), new Vector3(0.018f, 0.019f, 0.040f), matAnodizedBlack);
                b.Box("SidePlate", new Vector3(0.0212f, 0f, 0f), new Vector3(0.002f, 0.013f, 0.028f), matGunmetal);
                b.TubeZ("EmitterBezel", new Vector3(0.0115f, 0.0015f, 0.025f), 0.0125f, 0.010f, matSteel);
                b.TubeZ("EmitterLens", new Vector3(0.0115f, 0.0015f, 0.0305f), 0.0080f, 0.0015f, matGlassThermal);
                b.TubeX("Switch", new Vector3(0.0225f, 0f, -0.012f), 0.0060f, 0.002f, matSteel);
            }
            else
            {
                // Classic AN/PEQ-15 FDE housing with dual windage/elevation turrets & visible red emitter lens
                b.Box("PEQBody", new Vector3(0.013f, 0f, 0f), new Vector3(0.022f, 0.016f, 0.066f), matFdeTan);
                b.Box("TopFireButton", new Vector3(0.013f, 0.009f, -0.005f), new Vector3(0.012f, 0.0025f, 0.020f), matAnodizedBlack);
                b.TubeY("ModeSelector", new Vector3(0.013f, 0.010f, -0.020f), 0.010f, 0.004f, matGunmetal);
                b.TubeY("ElevDial", new Vector3(0.018f, 0.0095f, 0.016f), 0.0055f, 0.003f, matSteel);
                b.TubeX("WindDial", new Vector3(0.0245f, 0.0015f, 0.016f), 0.0055f, 0.003f, matSteel);
                b.TubeZ("EmitterBezel", new Vector3(0.018f, 0.0015f, 0.035f), 0.009f, 0.008f, matGunmetal);
                b.TubeZ("EmitterLens", new Vector3(0.018f, 0.0015f, 0.0392f), 0.005f, 0.0015f, matGlowRed);
                b.TubeZ("IlluminatorBezel", new Vector3(0.008f, 0.0015f, 0.035f), 0.008f, 0.008f, matGunmetal);
                b.Box("StatusLed", new Vector3(0.019f, 0.009f, -0.026f), new Vector3(0.003f, 0.002f, 0.003f), matGlowRed, sharp: true);
            }

            GameObject em = new GameObject("LaserEmitter");
            em.transform.SetParent(root.transform, false);
            em.transform.localPosition = LaserEmitterPos(type);
            emitterPoint = em.transform;
            return root;
        }

        private static Vector3 LaserEmitterPos(LaserType type)
        {
            switch (type)
            {
                case LaserType.Green_Perst4: return new Vector3(0.0155f, 0.001f, 0.038f);
                case LaserType.Violet_Compact: return new Vector3(0.0115f, 0.0015f, 0.032f);
                case LaserType.IR_Tactical: return new Vector3(0.0185f, 0.002f, 0.041f);
                case LaserType.Blue_Slim: return new Vector3(0.012f, 0.001f, 0.042f);
                case LaserType.Amber_Combo: return new Vector3(0.016f, 0.006f, 0.041f);
                default: return new Vector3(0.0185f, 0.0015f, 0.040f);
            }
        }

        public static GameObject BuildAccessoryUnit(Transform parent, AccessoryType type, Vector3 sidePos)
        {
            EnsureAssets();
            if (type == AccessoryType.None) return null;
            GameObject root = new GameObject("ModAccessory_" + type);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = sidePos;
            if (!TryAttachArt(root.transform, "accessory", type))
                new PartBuilder(root.transform).Box("Pod", new Vector3(-0.009f, 0f, 0f), new Vector3(0.018f, 0.022f, 0.050f), matAnodizedBlack);
            return root;
        }

        /// <summary>Visible drum or second magazine. Parented to the magazine itself so it follows the reload.</summary>
        internal static GameObject BuildMagazineExtra(Transform mag, MagAmmoType type)
        {
            if (mag == null || (type != MagAmmoType.Drum && type != MagAmmoType.Coupled)) return null;
            MeshFilter mf = mag.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return null;
            EnsureAssets();
            Bounds box = mf.sharedMesh.bounds;
            GameObject root = new GameObject("MagExtra_" + type);
            root.layer = mag.gameObject.layer;
            root.transform.SetParent(mag, false);
            if (type == MagAmmoType.Coupled)
            {
                float shift = box.size.x + 0.004f;
                GameObject twin = new GameObject("CoupledMag");
                twin.transform.SetParent(root.transform, false);
                twin.transform.localPosition = new Vector3(-shift, -box.size.y * 0.10f, 0f);
                twin.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                MeshRenderer source = mag.GetComponent<MeshRenderer>();
                twin.AddComponent<MeshRenderer>().sharedMaterials = source != null ? source.sharedMaterials : new[] { matAnodizedBlack };
                var clamp = new PartBuilder(root.transform);
                for (int i = 0; i < 2; i++)
                {
                    float y = box.min.y + box.size.y * (0.34f + i * 0.20f);
                    MagazineSlice(mf.sharedMesh, y, box.size.y * 0.06f, out float z0, out float z1);
                    clamp.Box("Coupler" + i, new Vector3(box.center.x - shift * 0.5f, y, (z0 + z1) * 0.5f), new Vector3(box.size.x + shift + 0.005f, 0.011f, z1 - z0 + 0.006f), matGunmetal);
                }
                return root;
            }
            float cut = box.min.y + box.size.y * 0.45f;
            MagazineSlice(mf.sharedMesh, cut, box.size.y * 0.12f, out float rear, out float front);
            mf.sharedMesh = WeaponMeshRegionStripper.ShortenMagazine(mf.sharedMesh, cut, rear, front);
            root.transform.localPosition = new Vector3(box.center.x, cut, (rear + front) * 0.5f);
            if (!TryAttachArt(root.transform, "mag", "drum"))
                new PartBuilder(root.transform).TubeZ("Drum", new Vector3(0f, -0.02f, 0f), 0.09f, 0.055f, matAnodizedBlack);
            return root;
        }

        private static void MagazineSlice(Mesh mesh, float y, float half, out float rear, out float front)
        {
            rear = float.MaxValue; front = float.MinValue;
            foreach (Vector3 v in mesh.vertices)
            {
                if (Mathf.Abs(v.y - y) > half) continue;
                rear = Mathf.Min(rear, v.z); front = Mathf.Max(front, v.z);
            }
            if (rear < front) return;
            rear = mesh.bounds.min.z; front = mesh.bounds.max.z;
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
            if (TryAttachArt(root.transform, "flashlight", type))
            {
                Vector3 lens;
                float size;
                switch (type)
                {
                    case FlashlightType.HighPower_Flood: lens = new Vector3(-0.0128f, 0f, 0.0390f); size = 0.0175f; break;
                    case FlashlightType.Twin_Lamp: lens = new Vector3(-0.0115f, 0f, 0.0350f); size = 0.0118f; break;
                    case FlashlightType.Long_Throw: lens = new Vector3(-0.0135f, 0f, 0.0470f); size = 0.0205f; break;
                    case FlashlightType.Red_Night: lens = new Vector3(-0.0110f, 0f, 0.0320f); size = 0.0138f; break;
                    default: lens = new Vector3(-0.0111f, 0f, 0.0336f); size = 0.0136f; break;
                }
                Material glow = type == FlashlightType.Red_Night ? matGlowRed : matGlowLamp;
                if (type == FlashlightType.Twin_Lamp)
                {
                    b.TubeZ("LensTop", lens + new Vector3(0f, 0.0082f, 0f), size, 0.0014f, glow);
                    b.TubeZ("LensLow", lens - new Vector3(0f, 0.0082f, 0f), size, 0.0014f, glow);
                }
                else b.TubeZ("Lens", lens, size, 0.0014f, glow);
                lensPoint = new GameObject("FlashlightOrigin").transform;
                lensPoint.SetParent(root.transform, false);
                lensPoint.localPosition = lens + new Vector3(0f, 0f, 0.005f);
                return root;
            }
            if (type == FlashlightType.Twin_Lamp)
            {
                const float tx = -0.0115f;
                b.Box("Mount", new Vector3(-0.002f, 0f, -0.006f), new Vector3(0.008f, 0.012f, 0.034f), matGunmetal);
                b.Box("Bridge", new Vector3(tx, 0f, -0.004f), new Vector3(0.0125f, 0.028f, 0.044f), matAnodizedBlack);
                for (int i = -1; i <= 1; i += 2)
                {
                    float ty = i * 0.0082f;
                    b.TubeZ("Head" + i, new Vector3(tx, ty, 0.025f), 0.0150f, 0.020f, matGunmetal);
                    BuildHollowCircularRing(b, "Crown" + i, new Vector3(tx, ty, 0.036f), 0.0058f, 0.0018f, 0.004f, matSteel);
                    b.TubeZ("Lens" + i, new Vector3(tx, ty, 0.0355f), 0.0116f, 0.002f, matGlowLamp);
                }
                b.Box("Switch", new Vector3(tx, 0f, -0.027f), new Vector3(0.010f, 0.016f, 0.004f), matSteel);
                lensPoint = new GameObject("FlashlightOrigin").transform;
                lensPoint.SetParent(root.transform, false);
                lensPoint.localPosition = new Vector3(tx, 0f, 0.039f);
                return root;
            }
            bool big = type == FlashlightType.HighPower_Flood;
            // Realistic compact SureFire Scout Mini (14.5mm) & Tactical Floodlight (17.5mm) proportions
            float d = big ? 0.0175f : 0.0145f;
            float len = big ? 0.078f : 0.068f;
            float ox = -(d * 0.56f + 0.003f);

            b.Box("Mount", new Vector3(-0.002f, 0f, -0.008f), new Vector3(0.008f, 0.011f, 0.036f), matGunmetal);
            b.TubeX("ClampBolt", new Vector3(-0.002f, 0f, -0.016f), 0.0045f, 0.011f, matSteel);
            b.TubeZ("Body", new Vector3(ox, 0f, 0f), d * 0.85f, len * 0.72f, matAnodizedBlack);
            b.TubeZ("CoolingRib1", new Vector3(ox, 0f, len * 0.20f), d * 1.00f, 0.0048f, matGunmetal);
            b.TubeZ("CoolingRib2", new Vector3(ox, 0f, len * 0.26f), d * 1.06f, 0.0048f, matGunmetal);
            if (big)
            {
                b.TubeZ("CoolingRib3", new Vector3(ox, 0f, len * 0.32f), d * 1.12f, 0.0048f, matGunmetal);
            }
            b.TubeZ("HeadBezel", new Vector3(ox, 0f, len * 0.39f), d * 1.15f, len * 0.24f, matGunmetal);
            BuildHollowCircularRing(b, "StrikeCrown", new Vector3(ox, 0f, len * 0.51f), d * 0.44f, d * 0.14f, 0.005f, matSteel);
            b.TubeZ("TailCap", new Vector3(ox, 0f, -len * 0.38f), d * 0.90f, 0.014f, matGunmetal);
            b.TubeZ("TailSwitch", new Vector3(ox, 0f, -len * 0.48f), d * 0.54f, 0.006f, matSteel);
            b.TubeZ("Lens", new Vector3(ox, 0f, len * 0.502f), d * 0.88f, 0.003f, matGlowLamp);

            GameObject lp = new GameObject("FlashlightOrigin");
            lp.transform.SetParent(root.transform, false);
            lp.transform.localPosition = new Vector3(ox, 0f, len * 0.53f);
            lensPoint = lp.transform;
            return root;
        }

        private static Texture2D GetStudioScopeReticleTex(OpticType t)
        {
            switch (t)
            {
                case OpticType.ACOG_4x:
                case OpticType.Prism25:
                    return texScopeAcog ?? texRedDot;
                case OpticType.PSO1_4x:
                    return texScopePso1 ?? texRedDot;
                case OpticType.Vortex_Razor_1_6x:
                    return texScopeLpvo ?? texRedDot;
                case OpticType.Leupold_3_12x:
                case OpticType.Nightforce_4_16x:
                case OpticType.LongRange:
                    return texScopeMilDot ?? texRedDot;
                case OpticType.FLIR_Thermal_2_8x:
                case OpticType.NVG_1PN93_1_6x:
                    return texScopeThermal ?? texRedDot;
                default:
                    return GetReflexTex(t);
            }
        }

        private static Texture2D CreateOpticalCrosshairTexture(int size, int style)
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
                    float ax = Mathf.Abs(dx);
                    float ay = Mathf.Abs(dy);

                    if (r > 0.98f)
                    {
                        pixels[row + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float bezel = SmoothEdge(0.86f, 0.94f, r);
                    float darkLine = 0f;
                    float illum = 0f;

                    if (style == 0) // LPVO BDC (Vortex Razor 1-6x)
                    {
                        float hFine = (1f - SmoothEdge(0.008f, 0.016f, ay)) * (1f - SmoothEdge(0.84f, 0.88f, ax));
                        float vFine = (1f - SmoothEdge(0.008f, 0.016f, ax)) * (1f - SmoothEdge(0.84f, 0.88f, ay));
                        float hThick = (1f - SmoothEdge(0.022f, 0.032f, ay)) * SmoothEdge(0.45f, 0.48f, ax) * (1f - SmoothEdge(0.86f, 0.90f, ax));
                        float vThick = (1f - SmoothEdge(0.022f, 0.032f, ax)) * SmoothEdge(0.45f, 0.48f, ay) * (1f - SmoothEdge(0.86f, 0.90f, ay));
                        float ticks = 0f;
                        for (int k = 1; k <= 3; k++)
                        {
                            float ty = -k * 0.14f;
                            float tw = 0.09f - k * 0.016f;
                            ticks = Mathf.Max(ticks, (1f - SmoothEdge(0.008f, 0.016f, Mathf.Abs(dy - ty))) * (1f - SmoothEdge(tw, tw + 0.012f, ax)));
                        }
                        darkLine = Mathf.Max(Mathf.Max(hFine, vFine), Mathf.Max(Mathf.Max(hThick, vThick), ticks));
                        float cDot = 1f - SmoothEdge(0.022f, 0.042f, r);
                        float horseshoe = (1f - SmoothEdge(0.012f, 0.024f, Mathf.Abs(r - 0.17f))) * (dy > -0.10f ? 1f : 0f);
                        illum = Mathf.Max(cDot, horseshoe * 0.9f);
                    }
                    else if (style == 1) // ACOG 4x / Elcan chevron + BDC ladder
                    {
                        float chevDist = Mathf.Abs(dy + ax * 0.92f + 0.02f);
                        float chevMask = (1f - SmoothEdge(0.14f, 0.16f, ax)) * (1f - SmoothEdge(-0.005f, 0.015f, dy));
                        illum = (1f - SmoothEdge(0.014f, 0.030f, chevDist)) * chevMask;
                        float stem = (1f - SmoothEdge(0.009f, 0.018f, ax)) * SmoothEdge(-0.78f, -0.74f, dy) * (1f - SmoothEdge(-0.10f, -0.08f, dy));
                        float hBar = (1f - SmoothEdge(0.014f, 0.024f, ay)) * SmoothEdge(0.24f, 0.27f, ax) * (1f - SmoothEdge(0.86f, 0.90f, ax));
                        float ladder = 0f;
                        for (int k = 1; k <= 4; k++)
                        {
                            float ty = -0.14f - k * 0.12f;
                            float tw = 0.12f - k * 0.018f;
                            ladder = Mathf.Max(ladder, (1f - SmoothEdge(0.008f, 0.016f, Mathf.Abs(dy - ty))) * (1f - SmoothEdge(tw, tw + 0.012f, ax)));
                        }
                        darkLine = Mathf.Max(stem, Mathf.Max(hBar, ladder));
                    }
                    else if (style == 2) // PSO-1 stacked chevrons + mil hashes + stadia baseline
                    {
                        float chev1 = (1f - SmoothEdge(0.012f, 0.026f, Mathf.Abs(dy + ax * 0.95f))) * (1f - SmoothEdge(0.11f, 0.13f, ax)) * (dy <= 0.01f ? 1f : 0f);
                        float chev2 = (1f - SmoothEdge(0.010f, 0.020f, Mathf.Abs((dy + 0.18f) + ax * 0.95f))) * (1f - SmoothEdge(0.08f, 0.10f, ax)) * (dy <= -0.17f ? 1f : 0f);
                        illum = Mathf.Max(chev1, chev2 * 0.85f);
                        float hLine = (1f - SmoothEdge(0.008f, 0.016f, ay)) * SmoothEdge(0.15f, 0.18f, ax) * (1f - SmoothEdge(0.85f, 0.88f, ax));
                        float ticks = 0f;
                        for (int k = 2; k <= 5; k++)
                        {
                            float tx = k * 0.13f;
                            ticks = Mathf.Max(ticks, (1f - SmoothEdge(0.008f, 0.016f, Mathf.Abs(ax - tx))) * (1f - SmoothEdge(0.045f, 0.06f, ay)));
                        }
                        float stadiaBase = (1f - SmoothEdge(0.008f, 0.016f, Mathf.Abs(dy + 0.56f))) * SmoothEdge(-0.62f, -0.58f, dx) * (1f - SmoothEdge(-0.18f, -0.14f, dx));
                        darkLine = Mathf.Max(hLine, Mathf.Max(ticks, stadiaBase));
                    }
                    else if (style == 3) // Precision Mil-Dot (Nightforce / S&B)
                    {
                        float hFine = (1f - SmoothEdge(0.007f, 0.014f, ay)) * (1f - SmoothEdge(0.86f, 0.90f, ax));
                        float vFine = (1f - SmoothEdge(0.007f, 0.014f, ax)) * (1f - SmoothEdge(0.86f, 0.90f, ay));
                        float hOuter = (1f - SmoothEdge(0.022f, 0.032f, ay)) * SmoothEdge(0.56f, 0.59f, ax) * (1f - SmoothEdge(0.87f, 0.91f, ax));
                        float vOuter = (1f - SmoothEdge(0.022f, 0.032f, ax)) * SmoothEdge(0.56f, 0.59f, ay) * (1f - SmoothEdge(0.87f, 0.91f, ay));
                        float dots = 0f;
                        for (int k = 1; k <= 4; k++)
                        {
                            float p = k * 0.13f;
                            dots = Mathf.Max(dots, 1f - SmoothEdge(0.014f, 0.024f, Mathf.Sqrt((ax - p) * (ax - p) + ay * ay)));
                            dots = Mathf.Max(dots, 1f - SmoothEdge(0.014f, 0.024f, Mathf.Sqrt(ax * ax + (ay - p) * (ay - p))));
                        }
                        darkLine = Mathf.Max(Mathf.Max(hFine, vFine), Mathf.Max(Mathf.Max(hOuter, vOuter), dots));
                        illum = ((1f - SmoothEdge(0.009f, 0.018f, ay)) * (1f - SmoothEdge(0.08f, 0.11f, ax)))
                              + ((1f - SmoothEdge(0.009f, 0.018f, ax)) * (1f - SmoothEdge(0.08f, 0.11f, ay)));
                        illum = Mathf.Clamp01(illum);
                    }
                    else // FLIR Thermal / PVS-4 NVG tactical bracket + cross
                    {
                        float hCross = (1f - SmoothEdge(0.010f, 0.018f, ay)) * SmoothEdge(0.06f, 0.08f, ax) * (1f - SmoothEdge(0.36f, 0.39f, ax));
                        float vCross = (1f - SmoothEdge(0.010f, 0.018f, ax)) * SmoothEdge(0.06f, 0.08f, ay) * (1f - SmoothEdge(0.36f, 0.39f, ay));
                        float cDot = 1f - SmoothEdge(0.018f, 0.032f, r);
                        float box = ((1f - SmoothEdge(0.012f, 0.022f, Mathf.Abs(ax - 0.50f))) * SmoothEdge(0.30f, 0.33f, ay) * (1f - SmoothEdge(0.50f, 0.52f, ay)))
                                  + ((1f - SmoothEdge(0.012f, 0.022f, Mathf.Abs(ay - 0.50f))) * SmoothEdge(0.30f, 0.33f, ax) * (1f - SmoothEdge(0.50f, 0.52f, ax)));
                        illum = Mathf.Clamp01(Mathf.Max(Mathf.Max(hCross, vCross), Mathf.Max(cDot, box)));
                    }

                    float totalA = Mathf.Clamp01(Mathf.Max(bezel, Mathf.Max(darkLine * 0.92f, illum)));
                    if (totalA < 0.02f)
                    {
                        pixels[row + x] = new Color32(0, 0, 0, 0);
                    }
                    else if (illum >= darkLine && illum >= bezel)
                    {
                        pixels[row + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(illum * 255f), 0, 255));
                    }
                    else
                    {
                        byte aByte = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(bezel, darkLine * 0.92f) * 255f), 0, 255);
                        pixels[row + x] = new Color32(18, 20, 24, aByte);
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// Spawns a crisp, illuminated sight-picture eyepiece disc at the rear of magnified scopes in the Gunsmith
        /// ("ВИД В ПРИЦЕЛ") so the player sees the real crosshair + thermal/NVG/optical lens instead of an opaque back cap.
        /// </summary>
        public static void AttachStudioEyepieceReticle(Transform opticRoot, OpticSpec spec)
        {
            if (opticRoot == null || spec.IsReflex || spec.Type == OpticType.Stock || spec.Type == OpticType.IronTritium)
                return;
            EnsureAssets();

            float rearZ = -(spec.Length * 0.5f + 0.004f);
            float diam = Mathf.Clamp(spec.LensRadius * 2.15f, 0.028f, 0.048f);
            Vector3 pos = new Vector3(0f, spec.SightRiseY, rearZ);
            if (DummyWarMod.Simulation.OpticCalibrationModel.TryGetScopeCalibration((int)spec.Type, out var cal))
            {
                pos = new Vector3(0f, cal.LensY, cal.StudioReticleZ);
                diam = Mathf.Clamp(cal.LensRadius * 2.04f, 0.028f, 0.046f);
            }

            // 1. Subtle tinted glass backdrop inside the eyepiece ring
            Color glassCol = spec.IsThermal
                ? new Color(0.14f, 0.17f, 0.22f, 0.96f)
                : spec.IsNvg
                    ? new Color(0.06f, 0.22f, 0.10f, 0.94f)
                    : new Color(0.12f, 0.16f, 0.21f, 0.92f);

            var b = new PartBuilder(opticRoot);
            Color32 glassKey = glassCol;
            if (!studioEyepieceMatCache.TryGetValue(glassKey, out Material bgMat) || bgMat == null)
            {
                Shader unlit = Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
                if (unlit != null)
                {
                    bgMat = new Material(unlit)
                    {
                        color = glassCol,
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    studioEyepieceMatCache[glassKey] = bgMat;
                }
            }
            if (bgMat != null)
            {
                b.GlassDisc("StudioEyepieceGlass", pos, diam, bgMat);
            }

            // 2. Crisp optical crosshair directly in front of the eyepiece glass facing -Z toward studio camera
            Texture2D retTex = GetStudioScopeReticleTex(spec.Type);
            Color retCol = spec.IsThermal
                ? new Color(0.95f, 0.98f, 1f, 1f)
                : spec.IsNvg
                    ? new Color(0.32f, 1f, 0.45f, 1f)
                    : (spec.ReticleColor.a > 0.1f ? spec.ReticleColor : new Color(1f, 0.25f, 0.18f, 1f));
            b.ReticleQuad("StudioEyepieceReticle", pos + new Vector3(0f, 0f, -0.0020f), diam * 0.96f, retTex, retCol);
        }

        // CC0 Mega Weapon Pack (3dassets.dev) models: offset = -(mount port), real-world metres.
        static bool MwpRaw(Transform root, string key, Vector3 offset)
        {
            return ExternalWeaponMeshLoader.TryAttachExternalAttachment(root, key, offset, 1.0f,
                ExternalWeaponMeshLoader.AttachmentMountMode.Raw);
        }

        static bool TryAttachMwpOptic(Transform root, OpticType t)
        {
            if (DummyWarMod.Simulation.OpticCalibrationModel.TryGetScopeCalibration((int)t, out var cal))
            {
                Vector3 off = new Vector3(cal.MwpOffsetX, cal.MwpOffsetY, cal.MwpOffsetZ);
                switch (t)
                {
                    case OpticType.ACOG_4x: return MwpRaw(root, "att_mwp_prism_scope_3x", off);
                    case OpticType.Vortex_Razor_1_6x:
                    case OpticType.PSO1_4x: return MwpRaw(root, "att_mwp_scope_4x", off);
                    case OpticType.Leupold_3_12x:
                    case OpticType.Nightforce_4_16x: return MwpRaw(root, "att_mwp_scope_8x", off);
                    case OpticType.FLIR_Thermal_2_8x: return MwpRaw(root, "att_mwp_thermal_sight", off);
                    case OpticType.NVG_1PN93_1_6x: return MwpRaw(root, "att_mwp_night_sight", off);
                }
            }
            return false;
        }

        public static GameObject BuildGripUnit(Transform parent, GripType type, Vector3 underPos)
        {
            EnsureAssets();
            if (type == GripType.None) return null;

            GameObject root = new GameObject("ModGrip_" + type);
            root.transform.SetParent(parent, false);
            // The folded bipod hinge is 30 mm forward of its mesh origin.
            root.transform.localPosition = underPos - (type == GripType.Bipod ? new Vector3(0f, 0f, 0.030f) : Vector3.zero);
            root.transform.localRotation = Quaternion.identity;
            if (TryAttachArt(root.transform, "grip", type)) return root;
            // Third-party exports use a foot pivot. Fit the upper face of the whole
            // imported grip to the seat even if its author changes the pivot or height.
            if (type == GripType.Vertical_Grip || type == GripType.Angled_AFG)
            {
                bool vertical = type == GripType.Vertical_Grip;
                if (ExternalWeaponMeshLoader.TryAttachExternalAttachment(root.transform,
                    vertical ? "att_mwp_vertical_grip" : "att_mwp_angled_grip",
                    new Vector3(0f, 0.0004f, 0f), 1f, ExternalWeaponMeshLoader.AttachmentMountMode.UnderRail,
                    maxHeightM: vertical ? 0.107f : 0.060f)) return root;
            }

            var b = new PartBuilder(root.transform);
            switch (type)
            {
                case GripType.Vertical_Grip:
                    b.Box("RailClamp", new Vector3(0f, -0.003f, 0f), new Vector3(0.023f, 0.010f, 0.040f), matGunmetal);
                    b.TubeX("ClampBolt", new Vector3(0f, -0.003f, 0f), 0.005f, 0.028f, matSteel);
                    b.TubeY("NeckCollar", new Vector3(0f, -0.010f, 0f), 0.025f, 0.006f, matGunmetal);
                    b.TubeY("Handle", new Vector3(0f, -0.046f, 0f), 0.022f, 0.074f, matAnodizedBlack);
                    for (int r = 0; r < 4; r++)
                    {
                        b.TubeY("GripRib" + r, new Vector3(0f, -0.022f - r * 0.0145f, 0f), 0.024f, 0.0050f, (r & 1) == 0 ? matGunmetal : matAnodizedBlack);
                    }
                    b.TubeY("Cap", new Vector3(0f, -0.085f, 0f), 0.0238f, 0.008f, matSteel);
                    break;

                case GripType.Angled_AFG:
                    b.Box("RailClamp", new Vector3(0f, -0.003f, 0f), new Vector3(0.025f, 0.010f, 0.098f), matGunmetal);
                    b.TubeX("ClampBolt", new Vector3(0f, -0.003f, -0.012f), 0.0048f, 0.030f, matSteel);
                    b.Box("AngledBody", new Vector3(0f, -0.020f, 0.007f), new Vector3(0.024f, 0.022f, 0.076f), matFdeTan, new Vector3(-22f, 0f, 0f));
                    b.Box("GripRidge1", new Vector3(0f, -0.024f, -0.008f), new Vector3(0.0255f, 0.0035f, 0.008f), matAnodizedBlack, new Vector3(-22f, 0f, 0f));
                    b.Box("GripRidge2", new Vector3(0f, -0.021f, 0.006f), new Vector3(0.0255f, 0.0035f, 0.008f), matAnodizedBlack, new Vector3(-22f, 0f, 0f));
                    b.Box("FingerShelf", new Vector3(0f, -0.017f, 0.020f), new Vector3(0.026f, 0.008f, 0.010f), matAnodizedBlack, new Vector3(-10f, 0f, 0f));
                    b.Box("FrontStop", new Vector3(0f, -0.025f, 0.043f), new Vector3(0.024f, 0.028f, 0.012f), matAnodizedBlack);
                    break;

                case GripType.Stubby:
                    b.Box("Clamp", new Vector3(0,-0.004f,0), new Vector3(0.026f,0.011f,0.035f), matGunmetal);
                    b.TubeX("Pin", new Vector3(0,-0.004f,0), 0.005f, 0.028f, matSteel);
                    b.TubeY("Stub", new Vector3(0,-0.032f,0), 0.026f, 0.050f, matAnodizedBlack);
                    for (int i = 0; i < 5; i++)
                        b.TubeY("Flute" + i, new Vector3(0,-0.015f-i*0.008f,0),0.028f,0.003f,matGunmetal);
                    b.TubeY("Heel", new Vector3(0,-0.056f,0), 0.030f, 0.005f, matAnodizedBlack);
                    break;
                case GripType.HandStop:
                    b.Box("Shoe", new Vector3(0,-0.003f,0), new Vector3(0.022f,0.009f,0.046f), matAnodizedBlack);
                    b.TubeX("Pin", new Vector3(0,-0.004f,0), 0.005f, 0.024f, matSteel);
                    b.Box("Hook", new Vector3(0,-0.016f,-0.015f), new Vector3(0.022f,0.027f,0.010f), matFdeTan, new Vector3(15f,0,0));
                    for (int i = 0; i < 4; i++)
                        b.Box("Tread" + i, new Vector3(0,-0.008f,-0.004f+i*0.007f), new Vector3(0.020f,0.003f,0.004f), matGunmetal);
                    break;
                case GripType.Skeleton_Vertical:
                    b.Box("Shoe", new Vector3(0f, -0.004f, 0f), new Vector3(0.024f, 0.011f, 0.040f), matGunmetal);
                    b.TubeX("Pin", new Vector3(0f, -0.004f, 0f), 0.005f, 0.027f, matSteel);
                    b.Box("PostF", new Vector3(0f, -0.045f, 0.0115f), new Vector3(0.018f, 0.074f, 0.007f), matAnodizedBlack);
                    b.Box("PostR", new Vector3(0f, -0.045f, -0.0115f), new Vector3(0.018f, 0.074f, 0.007f), matAnodizedBlack);
                    for (int i = 0; i < 3; i++)
                        b.Box("Rung" + i, new Vector3(0f, -0.026f - i * 0.019f, 0f), new Vector3(0.015f, 0.005f, 0.020f), matGunmetal);
                    b.Box("Foot", new Vector3(0f, -0.084f, 0f), new Vector3(0.021f, 0.007f, 0.032f), matAnodizedBlack);
                    break;
                case GripType.Compact_Angled:
                    b.Box("Shoe", new Vector3(0f, -0.003f, 0f), new Vector3(0.024f, 0.009f, 0.066f), matGunmetal);
                    b.TubeX("Pin", new Vector3(0f, -0.004f, 0.018f), 0.005f, 0.027f, matSteel);
                    b.Box("Ramp", new Vector3(0f, -0.018f, -0.003f), new Vector3(0.022f, 0.018f, 0.054f), matAnodizedBlack, new Vector3(28f, 0f, 0f));
                    b.Box("Heel", new Vector3(0f, -0.022f, 0.022f), new Vector3(0.022f, 0.030f, 0.012f), matAnodizedBlack);
                    for (int i = 0; i < 3; i++)
                        b.Box("Rib" + i, new Vector3(0f, -0.016f - i * 0.0070f, -0.018f + i * 0.013f), new Vector3(0.0235f, 0.004f, 0.005f), matFdeTan, new Vector3(28f, 0f, 0f));
                    break;
                case GripType.Bipod:
                    // Flush Picatinny rail clamp + swivel stud + tension springs + notched telescoping legs
                    b.Box("RailClamp", new Vector3(0f, -0.002f, 0.030f), new Vector3(0.028f, 0.008f, 0.042f), matAnodizedBlack);
                    b.TubeX("ClampBolt", new Vector3(0f, -0.002f, 0.030f), 0.0052f, 0.033f, matSteel);
                    b.Box("Pivot", new Vector3(0f, -0.010f, 0.030f), new Vector3(0.032f, 0.013f, 0.036f), matGunmetal);
                    b.TubeX("HingePin", new Vector3(0f, -0.015f, 0.030f), 0.0075f, 0.040f, matSteel);
                    b.TubeZ("SpringL", new Vector3(-0.013f, -0.014f, 0.004f), 0.0058f, 0.034f, matSteel);
                    b.TubeZ("SpringR", new Vector3(0.013f, -0.014f, 0.004f), 0.0058f, 0.034f, matSteel);
                    b.TubeZ("LegL", new Vector3(-0.018f, -0.019f, -0.030f), 0.010f, 0.130f, matAnodizedBlack);
                    b.TubeZ("LegR", new Vector3(0.018f, -0.019f, -0.030f), 0.010f, 0.130f, matAnodizedBlack);
                    b.TubeZ("CollarL", new Vector3(-0.018f, -0.019f, -0.068f), 0.0128f, 0.012f, matSteel);
                    b.TubeZ("CollarR", new Vector3(0.018f, -0.019f, -0.068f), 0.0128f, 0.012f, matSteel);
                    b.TubeZ("FootL", new Vector3(-0.018f, -0.019f, -0.098f), 0.0155f, 0.014f, matSteel);
                    b.TubeZ("FootR", new Vector3(0.018f, -0.019f, -0.098f), 0.0155f, 0.014f, matSteel);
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
            if (TryAttachArt(root.transform, "barrel", type, sc))
            {
                GunsmithModule module = GunsmithModuleModel.Find(GunsmithModuleModel.Barrel, (int)type);
                  addedLength = sc * (module != null ? module.LengthM : type == BarrelType.Heavy_Long ? 0.092f : type == BarrelType.Fluted_Match ? 0.048f : type == BarrelType.Shrouded ? 0.085f : 0.010f);
                return root;
            }

            switch (type)
            {
                case BarrelType.Short_CQB:
                    // Compact CQB gas block + cross-pins + short fluted shroud + hollow muzzle protector
                    b.TubeZ("CqbCollar", new Vector3(0f, 0f, -0.035f * sc), 0.025f * sc, 0.068f * sc, matGunmetal);
                    b.Box("GasBlock", new Vector3(0f, 0.011f * sc, -0.045f * sc), new Vector3(0.018f * sc, 0.020f * sc, 0.026f * sc), matAnodizedBlack);
                    b.TubeX("GasPin1", new Vector3(0f, 0.010f * sc, -0.052f * sc), 0.0038f * sc, 0.020f * sc, matSteel);
                    b.TubeX("GasPin2", new Vector3(0f, 0.010f * sc, -0.038f * sc), 0.0038f * sc, 0.020f * sc, matSteel);
                    BuildHollowCircularRing(b, "ThreadProtector", new Vector3(0f, 0f, 0.003f * sc), 0.0055f * sc, 0.0050f * sc, 0.014f * sc, matSteel);
                    break;

                case BarrelType.Heavy_Long:
                    addedLength = 0.092f * sc;
                    b.TubeZ("HeavyCollar", new Vector3(0f, 0f, -0.020f * sc), 0.0245f * sc, 0.045f * sc, matAnodizedBlack);
                    b.TubeZ("ShoulderStep", new Vector3(0f, 0f, 0.005f * sc), 0.023f * sc, 0.010f * sc, matSteel);
                    BuildHollowCircularRing(b, "LongTube", new Vector3(0f, 0f, addedLength * 0.5f), 0.0055f * sc, 0.00525f * sc, addedLength, matGunmetal);
                    BuildHollowCircularRing(b, "HarmonicRing", new Vector3(0f, 0f, addedLength * 0.72f), 0.010f * sc, 0.0025f * sc, 0.012f * sc, matSteel);
                    BuildHollowCircularRing(b, "Crown", new Vector3(0f, 0f, addedLength - 0.002f * sc), 0.0055f * sc, 0.0048f * sc, 0.010f * sc, matSteel);
                    break;

                case BarrelType.Fluted_Match:
                    addedLength = 0.048f * sc;
                    b.TubeZ("MatchBase", new Vector3(0f, 0f, -0.022f * sc), 0.0225f * sc, 0.055f * sc, matSteel);
                    BuildHollowCircularRing(b, "MatchExt", new Vector3(0f, 0f, addedLength * 0.5f), 0.0052f * sc, 0.00455f * sc, addedLength, matSteel);
                    for (int i = 0; i < 6; i++)
                    {
                        float ang = i * 60f * 0.017453292f;
                        b.Box("FluteRib" + i, new Vector3(Mathf.Cos(ang) * 0.0095f * sc, Mathf.Sin(ang) * 0.0095f * sc, addedLength * 0.35f),
                            new Vector3(0.0026f * sc, 0.0026f * sc, (addedLength + 0.02f) * 0.85f), matAnodizedBlack);
                    }
                    BuildHollowCircularRing(b, "MatchCrown", new Vector3(0f, 0f, addedLength - 0.002f * sc), 0.0052f * sc, 0.0046f * sc, 0.010f * sc, matGunmetal);
                    break;
                case BarrelType.Shrouded:
                    addedLength = 0.085f * sc;
                    b.TubeZ("Nut", new Vector3(0f, 0f, -0.010f * sc), 0.026f * sc, 0.024f * sc, matGunmetal);
                    BuildHollowCircularRing(b, "Tube", new Vector3(0f, 0f, addedLength * 0.5f), 0.0052f * sc, 0.0036f * sc, addedLength, matSteel);
                    for (int r = 0; r < 4; r++)
                        BuildHollowCircularRing(b, "Hoop" + r, new Vector3(0f, 0f, (0.006f + r * 0.0235f) * sc), 0.0125f * sc, 0.0030f * sc, 0.007f * sc, matAnodizedBlack);
                    for (int i = 0; i < 6; i++)
                    {
                        float ang = (i * 60f + 30f) * 0.017453292f;
                        b.Box("Rail" + i, new Vector3(Mathf.Cos(ang) * 0.014f * sc, Mathf.Sin(ang) * 0.014f * sc, 0.0415f * sc),
                            new Vector3(0.0034f * sc, 0.0034f * sc, 0.076f * sc), matAnodizedBlack);
                    }
                    b.TubeZ("Spacer", new Vector3(0f, 0f, 0.0765f * sc), 0.026f * sc, 0.004f * sc, matAnodizedBlack);
                    break;
            }

            return root;
        }

        public static GameObject BuildStockUnit(Transform parent, StockType type, Vector3 stockAnchor, float lengthScale = 1f, float radialScale = 1f)
        {
            EnsureAssets();
            if (type == StockType.Stock) return null;

            GameObject root = new GameObject("ModStock_" + type);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = stockAnchor;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = new Vector3(
                Mathf.Clamp(radialScale, 0.80f, 1.20f),
                Mathf.Clamp(radialScale, 0.80f, 1.20f),
                Mathf.Clamp(lengthScale, 0.72f, 1.28f));
            if (TryAttachArt(root.transform, "stock", type)) return root;
            string mwpStock = type == StockType.Tactical_Buffer ? "att_mwp_collapsing_stock" : type == StockType.Sniper_CheekRest ? "att_mwp_fixed_stock" : type == StockType.Skeleton_Folded ? "att_mwp_folding_stock" : null;
            if (mwpStock != null && ExternalWeaponMeshLoader.TryAttachExternalAttachment(root.transform, mwpStock,
                new Vector3(0f, 0.006f - (type == StockType.Sniper_CheekRest ? 0.0586f : 0.052f), 0.032f),
                1f, ExternalWeaponMeshLoader.AttachmentMountMode.StockFace)) return root;

            var b = new PartBuilder(root.transform);
            switch (type)
            {
                case StockType.Skeleton_Folded:
                    b.Box("HingeBlock", new Vector3(0f, 0.005f, 0.02f), new Vector3(0.036f, 0.044f, 0.024f), matWarmGraphite);
                    b.Box("HingeSeamCollar", new Vector3(0f, 0.005f, 0.031f), new Vector3(0.039f, 0.047f, 0.005f), matTitaniumCollar);
                    b.TubeY("HingePin", new Vector3(-0.019f, 0.005f, 0.02f), 0.0075f, 0.048f, matTitaniumCollar);
                    b.Box("TopStrut", new Vector3(0f, 0.020f, -0.055f), new Vector3(0.016f, 0.014f, 0.145f), matWarmGraphite);
                    b.Box("BotStrut", new Vector3(0f, -0.024f, -0.058f), new Vector3(0.014f, 0.012f, 0.140f), matWarmGraphite, new Vector3(-8f, 0f, 0f));
                    b.Box("GussetBrace", new Vector3(0f, -0.002f, -0.068f), new Vector3(0.012f, 0.042f, 0.012f), matSteel, new Vector3(18f, 0f, 0f));
                    b.Box("MinimalButtpad", new Vector3(0f, -0.004f, -0.128f), new Vector3(0.028f, 0.088f, 0.016f), matWarmGraphite);
                    b.Box("RubberTip", new Vector3(0f, -0.004f, -0.137f), new Vector3(0.026f, 0.084f, 0.006f), matAnodizedBlack);
                    break;

                case StockType.Tactical_Buffer:
                    b.Box("EndPlate", new Vector3(0f, 0.008f, 0.026f), new Vector3(0.036f, 0.042f, 0.008f), matWarmGraphite);
                    b.TubeZ("CastleNut", new Vector3(0f, 0.012f, 0.016f), 0.038f, 0.014f, matTitaniumCollar);
                    b.TubeZ("BufferTube", new Vector3(0f, 0.012f, -0.045f), 0.032f, 0.145f, matGunmetal);
                    b.Box("IndexTrack", new Vector3(0f, -0.004f, -0.045f), new Vector3(0.010f, 0.008f, 0.132f), matAnodizedBlack);
                    // Sloped heel and open triangular web instead of a solid rectangular block.
                    b.Box("StockComb", new Vector3(0f, 0.009f, -0.072f), new Vector3(0.040f, 0.038f, 0.115f), matFdeTan);
                    b.Box("HeelBrace", new Vector3(0f, -0.031f, -0.077f), new Vector3(0.028f, 0.015f, 0.112f), matFdeTan, new Vector3(-28f, 0f, 0f));
                    b.Box("HeelPost", new Vector3(0f, -0.021f, -0.111f), new Vector3(0.033f, 0.066f, 0.018f), matFdeTan);
                    b.Box("LeverPivot", new Vector3(0f, -0.019f, -0.043f), new Vector3(0.021f, 0.028f, 0.014f), matGunmetal);
                    b.Box("AdjustLever", new Vector3(0f, -0.034f, -0.056f), new Vector3(0.016f, 0.014f, 0.054f), matAnodizedBlack, new Vector3(12f, 0f, 0f));
                    b.TubeX("QdSlingSocket", new Vector3(0.021f, 0.002f, -0.098f), 0.011f, 0.004f, matTitaniumCollar);
                    b.Box("CheekSaddle", new Vector3(0f, 0.030f, -0.068f), new Vector3(0.044f, 0.016f, 0.095f), matAnodizedBlack);
                    b.Box("RecoilPadPlate", new Vector3(0f, -0.008f, -0.120f), new Vector3(0.041f, 0.110f, 0.005f), matGunmetal);
                    b.Box("RecoilPad", new Vector3(0f, -0.008f, -0.132f), new Vector3(0.042f, 0.112f, 0.022f), matAnodizedBlack);
                    break;

                case StockType.Sniper_CheekRest:
                    b.Box("AdapterBlock", new Vector3(0f, 0.004f, 0.012f), new Vector3(0.038f, 0.052f, 0.020f), matWarmGraphite);
                    b.Box("AdapterCollar", new Vector3(0f, 0.004f, 0.022f), new Vector3(0.041f, 0.055f, 0.005f), matTitaniumCollar);
                    b.Box("PrecisionFrame", new Vector3(0f, -0.006f, -0.065f), new Vector3(0.040f, 0.084f, 0.142f), matOlive);
                    b.TubeY("GuideRodF", new Vector3(0f, 0.026f, -0.032f), 0.007f, 0.038f, matTitaniumCollar);
                    b.TubeY("GuideRodR", new Vector3(0f, 0.026f, -0.072f), 0.007f, 0.038f, matTitaniumCollar);
                    b.Box("CheekRiser", new Vector3(0f, 0.044f, -0.052f), new Vector3(0.044f, 0.024f, 0.092f), matAnodizedBlack);
                    b.TubeX("RiserDial", new Vector3(0.023f, 0.016f, -0.052f), 0.016f, 0.010f, matTitaniumCollar);
                    b.TubeY("MonoPodCollar", new Vector3(0f, -0.044f, -0.105f), 0.022f, 0.010f, matWarmGraphite);
                    b.TubeY("MonoPod", new Vector3(0f, -0.062f, -0.105f), 0.015f, 0.036f, matTitaniumCollar);
                    b.Box("HeavyPad", new Vector3(0f, -0.006f, -0.140f), new Vector3(0.044f, 0.120f, 0.026f), matAnodizedBlack);
                    b.Box("PadPlate", new Vector3(0f, -0.006f, -0.126f), new Vector3(0.042f, 0.114f, 0.005f), matSteel);
                    break;
                case StockType.Wire_PDW:
                    b.Box("EndPlate", new Vector3(0f, 0.004f, 0.022f), new Vector3(0.036f, 0.044f, 0.016f), matGunmetal);
                    for (int i = -1; i <= 1; i += 2)
                    {
                        b.TubeZ("Rod" + i, new Vector3(i * 0.0135f, 0.012f, -0.055f), 0.0075f, 0.150f, matSteel);
                        b.TubeZ("Sleeve" + i, new Vector3(i * 0.0135f, 0.012f, 0.004f), 0.0115f, 0.026f, matAnodizedBlack);
                    }
                    b.Box("Pad", new Vector3(0f, -0.014f, -0.132f), new Vector3(0.034f, 0.082f, 0.010f), matAnodizedBlack);
                    b.Box("Rubber", new Vector3(0f, -0.014f, -0.139f), new Vector3(0.032f, 0.078f, 0.006f), matGunmetal);
                    break;
                case StockType.Adjustable_DMR:
                    b.Box("EndPlate", new Vector3(0f, 0.004f, 0.022f), new Vector3(0.037f, 0.048f, 0.016f), matGunmetal);
                    b.TubeZ("Tube", new Vector3(0f, 0.010f, -0.050f), 0.030f, 0.140f, matAnodizedBlack);
                    b.Box("LowerSpar", new Vector3(0f, -0.036f, -0.070f), new Vector3(0.022f, 0.012f, 0.100f), matFdeTan, new Vector3(-14f, 0f, 0f));
                    b.Box("RearSpar", new Vector3(0f, -0.014f, -0.112f), new Vector3(0.030f, 0.086f, 0.014f), matFdeTan);
                    b.Box("Cheek", new Vector3(0f, 0.031f, -0.060f), new Vector3(0.036f, 0.014f, 0.088f), matFdeTan);
                    b.TubeX("CheekWheel", new Vector3(0f, 0.021f, -0.060f), 0.013f, 0.046f, matSteel);
                    b.TubeZ("LengthRod", new Vector3(0f, -0.010f, -0.124f), 0.012f, 0.014f, matSteel);
                    b.Box("Pad", new Vector3(0f, -0.010f, -0.137f), new Vector3(0.036f, 0.112f, 0.016f), matAnodizedBlack);
                    break;
            }

            return root;
        }

        public static GameObject BuildHandguardUnit(Transform parent, HandguardType type, Vector3 handguardCenter, float lengthScale = 1f, float radialScale = 1f)
        {
            EnsureAssets();
            if (type == HandguardType.Stock) return null;

            GameObject root = new GameObject("ModHandguard_" + type);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = handguardCenter;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = new Vector3(
                Mathf.Clamp(radialScale, 0.80f, 1.45f),
                Mathf.Clamp(radialScale, 0.80f, 1.45f),
                Mathf.Clamp(lengthScale, 0.38f, 2.35f));
            if (TryAttachArt(root.transform, "handguard", type)) return root;

            var b = new PartBuilder(root.transform);
            switch (type)
            {
                case HandguardType.Lightweight_MLOK:
                    b.Box("MLokShellL", new Vector3(-0.023f, 0f, 0f), new Vector3(0.006f, 0.036f, 0.165f), matAnodizedBlack);
                    b.Box("MLokShellR", new Vector3(0.023f, 0f, 0f), new Vector3(0.006f, 0.036f, 0.165f), matAnodizedBlack);
                    b.Box("MLokBottom", new Vector3(0f, -0.020f, 0f), new Vector3(0.040f, 0.006f, 0.165f), matAnodizedBlack);
                    b.Box("TopRail", new Vector3(0f, 0.021f, 0f), new Vector3(0.024f, 0.007f, 0.168f), matGunmetal);
                    BuildHollowCircularRing(b, "BarrelNutClamp", new Vector3(0f, 0f, -0.078f), 0.017f, 0.009f, 0.022f, matGunmetal);
                    b.TubeX("ClampScrew1", new Vector3(0f, -0.018f, -0.072f), 0.005f, 0.048f, matSteel);
                    b.TubeX("ClampScrew2", new Vector3(0f, -0.018f, -0.084f), 0.005f, 0.048f, matSteel);
                    for (int i = -2; i <= 2; i++)
                    {
                        b.Box("SlotL" + i, new Vector3(-0.0261f, 0f, i * 0.030f), new Vector3(0.001f, 0.007f, 0.021f), matAnodizedBlack);
                        b.Box("SlotR" + i, new Vector3(0.0261f, 0f, i * 0.030f), new Vector3(0.001f, 0.007f, 0.021f), matAnodizedBlack);
                        b.Box("TopTooth" + i, new Vector3(0f, 0.0255f, i * 0.028f), new Vector3(0.022f, 0.003f, 0.010f), matAnodizedBlack);
                    }
                    break;

                case HandguardType.Tactical_QuadRail:
                    b.Box("RailTop", new Vector3(0f, 0.024f, 0f), new Vector3(0.024f, 0.009f, 0.178f), matFdeTan);
                    b.Box("RailBot", new Vector3(0f, -0.024f, 0f), new Vector3(0.024f, 0.009f, 0.178f), matFdeTan);
                    b.Box("RailL", new Vector3(-0.025f, 0f, 0f), new Vector3(0.009f, 0.026f, 0.178f), matFdeTan);
                    b.Box("RailR", new Vector3(0.025f, 0f, 0f), new Vector3(0.009f, 0.026f, 0.178f), matFdeTan);
                    // 4 structural diagonal ribs connecting the rails into one rigid chassis
                    b.Box("GussetTL", new Vector3(-0.018f, 0.017f, 0f), new Vector3(0.014f, 0.005f, 0.168f), matAnodizedBlack, new Vector3(0f, 0f, 45f));
                    b.Box("GussetTR", new Vector3(0.018f, 0.017f, 0f), new Vector3(0.014f, 0.005f, 0.168f), matAnodizedBlack, new Vector3(0f, 0f, -45f));
                    b.Box("GussetBL", new Vector3(-0.018f, -0.017f, 0f), new Vector3(0.014f, 0.005f, 0.168f), matAnodizedBlack, new Vector3(0f, 0f, -45f));
                    b.Box("GussetBR", new Vector3(0.018f, -0.017f, 0f), new Vector3(0.014f, 0.005f, 0.168f), matAnodizedBlack, new Vector3(0f, 0f, 45f));
                    b.Box("ClampRing", new Vector3(0f, 0f, -0.082f), new Vector3(0.056f, 0.052f, 0.018f), matAnodizedBlack);
                    b.TubeX("ClampBolt", new Vector3(0f, -0.018f, -0.082f), 0.005f, 0.060f, matSteel);
                    for (int i = -2; i <= 2; i++)
                    {
                        b.Box("PicToothT" + i, new Vector3(0f, 0.0292f, i * 0.030f), new Vector3(0.022f, 0.0028f, 0.011f), matGunmetal);
                        b.Box("PicToothB" + i, new Vector3(0f, -0.0292f, i * 0.030f), new Vector3(0.022f, 0.0028f, 0.011f), matGunmetal);
                    }
                    break;

                case HandguardType.Carbon_FreeFloat:
                    // Hollow carbon tube so the barrel passes cleanly through without collision!
                    BuildHollowCircularRing(b, "CarbonTube", new Vector3(0f, 0f, 0.010f), 0.0195f, 0.0045f, 0.188f, matGunmetal);
                    BuildHollowCircularRing(b, "RearLock", new Vector3(0f, 0f, -0.082f), 0.0190f, 0.0075f, 0.020f, matSteel);
                    BuildHollowCircularRing(b, "FrontRing", new Vector3(0f, 0f, 0.102f), 0.0195f, 0.0050f, 0.008f, matAnodizedBlack);
                    b.Box("TopMiniRail", new Vector3(0f, 0.0255f, 0.055f), new Vector3(0.020f, 0.006f, 0.072f), matAnodizedBlack);
                    b.Box("BotMiniRail", new Vector3(0f, -0.0255f, 0.045f), new Vector3(0.018f, 0.005f, 0.056f), matAnodizedBlack);
                    break;
                case HandguardType.Skeleton_Frame:
                    b.Box("Top", new Vector3(0f, 0.0215f, 0f), new Vector3(0.024f, 0.007f, 0.165f), matGunmetal);
                    b.Box("Bottom", new Vector3(0f, -0.0200f, 0f), new Vector3(0.034f, 0.006f, 0.165f), matGunmetal);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        b.Box("Beam" + s, new Vector3(s * 0.0240f, 0f, 0f), new Vector3(0.004f, 0.008f, 0.165f), matGunmetal);
                        for (int i = -2; i <= 2; i++)
                            b.Box("Strut" + s + "_" + i, new Vector3(s * 0.0225f, 0f, i * 0.0385f), new Vector3(0.005f, 0.040f, 0.007f), matAnodizedBlack);
                    }
                    BuildHollowCircularRing(b, "RearLock", new Vector3(0f, 0f, -0.078f), 0.0175f, 0.0085f, 0.014f, matSteel);
                    for (int i = -3; i <= 3; i++)
                        b.Box("Tooth" + i, new Vector3(0f, 0.0262f, i * 0.0215f), new Vector3(0.021f, 0.0028f, 0.009f), matAnodizedBlack);
                    break;
                case HandguardType.Ribbed_Polymer:
                    for (int s = -1; s <= 1; s += 2)
                    {
                        b.Box("Side" + s, new Vector3(s * 0.0225f, 0f, 0f), new Vector3(0.007f, 0.034f, 0.165f), matFdeTan);
                        for (int i = -4; i <= 4; i++)
                            b.Box("Rib" + s + "_" + i, new Vector3(s * 0.0250f, 0f, i * 0.0175f), new Vector3(0.0035f, 0.030f, 0.007f), matFdeTan);
                    }
                    b.Box("Bottom", new Vector3(0f, -0.0195f, 0f), new Vector3(0.042f, 0.007f, 0.165f), matFdeTan);
                    b.Box("Top", new Vector3(0f, 0.0205f, 0f), new Vector3(0.036f, 0.007f, 0.165f), matFdeTan);
                    b.Box("CapF", new Vector3(0f, 0f, 0.0845f), new Vector3(0.050f, 0.046f, 0.005f), matGunmetal);
                    b.Box("CapR", new Vector3(0f, 0f, -0.0845f), new Vector3(0.050f, 0.046f, 0.005f), matGunmetal);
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
            b.Box("SpineRibL", new Vector3(-0.0136f, -h * 0.04f, 0f), new Vector3(0.0022f, h * 0.72f, 0.010f), matGunmetal, new Vector3(10f, 0f, 0f));
            b.Box("SpineRibR", new Vector3(0.0136f, -h * 0.04f, 0f), new Vector3(0.0022f, h * 0.72f, 0.010f), matGunmetal, new Vector3(10f, 0f, 0f));
            b.Box("FloorPlate", new Vector3(0f, -h * 0.52f, -0.010f), new Vector3(0.030f, 0.013f, 0.068f), matGunmetal, new Vector3(10f, 0f, 0f));
            b.Box("BaseTab", new Vector3(0f, -h * 0.56f, -0.012f), new Vector3(0.016f, 0.006f, 0.022f), matSteel, new Vector3(10f, 0f, 0f));
            b.Box("FeedLips", new Vector3(0f, h * 0.50f, 0.008f), new Vector3(0.022f, 0.014f, 0.056f), matSteel);

            if (type == MagAmmoType.Drum)
            {
                GameObject drum = new GameObject("PreviewDrum");
                drum.transform.SetParent(root.transform, false);
                drum.transform.localPosition = new Vector3(0f, -h * 0.5f, -0.010f);
                TryAttachArt(drum.transform, "mag", "drum");
            }
            else if (type == MagAmmoType.Coupled)
            {
                b.Box("TwinBody", new Vector3(-0.031f, -0.012f, 0f), new Vector3(0.026f, h, 0.062f), bodyMat, new Vector3(10f, 0f, 0f));
                b.Box("CouplerA", new Vector3(-0.0155f, 0.012f, 0f), new Vector3(0.064f, 0.011f, 0.070f), matGunmetal, new Vector3(10f, 0f, 0f));
                b.Box("CouplerB", new Vector3(-0.0155f, -0.022f, -0.006f), new Vector3(0.064f, 0.011f, 0.070f), matGunmetal, new Vector3(10f, 0f, 0f));
            }

            // Top visible cartridge peeking at feed lips
            Material bulletTipMat = type == MagAmmoType.Tracers_Red ? matGlowRed
                : (type == MagAmmoType.Tracers_Green ? matGlowGreen : matSteel);
            b.TubeZ("TopCartridge", new Vector3(0f, h * 0.55f, 0.010f), 0.011f, 0.042f, bulletTipMat);

            if (type == MagAmmoType.Tracers_Red || type == MagAmmoType.Tracers_Green)
            {
                Material tipMat = type == MagAmmoType.Tracers_Red ? matGlowRed : matGlowGreen;
                b.Box("TracerBand", new Vector3(0f, -h * 0.18f, 0f), new Vector3(0.0295f, 0.014f, 0.065f), tipMat, new Vector3(10f, 0f, 0f));
            }
            else if (type == MagAmmoType.Subsonic_Stealth)
            {
                b.Box("SubsonicBand", new Vector3(0f, -h * 0.18f, 0f), new Vector3(0.0295f, 0.012f, 0.065f), matSteel, new Vector3(10f, 0f, 0f));
            }
            else if (type == MagAmmoType.ExtendedMag)
            {
                b.Box("WindowStripL", new Vector3(-0.0138f, h * 0.05f, 0.012f), new Vector3(0.0018f, h * 0.42f, 0.009f), matSteel, new Vector3(10f, 0f, 0f));
                b.Box("WindowStripR", new Vector3(0.0138f, h * 0.05f, 0.012f), new Vector3(0.0018f, h * 0.42f, 0.009f), matSteel, new Vector3(10f, 0f, 0f));
            }

            return root;
        }
    }
}
