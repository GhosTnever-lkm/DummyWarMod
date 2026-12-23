using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Full 3D anatomical trauma visualizer &amp; live X-Ray inspection mode:
    /// 1. Cranial/skull fracture cavities with splintered skull plates &amp; exposed brain tissue (zero yellow).
    /// 2. Deep chest/abdomen cavities with curved broken ribs &amp; dark-crimson internal organs (lungs/heart/liver).
    /// 3. Open compound limb fractures with jagged cortical bone shards piercing through torn flesh/cloth.
    /// 4. Manual X-Ray inspection of one soldier and the latest wound track.
    /// </summary>
    public sealed class DeepAnatomyVisualSystem : MonoBehaviour
    {
        public static DeepAnatomyVisualSystem Instance { get; private set; }

        private const int MaxTraumaDecorations = 28;
        private const float XRayRange = 32f;
        public bool XRayEnabled { get; private set; }
        public ArenaTarget SelectedTarget => selectedRig?.Target;
        public int SelectedNumber { get; private set; }

        private readonly List<GameObject> activeTraumaObjects = new List<GameObject>(MaxTraumaDecorations + 4);
        private readonly List<Renderer> rendererScratch = new List<Renderer>(32);
        private readonly RaycastHit[] selectionHits = new RaycastHit[48];
        private XRayRig selectedRig;

        private sealed class XRayRig
        {
            public ArenaTarget Target;
            public RagdollBody Body;
            public readonly List<GameObject> RigRoots = new List<GameObject>(48);
            public readonly List<Renderer> HiddenRenderers = new List<Renderer>(24);
            public GameObject Beam;
            public GameObject Marker;
            public int DisplayedPath;
        }

        // Shared procedural materials (clinical deep colors, ZERO yellow!)
        private static Material matBoneCool;
        private static Material matBrainTissue;
        private static Material matLungTissue;
        private static Material matLiverTissue;
        private static Material matHeartTissue;
        private static Material matDarkCavity;
        private static Material matArteryRed;
        private static Material matVeinDark;
        private static Material matCartilage;
        private static Material matDamagedHighlight;
        private static Material matTraceBeam;

        // Shared procedural meshes
        private static Mesh meshCurvedRib;
        private static Mesh meshBoneShard;
        private static Mesh meshSphere;
        private static Mesh meshCyl;
        private static Mesh meshCube;

        private float nextXRaySyncAt;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ClearAll();
            if (Instance == this)
            {
                ReleaseSharedAssets();
                Instance = null;
            }
        }

        public static void ReleaseSharedAssets()
        {
            DestroyAndNull(ref matBoneCool);
            DestroyAndNull(ref matBrainTissue);
            DestroyAndNull(ref matLungTissue);
            DestroyAndNull(ref matLiverTissue);
            DestroyAndNull(ref matHeartTissue);
            DestroyAndNull(ref matDarkCavity);
            DestroyAndNull(ref matArteryRed);
            DestroyAndNull(ref matVeinDark);
            DestroyAndNull(ref matCartilage);
            DestroyAndNull(ref matDamagedHighlight);
            DestroyAndNull(ref matTraceBeam);

            DestroyAndNull(ref meshCurvedRib);
            DestroyAndNull(ref meshBoneShard);

            // Built-in Unity resources: null references only, never Destroy.
            meshSphere = null;
            meshCyl = null;
            meshCube = null;
        }

        private static void DestroyAndNull<T>(ref T asset) where T : UnityEngine.Object
        {
            if (asset != null)
            {
                Destroy(asset);
                asset = null;
            }
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            ClearAll();
        }

        public void SetXRayEnabled(bool enabled)
        {
            if (XRayEnabled == enabled) return;
            XRayEnabled = enabled;
            ClearSelection();
            if (!enabled || DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;

            // Acquire exactly once on the rising edge. Never follow the reticle in Update.
            Camera cam = ModCameraUtil.GetActiveCamera();
            var demo = ReconstructionDemo.Instance;
            if (cam == null || demo == null || demo.Targets == null) return;
            int count = Physics.RaycastNonAlloc(cam.transform.position, cam.transform.forward,
                selectionHits, XRayRange, -5, QueryTriggerInteraction.Ignore);
            if (count == selectionHits.Length) return; // A truncated, unordered hit list cannot prove visibility.
            float nearest = float.PositiveInfinity;
            RagdollBody body = null;
            for (int i = 0; i < count; i++)
            {
                var hit = selectionHits[i];
                if (hit.collider == null || hit.distance >= nearest) continue;
                HitZone zone = ShotQuery.ZoneOf(hit.collider);
                var candidate = zone != null && zone.Owner != null ? zone.Owner.GetComponent<ArenaTarget>()
                    : hit.collider.GetComponentInParent<ArenaTarget>();
                if (candidate != null && candidate.Brain != null && candidate.Brain.PlayerControlled) continue;
                nearest = hit.distance; // Walls also win this comparison, with no candidate.
                body = candidate != null && (zone == null || !zone.Lost) ? candidate.Body : null;
            }
            if (body == null) return;
            for (int i = 0; i < demo.Targets.Count; i++)
            {
                var target = demo.Targets[i];
                if (target == null || target.Body != body || !CanInspect(target, cam)) continue;
                EnsureAssets();
                if (meshSphere == null || meshCyl == null || meshCube == null) return;
                SelectedNumber = i + 1;
                selectedRig = new XRayRig { Target = target, Body = body };
                try
                {
                    BuildXRayRigForSoldier(selectedRig);
                    RefreshTrack();
                }
                catch (Exception ex)
                {
                    ClearSelection();
                    ModDiagnostics.LogCaught("Anatomy.Select", ex);
                }
                return;
            }
        }

        private static bool CanInspect(ArenaTarget target, Camera cam)
        {
            return cam != null && target != null && target.gameObject.activeInHierarchy && target.Brain != null
                && !target.Brain.PlayerControlled && target.Body != null && !target.Body.Dead && target.Body.Chest != null
                && (target.Body.Chest.transform.position - cam.transform.position).sqrMagnitude <= XRayRange * XRayRange;
        }

        private void OnDisable() => SetXRayEnabled(false);

        public void ClearAll()
        {
            for (int i = 0; i < activeTraumaObjects.Count; i++)
            {
                if (activeTraumaObjects[i] != null) Destroy(activeTraumaObjects[i]);
            }
            activeTraumaObjects.Clear();
            SetXRayEnabled(false);
        }

        private void ClearSelection()
        {
            var rig = selectedRig;
            selectedRig = null;
            SelectedNumber = 0;
            rendererScratch.Clear();
            if (rig == null) return;
            foreach (Renderer r in rig.HiddenRenderers)
                if (r != null) r.enabled = true;
            foreach (GameObject root in rig.RigRoots)
                if (root != null) Destroy(root);
            if (rig.Beam != null) Destroy(rig.Beam);
            if (rig.Marker != null) Destroy(rig.Marker);
        }

        private void Update()
        {
            if (selectedRig == null || Time.unscaledTime < nextXRaySyncAt) return;
            nextXRaySyncAt = Time.unscaledTime + 0.1f;
            var target = selectedRig.Target;
            if (!CanInspect(target, ModCameraUtil.GetActiveCamera()) || target.Body != selectedRig.Body)
            {
                ClearSelection();
                return;
            }
            RefreshTrack();
        }

        private static void EnsureAssets()
        {
            if (matBoneCool != null && meshCurvedRib != null && meshBoneShard != null) return;
            Shader std = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            if (std == null) return;

            Material MakeMat(string name, Color col, float gloss, Color? emission = null)
            {
                var m = new Material(std) { name = name, color = col, hideFlags = HideFlags.HideAndDontSave };
                if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.03f);
                if (emission.HasValue && m.HasProperty("_EmissionColor"))
                {
                    m.EnableKeyword("_EMISSION");
                    m.SetColor("_EmissionColor", emission.Value);
                }
                return m;
            }

            matBoneCool = MakeMat("Mod_AnatBoneCool", new Color(0.76f, 0.72f, 0.70f), 0.34f);
            matBrainTissue = MakeMat("Mod_AnatBrain", new Color(0.68f, 0.42f, 0.46f), 0.48f);
            matLungTissue = MakeMat("Mod_AnatLung", new Color(0.46f, 0.14f, 0.18f), 0.52f);
            matLiverTissue = MakeMat("Mod_AnatLiver", new Color(0.32f, 0.055f, 0.085f), 0.56f);
            matHeartTissue = MakeMat("Mod_AnatHeart", new Color(0.54f, 0.045f, 0.075f), 0.60f);
            matDarkCavity = MakeMat("Mod_AnatDarkCavity", new Color(0.11f, 0.018f, 0.022f), 0.30f);
            matArteryRed = MakeMat("Mod_AnatArtery", new Color(0.78f, 0.03f, 0.05f), 0.62f, new Color(0.28f, 0.01f, 0.02f));
            matVeinDark = MakeMat("Mod_AnatVein", new Color(0.18f, 0.04f, 0.26f), 0.54f);
            matCartilage = MakeMat("Mod_AnatCartilage", new Color(0.58f, 0.42f, 0.45f), 0.44f);
            matDamagedHighlight = MakeMat("Mod_AnatDamaged", UI.TacticalTheme.AccentOrange, 0.72f, UI.TacticalTheme.AccentOrange);
            matTraceBeam = MakeMat("Mod_AnatTraceBeam", UI.TacticalTheme.AccentOrangeHot, 0.78f, UI.TacticalTheme.AccentOrangeHot);

            meshCurvedRib = BuildCurvedRibMesh();
            meshBoneShard = BuildJaggedBoneShardMesh();
            meshSphere = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            meshCyl = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
            meshCube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        }

        private static Mesh BuildCurvedRibMesh()
        {
            const int steps = 8;
            var verts = new List<Vector3>((steps + 1) * 4);
            var tris = new List<int>(steps * 24);
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                float ang = t * 1.65f; // curved arc
                float cx = Mathf.Cos(ang);
                float sz = Mathf.Sin(ang);
                float w = 0.08f * (1f - 0.35f * t);
                float h = 0.055f;
                Vector3 center = new Vector3(cx, -t * 0.18f, sz);
                Vector3 radOut = new Vector3(cx, 0f, sz).normalized;
                verts.Add(center + radOut * w + Vector3.up * h);
                verts.Add(center - radOut * w + Vector3.up * h);
                verts.Add(center - radOut * w - Vector3.up * h);
                verts.Add(center + radOut * w - Vector3.up * h);
            }
            for (int i = 0; i < steps; i++)
            {
                int a = i * 4;
                int b = (i + 1) * 4;
                for (int f = 0; f < 4; f++)
                {
                    int f2 = (f + 1) % 4;
                    tris.Add(a + f); tris.Add(b + f); tris.Add(b + f2);
                    tris.Add(a + f); tris.Add(b + f2); tris.Add(a + f2);
                }
            }
            Mesh m = new Mesh { name = "ModCurvedRibMesh", hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        private static Mesh BuildJaggedBoneShardMesh()
        {
            var verts = new Vector3[]
            {
                new Vector3(-0.45f, -0.35f, 0f),
                new Vector3( 0.45f, -0.35f, 0f),
                new Vector3( 0.38f,  0.35f, 0f),
                new Vector3(-0.38f,  0.35f, 0f),
                new Vector3(-0.22f, -0.18f, 0.58f),
                new Vector3( 0.25f, -0.10f, 0.68f),
                new Vector3( 0.15f,  0.18f, 0.62f),
                new Vector3(-0.18f,  0.16f, 0.52f),
                new Vector3( 0.06f,  0.02f, 1.00f)
            };
            var tris = new int[]
            {
                0,1,5, 0,5,4, 1,2,6, 1,6,5, 2,3,7, 2,7,6, 3,0,4, 3,4,7,
                4,5,8, 5,6,8, 6,7,8, 7,4,8
            };
            Mesh m = new Mesh { name = "ModBoneShardMesh", hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        private void RegisterTraumaObject(GameObject go)
        {
            for (int i = activeTraumaObjects.Count - 1; i >= 0; i--)
            {
                if (activeTraumaObjects[i] == null) activeTraumaObjects.RemoveAt(i);
            }
            while (activeTraumaObjects.Count >= MaxTraumaDecorations)
            {
                GameObject old = activeTraumaObjects[0];
                activeTraumaObjects.RemoveAt(0);
                if (old != null) Destroy(old);
            }
            activeTraumaObjects.Add(go);
        }

        private static GameObject AddPart(Transform parent, string name, Vector3 pos, Quaternion rot, Vector3 scale, Mesh mesh, Material mat)
        {
            if (mesh == null || mat == null) return null;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }

        private static Quaternion SafeLook(Vector3 fwd, Vector3 upHint)
        {
            Vector3 f = fwd.sqrMagnitude > 1e-5f ? fwd.normalized : Vector3.forward;
            Vector3 u = upHint.sqrMagnitude > 1e-5f ? upHint.normalized : Vector3.up;
            if (Mathf.Abs(Vector3.Dot(f, u)) > 0.92f) u = Mathf.Abs(f.y) < 0.9f ? Vector3.up : Vector3.right;
            return ModCameraUtil.SafeLookRotation(f, u);
        }

        private static void NormalizeParentScale(Transform root, Transform host)
        {
            Vector3 s = host.lossyScale;
            root.localScale = new Vector3(
                1f / Mathf.Max(0.05f, Mathf.Abs(s.x)),
                1f / Mathf.Max(0.05f, Mathf.Abs(s.y)),
                1f / Mathf.Max(0.05f, Mathf.Abs(s.z)));
        }

        // =========================================================================
        //  1. CRANIAL / SKULL FRACTURE TRAUMA (VISIBLE SKULL PLATES + BRAIN TISSUE)
        // =========================================================================
        public void ApplySkullCranialTrauma(HitZone headZone, Vector3 hitWorld, Vector3 outwardNormal, float impactEnergy)
        {
            if (headZone == null || DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;
            if (impactEnergy < 1.85f) return;
            EnsureAssets();
            if (meshSphere == null || meshBoneShard == null) return;

            var root = new GameObject("ModAnat_SkullTrauma");
            root.transform.SetParent(headZone.transform, worldPositionStays: true);
            root.transform.SetPositionAndRotation(hitWorld, SafeLook(outwardNormal, headZone.transform.up));
            NormalizeParentScale(root.transform, headZone.transform);

            float r = Mathf.Clamp(0.022f + impactEnergy * 0.0045f, 0.024f, 0.044f);
            // Dark recessed cranial cavity
            AddPart(root.transform, "Cranial_Cavity", new Vector3(0f, 0f, -r * 0.15f), Quaternion.identity,
                new Vector3(r * 1.45f, r * 1.25f, r * 0.45f), meshSphere, matDarkCavity);
            // Exposed wrinkled brain tissue lobe inside fracture
            AddPart(root.transform, "Cranial_BrainLobeA", new Vector3(-r * 0.18f, r * 0.10f, r * 0.04f), Quaternion.Euler(14f, -12f, 22f),
                new Vector3(r * 0.92f, r * 0.72f, r * 0.42f), meshSphere, matBrainTissue);
            AddPart(root.transform, "Cranial_BrainLobeB", new Vector3(r * 0.22f, -r * 0.12f, r * 0.02f), Quaternion.Euler(-18f, 15f, -30f),
                new Vector3(r * 0.78f, r * 0.66f, r * 0.36f), meshSphere, matBrainTissue);
            // 4 jagged skull bone plates framing the breach
            for (int i = 0; i < 4; i++)
            {
                float ang = i * 1.57f + 0.35f;
                AddPart(root.transform, "Cranial_Plate_" + i,
                    new Vector3(Mathf.Cos(ang) * r * 0.62f, Mathf.Sin(ang) * r * 0.56f, r * 0.03f),
                    Quaternion.Euler(18f, -14f, ang * 57.29578f),
                    new Vector3(r * 0.36f, r * 0.16f, r * 0.48f), meshBoneShard, matBoneCool);
            }

            RegisterTraumaObject(root);
        }

        // =========================================================================
        //  2. DEEP CHEST / ABDOMEN CAVITY (CURVED RIBS + DARK-CRIMSON ORGANS)
        // =========================================================================
        public void ApplyTorsoCavityTrauma(HitZone torsoZone, Vector3 hitWorld, Vector3 outwardNormal, bool isChest, float impactEnergy)
        {
            if (torsoZone == null || DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;
            if (impactEnergy < 2.2f) return;
            EnsureAssets();
            if (meshCurvedRib == null || meshSphere == null) return;

            var root = new GameObject(isChest ? "ModAnat_ChestCavity" : "ModAnat_AbdomenCavity");
            root.transform.SetParent(torsoZone.transform, worldPositionStays: true);
            root.transform.SetPositionAndRotation(hitWorld, SafeLook(outwardNormal, torsoZone.transform.up));
            NormalizeParentScale(root.transform, torsoZone.transform);

            float r = Mathf.Clamp(0.032f + impactEnergy * 0.005f, 0.035f, 0.062f);
            // Dark internal cavity
            AddPart(root.transform, "Torso_Cavity", new Vector3(0f, 0f, -r * 0.12f), Quaternion.identity,
                new Vector3(r * 1.65f, r * 1.40f, r * 0.42f), meshSphere, matDarkCavity);

            if (isChest)
            {
                // Exposed dark-crimson lung lobes & heart edge
                AddPart(root.transform, "Torso_LungLobe", new Vector3(-r * 0.22f, r * 0.12f, r * 0.04f), Quaternion.Euler(8f, 14f, 0f),
                    new Vector3(r * 0.95f, r * 1.10f, r * 0.45f), meshSphere, matLungTissue);
                AddPart(root.transform, "Torso_HeartEdge", new Vector3(r * 0.20f, -r * 0.10f, r * 0.02f), Quaternion.Euler(-10f, -18f, 20f),
                    new Vector3(r * 0.72f, r * 0.80f, r * 0.42f), meshSphere, matHeartTissue);
                // 3 curved broken ribs framing the chest breach
                for (int i = 0; i < 3; i++)
                {
                    float yOff = (i - 1) * (r * 0.46f);
                    AddPart(root.transform, "Torso_CurvedRib_" + i,
                        new Vector3((i & 1) == 0 ? -r * 0.55f : r * 0.55f, yOff, r * 0.06f),
                        Quaternion.Euler(0f, (i & 1) == 0 ? -25f : 155f, (i - 1) * 10f),
                        new Vector3(r * 0.75f, r * 0.75f, r * 0.75f), meshCurvedRib, matBoneCool);
                }
            }
            else
            {
                // Exposed deep dark-crimson liver & intestinal loops (ZERO yellow!)
                AddPart(root.transform, "Abd_Liver", new Vector3(-r * 0.24f, r * 0.20f, r * 0.04f), Quaternion.identity,
                    new Vector3(r * 1.05f, r * 0.68f, r * 0.44f), meshSphere, matLiverTissue);
                for (int i = 0; i < 3; i++)
                {
                    AddPart(root.transform, "Abd_Loop_" + i,
                        new Vector3((i - 1) * r * 0.34f, -r * 0.18f + (i & 1) * r * 0.16f, r * 0.06f),
                        Quaternion.Euler(15f * i, 22f, 40f * i),
                        new Vector3(r * 0.62f, r * 0.38f, r * 0.40f), meshSphere, (i & 1) == 0 ? matLungTissue : matLiverTissue);
                }
            }

            RegisterTraumaObject(root);
        }

        // =========================================================================
        //  3. OPEN COMPOUND LIMB FRACTURE (BONE SHARD PIERCING SKIN)
        // =========================================================================
        public void ApplyOpenFractureProtrusion(HitZone limbZone, Vector3 hitWorld, Vector3 outwardNormal)
        {
            if (limbZone == null || DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;
            EnsureAssets();
            if (meshBoneShard == null || meshSphere == null) return;

            var root = new GameObject("ModAnat_OpenFracture");
            root.transform.SetParent(limbZone.transform, worldPositionStays: true);
            root.transform.SetPositionAndRotation(hitWorld, SafeLook(outwardNormal, limbZone.transform.up));
            NormalizeParentScale(root.transform, limbZone.transform);

            // Torn bloody skin breach
            AddPart(root.transform, "Frac_Breach", new Vector3(0f, 0f, -0.004f), Quaternion.identity,
                new Vector3(0.032f, 0.022f, 0.012f), meshSphere, matDarkCavity);
            // Jagged white-grey cortical bone tip protruding 2.5cm through torn tissue
            AddPart(root.transform, "Frac_BoneShard", new Vector3(0f, 0f, 0.002f), Quaternion.Euler(22f, -15f, 35f),
                new Vector3(0.013f, 0.011f, 0.028f), meshBoneShard, matBoneCool);

            RegisterTraumaObject(root);
        }

        // =========================================================================
        //  4. LIVE IN-GAME X-RAY MODE & 3D BULLET PENETRATION TRACE BEAMS
        // =========================================================================
        public void RecordXRayBulletTrace(ArenaTarget target, Vector3 entryWorld, Vector3 exitWorld, AnatomicalRegion struckRegion)
        {
            if (selectedRig == null || target == null || selectedRig.Target != target) return;
            // Use the same wound as the readout, not an unrelated world-space trail.
            RefreshTrack();
        }

        private void RefreshTrack()
        {
            var rig = selectedRig;
            var model = TacticalCombatManager.Instance?.InspectAnatomy(rig.Target);
            int count = model?.PathCount ?? 0;
            if (rig.DisplayedPath == count) return;
            rig.DisplayedPath = count;
            if (rig.Beam != null) Destroy(rig.Beam);
            if (rig.Marker != null) Destroy(rig.Marker);
            if (count == 0) return;
            var path = model.LastPath;
            foreach (HitZone zone in UniformSkin.Zones(rig.Body))
            {
                if (zone == null || zone.Lost || BodyDeformationSystem.MapRegion(zone.Region) != path.Region
                    || TacticalCombatManager.GetLimbSide(rig.Body, zone) != path.Side) continue;
                var start = new Vector3(path.Entry.X, path.Entry.Y, path.Entry.Z);
                var end = new Vector3(path.End.X, path.End.Y, path.End.Z);
                Vector3 delta = end - start;
                if (delta.sqrMagnitude < 1e-8f) return;
                rig.Beam = AddPart(zone.transform, "ModAnat_XRayTrace", (start + end) * 0.5f,
                    Quaternion.FromToRotation(Vector3.up, delta.normalized), new Vector3(0.009f, delta.magnitude * 0.5f, 0.009f), meshCyl, matTraceBeam);
                rig.Marker = AddPart(zone.transform, "ModAnat_XRayEntry", start, Quaternion.identity,
                    Vector3.one * 0.025f, meshSphere, matDamagedHighlight);
                return;
            }
        }

        private void BuildXRayRigForSoldier(XRayRig rig)
        {
            var target = rig.Target;
            var rag = rig.Body;

            // Hide outer uniform/skin renderers cleanly (restored 100% when X-Ray is turned off)
            rendererScratch.Clear();
            target.GetComponentsInChildren(true, rendererScratch);
            for (int i = 0; i < rendererScratch.Count; i++)
            {
                Renderer r = rendererScratch[i];
                // The stripped player has only a setter for forceRenderingOff. Leave that
                // flag alone and remember precisely which enabled renderers we changed.
                if (r == null || !r.enabled) continue;
                string n = r.gameObject.name;
                if (n.StartsWith("ModAnat_") || n.StartsWith("ModSeveredStump") || n.StartsWith("ModThroughHole")) continue;
                if (r is SkinnedMeshRenderer || n.Contains("Surface"))
                {
                    r.enabled = false;
                    rig.HiddenRenderers.Add(r);
                }
            }

            void AddXRayPart(HitZone hz, string name, Vector3 pos, Quaternion rot, Vector3 scale, Mesh mesh, Material mat)
            {
                if (hz == null || hz.Lost) return;
                var go = new GameObject("ModAnat_XRay_" + name);
                go.transform.SetParent(hz.transform, false);
                go.transform.localPosition = pos;
                go.transform.localRotation = rot;
                go.transform.localScale = scale;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                rig.RigRoots.Add(go);
            }

            // Head: skull + brain + trachea + carotids
            if (rag.Head != null)
            {
                AddXRayPart(rag.Head, "Brain", new Vector3(0f, 0.02f, 0f), Quaternion.identity, new Vector3(0.12f, 0.11f, 0.13f), meshSphere, matBrainTissue);
                AddXRayPart(rag.Head, "Jaw", new Vector3(0f, -0.06f, 0.03f), Quaternion.identity, new Vector3(0.08f, 0.035f, 0.07f), meshCube, matBoneCool);
                AddXRayPart(rag.Head, "Trachea", new Vector3(0f, -0.10f, 0.02f), Quaternion.identity, new Vector3(0.024f, 0.055f, 0.024f), meshCyl, matCartilage);
                AddXRayPart(rag.Head, "CarotidL", new Vector3(-0.024f, -0.09f, 0.01f), Quaternion.identity, new Vector3(0.010f, 0.055f, 0.010f), meshCyl, matArteryRed);
                AddXRayPart(rag.Head, "CarotidR", new Vector3(0.024f, -0.09f, 0.01f), Quaternion.identity, new Vector3(0.010f, 0.055f, 0.010f), meshCyl, matArteryRed);
            }

            // Chest: spine, heart, lungs, aorta, vena cava, curved ribs
            if (rag.Chest != null)
            {
                for (int rib = 0; rib < 6; rib++)
                {
                    var level = new Vector3(0f, 0.115f - rib * 0.036f, -0.01f);
                    var size = new Vector3(0.15f, 0.085f, 0.115f);
                    AddXRayPart(rag.Chest, "RibR", level, Quaternion.identity, size, meshCurvedRib, matBoneCool);
                    AddXRayPart(rag.Chest, "RibL", level, Quaternion.Euler(0f, -90f, 0f),
                        new Vector3(size.z, size.y, size.x), meshCurvedRib, matBoneCool);
                }
                AddXRayPart(rag.Chest, "Spine", new Vector3(0f, 0f, -0.055f), Quaternion.identity, new Vector3(0.042f, 0.18f, 0.042f), meshCyl, matBoneCool);
                AddXRayPart(rag.Chest, "Heart", new Vector3(-0.035f, -0.005f, 0.045f), Quaternion.identity, new Vector3(0.085f, 0.105f, 0.078f), meshSphere, matHeartTissue);
                AddXRayPart(rag.Chest, "LungL", new Vector3(-0.075f, 0.04f, -0.005f), Quaternion.identity, new Vector3(0.095f, 0.19f, 0.10f), meshSphere, matLungTissue);
                AddXRayPart(rag.Chest, "LungR", new Vector3(0.075f, 0.04f, -0.005f), Quaternion.identity, new Vector3(0.095f, 0.19f, 0.10f), meshSphere, matLungTissue);
                AddXRayPart(rag.Chest, "Aorta", new Vector3(0.012f, -0.02f, -0.01f), Quaternion.identity, new Vector3(0.020f, 0.16f, 0.020f), meshCyl, matArteryRed);
                AddXRayPart(rag.Chest, "VenaCava", new Vector3(-0.016f, -0.02f, -0.014f), Quaternion.identity, new Vector3(0.022f, 0.16f, 0.022f), meshCyl, matVeinDark);
                AddXRayPart(rag.Chest, "Liver", new Vector3(0.075f, -0.155f, 0.022f), Quaternion.identity, new Vector3(0.11f, 0.075f, 0.085f), meshSphere, matLiverTissue);
            }

            // Pelvis: pelvic bone + iliac arteries
            if (rag.Pelvis != null)
            {
                AddXRayPart(rag.Pelvis, "PelvisBone", Vector3.zero, Quaternion.identity, new Vector3(0.21f, 0.095f, 0.12f), meshSphere, matBoneCool);
                AddXRayPart(rag.Pelvis, "IliacL", new Vector3(-0.05f, -0.02f, 0.01f), Quaternion.Euler(0f, 0f, -22f), new Vector3(0.015f, 0.08f, 0.015f), meshCyl, matArteryRed);
                AddXRayPart(rag.Pelvis, "IliacR", new Vector3(0.05f, -0.02f, 0.01f), Quaternion.Euler(0f, 0f, 22f), new Vector3(0.015f, 0.08f, 0.015f), meshCyl, matArteryRed);
            }

            // Limbs: long bones + dual Tibia/Fibula & Radius/Ulna + femoral/brachial arteries
            void AddLimbPair(HitZone[] arr, AnatomicalRegion reg, float rBone, float hBone, bool dual, bool withArtery)
            {
                if (arr == null) return;
                for (int i = 0; i < arr.Length; i++)
                {
                    if (arr[i] == null || arr[i].Lost) continue;
                    if (dual)
                    {
                        AddXRayPart(arr[i], reg + "_B1", new Vector3(-rBone * 0.7f, 0f, 0f), Quaternion.identity, new Vector3(rBone, hBone, rBone), meshCyl, matBoneCool);
                        AddXRayPart(arr[i], reg + "_B2", new Vector3(rBone * 0.7f, 0f, -rBone * 0.3f), Quaternion.identity, new Vector3(rBone * 0.65f, hBone * 0.94f, rBone * 0.65f), meshCyl, matBoneCool);
                    }
                    else
                    {
                        AddXRayPart(arr[i], reg + "_B", Vector3.zero, Quaternion.identity, new Vector3(rBone, hBone, rBone), meshCyl, matBoneCool);
                    }
                    if (withArtery)
                    {
                        AddXRayPart(arr[i], reg + "_Art", new Vector3(rBone * 0.65f, 0f, rBone * 0.55f), Quaternion.identity, new Vector3(0.012f, hBone * 0.92f, 0.012f), meshCyl, matArteryRed);
                    }
                }
            }

            AddLimbPair(rag.Thighs, AnatomicalRegion.Thigh, 0.040f, 0.18f, dual: false, withArtery: true);
            AddLimbPair(rag.Shins, AnatomicalRegion.Shin, 0.030f, 0.17f, dual: true, withArtery: true);
            AddLimbPair(rag.UpperArms, AnatomicalRegion.UpperArm, 0.030f, 0.13f, dual: false, withArtery: true);
            AddLimbPair(rag.Forearms, AnatomicalRegion.Forearm, 0.022f, 0.12f, dual: true, withArtery: true);

        }
    }
}
