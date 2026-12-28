using System.Collections.Generic;
using CombatSandbox;
using DummyWarMod.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace DummyWarMod.Civilians
{
    /// <summary>
    /// High-craftsmanship DummyWar-native 3D character visual builder for Civilians (v2.4.0 Overhaul):
    /// - Eliminates duplicate spheres/eyes! Exposes organic FleshMeshes ("Surface") on Head, Neck & Hands so
    ///   DummyWar's native FleshDamage & animated blinking Eyes.Build attach seamlessly with 100% authentic human faces!
    /// - Uses organic rounded geometry (FleshMeshes.RoundedBox & FleshMeshes.Capsule) + procedural woven fabric textures
    ///   (denim twill, wool knit, quilted parka, herringbone tweed) instead of raw plastic Minecraft cubes!
    /// - Tailored multi-layered outfits, contoured sculpted hair, wire-rim glasses with open eye lenses, sneakers with soles,
    ///   and reactive SoldierLook-compatible Brows & Mouth!
    /// </summary>
    public static class CivilianVisualBuilder
    {
        private static readonly Dictionary<string, Material> matCache = new Dictionary<string, Material>();
        private static readonly Dictionary<string, Mesh> meshCache = new Dictionary<string, Mesh>();
        private static Shader cachedShader;

        private static Texture2D texDenim;
        private static Texture2D texKnit;
        private static Texture2D texQuilt;
        private static Texture2D texTweed;
        private static Texture2D texHairStrand;

        private static readonly Color[] SkinTones =
        {
            new Color(0.87f, 0.72f, 0.60f),
            new Color(0.83f, 0.67f, 0.55f),
            new Color(0.90f, 0.77f, 0.66f),
            new Color(0.76f, 0.60f, 0.47f)
        };

        private static readonly Color[] HairColors =
        {
            new Color(0.13f, 0.09f, 0.06f), // Dark espresso
            new Color(0.26f, 0.16f, 0.09f), // Chestnut
            new Color(0.62f, 0.50f, 0.31f), // Warm dark blonde
            new Color(0.07f, 0.07f, 0.08f), // Natural black
            new Color(0.45f, 0.21f, 0.12f), // Auburn
            new Color(0.34f, 0.25f, 0.17f)  // Ash brown
        };

        private static readonly Color[] ManTops =
        {
            new Color(0.15f, 0.23f, 0.34f), // Navy quilted jacket
            new Color(0.30f, 0.29f, 0.27f), // Charcoal field parka
            new Color(0.40f, 0.16f, 0.17f), // Burgundy bomber
            new Color(0.20f, 0.31f, 0.24f), // Pine work jacket
            new Color(0.14f, 0.15f, 0.17f), // Graphite hoodie-jacket
            new Color(0.48f, 0.39f, 0.28f)  // Camel wool sweater
        };

        private static readonly Color[] WomanTops =
        {
            new Color(0.52f, 0.15f, 0.20f), // Wine wool trench
            new Color(0.16f, 0.40f, 0.43f), // Deep teal cardigan
            new Color(0.76f, 0.70f, 0.61f), // Oatmeal knit coat
            new Color(0.64f, 0.48f, 0.20f), // Ochre winter coat
            new Color(0.38f, 0.21f, 0.40f), // Plum tailored jacket
            new Color(0.24f, 0.38f, 0.54f)  // Slate-blue parka
        };

        private static readonly Color[] ChildTops =
        {
            new Color(0.74f, 0.20f, 0.20f), // Crimson puffer hoodie
            new Color(0.18f, 0.42f, 0.74f), // Cobalt jacket
            new Color(0.82f, 0.65f, 0.16f), // Amber raincoat
            new Color(0.20f, 0.58f, 0.42f), // Seafoam hoodie
            new Color(0.80f, 0.40f, 0.16f), // Terracotta puffer
            new Color(0.48f, 0.36f, 0.66f)  // Soft violet sweater
        };

        private static readonly Color[] ElderlyTops =
        {
            new Color(0.38f, 0.34f, 0.29f), // Herringbone tweed coat
            new Color(0.24f, 0.27f, 0.33f), // Slate wool overcoat
            new Color(0.42f, 0.31f, 0.23f), // Walnut cardigan
            new Color(0.29f, 0.33f, 0.29f), // Olive wool coat
            new Color(0.42f, 0.25f, 0.29f), // Muted burgundy shawl-coat
            new Color(0.33f, 0.33f, 0.36f)  // Charcoal overcoat
        };

        private static readonly Color[] ShirtInnerColors =
        {
            new Color(0.86f, 0.85f, 0.82f), // Off-white tee
            new Color(0.22f, 0.24f, 0.27f), // Heather dark grey
            new Color(0.68f, 0.72f, 0.76f), // Light chambray
            new Color(0.78f, 0.72f, 0.62f)  // Warm cream knit
        };

        private static readonly Color[] BottomColors =
        {
            new Color(0.17f, 0.24f, 0.35f), // Indigo denim jeans
            new Color(0.14f, 0.14f, 0.16f), // Black slacks
            new Color(0.27f, 0.25f, 0.21f), // Olive-khaki chinos
            new Color(0.21f, 0.22f, 0.25f), // Dark charcoal trousers
            new Color(0.24f, 0.19f, 0.16f), // Espresso corduroy
            new Color(0.22f, 0.31f, 0.44f)  // Classic blue jeans
        };

        public static void ClearCaches()
        {
            foreach (KeyValuePair<string, Material> kv in matCache)
            {
                if (kv.Value != null) Object.Destroy(kv.Value);
            }
            matCache.Clear();

            foreach (KeyValuePair<string, Mesh> kv in meshCache)
            {
                if (kv.Value != null) Object.Destroy(kv.Value);
            }
            meshCache.Clear();

            if (texDenim != null) { Object.Destroy(texDenim); texDenim = null; }
            if (texKnit != null) { Object.Destroy(texKnit); texKnit = null; }
            if (texQuilt != null) { Object.Destroy(texQuilt); texQuilt = null; }
            if (texTweed != null) { Object.Destroy(texTweed); texTweed = null; }
            if (texHairStrand != null) { Object.Destroy(texHairStrand); texHairStrand = null; }

            cachedShader = null;
        }

        private static void EnsureTextures()
        {
            if (texDenim != null) return;
            texDenim = MakeFabricTex("Denim", 0);
            texKnit = MakeFabricTex("Knit", 1);
            texQuilt = MakeFabricTex("Quilt", 2);
            texTweed = MakeFabricTex("Tweed", 3);
            texHairStrand = MakeFabricTex("Hair", 4);
        }

        private static Texture2D MakeFabricTex(string name, int pattern)
        {
            const int S = 64;
            Texture2D t = new Texture2D(S, S, TextureFormat.RGBA32, true)
            {
                name = "CivTex_" + name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var cols = new Color32[S * S];

            // The woven patterns repeat every 64 texels. Wrap the low-frequency
            // variation too, so the same cloth does not acquire a tile border.
            // Keep the original quilting and hair pixel recipes unchanged.
            const int NoiseCells = 14; // 14 / 64 is close to the previous 0.22 frequency
            float[] tileNoise = null;
            if (pattern == 0 || pattern == 1 || pattern == 3)
            {
                tileNoise = new float[NoiseCells * NoiseCells];
                float sum = 0f;
                for (int i = 0; i < tileNoise.Length; i++)
                {
                    uint h;
                    unchecked
                    {
                        h = (uint)(i + 1) + (uint)(pattern + 1) * 0x9E3779B9u;
                        h = (h ^ (h >> 16)) * 0x7FEB352Du;
                        h = (h ^ (h >> 15)) * 0x846CA68Bu;
                        h ^= h >> 16;
                    }
                    tileNoise[i] = (h & 0x00FFFFFFu) * (1f / 16777215f);
                    sum += tileNoise[i];
                }

                // Recenter each deterministic field without clipping or changing
                // the weave's existing shade coefficients and material palette.
                float mean = sum / tileNoise.Length;
                float gain = 0.5f / Mathf.Max(mean, 1f - mean);
                for (int i = 0; i < tileNoise.Length; i++)
                    tileNoise[i] = 0.5f + (tileNoise[i] - mean) * gain;
            }
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float v = 0.92f;
                    float n = 0.5f;
                    if (tileNoise != null)
                    {
                        float u = (x + 0.5f) * (NoiseCells / (float)S);
                        float w = (y + 0.5f) * (NoiseCells / (float)S);
                        int ix = Mathf.FloorToInt(u);
                        int iy = Mathf.FloorToInt(w);
                        float fx = u - ix, fy = w - iy;
                        fx = fx * fx * (3f - 2f * fx);
                        fy = fy * fy * (3f - 2f * fy);
                        int nx = (ix + 1) % NoiseCells;
                        int ny = (iy + 1) % NoiseCells;
                        float a = Mathf.Lerp(tileNoise[iy * NoiseCells + ix], tileNoise[iy * NoiseCells + nx], fx);
                        float b0 = Mathf.Lerp(tileNoise[ny * NoiseCells + ix], tileNoise[ny * NoiseCells + nx], fx);
                        n = Mathf.Lerp(a, b0, fy);
                    }
                    if (pattern == 0) // Diagonal denim twill
                    {
                        int diag = (x + y * 2) & 3;
                        v = (diag < 2 ? 0.97f : 0.85f) + (n - 0.5f) * 0.08f;
                    }
                    else if (pattern == 1) // Ribbed knit wool
                    {
                        float rib = Mathf.Sin(x * 0.785398f) * 0.06f;
                        float loop = ((y & 3) == 0) ? -0.05f : 0.02f;
                        v = 0.92f + rib + loop + (n - 0.5f) * 0.06f;
                    }
                    else if (pattern == 2) // Quilted puffer / ripstop parka
                    {
                        int band = y & 15;
                        float seam = (band == 0 || band == 15) ? 0.76f : (0.94f + Mathf.Sin(band / 15f * 3.14159f) * 0.06f);
                        float rip = ((x & 3) == 0 || (y & 3) == 0) ? -0.02f : 0.01f;
                        v = seam + rip;
                    }
                    else if (pattern == 3) // Herringbone tweed
                    {
                        int zig = ((x & 7) < 4) ? ((x + y) & 3) : ((x - y + 64) & 3);
                        v = (zig < 2 ? 0.96f : 0.84f) + (n - 0.5f) * 0.07f;
                    }
                    else // Natural hair strand micro-variation
                    {
                        float strand = Mathf.PerlinNoise(x * 0.65f, y * 0.12f);
                        v = 0.84f + strand * 0.22f;
                    }
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 150, 255);
                    cols[y * S + x] = new Color32(b, b, b, 255);
                }
            }
            t.SetPixels32(cols);
            t.Apply(true);
            return t;
        }

        private static Material Mat(string key, Color color, float gloss = 0.08f, Texture2D fabric = null, float tile = 3f, float metallic = 0f)
        {
            EnsureTextures();
            if (matCache.TryGetValue(key, out Material m) && m != null) return m;
            if (cachedShader == null) cachedShader = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            m = new Material(cachedShader)
            {
                name = "Civ_" + key,
                color = color,
                enableInstancing = true,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (fabric != null)
            {
                m.mainTexture = fabric;
                // Integer circumference repeats keep both sides of a wrapped sleeve in phase.
                m.mainTextureScale = new Vector2(Mathf.Max(1f, Mathf.Round(tile)), tile);
            }
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            matCache[key] = m;
            return m;
        }

        private static void AssignUv(Mesh m, int capsuleSegments = 0)
        {
            if (m == null) return;
            Vector3[] verts = m.vertices;
            Vector3[] norms = m.normals;
            Vector2[] uvs = new Vector2[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 v = verts[i];
                if (capsuleSegments > 0)
                {
                    // FleshMeshes.Capsule emits each ring with segments + 1 vertices.
                    // Its duplicate endpoints occupy U=0 and U=1; an angle-derived
                    // wrap at a different edge would stretch the weave across one quad.
                    float u = (i % (capsuleSegments + 1)) / (float)capsuleSegments;
                    uvs[i] = new Vector2(u, v.y * 0.5f + 0.5f);
                }
                else
                {
                    Vector3 n = i < norms.Length ? norms[i] : Vector3.forward;
                    float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
                    if (ax >= ay && ax >= az) uvs[i] = new Vector2(v.z + 0.5f, v.y + 0.5f);
                    else if (ay >= ax && ay >= az) uvs[i] = new Vector2(v.x + 0.5f, v.z + 0.5f);
                    else uvs[i] = new Vector2(v.x + 0.5f, v.y + 0.5f);
                }
            }
            m.uv = uvs;
        }

        private static Mesh GetRoundedBox(Vector3 aspectSize, float bevelRatio, int divs = 8)
        {
            string key = $"RB_{Mathf.RoundToInt(aspectSize.x * 100)}_{Mathf.RoundToInt(aspectSize.y * 100)}_{Mathf.RoundToInt(aspectSize.z * 100)}_{Mathf.RoundToInt(bevelRatio * 100)}_{divs}";
            if (meshCache.TryGetValue(key, out Mesh m) && m != null) return m;
            float minDim = Mathf.Min(aspectSize.x, Mathf.Min(aspectSize.y, aspectSize.z));
            m = FleshMeshes.RoundedBox(aspectSize, minDim * bevelRatio, divs);
            AssignUv(m);
            m.name = key;
            m.hideFlags = HideFlags.HideAndDontSave;
            meshCache[key] = m;
            return m;
        }

        private static Mesh GetOrganicCapsule(float flat = 1f, int segs = 22)
        {
            string key = $"Capsule_{Mathf.RoundToInt(flat * 100)}_{segs}";
            if (meshCache.TryGetValue(key, out Mesh m) && m != null) return m;
            m = FleshMeshes.Capsule(segs, 7, 6, flat);
            AssignUv(m, capsuleSegments: segs);
            m.name = key;
            m.hideFlags = HideFlags.HideAndDontSave;
            meshCache[key] = m;
            return m;
        }

        /// <summary>One shared, open oval wire frame; dimensions match the old four bars.</summary>
        private static Mesh GetSpectacleRim()
        {
            const string key = "SpectacleRim";
            if (meshCache.TryGetValue(key, out Mesh m) && m != null) return m;

            const int around = 20;
            const int tube = 8;
            const int stride = tube + 1;
            const float tau = 6.283185307f;
            var vertices = new Vector3[(around + 1) * stride];
            var normals = new Vector3[vertices.Length];
            var indices = new int[around * tube * 6];

            for (int i = 0; i <= around; i++)
            {
                float a = tau * i / around;
                float c = Mathf.Cos(a), s = Mathf.Sin(a);
                Vector3 center = new Vector3(c * 0.019f, s * 0.015f, 0f);
                // Outward normal of the ellipse, rather than a stretched circular tube.
                Vector3 radial = new Vector3(c / 0.019f, s / 0.015f, 0f).normalized;
                for (int j = 0; j <= tube; j++)
                {
                    float b = tau * j / tube;
                    float cb = Mathf.Cos(b), sb = Mathf.Sin(b);
                    int k = i * stride + j;
                    vertices[k] = center + radial * (0.002f * cb) + Vector3.forward * (0.0025f * sb);
                    normals[k] = (radial * (cb / 0.002f) + Vector3.forward * (sb / 0.0025f)).normalized;
                }
            }

            int t = 0;
            for (int i = 0; i < around; i++)
                for (int j = 0; j < tube; j++)
                {
                    int k = i * stride + j;
                    indices[t++] = k;
                    indices[t++] = k + stride;
                    indices[t++] = k + 1;
                    indices[t++] = k + 1;
                    indices[t++] = k + stride;
                    indices[t++] = k + stride + 1;
                }

            m = new Mesh { name = key, hideFlags = HideFlags.HideAndDontSave };
            m.vertices = vertices;
            m.normals = normals;
            m.triangles = indices;
            m.RecalculateBounds();
            meshCache[key] = m;
            return m;
        }

        private static GameObject AddSculpted(
            Transform parent,
            string name,
            Mesh mesh,
            Vector3 localPos,
            Vector3 localScale,
            Material mat,
            Vector3 euler = default)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            if (euler.sqrMagnitude > 0.0001f) go.transform.localRotation = Quaternion.Euler(euler);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.On;
            return go;
        }

        private static bool FiniteVisualPoint(Vector3 p)
        {
            return !float.IsNaN(p.x) && !float.IsInfinity(p.x)
                && !float.IsNaN(p.y) && !float.IsInfinity(p.y)
                && !float.IsNaN(p.z) && !float.IsInfinity(p.z);
        }

        // Measure only the already-built decorative render mesh in a common
        // visual space. Its authored mesh may not have unit bounds.
        private static bool TryGetVisualBounds(GameObject piece, Transform space, out Bounds bounds)
        {
            bounds = default;
            if (piece == null || space == null || piece.GetComponent<MeshRenderer>() == null)
                return false;
            MeshFilter filter = piece.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return false;
            Bounds meshBounds = filter.sharedMesh.bounds;
            Vector3 lo = meshBounds.min, hi = meshBounds.max;
            for (int k = 0; k < 8; k++)
            {
                Vector3 corner = new Vector3((k & 1) == 0 ? lo.x : hi.x,
                    (k & 2) == 0 ? lo.y : hi.y, (k & 4) == 0 ? lo.z : hi.z);
                Vector3 local = space.InverseTransformPoint(piece.transform.TransformPoint(corner));
                if (!FiniteVisualPoint(local)) return false;
                if (k == 0) bounds = new Bounds(local, Vector3.zero);
                else bounds.Encapsulate(local);
            }
            return bounds.size.x > 0.0001f && bounds.size.y > 0.0001f && bounds.size.z > 0.0001f;
        }

        // A tiny decorative transition across a genuine positive gap. In each
        // transverse axis it stays strictly inside both original bounds.
        // Existing parts, their transforms and the source meshes never change.
        private static void AddVisualSeam(Transform parent, string name, GameObject first,
            GameObject second, Mesh seamMesh, Material material, int axis)
        {
            if (seamMesh == null || material == null || axis < 0 || axis > 2
                || !TryGetVisualBounds(first, parent, out Bounds a)
                || !TryGetVisualBounds(second, parent, out Bounds b)) return;
            if (a.center[axis] > b.center[axis]) { Bounds swap = a; a = b; b = swap; }
            float nearA = a.max[axis], nearB = b.min[axis];
            float gap = nearB - nearA;
            float smaller = Mathf.Min(a.size[axis], b.size[axis]);
            if (gap <= 0.0001f || gap > smaller * 0.50f) return;

            // Short overlap into both existing pieces to hide the join's edge.
            float inset = Mathf.Min(smaller * 0.16f, Mathf.Max(gap * 0.75f, smaller * 0.06f));
            Vector3 min = Vector3.Max(a.min, b.min), max = Vector3.Min(a.max, b.max);
            min[axis] = nearA - inset;
            max[axis] = nearB + inset;
            for (int d = 0; d < 3; d++)
            {
                if (d == axis) continue;
                float span = max[d] - min[d];
                if (span <= 0.0001f) return;
                // The shoulder yoke fills the upper overlap, not the lower
                // armpit space. Keep all sides within the original envelope.
                min[d] += span * (axis == 0 && d == 1 ? 0.24f : 0.08f);
                max[d] -= span * 0.08f;
            }
            Vector3 size = max - min, center = (min + max) * 0.5f;
            Bounds native = seamMesh.bounds;
            Vector3 nativeSize = native.size;
            if (!FiniteVisualPoint(size) || !FiniteVisualPoint(center)
                || !FiniteVisualPoint(nativeSize) || !FiniteVisualPoint(native.center)
                || size.x <= 0.0001f || size.y <= 0.0001f || size.z <= 0.0001f
                || nativeSize.x <= 0.0001f || nativeSize.y <= 0.0001f || nativeSize.z <= 0.0001f) return;
            Vector3 scale = new Vector3(size.x / nativeSize.x, size.y / nativeSize.y, size.z / nativeSize.z);
            Vector3 position = center - Vector3.Scale(native.center, scale);
            if (!FiniteVisualPoint(scale) || !FiniteVisualPoint(position)) return;
            AddSculpted(parent, name, seamMesh, position, scale, material);
        }

        /// <summary>
        /// Creates a cleanly scaled RagdollBody (0.72x for Youth/Child, 1.0x for Adult).
        /// </summary>
        public static RagdollBody CreateCivilianRagdoll(Vector3 position, Quaternion rotation, float scale)
        {
            if (Mathf.Abs(scale - 1f) < 0.01f)
            {
                return RagdollBody.Create(position, rotation);
            }

            GameObject obj = new GameObject("CivilianRagdoll");
            obj.transform.SetPositionAndRotation(position, rotation);
            RagdollBody rag = obj.AddComponent<RagdollBody>();
            float massScale = Mathf.Clamp(scale * scale * scale, 0.32f, 1.0f);

            HitZone MakePart(string label, BodyRegion region, Vector3 localPos, Vector3 size, float mass, bool capsule, bool head = false)
            {
                GameObject go = new GameObject(label);
                go.layer = 8;
                go.transform.SetParent(rag.transform, false);
                go.transform.localPosition = localPos * scale;
                Collider col;
                if (capsule || head)
                {
                    CapsuleCollider cc = go.AddComponent<CapsuleCollider>();
                    float headScale = head ? Mathf.Lerp(scale, 1f, 0.22f) : scale;
                    cc.radius = head ? (0.1275f * headScale) : (size.x * 0.5f * scale);
                    cc.height = head ? (0.305f * headScale) : (size.y * scale);
                    col = cc;
                }
                else
                {
                    BoxCollider bc = go.AddComponent<BoxCollider>();
                    bc.size = size * scale;
                    col = bc;
                }
                col.contactOffset = 0.003f;
                Rigidbody rb = go.AddComponent<Rigidbody>();
                rb.mass = Mathf.Max(0.35f, mass * massScale);
                rb.isKinematic = true;
                rb.drag = 0.06f;
                rb.angularDrag = 0.08f;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.solverIterations = 16;
                rb.solverVelocityIterations = 4;
                rb.maxAngularVelocity = 22f;
                rb.maxDepenetrationVelocity = 2f;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

                HitZone hz = go.AddComponent<HitZone>();
                hz.Owner = rag;
                hz.Body = rb;
                hz.Region = region;
                hz.Shape = col;
                hz.Index = rag.Parts.Count;
                rag.Parts.Add(hz);
                return hz;
            }

            rag.Pelvis = MakePart("Pelvis", BodyRegion.Pelvis, new Vector3(0f, 0.985f, 0f), new Vector3(0.35f, 0.235f, 0.24f), 11f, false);
            rag.Chest = MakePart("Chest", BodyRegion.Chest, new Vector3(0f, 1.265f, 0f), new Vector3(0.41f, 0.37f, 0.245f), 22f, false);
            rag.Head = MakePart("Head", BodyRegion.Head, new Vector3(0f, 1.675f, 0f), new Vector3(0.255f, 0.305f, 0.26f), 5f, false, true);

            rag.Connect(rag.Chest, rag.Pelvis, new Vector3(0f, 1.09f, 0f) * scale, -35f, 45f, 30f, 30f);
            rag.Connect(rag.Head, rag.Chest, new Vector3(0f, 1.48f, 0f) * scale, -45f, 45f, 55f, 35f);

            GameObject neck = new GameObject("Neck");
            neck.layer = 8;
            neck.transform.SetParent(rag.Chest.transform, false);
            neck.transform.localPosition = new Vector3(0f, 0.22f * scale, 0f);
            rag.Neck = neck.AddComponent<CapsuleCollider>();
            rag.Neck.radius = 0.062f * scale;
            rag.Neck.height = 0.18f * scale;
            rag.Neck.contactOffset = 0.003f;

            for (int i = 0; i < 2; i++)
            {
                float sgn = i == 0 ? -1f : 1f;
                string pfx = i == 0 ? "Left " : "Right ";
                rag.UpperArms[i] = MakePart(pfx + "upper arm", BodyRegion.UpperArm, new Vector3(sgn * 0.265f, 1.23f, 0f), new Vector3(0.14f, 0.44f, 0.14f), 3.2f, true);
                rag.Forearms[i] = MakePart(pfx + "forearm", BodyRegion.Forearm, new Vector3(sgn * 0.265f, 0.94f, 0f), new Vector3(0.115f, 0.4f, 0.115f), 2f, true);
                rag.Hands[i] = MakePart(pfx + "hand", BodyRegion.Hand, new Vector3(sgn * 0.265f, 0.73f, 0.01f), new Vector3(0.085f, 0.14f, 0.06f), 0.8f, false);
                rag.Thighs[i] = MakePart(pfx + "thigh", BodyRegion.Thigh, new Vector3(sgn * 0.105f, 0.70f, 0f), new Vector3(0.17f, 0.57f, 0.17f), 7.5f, true);
                rag.Shins[i] = MakePart(pfx + "shin", BodyRegion.Shin, new Vector3(sgn * 0.105f, 0.3075f, 0f), new Vector3(0.12f, 0.50f, 0.125f), 3.6f, true);
                rag.Feet[i] = MakePart(pfx + "foot", BodyRegion.Foot, new Vector3(sgn * 0.105f, 0.065f, 0.06f), new Vector3(0.14f, 0.125f, 0.28f), 1.2f, false);

                rag.Connect(rag.UpperArms[i], rag.Chest, new Vector3(sgn * 0.245f, 1.375f, 0f) * scale, -130f, 80f, 75f, 85f);
                rag.Connect(rag.Forearms[i], rag.UpperArms[i], new Vector3(sgn * 0.265f, 1.085f, 0f) * scale, -145f, 0f, 0f, 0f);
                rag.Connect(rag.Hands[i], rag.Forearms[i], new Vector3(sgn * 0.265f, 0.80f, 0f) * scale, -40f, 45f, 0f, 25f);
                rag.Connect(rag.Thighs[i], rag.Pelvis, new Vector3(sgn * 0.105f, 0.90f, 0f) * scale, -115f, 45f, 40f, 50f);
                rag.Connect(rag.Shins[i], rag.Thighs[i], new Vector3(sgn * 0.105f, 0.50f, 0f) * scale, 0f, 150f, 0f, 0f);
                rag.Connect(rag.Feet[i], rag.Shins[i], new Vector3(sgn * 0.105f, 0.115f, 0f) * scale, -40f, 40f, 0f, 20f);
            }

            Collider[] cols = rag.GetComponentsInChildren<Collider>();
            for (int i = 0; i < cols.Length; i++)
            {
                for (int j = i + 1; j < cols.Length; j++)
                {
                    Physics.IgnoreCollision(cols[i], cols[j], true);
                }
            }

            return rag;
        }

        /// <summary>
        /// Builds authentic, organic DummyWar-compatible human skin ("Surface") + tailored woven-fabric civilian clothing!
        /// IMPORTANT: Must be called BEFORE ReconstructionDemo.Instance.Register(target) so native FleshDamage & animated
        /// blinking Eyes.Build hook directly onto Head/Neck/Hands/Torso with ZERO duplicate spheres!
        /// </summary>
        public static void BuildVisuals(RagdollBody rag, in CivilianProfile profile)
        {
            if (rag == null || rag.Chest == null || rag.Head == null || rag.Pelvis == null) return;
            EnsureTextures();

            int v = profile.OutfitVariant & 0x7FFFFFFF;
            int v6 = v % 6;
            bool isChild = profile.Kind == CivilianKind.Child;
            bool isWoman = profile.Kind == CivilianKind.Woman;
            bool isElderly = profile.Kind == CivilianKind.Elderly;

            float sc = isChild ? profile.BodyScale : 1.0f;
            float headSc = isChild ? Mathf.Lerp(sc, 1f, 0.22f) : 1.0f;

            Material skinMat = Mat("Skin_" + (v % SkinTones.Length), SkinTones[v % SkinTones.Length], 0.10f);
            Color hairCol = isElderly
                ? ((v % 2 == 0) ? new Color(0.78f, 0.78f, 0.80f) : new Color(0.62f, 0.61f, 0.59f))
                : HairColors[v % HairColors.Length];
            Material hairMat = Mat($"Hair_{profile.Kind}_{v % 6}", hairCol, 0.14f, texHairStrand, 2.5f);

            Color topCol = isWoman ? WomanTops[v % WomanTops.Length]
                : (isChild ? ChildTops[v % ChildTops.Length]
                : (isElderly ? ElderlyTops[v % ElderlyTops.Length]
                : ManTops[v % ManTops.Length]));

            Texture2D topTex = isElderly ? texTweed : ((v % 2 == 0) ? texQuilt : texKnit);
            Material topMat = Mat($"ClothingTop_{profile.Kind}_{v % 6}", topCol, 0.07f, topTex, 3.2f);
            Material topDarkMat = Mat($"ClothingTrim_{profile.Kind}_{v % 6}", topCol * 0.76f, 0.07f, topTex, 3.2f);
            Material innerShirtMat = Mat("InnerShirt_" + (v % ShirtInnerColors.Length), ShirtInnerColors[v % ShirtInnerColors.Length], 0.06f, texKnit, 4f);

            int botIdx = (v + (int)profile.Kind) % BottomColors.Length;
            Texture2D botTex = (botIdx == 0 || botIdx == 5) ? texDenim : texTweed;
            Material botMat = Mat("ClothingBot_" + botIdx, BottomColors[botIdx], 0.07f, botTex, 3.5f);

            int shoeKeyIdx = isChild ? (v % 2) : ((v % 3 == 0) ? 0 : 1);
            Color shoeBodyCol = isChild
                ? (shoeKeyIdx == 0 ? new Color(0.18f, 0.24f, 0.36f) : new Color(0.55f, 0.18f, 0.18f))
                : (shoeKeyIdx == 0 ? new Color(0.16f, 0.12f, 0.10f) : new Color(0.11f, 0.11f, 0.12f));
            Material shoeMat = Mat($"Shoe_{profile.Kind}_{shoeKeyIdx}", shoeBodyCol, 0.16f);
            Material soleMat = isElderly
                ? Mat("ShoeSoleDark", new Color(0.06f, 0.06f, 0.06f), 0.12f)
                : Mat("ShoeSoleWhite", new Color(0.84f, 0.83f, 0.80f), 0.12f);

            Material browMat = isElderly
                ? Mat("Brow_Elderly", new Color(0.58f, 0.57f, 0.58f), 0.05f)
                : Mat($"Brow_{v % HairColors.Length}", hairCol * 0.75f, 0.05f);
            Material mouthMat = Mat(isWoman ? "Mouth_Woman" : "Mouth_Default", isWoman ? new Color(0.46f, 0.17f, 0.18f) : new Color(0.20f, 0.08f, 0.07f), 0.16f);

            Mesh torsoMesh = GetRoundedBox(new Vector3(0.40f, 0.37f, 0.24f), 0.26f, 10);
            Mesh pelvisMesh = GetRoundedBox(new Vector3(0.35f, 0.24f, 0.24f), 0.28f, 9);
            Mesh softDetail = GetRoundedBox(Vector3.one, 0.24f, 6);
            Mesh seamDetail = GetRoundedBox(Vector3.one, 0.18f, 3);
            Mesh limbCap = GetOrganicCapsule(1.0f, 22);
            Mesh headCap = GetOrganicCapsule(0.72f, 26);

            // =========================================================================
            // 1. TORSO, LAYERED JACKET/COAT, INNER SHIRT, LAPELS & POCKETS
            // =========================================================================
            float chestW = isWoman ? 0.365f : (isElderly ? 0.39f : 0.415f);
            float chestD = isWoman ? 0.232f : 0.248f;

            // Clothed torso mesh (NOT named "Surface" so FleshDamage.Initialize preserves our woven fabric texture!)
            GameObject jacketTorso = AddSculpted(rag.Chest.transform, "JacketTorso", torsoMesh, Vector3.zero, new Vector3(chestW, 0.375f, chestD) * sc, topMat);

            // Organic sculpted neck ("Surface")
            AddSculpted(rag.Chest.transform, "Neck Surface", limbCap, new Vector3(0f, 0.205f, -0.005f) * sc, new Vector3(0.118f, 0.085f, 0.118f) * sc, skinMat);

            // Inner crew-neck shirt triangle at upper chest + open jacket lapels + center zipper/placket + side pockets!
            AddSculpted(rag.Chest.transform, "InnerShirtV", softDetail, new Vector3(0f, 0.115f, chestD * 0.485f) * sc, new Vector3(0.105f, 0.125f, 0.022f) * sc, innerShirtMat);
            // The lower front placket continues below the inner shirt, within the existing coat silhouette.
            AddSculpted(rag.Chest.transform, "JacketPlacket", seamDetail,
                new Vector3(0f, -0.065f, chestD * 0.5f + 0.002f) * sc,
                new Vector3(0.018f, 0.182f, 0.010f) * sc, topDarkMat);
            for (int s = -1; s <= 1; s += 2)
            {
                AddSculpted(rag.Chest.transform, s < 0 ? "LapelL" : "LapelR", softDetail,
                    new Vector3(s * 0.072f, 0.125f, chestD * 0.49f) * sc,
                    new Vector3(0.052f, 0.145f, 0.024f) * sc, topDarkMat, new Vector3(0f, 0f, s * -16f));

                AddSculpted(rag.Chest.transform, s < 0 ? "PocketL" : "PocketR", softDetail,
                    new Vector3(s * chestW * 0.31f, -0.085f, chestD * 0.48f) * sc,
                    new Vector3(0.095f, 0.105f, 0.022f) * sc, topDarkMat, new Vector3(0f, 0f, s * 6f));
                AddSculpted(rag.Chest.transform, s < 0 ? "PocketLipL" : "PocketLipR", seamDetail,
                    new Vector3(s * (chestW * 0.31f - 0.0048f), -0.040f, chestD * 0.48f + 0.011f) * sc,
                    new Vector3(0.082f, 0.012f, 0.009f) * sc, topMat, new Vector3(0f, 0f, s * 6f));
            }
            // Back collar roll / folded hood on hoodies & parkas!
            bool hasHood = isChild || (!isElderly && v % 2 == 0);
            if (hasHood)
            {
                AddSculpted(rag.Chest.transform, "FoldedHood", torsoMesh,
                    new Vector3(0f, 0.165f, -chestD * 0.42f) * sc,
                    new Vector3(0.22f, 0.105f, 0.115f) * sc, topDarkMat, new Vector3(18f, 0f, 0f));
            }
            else
            {
                AddSculpted(rag.Chest.transform, "CollarBack", softDetail,
                    new Vector3(0f, 0.175f, -0.015f) * sc,
                    new Vector3(0.165f, 0.048f, 0.155f) * sc, topDarkMat);
            }

            // Pelvis & tailored coat hem / belted coat
            float pelvW = isWoman ? 0.355f : 0.348f;
            bool longCoat = (isWoman && v % 2 == 0) || isElderly;
            AddSculpted(rag.Pelvis.transform, "TrouserPelvis", pelvisMesh, Vector3.zero,
                new Vector3(pelvW, 0.238f, 0.238f) * sc, longCoat ? topMat : botMat);

            if (isWoman)
            {
                // Tailored belted coat hem or A-line skirt with soft rounded drape (no boxy cube!)
                AddSculpted(rag.Pelvis.transform, "WaistBelt", softDetail,
                    new Vector3(0f, 0.095f, 0f) * sc, new Vector3(pelvW * 1.03f, 0.036f, 0.246f) * sc, topDarkMat);
                if (v % 2 == 0)
                {
                    AddSculpted(rag.Pelvis.transform, "CoatSkirtDrape", torsoMesh,
                        new Vector3(0f, -0.10f, -0.005f) * sc, new Vector3(0.385f, 0.22f, 0.265f) * sc, topMat);
                }
            }
            else if (isElderly)
            {
                AddSculpted(rag.Pelvis.transform, "OvercoatHem", torsoMesh,
                    new Vector3(0f, -0.065f, -0.008f) * sc, new Vector3(0.385f, 0.21f, 0.258f) * sc, topMat);
                // Warm knitted scarf draped down front of chest!
                int scarfIdx = v % 3;
                Color scarfCol = scarfIdx == 0
                    ? new Color(0.52f, 0.22f, 0.18f)
                    : (scarfIdx == 1 ? new Color(0.20f, 0.34f, 0.28f) : new Color(0.56f, 0.44f, 0.22f));
                Material scarfMat = Mat("ElderlyScarf_" + scarfIdx, scarfCol, 0.06f, texKnit, 4f);
                AddSculpted(rag.Chest.transform, "KnitScarfNeck", softDetail,
                    new Vector3(0f, 0.168f, 0.01f) * sc, new Vector3(0.175f, 0.055f, 0.168f) * sc, scarfMat);
                AddSculpted(rag.Chest.transform, "KnitScarfTail", softDetail,
                    new Vector3(0.035f, 0.045f, chestD * 0.51f) * sc, new Vector3(0.065f, 0.21f, 0.022f) * sc, scarfMat, new Vector3(0f, 0f, -5f));
            }

            // =========================================================================
            // 2. ARMS, SLEEVE CUFFS & ORGANIC HANDS
            // =========================================================================
            for (int i = 0; i < 2; i++)
            {
                float armD = isWoman ? 0.118f : 0.136f;
                GameObject jacketSleeve = AddSculpted(rag.UpperArms[i].transform, "JacketUpperArm", limbCap, Vector3.zero,
                    new Vector3(armD, 0.215f, armD) * sc, topMat);
                if (isWoman || isElderly)
                    AddVisualSeam(rag.Chest.transform, "JacketShoulderJoin" + i, jacketTorso, jacketSleeve, softDetail, topMat, 0);
                AddSculpted(rag.Forearms[i].transform, "JacketForearm", limbCap, Vector3.zero,
                    new Vector3(armD * 0.86f, 0.195f, armD * 0.86f) * sc, topMat);
                AddSculpted(rag.Forearms[i].transform, "SleeveCuff", limbCap, new Vector3(0f, -0.155f, 0f) * sc,
                    new Vector3(armD * 0.90f, 0.032f, armD * 0.90f) * sc, topDarkMat);

                // Sculpted rounded hand + thumb!
                AddSculpted(rag.Hands[i].transform, "Hand Surface", torsoMesh, Vector3.zero,
                    new Vector3(0.078f, 0.132f, 0.052f) * sc, skinMat);
                float sgn = i == 0 ? 1f : -1f;
                AddSculpted(rag.Hands[i].transform, "Thumb", limbCap,
                    new Vector3(sgn * 0.034f, 0.015f, 0.022f) * sc,
                    new Vector3(0.026f, 0.036f, 0.026f) * sc, skinMat, new Vector3(-22f, 0f, sgn * -24f));
            }

            // =========================================================================
            // 3. LEGS & TWO-TONE SNEAKERS / SHOES (Upper + Sole + Toe Cap)
            // =========================================================================
            for (int i = 0; i < 2; i++)
            {
                float legD = isWoman ? 0.152f : 0.168f;
                AddSculpted(rag.Thighs[i].transform, "TrouserThigh", limbCap, Vector3.zero,
                    new Vector3(legD, 0.275f, legD) * sc, botMat);
                AddSculpted(rag.Shins[i].transform, "TrouserShin", limbCap, Vector3.zero,
                    new Vector3(legD * 0.78f, 0.245f, legD * 0.78f) * sc, botMat);

                // Sculpted rounded shoe upper + contrasting rubber outsole!
                Transform footTf = rag.Feet[i].transform;
                AddSculpted(footTf, "ShoeUpper", torsoMesh, new Vector3(0f, 0.008f, 0.005f) * sc,
                    new Vector3(0.128f, 0.096f, 0.258f) * sc, shoeMat);
                AddSculpted(footTf, "ShoeSole", softDetail, new Vector3(0f, -0.042f, 0.006f) * sc,
                    new Vector3(0.134f, 0.026f, 0.268f) * sc, soleMat);
                AddSculpted(footTf, "ShoeAnkleCollar", limbCap, new Vector3(0f, 0.048f, -0.055f) * sc,
                    new Vector3(0.105f, 0.035f, 0.108f) * sc, shoeMat);
            }

            // =========================================================================
            // 4. NATIVE DUMMYWAR HEAD ("Surface"), REACTIVE BROWS/MOUTH & SCULPTED HAIR!
            //    (NO duplicate sphere eyes! Native Eyes.Build creates real blinking eyes on adults!)
            // =========================================================================
            Transform headTf = rag.Head.transform;
            // Exact DummyWar Head face-plane dimensions matching Eyes.Make (eye center z=0.109956, r=0.0172 -> socket z~0.106, nose z=0.1215)
            GameObject headSurf = AddSculpted(headTf, "Head Surface", headCap, Vector3.zero,
                new Vector3(0.234f, 0.148f, 0.226f) * headSc, skinMat);
            // Tag Mesh name with "Capsule" so FleshDamage.Initialize recognizes it as the capsule head!
            headSurf.GetComponent<MeshFilter>().sharedMesh.name = "Head Capsule";

            // Subtle sculpted ears matching DummyWar's face plane (adults get sculpted Nose from Eyes.Build; child gets ChildNose below!)
            if (isChild)
            {
                AddSculpted(headTf, "ChildNose", softDetail, new Vector3(0f, -0.010f, 0.120f) * headSc,
                    new Vector3(0.026f, 0.038f, 0.026f) * headSc, skinMat, new Vector3(-8f, 0f, 0f));
            }
            for (int s = -1; s <= 1; s += 2)
            {
                AddSculpted(headTf, s < 0 ? "EarL" : "EarR", softDetail,
                    new Vector3(s * 0.118f, -0.004f, -0.008f) * headSc,
                    new Vector3(0.018f, 0.042f, 0.026f) * headSc, skinMat);
            }

            // Expressive DummyWar-matched Brows & Mouth (cleanly proud of the z=0.113 face surface!)
            for (int s = 0; s < 2; s++)
            {
                float sgn = s == 0 ? -1f : 1f;
                AddSculpted(headTf, s == 0 ? "Brow left" : "Brow right", softDetail,
                    new Vector3(sgn * 0.042f, 0.046f, 0.116f) * headSc,
                    new Vector3(0.040f, 0.009f, 0.014f) * headSc, browMat, new Vector3(0f, 0f, sgn * -5f));
            }
            AddSculpted(headTf, "Mouth", softDetail,
                new Vector3(0f, -0.056f, 0.115f) * headSc,
                new Vector3(0.040f, 0.0085f, 0.012f) * headSc, mouthMat);

            // For Child (where Target.enabled=false and Eyes.Build uses 1.0x unscaled offset if not built manually),
            // build clean, flat-fitted DummyWar eyes ONLY if child; adults get real blinking Eyes.Build from ReconstructionDemo.Register!
            if (isChild)
            {
                Material eyeWhite = Mat("ChildEyeWhite", new Color(0.94f, 0.94f, 0.94f), 0.35f);
                int irisIdx = v % 2;
                Material irisMat = Mat("ChildIris_" + irisIdx, irisIdx == 0 ? new Color(0.24f, 0.38f, 0.52f) : new Color(0.28f, 0.20f, 0.12f), 0.5f);
                Material pupilMat = Mat("ChildPupil", new Color(0.05f, 0.05f, 0.06f), 0.6f);
                for (int s = -1; s <= 1; s += 2)
                {
                    AddSculpted(headTf, "ChildEye_" + s, softDetail, new Vector3(s * 0.040f, 0.018f, 0.111f) * headSc, new Vector3(0.030f, 0.021f, 0.014f) * headSc, eyeWhite);
                    AddSculpted(headTf, "ChildIris_" + s, softDetail, new Vector3(s * 0.040f, 0.018f, 0.116f) * headSc, new Vector3(0.017f, 0.017f, 0.010f) * headSc, irisMat);
                    AddSculpted(headTf, "ChildPupil_" + s, softDetail, new Vector3(s * 0.040f, 0.018f, 0.119f) * headSc, new Vector3(0.009f, 0.009f, 0.008f) * headSc, pupilMat);
                }
            }

            // =========================================================================
            // 5. CONTOURED SCULPTED HAIRSTYLES, HATS & PROPS (Zero balloon spheres!)
            // =========================================================================
            if (isWoman)
            {
                if (v % 3 == 2)
                {
                    // Traditional folded headscarf / shawl hugging back & crown cleanly (strictly behind face z<=0.095 & above brows y>=0.068!)
                    Material scarfMat = Mat("WomanHeadscarf_" + v6, Color.Lerp(topCol, new Color(0.88f, 0.84f, 0.78f), 0.35f), 0.08f, texKnit, 3f);
                    AddSculpted(headTf, "ScarfCrown", headCap, new Vector3(0f, 0.078f, -0.028f) * headSc, new Vector3(0.250f, 0.074f, 0.240f) * headSc, scarfMat);
                    AddSculpted(headTf, "ScarfNape", torsoMesh, new Vector3(0f, -0.045f, -0.078f) * headSc, new Vector3(0.248f, 0.175f, 0.145f) * headSc, scarfMat);
                    AddSculpted(headTf, "Fringe", softDetail, new Vector3(0f, 0.096f, 0.088f) * headSc, new Vector3(0.155f, 0.024f, 0.046f) * headSc, hairMat, new Vector3(10f, 0f, 0f));
                }
                else
                {
                    // Sculpted layered hair: contoured crown behind face plane + high forehead bangs above eyebrows + side locks behind ears!
                    AddSculpted(headTf, "HairCrown", headCap, new Vector3(0f, 0.078f, -0.028f) * headSc, new Vector3(0.248f, 0.074f, 0.238f) * headSc, hairMat);
                    AddSculpted(headTf, "HairBangsL", softDetail, new Vector3(-0.036f, 0.096f, 0.088f) * headSc, new Vector3(0.115f, 0.024f, 0.046f) * headSc, hairMat, new Vector3(10f, -8f, 6f));
                    AddSculpted(headTf, "HairBangsR", softDetail, new Vector3(0.052f, 0.095f, 0.086f) * headSc, new Vector3(0.088f, 0.022f, 0.044f) * headSc, hairMat, new Vector3(10f, 10f, -8f));
                    for (int s = -1; s <= 1; s += 2)
                    {
                        AddSculpted(headTf, s < 0 ? "SideLockL" : "SideLockR", limbCap,
                            new Vector3(s * 0.116f, -0.035f, -0.012f) * headSc,
                            new Vector3(0.048f, 0.130f, 0.082f) * headSc, hairMat, new Vector3(6f, 0f, s * 4f));
                    }
                    AddSculpted(headTf, "HairBackDrape", torsoMesh, new Vector3(0f, -0.068f, -0.098f) * headSc,
                        new Vector3(0.238f, 0.235f, 0.095f) * headSc, hairMat, new Vector3(-6f, 0f, 0f));

                    if (v % 2 == 1)
                    {
                        AddSculpted(headTf, "HairBun", headCap, new Vector3(0f, -0.035f, -0.155f) * headSc,
                            new Vector3(0.105f, 0.058f, 0.095f) * headSc, hairMat);
                    }
                }

                if (v % 2 == 0)
                {
                    Material bagMat = Mat("LeatherBag", new Color(0.26f, 0.15f, 0.10f), 0.28f);
                    Material strapMat = Mat("StrapMat", new Color(0.20f, 0.11f, 0.08f), 0.20f);
                    AddSculpted(rag.Pelvis.transform, "ShoulderBag", torsoMesh,
                        new Vector3(0.205f, -0.015f, 0.015f) * sc, new Vector3(0.072f, 0.165f, 0.195f) * sc, bagMat);
                    // Slim diagonal crossbody strap from left shoulder to right hip (front, back & shoulder cap)
                    AddSculpted(rag.Chest.transform, "BagStrapFront", softDetail,
                        new Vector3(0.03f, 0.005f, chestD * 0.505f) * sc, new Vector3(0.024f, 0.415f, 0.014f) * sc,
                        strapMat, new Vector3(0f, 0f, 39f));
                    AddSculpted(rag.Chest.transform, "BagStrapBack", softDetail,
                        new Vector3(0.03f, 0.005f, -chestD * 0.505f) * sc, new Vector3(0.024f, 0.415f, 0.014f) * sc,
                        strapMat, new Vector3(0f, 0f, 39f));
                    AddSculpted(rag.Chest.transform, "BagStrapShoulder", softDetail,
                        new Vector3(-0.105f, 0.186f, 0f) * sc, new Vector3(0.028f, 0.014f, chestD * 1.01f) * sc,
                        strapMat);
                }
            }
            else if (profile.Kind == CivilianKind.Man)
            {
                if (v % 3 == 1)
                {
                    // Ribbed cuffed knit beanie sitting cleanly on upper forehead (y>=0.070, well above eyebrows y=0.046!)
                    Material beanieMat = Mat("ManBeanie_" + v6, Color.Lerp(topCol, new Color(0.14f, 0.14f, 0.16f), 0.55f), 0.06f, texKnit, 4f);
                    AddSculpted(headTf, "BeanieCrown", headCap, new Vector3(0f, 0.092f, -0.022f) * headSc, new Vector3(0.244f, 0.066f, 0.236f) * headSc, beanieMat);
                    AddSculpted(headTf, "BeanieCuff", softDetail, new Vector3(0f, 0.084f, -0.014f) * headSc, new Vector3(0.250f, 0.030f, 0.242f) * headSc, beanieMat, new Vector3(-4f, 0f, 0f));
                }
                else if (v % 3 == 2)
                {
                    // Casual baseball cap + short side hair (visor high above eyes!)
                    Material capMat = Mat("ManCap_" + v6, topDarkMat.color, 0.10f, texTweed, 3f);
                    AddSculpted(headTf, "CapDome", headCap, new Vector3(0f, 0.088f, -0.020f) * headSc, new Vector3(0.244f, 0.066f, 0.238f) * headSc, capMat);
                    AddSculpted(headTf, "CapVisor", softDetail, new Vector3(0f, 0.082f, 0.128f) * headSc, new Vector3(0.165f, 0.013f, 0.105f) * headSc, capMat, new Vector3(-3f, 0f, 0f));
                    AddSculpted(headTf, "HairNape", softDetail, new Vector3(0f, 0.005f, -0.115f) * headSc, new Vector3(0.21f, 0.085f, 0.055f) * headSc, hairMat);
                }
                else
                {
                    // Sculpted parted short hair + sideburns + optional neat trimmed beard!
                    AddSculpted(headTf, "HairTop", headCap, new Vector3(0f, 0.082f, -0.026f) * headSc, new Vector3(0.242f, 0.070f, 0.236f) * headSc, hairMat);
                    AddSculpted(headTf, "HairQuiff", softDetail, new Vector3(0.015f, 0.098f, 0.084f) * headSc, new Vector3(0.155f, 0.024f, 0.058f) * headSc, hairMat, new Vector3(8f, 0f, -4f));
                    for (int s = -1; s <= 1; s += 2)
                    {
                        AddSculpted(headTf, s < 0 ? "SideburnL" : "SideburnR", softDetail,
                            new Vector3(s * 0.118f, 0.018f, -0.005f) * headSc, new Vector3(0.020f, 0.072f, 0.058f) * headSc, hairMat);
                    }
                    if (v % 2 == 0)
                    {
                        AddSculpted(headTf, "TrimmedBeard", headCap, new Vector3(0f, -0.078f, 0.006f) * headSc,
                            new Vector3(0.205f, 0.054f, 0.195f) * headSc, hairMat);
                    }
                }

                if (v % 2 == 1)
                {
                    Material packMat = Mat("Daypack_" + v6, new Color(0.18f, 0.20f, 0.22f), 0.12f, texQuilt, 2.5f);
                    AddSculpted(rag.Chest.transform, "Daypack", torsoMesh,
                        new Vector3(0f, -0.005f, -0.175f) * sc, new Vector3(0.265f, 0.315f, 0.125f) * sc, packMat);
                }
            }
            else if (isChild)
            {
                // Sculpted youth hair (crown strictly behind face plane & fringe above eyebrows so ChildEye_* are 100% visible!)
                AddSculpted(headTf, "YouthHairCrown", headCap, new Vector3(0f, 0.080f, -0.026f) * headSc, new Vector3(0.244f, 0.070f, 0.236f) * headSc, hairMat);
                AddSculpted(headTf, "YouthFringe", softDetail, new Vector3(0f, 0.095f, 0.086f) * headSc, new Vector3(0.155f, 0.024f, 0.048f) * headSc, hairMat, new Vector3(10f, 0f, 0f));
                if (v % 2 == 1)
                {
                    for (int s = -1; s <= 1; s += 2)
                    {
                        AddSculpted(headTf, s < 0 ? "TwinBunL" : "TwinBunR", headCap,
                            new Vector3(s * 0.132f, 0.045f, -0.035f) * headSc, new Vector3(0.085f, 0.055f, 0.085f) * headSc, hairMat);
                    }
                }

                Color packCol = ChildTops[(v + 2) % ChildTops.Length];
                Material kidPackMat = Mat("YouthPack_" + v6, packCol, 0.12f, texQuilt, 2.5f);
                AddSculpted(rag.Chest.transform, "SchoolPack", torsoMesh,
                    new Vector3(0f, -0.015f, -0.165f) * sc, new Vector3(0.245f, 0.275f, 0.118f) * sc, kidPackMat);
                AddSculpted(rag.Chest.transform, "SchoolPocket", softDetail,
                    new Vector3(0f, -0.065f, -0.225f) * sc, new Vector3(0.195f, 0.135f, 0.035f) * sc, Mat("PackTrim_" + v6, packCol * 0.78f, 0.12f));
            }
            else // Elderly
            {
                // Silver temple/nape hair + classic tweed flat cap + HOLLOW wire-rim spectacles (so real blinking eyes show cleanly!) + curved J-handle cane!
                for (int s = -1; s <= 1; s += 2)
                {
                    AddSculpted(headTf, s < 0 ? "SilverTempleL" : "SilverTempleR", softDetail,
                        new Vector3(s * 0.120f, 0.025f, -0.015f) * headSc, new Vector3(0.028f, 0.080f, 0.135f) * headSc, hairMat);
                }
                AddSculpted(headTf, "SilverNape", softDetail, new Vector3(0f, 0.018f, -0.115f) * headSc, new Vector3(0.22f, 0.095f, 0.065f) * headSc, hairMat);

                if (v % 2 == 0)
                {
                    // Sculpted rounded tweed flat cap (ivy cap)
                    Material capMat = Mat("FlatCap_" + v6, topDarkMat.color, 0.08f, texTweed, 4f);
                    AddSculpted(headTf, "FlatCapCrown", headCap, new Vector3(0f, 0.092f, 0.008f) * headSc,
                        new Vector3(0.268f, 0.058f, 0.285f) * headSc, capMat, new Vector3(7f, 0f, 0f));
                    AddSculpted(headTf, "FlatCapVisor", softDetail, new Vector3(0f, 0.078f, 0.138f) * headSc,
                        new Vector3(0.175f, 0.014f, 0.075f) * headSc, capMat, new Vector3(10f, 0f, 0f));
                }
                else
                {
                    AddSculpted(headTf, "SilverCrown", headCap, new Vector3(0f, 0.055f, -0.022f) * headSc,
                        new Vector3(0.256f, 0.098f, 0.255f) * headSc, hairMat);
                }

                // Continuous wire-rim spectacles with open lens centers and unobstructed eyes.
                Material wireMat = Mat("WireSpectacles", new Color(0.32f, 0.28f, 0.22f), 0.62f, null, 3f, 0.80f);
                AddSculpted(headTf, "GlassesBridge", seamDetail, new Vector3(0f, 0.022f, 0.131f) * headSc, new Vector3(0.048f, 0.004f, 0.005f) * headSc, wireMat);
                Mesh frame = GetSpectacleRim();
                for (int s = -1; s <= 1; s += 2)
                {
                    float cx = s * 0.043f;
                    AddSculpted(headTf, "Rim_" + s, frame,
                        new Vector3(cx, 0.021f, 0.130f) * headSc, Vector3.one * headSc, wireMat);
                }

                // Classic polished wooden walking cane with curved ergonomic J-handle & rubber tip
                Material caneMat = Mat("PolishedWoodCane", new Color(0.32f, 0.18f, 0.09f), 0.36f);
                AddSculpted(rag.Hands[1].transform, "WalkingCaneShaft", limbCap,
                    new Vector3(0.018f, -0.34f, 0.055f) * sc, new Vector3(0.022f, 0.37f, 0.022f) * sc, caneMat);
                AddSculpted(rag.Hands[1].transform, "CaneGripTop", limbCap,
                    new Vector3(0.018f, 0.035f, 0.018f) * sc, new Vector3(0.025f, 0.055f, 0.025f) * sc, caneMat, new Vector3(90f, 0f, 0f));
                AddSculpted(rag.Hands[1].transform, "CaneRubberTip", limbCap,
                    new Vector3(0.018f, -0.71f, 0.055f) * sc, new Vector3(0.026f, 0.022f, 0.026f) * sc, soleMat);
            }
        }
    }
}
