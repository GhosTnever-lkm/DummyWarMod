using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Realistic close-range explosion dismemberment & severed-limb visual/audio integration:
    /// 1. Synchronizes vanilla ReconstructionDemo.Dismemberment with ModConfig.EnableBlastDismemberment.
    /// 2. Evaluates LOS-protected blast proximity on ReconstructionDemo.Detonate (capped max 4/blast, 2/victim).
    /// 3. On ArenaTarget.LoseLimb: cleanly detaches severed limb triangles from UniformSkin (zero rubber-taffy!),
    ///    restores detached HitZone + descendants' Surface renderers, spawns pooled 3D torn crimson stumps with
    ///    protruding white broken bone caps on BOTH cut faces (capped max 24 globally), emits arterial blood spray,
    ///    and plays bone-shatter scream or cuts off decapitated voice.
    /// </summary>
    public static class BlastDismembermentPatches
    {
        private const int MaxSeverPerStandardBlast = 2;
        private const int MaxSeverPerHeavyBlast = 3;
        private const int MaxSeverPerVictimStandard = 1;
        private const int MaxSeverPerVictimHeavy = 2;
        private const int MaxGlobalStumps = 24;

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

        private static Material matStumpFlesh;
        private static Material matStumpCore;
        private static Material matStumpBone;
        private static Mesh meshStumpCap;
        private static Mesh meshBrokenBone;

        public static void ResetSceneState()
        {
            for (int i = 0; i < activeStumps.Count; i++)
            {
                if (activeStumps[i] != null) UnityEngine.Object.Destroy(activeStumps[i]);
            }
            activeStumps.Clear();
            candidateScratch.Clear();
            descScratch.Clear();
            loseLimbDescScratch.Clear();
            preLostDescScratch.Clear();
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
            return Quaternion.LookRotation(fwd, up);
        }

        private static void EnsureStumpAssets()
        {
            if (matStumpFlesh != null && matStumpCore != null && matStumpBone != null
                && meshStumpCap != null && meshBrokenBone != null)
                return;

            Shader std = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            if (std == null) return;

            if (matStumpFlesh == null)
            {
                matStumpFlesh = new Material(std)
                {
                    name = "Mod_SeveredStumpFlesh",
                    color = new Color(0.28f, 0.016f, 0.020f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matStumpFlesh.HasProperty("_Glossiness")) matStumpFlesh.SetFloat("_Glossiness", 0.76f);
                if (matStumpFlesh.HasProperty("_Metallic")) matStumpFlesh.SetFloat("_Metallic", 0.02f);
            }

            if (matStumpCore == null)
            {
                matStumpCore = new Material(std)
                {
                    name = "Mod_SeveredStumpMarrow",
                    color = new Color(0.11f, 0.008f, 0.010f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matStumpCore.HasProperty("_Glossiness")) matStumpCore.SetFloat("_Glossiness", 0.65f);
            }

            if (matStumpBone == null)
            {
                matStumpBone = new Material(std)
                {
                    name = "Mod_SeveredBrokenBone",
                    color = new Color(0.88f, 0.84f, 0.76f),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (matStumpBone.HasProperty("_Glossiness")) matStumpBone.SetFloat("_Glossiness", 0.34f);
                if (matStumpBone.HasProperty("_Metallic")) matStumpBone.SetFloat("_Metallic", 0.0f);
            }

            if (meshStumpCap == null)
            {
                meshStumpCap = BuildUnitStumpCapMesh();
            }
            if (meshBrokenBone == null)
            {
                meshBrokenBone = BuildUnitBrokenBoneMesh();
            }
        }

        /// <summary>
        /// Builds a jagged wet torn-flesh stump cap (unit XY radius = 1.0, extending from z = -0.35 sleeve to z = +0.22 lip)
        /// oriented along +Z outward cut normal. Double-sided cap + tapered cuff so it reads cleanly from any angle.
        /// </summary>
        private static Mesh BuildUnitStumpCapMesh()
        {
            const int segs = 12;
            var verts = new List<Vector3>(segs * 3 + 2);
            var norms = new List<Vector3>(segs * 3 + 2);
            var tris = new List<int>(segs * 18);

            // Center vertex of front cut face (index 0)
            verts.Add(new Vector3(0f, 0f, 0.10f));
            norms.Add(Vector3.forward);

            // Ring 1 (front ragged lip: indices 1..segs)
            // Ring 2 (back cuff sleeve tucked into limb: indices segs+1..2*segs)
            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                float jag = 0.88f + 0.24f * Mathf.PerlinNoise(cx * 2.4f + 5.1f, sy * 2.4f + 2.7f);
                float zJag = 0.14f + 0.12f * Mathf.PerlinNoise(cx * 3.1f + 1.3f, sy * 3.1f - 4.2f);
                verts.Add(new Vector3(cx * jag, sy * jag, zJag));
                norms.Add(new Vector3(cx * 0.45f, sy * 0.45f, 0.89f).normalized);
            }
            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                verts.Add(new Vector3(cx * 0.96f, sy * 0.96f, -0.36f));
                norms.Add(new Vector3(cx, sy, -0.15f).normalized);
            }

            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                int f0 = 1 + i;
                int f1 = 1 + next;
                int b0 = 1 + segs + i;
                int b1 = 1 + segs + next;

                // Front cut face (+Z front-facing: Cross(f0, f1) = +Z)
                tris.Add(0); tris.Add(f0); tris.Add(f1);
                // Side torn cuff (outward radial normal)
                tris.Add(b0); tris.Add(b1); tris.Add(f0);
                tris.Add(b1); tris.Add(f1); tris.Add(f0);
                // Back-side safeguard for ragged lip overhang
                tris.Add(b0); tris.Add(f0); tris.Add(b1);
                tris.Add(b1); tris.Add(f0); tris.Add(f1);
            }

            Mesh m = new Mesh { name = "ModSeveredStumpCapMesh", hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// Builds a jagged splintered broken bone cylinder (unit XY radius = 1.0, protruding from z = -0.10 to ~1.05).
        /// </summary>
        private static Mesh BuildUnitBrokenBoneMesh()
        {
            const int segs = 8;
            var verts = new List<Vector3>(segs * 2 + 1);
            var norms = new List<Vector3>(segs * 2 + 1);
            var tris = new List<int>(segs * 12);

            // Base ring (0..segs-1) and jagged broken tip ring (segs..2*segs-1)
            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                verts.Add(new Vector3(cx, sy, -0.10f));
                norms.Add(new Vector3(cx, sy, 0f));
            }
            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * 6.2831853f;
                float cx = Mathf.Cos(ang);
                float sy = Mathf.Sin(ang);
                // Oblique jagged fracture tip (higher on one side like a snapped diaphysis!)
                float tipZ = 0.72f + 0.34f * Mathf.Clamp01(0.5f + 0.5f * cx) + 0.14f * ((i & 1) == 0 ? 1f : -0.4f);
                float tipR = 0.84f + 0.12f * ((i & 1) == 0 ? 1f : -1f);
                verts.Add(new Vector3(cx * tipR, sy * tipR, tipZ));
                norms.Add(new Vector3(cx * 0.88f, sy * 0.88f, 0.46f).normalized);
            }

            // Tip center cap vertex (index 2*segs)
            int tipCenter = verts.Count;
            verts.Add(new Vector3(0f, 0f, 0.78f));
            norms.Add(Vector3.forward);

            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                int b0 = i;
                int b1 = next;
                int t0 = segs + i;
                int t1 = segs + next;

                // Outer cylinder shaft (outward radial normal)
                tris.Add(b0); tris.Add(b1); tris.Add(t0);
                tris.Add(b1); tris.Add(t1); tris.Add(t0);
                // Fractured bone end face (+Z)
                tris.Add(tipCenter); tris.Add(t0); tris.Add(t1);
            }

            Mesh m = new Mesh { name = "ModBrokenBoneCapMesh", hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        private static void SpawnSeveredStump(HitZone hostZone, Vector3 cutWorld, Vector3 outwardDir, BodyRegion severedRegion, bool isProximalSide)
        {
            if (hostZone == null) return;
            EnsureStumpAssets();
            if (matStumpFlesh == null || matStumpCore == null || matStumpBone == null
                || meshStumpCap == null || meshBrokenBone == null) return;

            // Prune destroyed stumps (e.g. from scene transitions) and enforce global budget (max 24)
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
            switch (severedRegion)
            {
                case BodyRegion.Thigh:
                    stumpRadius = 0.082f;
                    boneRadius = 0.015f;
                    boneLen = 0.032f;
                    break;
                case BodyRegion.Shin:
                    stumpRadius = 0.056f;
                    boneRadius = 0.010f;
                    boneLen = 0.028f;
                    dualBone = true; // Tibia + Fibula
                    break;
                case BodyRegion.UpperArm:
                    stumpRadius = 0.058f;
                    boneRadius = 0.012f;
                    boneLen = 0.028f;
                    break;
                case BodyRegion.Forearm:
                    stumpRadius = 0.044f;
                    boneRadius = 0.0085f;
                    boneLen = 0.025f;
                    dualBone = true; // Radius + Ulna
                    break;
                case BodyRegion.Head:
                    stumpRadius = 0.062f;
                    boneRadius = 0.014f;
                    boneLen = 0.026f;
                    break;
                default: // Hand / Foot
                    stumpRadius = 0.036f;
                    boneRadius = 0.008f;
                    boneLen = 0.018f;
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

            // 1. Wet torn crimson stump cap
            GameObject cap = new GameObject("ModSeveredStump_Cap");
            cap.transform.SetParent(root.transform, false);
            cap.transform.localScale = new Vector3(stumpRadius, stumpRadius, stumpRadius * 0.95f);
            cap.AddComponent<MeshFilter>().sharedMesh = meshStumpCap;
            MeshRenderer capMr = cap.AddComponent<MeshRenderer>();
            capMr.sharedMaterial = matStumpFlesh;
            capMr.shadowCastingMode = ShadowCastingMode.Off;

            // 2. Dark central muscle/artery cavity inset
            GameObject core = new GameObject("ModSeveredStump_Core");
            core.transform.SetParent(root.transform, false);
            core.transform.localPosition = new Vector3(0f, 0f, stumpRadius * 0.14f);
            core.transform.localScale = new Vector3(stumpRadius * 0.56f, stumpRadius * 0.56f, stumpRadius * 0.45f);
            core.AddComponent<MeshFilter>().sharedMesh = meshStumpCap;
            MeshRenderer coreMr = core.AddComponent<MeshRenderer>();
            coreMr.sharedMaterial = matStumpCore;
            coreMr.shadowCastingMode = ShadowCastingMode.Off;

            // 3. Protruding broken white bone tip(s)
            if (dualBone)
            {
                for (int k = 0; k < 2; k++)
                {
                    float offsetX = (k == 0 ? -1f : 1f) * (stumpRadius * 0.28f);
                    float rScale = k == 0 ? boneRadius : (boneRadius * 0.72f);
                    float lScale = k == 0 ? boneLen : (boneLen * 0.80f);
                    GameObject bone = new GameObject("ModSeveredStump_Bone_" + k);
                    bone.transform.SetParent(root.transform, false);
                    bone.transform.localPosition = new Vector3(offsetX, 0f, stumpRadius * 0.10f);
                    bone.transform.localRotation = Quaternion.Euler(k == 0 ? 5f : -6f, k == 0 ? -4f : 7f, k * 140f);
                    bone.transform.localScale = new Vector3(rScale, rScale, lScale);
                    bone.AddComponent<MeshFilter>().sharedMesh = meshBrokenBone;
                    MeshRenderer bmr = bone.AddComponent<MeshRenderer>();
                    bmr.sharedMaterial = matStumpBone;
                    bmr.shadowCastingMode = ShadowCastingMode.Off;
                }
            }
            else
            {
                GameObject bone = new GameObject("ModSeveredStump_Bone");
                bone.transform.SetParent(root.transform, false);
                bone.transform.localPosition = new Vector3(0f, 0f, stumpRadius * 0.10f);
                bone.transform.localRotation = Quaternion.Euler(4f, -5f, isProximalSide ? 25f : 195f);
                bone.transform.localScale = new Vector3(boneRadius, boneRadius, boneLen);
                bone.AddComponent<MeshFilter>().sharedMesh = meshBrokenBone;
                MeshRenderer bmr = bone.AddComponent<MeshRenderer>();
                bmr.sharedMaterial = matStumpBone;
                bmr.shadowCastingMode = ShadowCastingMode.Off;
            }

            activeStumps.Add(root);
        }

        private static void RestoreLimbSurfaceRenderer(HitZone hz)
        {
            if (hz == null) return;
            Transform surf = hz.transform.Find("Surface");
            if (surf != null)
            {
                MeshRenderer mr = surf.GetComponent<MeshRenderer>();
                if (mr != null)
                {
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
            int drops = isMajorLimb ? 16 : 11;

            Optimization.OptimizationPatches.BypassDropletThrottle = true;
            try
            {
                for (int i = 0; i < drops; i++)
                {
                    Vector3 spread = UnityEngine.Random.insideUnitSphere * 0.42f;
                    Vector3 jet = (dir + Vector3.up * 0.25f + spread).normalized;
                    float spd = UnityEngine.Random.Range(2.2f, isMajorLimb ? 6.2f : 4.6f);
                    float vol = UnityEngine.Random.Range(0.24f, 0.62f);
                    float diam = Mathf.Pow(6f * vol * 1e-6f / 3.14159265f, 1f / 3f) * UnityEngine.Random.Range(1.15f, 1.55f);
                    demo.Droplets.Emit(cutWorld + dir * 0.02f, bodyVel + jet * spd, diam, vol, DropKind.Spray, srcId, 4.5f, 0f, 0.98f, 0, -1);
                }

                // Bright arterial aerosol mist burst right at amputation point
                for (int p = 0; p < 2; p++)
                {
                    demo.Droplets.Emit(cutWorld + dir * 0.03f, bodyVel + dir * (1.2f + p * 0.6f) + UnityEngine.Random.insideUnitSphere * 0.35f,
                        isMajorLimb ? 0.18f : 0.13f, 0f, DropKind.Puff, srcId, 0.50f, 0f, 0.98f, 0, -1);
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

                    // Sort closest limb to blast center first so the facing side takes dismemberment naturally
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

                        // Record descendants already detached BEFORE this sever so chain cuts (e.g. Hand then Forearm) never double-launch them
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

                        // Tag blast/dismember context BEFORE LoseLimb so any death inside LoseLimb gets BlastTraumaCollapse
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

                        // Apply realistic outward + upward blast velocity & angular tumble to severed limb + all descendants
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

                // 1. Strip severed limb triangles from UniformSkin.Skins[] so severed uniformed limbs NEVER stretch like rubber taffy!
                BodyDeformationSystem.Instance?.DetachLimbFromUniformSkin(__instance, part, loseLimbDescScratch);

                // 2. Re-enable underlying Surface MeshRenderer on severed HitZone + descendants so flying limbs render cleanly!
                RestoreLimbSurfaceRenderer(part);
                for (int i = 0; i < loseLimbDescScratch.Count; i++)
                {
                    RestoreLimbSurfaceRenderer(loseLimbDescScratch[i]);
                }

                // 3. Spawn crisp 3D torn crimson stumps + protruding white bone caps on BOTH cut faces + arterial spray!
                if (!DummyWarMod.TestLab.TestLabConfig.IsHeadless && !Application.isBatchMode)
                {
                    // Point strictly along the severed limb's bone axis (CutPoint -> PartCenter), so Pelvis->Thigh points
                    // downward along the femur and Chest->UpperArm points along the humerus instead of sideways!
                    Vector3 outProx = __state.PartCenter - __state.CutPoint;
                    if (outProx.sqrMagnitude < 1e-5f && __state.Proximal != null)
                    {
                        outProx = __state.CutPoint - __state.Proximal.transform.position;
                    }
                    if (outProx.sqrMagnitude < 1e-5f) outProx = Vector3.up;
                    outProx.Normalize();

                    if (__state.Proximal != null)
                    {
                        SpawnSeveredStump(__state.Proximal, __state.CutPoint, outProx, part.Region, isProximalSide: true);
                    }
                    SpawnSeveredStump(part, __state.CutPoint, -outProx, part.Region, isProximalSide: false);

                    bool major = part.Region == BodyRegion.Thigh || part.Region == BodyRegion.UpperArm
                        || part.Region == BodyRegion.Head || part.Region == BodyRegion.Shin || part.Region == BodyRegion.Forearm;
                    EmitSeverArterialSpray(__instance, __state.CutPoint, outProx, major);
                }

                // 4. Voice reaction: instant vocal cut-off on decapitation, visceral bone-shatter scream on live limb loss!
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
}
