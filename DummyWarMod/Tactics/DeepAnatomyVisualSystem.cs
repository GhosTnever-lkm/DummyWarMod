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
    /// Full 3D anatomical trauma visualizer &amp; multi-target live X-Ray inspection mode (F11 + [P]):
    /// 1. Cranial/skull fracture cavities with splintered skull plates &amp; exposed brain tissue (zero yellow).
    /// 2. Deep chest/abdomen cavities with curved broken ribs &amp; dark-crimson internal organs (lungs/heart/liver).
    /// 3. Open compound limb fractures with jagged cortical bone shards piercing through torn flesh/cloth.
    /// 4. Multi-target live X-Ray for up to 8 nearest living &amp; dead soldiers within 25 m (armor/clothes hidden,
    ///    held weapons preserved, damaged organs/fractured bones highlighted, up to 4 bullet tracks).
    /// </summary>
    public sealed class DeepAnatomyVisualSystem : MonoBehaviour
    {
        public static DeepAnatomyVisualSystem Instance { get; private set; }

        private const int MaxTraumaDecorations = 28;
        private const int MaxXRayRigs = XRaySelectionModel.DefaultMaxTargets;
        private const float XRayRange = XRaySelectionModel.DefaultRangeM;
        private const float XRayReleaseRange = XRaySelectionModel.ReleaseRangeM;
        private const float XRayFocusRange = 32f;

        public bool XRayEnabled { get; private set; }
        public int ActiveRigCount => activeRigs.Count;
        public ArenaTarget SelectedTarget { get; private set; }
        public int SelectedNumber { get; private set; }

        private readonly List<GameObject> activeTraumaObjects = new List<GameObject>(MaxTraumaDecorations + 4);
        private readonly List<Renderer> rendererScratch = new List<Renderer>(64);
        private readonly RaycastHit[] selectionHits = new RaycastHit[48];
        private readonly Dictionary<int, XRayRig> activeRigs = new Dictionary<int, XRayRig>(MaxXRayRigs + 2);
        private readonly List<int> removeKeysScratch = new List<int>(MaxXRayRigs + 2);
        private readonly List<CandidateEntry> candidateScratch = new List<CandidateEntry>(64);

        private struct CandidateEntry
        {
            public ArenaTarget Target;
            public int InstanceId;
            public int Number;
            public float Dist;
            public float Score;
            public bool IsInjured;
        }

        private struct XRayTaggedPart
        {
            public MeshRenderer Renderer;
            public Material BaseMaterial;
            public AnatomicalOrgan Organ;
            public BoneFractureFlags Bone;
            public bool Highlighted;
        }

        private sealed class XRayRig
        {
            public int InstanceId;
            public int Number;
            public ArenaTarget Target;
            public RagdollBody Body;
            public readonly List<GameObject> RigRoots = new List<GameObject>(64);
            public readonly List<Renderer> HiddenRenderers = new List<Renderer>(48);
            public readonly List<XRayTaggedPart> TaggedParts = new List<XRayTaggedPart>(64);
            public readonly List<GameObject> TraceObjects = new List<GameObject>(12);
            public int DisplayedPathCount = -1;
            public AnatomicalOrgan DisplayedOrgans;
            public BoneFractureFlags DisplayedBones;
            public Organ DisplayedVanillaOrgans;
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
            if (!enabled)
            {
                ClearAllRigs();
                return;
            }
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;
            nextXRaySyncAt = 0f;
            SyncActiveXRayRigs(ModCameraUtil.GetActiveCamera());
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

        private void ClearAllRigs()
        {
            if (activeRigs.Count > 0)
            {
                removeKeysScratch.Clear();
                foreach (var kv in activeRigs) removeKeysScratch.Add(kv.Key);
                for (int i = 0; i < removeKeysScratch.Count; i++)
                {
                    if (activeRigs.TryGetValue(removeKeysScratch[i], out XRayRig rig))
                        DestroyRig(rig);
                }
                activeRigs.Clear();
                removeKeysScratch.Clear();
            }
            SelectedTarget = null;
            SelectedNumber = 0;
            rendererScratch.Clear();
        }

        private static void DestroyRig(XRayRig rig)
        {
            if (rig == null) return;
            for (int i = 0; i < rig.HiddenRenderers.Count; i++)
            {
                if (rig.HiddenRenderers[i] != null) rig.HiddenRenderers[i].enabled = true;
            }
            rig.HiddenRenderers.Clear();
            for (int i = 0; i < rig.RigRoots.Count; i++)
            {
                if (rig.RigRoots[i] != null) Destroy(rig.RigRoots[i]);
            }
            rig.RigRoots.Clear();
            ClearTraceObjects(rig);
            rig.TaggedParts.Clear();
        }

        private static void ClearTraceObjects(XRayRig rig)
        {
            if (rig == null) return;
            for (int i = 0; i < rig.TraceObjects.Count; i++)
            {
                if (rig.TraceObjects[i] != null) Destroy(rig.TraceObjects[i]);
            }
            rig.TraceObjects.Clear();
        }

        private void Update()
        {
            // F11 combat hotkey to toggle multi-target X-Ray anywhere without entering [P]
            if (!DummyWarMod.TestLab.TestLabConfig.IsHeadless && !Application.isBatchMode
                && ModConfig.XRayToggleKey != null && ModConfig.XRayToggleKey.Value != KeyCode.None
                && !GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !UI.OperatorLoadoutUI.IsOpen && !SandboxEditor.Typing
                && Input.GetKeyDown(ModConfig.XRayToggleKey.Value))
            {
                bool next = !XRayEnabled;
                SetXRayEnabled(next);
                BattleDirector.Instance?.Notice?.Invoke(next
                    ? (ActiveRigCount > 0 ? $"Рентген ВКЛ ({ActiveRigCount}/{MaxXRayRigs})" : $"Рентген ВКЛ — нет бойцов в {XRayRange:0} м")
                    : "Рентген ВЫКЛ");
            }

            if (!XRayEnabled || DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;
            if (Time.unscaledTime < nextXRaySyncAt) return;
            nextXRaySyncAt = Time.unscaledTime + 0.12f;
            SyncActiveXRayRigs(ModCameraUtil.GetActiveCamera());
        }

        private static bool IsValidXRayTarget(ArenaTarget target, BattleDirector dir)
        {
            if (target == null || !target.gameObject.activeInHierarchy || target.Body == null || target.Body.Chest == null)
                return false;
            // Exclude own soldier only while camera is inside head/weapon view
            if (target.Brain != null && target.Brain.PlayerControlled && dir != null
                && (dir.FirstPerson || dir.HelmetCam || CameraFx.WeaponCameraController.SideCamActive || CameraFx.WeaponCameraController.GunCamActive))
                return false;
            return true;
        }

        private static bool IsTargetInjured(ArenaTarget target)
        {
            if (target == null) return false;
            if (target.Body != null && target.Body.Dead) return true;
            var model = TacticalCombatManager.Instance?.InspectAnatomy(target);
            if (model != null && (model.PathCount > 0 || model.Injuries != AnatomicalOrgan.None || model.Fractures != BoneFractureFlags.None))
                return true;
            return target.LastOrgans != Organ.None || (target.Vitals != null && target.Vitals.BloodLost > 25f);
        }

        private void SyncActiveXRayRigs(Camera cam)
        {
            var demo = ReconstructionDemo.Instance;
            if (cam == null || demo == null || demo.Targets == null)
            {
                ClearAllRigs();
                return;
            }

            BattleDirector dir = BattleDirector.Instance;
            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;

            candidateScratch.Clear();
            var targets = demo.Targets;
            for (int i = 0; i < targets.Count; i++)
            {
                ArenaTarget t = targets[i];
                if (!IsValidXRayTarget(t, dir)) continue;
                Vector3 chestPos = t.Body.Chest.transform.position;
                Vector3 delta = chestPos - camPos;
                float dist = delta.magnitude;
                int id = t.GetInstanceID();
                bool alreadyActive = activeRigs.ContainsKey(id);
                float maxR = alreadyActive ? XRayReleaseRange : XRayRange;
                if (dist > maxR) continue;
                float fwdDot = dist > 0.01f ? Vector3.Dot(camFwd, delta / dist) : 1f;
                bool injured = IsTargetInjured(t);
                float score = XRaySelectionModel.ComputeCandidateScore(dist, fwdDot, t.Body.Dead, injured, maxR);
                if (score < 0f) continue;
                if (alreadyActive) score += 8f; // hysteresis stability
                candidateScratch.Add(new CandidateEntry
                {
                    Target = t,
                    InstanceId = id,
                    Number = i + 1,
                    Dist = dist,
                    Score = score,
                    IsInjured = injured
                });
            }

            // Sort descending by score (in-place insertion sort, zero GC)
            for (int i = 1; i < candidateScratch.Count; i++)
            {
                var key = candidateScratch[i];
                int j = i - 1;
                while (j >= 0 && candidateScratch[j].Score < key.Score)
                {
                    candidateScratch[j + 1] = candidateScratch[j];
                    j--;
                }
                candidateScratch[j + 1] = key;
            }

            int keepCount = Mathf.Min(MaxXRayRigs, candidateScratch.Count);

            // Evict rigs no longer in top keepCount
            removeKeysScratch.Clear();
            foreach (var kv in activeRigs)
            {
                bool keep = false;
                for (int i = 0; i < keepCount; i++)
                {
                    if (candidateScratch[i].InstanceId == kv.Key
                        && candidateScratch[i].Target != null
                        && candidateScratch[i].Target.Body == kv.Value.Body)
                    {
                        keep = true;
                        break;
                    }
                }
                if (!keep) removeKeysScratch.Add(kv.Key);
            }
            for (int i = 0; i < removeKeysScratch.Count; i++)
            {
                if (activeRigs.TryGetValue(removeKeysScratch[i], out XRayRig oldRig))
                {
                    DestroyRig(oldRig);
                    activeRigs.Remove(removeKeysScratch[i]);
                }
            }

            // Build rigs for newly selected soldiers
            if (keepCount > 0)
            {
                EnsureAssets();
                if (meshSphere != null && meshCyl != null && meshCube != null)
                {
                    for (int i = 0; i < keepCount; i++)
                    {
                        var c = candidateScratch[i];
                        if (activeRigs.TryGetValue(c.InstanceId, out XRayRig existing))
                        {
                            existing.Number = c.Number;
                            continue;
                        }
                        var rig = new XRayRig
                        {
                            InstanceId = c.InstanceId,
                            Number = c.Number,
                            Target = c.Target,
                            Body = c.Target.Body
                        };
                        try
                        {
                            BuildXRayRigForSoldier(rig);
                            activeRigs[c.InstanceId] = rig;
                        }
                        catch (Exception ex)
                        {
                            DestroyRig(rig);
                            ModDiagnostics.LogCaught("Anatomy.BuildXRayRig", ex);
                        }
                    }
                }
            }

            // Refresh organ/bone damage highlights & up to 4 bullet paths on every active rig
            foreach (var kv in activeRigs)
            {
                RefreshRigVisuals(kv.Value);
            }

            // Select HUD focus target:
            // 1) Target directly under reticle (including dead/static corpses)
            // 2) Nearest injured soldier among active rigs
            // 3) Nearest soldier among active rigs
            ArenaTarget focus = FindReticleFocusTarget(cam, dir);
            int focusNum = 0;
            if (focus != null)
            {
                if (activeRigs.TryGetValue(focus.GetInstanceID(), out XRayRig fRig))
                {
                    focusNum = fRig.Number;
                }
                else
                {
                    for (int i = 0; i < targets.Count; i++)
                    {
                        if (targets[i] == focus) { focusNum = i + 1; break; }
                    }
                }
            }
            if (focus == null && keepCount > 0)
            {
                float bestInjDist = float.PositiveInfinity;
                float bestAnyDist = float.PositiveInfinity;
                for (int i = 0; i < keepCount; i++)
                {
                    var c = candidateScratch[i];
                    if (!activeRigs.ContainsKey(c.InstanceId)) continue;
                    if (c.IsInjured && c.Dist < bestInjDist)
                    {
                        bestInjDist = c.Dist;
                        focus = c.Target;
                        focusNum = c.Number;
                    }
                    if (c.Dist < bestAnyDist && bestInjDist == float.PositiveInfinity)
                    {
                        bestAnyDist = c.Dist;
                        focus = c.Target;
                        focusNum = c.Number;
                    }
                }
            }

            SelectedTarget = focus;
            SelectedNumber = focusNum;
        }

        private ArenaTarget FindReticleFocusTarget(Camera cam, BattleDirector dir)
        {
            Vector3 origin = cam.transform.position;
            Vector3 fwd = cam.transform.forward;
            int count = Physics.RaycastNonAlloc(origin, fwd, selectionHits, XRayFocusRange, -5, QueryTriggerInteraction.Ignore);
            float nearestDist = float.PositiveInfinity;
            ArenaTarget rayTarget = null;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = selectionHits[i];
                if (hit.collider == null || hit.distance >= nearestDist) continue;
                HitZone zone = ShotQuery.ZoneOf(hit.collider);
                ArenaTarget cand = zone != null && zone.Owner != null
                    ? zone.Owner.GetComponent<ArenaTarget>()
                    : hit.collider.GetComponentInParent<ArenaTarget>();
                if (cand != null && !IsValidXRayTarget(cand, dir)) continue;
                nearestDist = hit.distance;
                rayTarget = cand;
            }
            if (rayTarget != null) return rayTarget;

            // Static corpses have colliders disabled: pick active rig closest to center ray
            ArenaTarget bestStatic = null;
            float bestPerpSq = 0.42f * 0.42f;
            foreach (var kv in activeRigs)
            {
                ArenaTarget t = kv.Value.Target;
                if (t == null || t.Body == null || !t.Static || t.Body.Chest == null) continue;
                Vector3 toChest = t.Body.Chest.transform.position - origin;
                float proj = Vector3.Dot(toChest, fwd);
                if (proj <= 0.1f || proj > XRayFocusRange) continue;
                float perpSq = (toChest - fwd * proj).sqrMagnitude;
                if (perpSq < bestPerpSq)
                {
                    bestPerpSq = perpSq;
                    bestStatic = t;
                }
            }
            return bestStatic;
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
                float ang = t * 1.65f;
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
            AddPart(root.transform, "Cranial_Cavity", new Vector3(0f, 0f, -r * 0.15f), Quaternion.identity,
                new Vector3(r * 1.45f, r * 1.25f, r * 0.45f), meshSphere, matDarkCavity);
            AddPart(root.transform, "Cranial_BrainLobeA", new Vector3(-r * 0.18f, r * 0.10f, r * 0.04f), Quaternion.Euler(14f, -12f, 22f),
                new Vector3(r * 0.92f, r * 0.72f, r * 0.42f), meshSphere, matBrainTissue);
            AddPart(root.transform, "Cranial_BrainLobeB", new Vector3(r * 0.22f, -r * 0.12f, r * 0.02f), Quaternion.Euler(-18f, 15f, -30f),
                new Vector3(r * 0.78f, r * 0.66f, r * 0.36f), meshSphere, matBrainTissue);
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
            AddPart(root.transform, "Torso_Cavity", new Vector3(0f, 0f, -r * 0.12f), Quaternion.identity,
                new Vector3(r * 1.65f, r * 1.40f, r * 0.42f), meshSphere, matDarkCavity);

            if (isChest)
            {
                AddPart(root.transform, "Torso_LungLobe", new Vector3(-r * 0.22f, r * 0.12f, r * 0.04f), Quaternion.Euler(8f, 14f, 0f),
                    new Vector3(r * 0.95f, r * 1.10f, r * 0.45f), meshSphere, matLungTissue);
                AddPart(root.transform, "Torso_HeartEdge", new Vector3(r * 0.20f, -r * 0.10f, r * 0.02f), Quaternion.Euler(-10f, -18f, 20f),
                    new Vector3(r * 0.72f, r * 0.80f, r * 0.42f), meshSphere, matHeartTissue);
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

            AddPart(root.transform, "Frac_Breach", new Vector3(0f, 0f, -0.004f), Quaternion.identity,
                new Vector3(0.032f, 0.022f, 0.012f), meshSphere, matDarkCavity);
            AddPart(root.transform, "Frac_BoneShard", new Vector3(0f, 0f, 0.002f), Quaternion.Euler(22f, -15f, 35f),
                new Vector3(0.013f, 0.011f, 0.028f), meshBoneShard, matBoneCool);

            RegisterTraumaObject(root);
        }

        // =========================================================================
        //  4. LIVE MULTI-TARGET X-RAY MODE (UP TO 8 SOLDIERS, 4 BULLET TRACKS)
        // =========================================================================
        public void RecordXRayBulletTrace(ArenaTarget target, Vector3 entryWorld, Vector3 exitWorld, AnatomicalRegion struckRegion)
        {
            if (target == null || activeRigs.Count == 0) return;
            if (activeRigs.TryGetValue(target.GetInstanceID(), out XRayRig rig))
            {
                RefreshRigVisuals(rig);
            }
        }

        private void RefreshRigVisuals(XRayRig rig)
        {
            if (rig == null || rig.Target == null || rig.Body == null) return;
            var model = TacticalCombatManager.Instance?.InspectAnatomy(rig.Target);
            AnatomicalOrgan injuries = model != null ? model.Injuries : AnatomicalOrgan.None;
            BoneFractureFlags fractures = model != null ? model.Fractures : BoneFractureFlags.None;
            Organ vanillaInj = rig.Target.Vitals != null ? rig.Target.Vitals.Injuries : Organ.None;

            // Mirror vanilla organ injuries when AnatomyModel doesn't hold the hit (e.g. direct vanilla damage)
            if ((vanillaInj & Organ.Brain) != 0) injuries |= AnatomicalOrgan.Brain;
            if ((vanillaInj & Organ.Heart) != 0) injuries |= AnatomicalOrgan.Heart;
            if ((vanillaInj & Organ.Aorta) != 0) injuries |= AnatomicalOrgan.Aorta;
            if ((vanillaInj & Organ.LeftLung) != 0) injuries |= AnatomicalOrgan.LeftLung;
            if ((vanillaInj & Organ.RightLung) != 0) injuries |= AnatomicalOrgan.RightLung;
            if ((vanillaInj & Organ.Liver) != 0) injuries |= AnatomicalOrgan.Liver;
            if ((vanillaInj & Organ.Gut) != 0) injuries |= AnatomicalOrgan.StomachGut;
            if ((vanillaInj & Organ.CervicalSpine) != 0) injuries |= AnatomicalOrgan.CervicalSpine;
            if ((vanillaInj & Organ.ThoracicSpine) != 0) injuries |= AnatomicalOrgan.ThoracicSpine;
            if ((vanillaInj & Organ.LumbarSpine) != 0) injuries |= AnatomicalOrgan.LumbarSpine;

            // 1. Live recolor damaged organs & fractured bones
            if (injuries != rig.DisplayedOrgans || fractures != rig.DisplayedBones || vanillaInj != rig.DisplayedVanillaOrgans)
            {
                rig.DisplayedOrgans = injuries;
                rig.DisplayedBones = fractures;
                rig.DisplayedVanillaOrgans = vanillaInj;
                for (int i = 0; i < rig.TaggedParts.Count; i++)
                {
                    var tp = rig.TaggedParts[i];
                    if (tp.Renderer == null) continue;
                    bool damaged = (tp.Organ != AnatomicalOrgan.None && (injuries & tp.Organ) != 0)
                        || (tp.Bone != BoneFractureFlags.None && (fractures & tp.Bone) != 0);
                    if (damaged != tp.Highlighted)
                    {
                        tp.Renderer.sharedMaterial = damaged ? matDamagedHighlight : tp.BaseMaterial;
                        tp.Highlighted = damaged;
                        rig.TaggedParts[i] = tp;
                    }
                }
            }

            // 2. Render up to 4 recent bullet wound tracks attached cleanly to local HitZones
            int totalHits = model != null ? model.PathCount : 0;
            if (rig.DisplayedPathCount == totalHits) return;
            rig.DisplayedPathCount = totalHits;
            ClearTraceObjects(rig);
            if (model == null || model.RecentPathCount == 0) return;

            int traceCount = Mathf.Min(AnatomyModel.MaxStoredPaths, model.RecentPathCount);
            for (int tIdx = 0; tIdx < traceCount; tIdx++)
            {
                AnatomyPath path = model.GetRecentPath(tIdx);
                HitZone zone = FindZoneForPath(rig.Body, path.Region, path.Side);
                if (zone == null) continue;
                Vector3 start = new Vector3(path.Entry.X, path.Entry.Y, path.Entry.Z);
                Vector3 end = new Vector3(path.End.X, path.End.Y, path.End.Z);
                Vector3 delta = end - start;
                if (delta.sqrMagnitude < 1e-8f) continue;

                float thickness = tIdx == 0 ? 0.009f : 0.006f;
                GameObject beam = AddPart(zone.transform, "ModAnat_XRayTrace", (start + end) * 0.5f,
                    Quaternion.FromToRotation(Vector3.up, delta.normalized),
                    new Vector3(thickness, delta.magnitude * 0.5f, thickness), meshCyl, matTraceBeam);
                GameObject entryMk = AddPart(zone.transform, "ModAnat_XRayEntry", start, Quaternion.identity,
                    Vector3.one * (tIdx == 0 ? 0.025f : 0.018f), meshSphere, matDamagedHighlight);
                GameObject exitMk = AddPart(zone.transform, "ModAnat_XRayExit", end, Quaternion.identity,
                    Vector3.one * (path.Stopped ? 0.020f : 0.016f), meshSphere, path.Stopped ? matBoneCool : matArteryRed);
                if (beam != null) rig.TraceObjects.Add(beam);
                if (entryMk != null) rig.TraceObjects.Add(entryMk);
                if (exitMk != null) rig.TraceObjects.Add(exitMk);
            }
        }

        private static HitZone FindZoneForPath(RagdollBody body, AnatomicalRegion region, int side)
        {
            if (body == null) return null;
            foreach (HitZone zone in UniformSkin.Zones(body))
            {
                if (zone == null || zone.Lost) continue;
                if (BodyDeformationSystem.MapRegion(zone.Region) != region) continue;
                if (TacticalCombatManager.GetLimbSide(body, zone) != side) continue;
                return zone;
            }
            return null;
        }

        private void HideOuterRenderers(Transform root, XRayRig rig)
        {
            if (root == null) return;
            rendererScratch.Clear();
            root.GetComponentsInChildren(true, rendererScratch);
            for (int i = 0; i < rendererScratch.Count; i++)
            {
                Renderer r = rendererScratch[i];
                if (r == null || !r.enabled) continue;
                string n = r.gameObject.name;
                if (n.StartsWith("ModAnat_") || n.StartsWith("ModSeveredStump") || n.StartsWith("ModThroughHole")) continue;
                // Keep held weapons visible so soldiers don't look like they fire bare hands!
                if (r.GetComponentInParent<CarriedRifle>() != null) continue;
                // Hide ALL uniforms, vests, helmets, pouches, face/skin, and baked "(still)" corpse meshes.
                r.enabled = false;
                rig.HiddenRenderers.Add(r);
            }
        }

        private void BuildXRayRigForSoldier(XRayRig rig)
        {
            var target = rig.Target;
            var rag = rig.Body;

            HideOuterRenderers(target.transform, rig);
            if (rag != null && !rag.transform.IsChildOf(target.transform))
            {
                HideOuterRenderers(rag.transform, rig);
            }

            void AddXRayPart(
                HitZone hz,
                string name,
                Vector3 pos,
                Quaternion rot,
                Vector3 scale,
                Mesh mesh,
                Material mat,
                AnatomicalOrgan organ = AnatomicalOrgan.None,
                BoneFractureFlags bone = BoneFractureFlags.None)
            {
                if (hz == null || hz.Lost) return;
                GameObject go = AddPart(hz.transform, "ModAnat_XRay_" + name, pos, rot, scale, mesh, mat);
                if (go == null) return;
                rig.RigRoots.Add(go);
                MeshRenderer mr = go.GetComponent<MeshRenderer>();
                if (mr != null && (organ != AnatomicalOrgan.None || bone != BoneFractureFlags.None))
                {
                    rig.TaggedParts.Add(new XRayTaggedPart
                    {
                        Renderer = mr,
                        BaseMaterial = mat,
                        Organ = organ,
                        Bone = bone,
                        Highlighted = false
                    });
                }
            }

            // Head & Neck: skull/brain, brainstem, eyes, jaw, trachea, cervical spine, carotids
            if (rag.Head != null)
            {
                AddXRayPart(rag.Head, "Brain", new Vector3(0f, 0.056f, -0.014f), Quaternion.identity, new Vector3(0.12f, 0.105f, 0.13f), meshSphere, matBrainTissue, AnatomicalOrgan.Brain, BoneFractureFlags.SkullCranium);
                AddXRayPart(rag.Head, "Brainstem", new Vector3(0f, -0.022f, -0.032f), Quaternion.identity, new Vector3(0.036f, 0.055f, 0.036f), meshCyl, matBrainTissue, AnatomicalOrgan.Brain);
                AddXRayPart(rag.Head, "Eyes", new Vector3(0f, 0.018f, 0.072f), Quaternion.identity, new Vector3(0.078f, 0.022f, 0.028f), meshCube, matCartilage, AnatomicalOrgan.Eyes);
                AddXRayPart(rag.Head, "Jaw", new Vector3(0f, -0.052f, 0.048f), Quaternion.identity, new Vector3(0.082f, 0.036f, 0.068f), meshCube, matBoneCool, AnatomicalOrgan.Jaw, BoneFractureFlags.JawMandible);
                AddXRayPart(rag.Head, "CervicalSpine", new Vector3(0f, -0.082f, -0.035f), Quaternion.identity, new Vector3(0.032f, 0.052f, 0.032f), meshCyl, matBoneCool, AnatomicalOrgan.CervicalSpine, BoneFractureFlags.CervicalVertebrae);
                AddXRayPart(rag.Head, "Trachea", new Vector3(0f, -0.095f, 0.024f), Quaternion.identity, new Vector3(0.024f, 0.052f, 0.024f), meshCyl, matCartilage, AnatomicalOrgan.Trachea);
                AddXRayPart(rag.Head, "CarotidL", new Vector3(-0.032f, -0.085f, 0.016f), Quaternion.identity, new Vector3(0.011f, 0.052f, 0.011f), meshCyl, matArteryRed, AnatomicalOrgan.CarotidArtery);
                AddXRayPart(rag.Head, "CarotidR", new Vector3(0.032f, -0.085f, 0.016f), Quaternion.identity, new Vector3(0.011f, 0.052f, 0.011f), meshCyl, matArteryRed, AnatomicalOrgan.CarotidArtery);
            }

            // Chest & Upper Abdomen: ribs, sternum, clavicles, scapulae, thoracic spine, heart, lungs, diaphragm, aorta, vena cava, subclavians, liver, spleen, stomach
            if (rag.Chest != null)
            {
                for (int rib = 0; rib < 6; rib++)
                {
                    var level = new Vector3(0f, 0.115f - rib * 0.036f, -0.01f);
                    var size = new Vector3(0.15f, 0.085f, 0.115f);
                    AddXRayPart(rag.Chest, "RibR", level, Quaternion.identity, size, meshCurvedRib, matBoneCool, AnatomicalOrgan.None, BoneFractureFlags.RibCageSternum);
                    AddXRayPart(rag.Chest, "RibL", level, Quaternion.Euler(0f, -90f, 0f), new Vector3(size.z, size.y, size.x), meshCurvedRib, matBoneCool, AnatomicalOrgan.None, BoneFractureFlags.RibCageSternum);
                }
                AddXRayPart(rag.Chest, "Sternum", new Vector3(0f, 0.02f, 0.095f), Quaternion.identity, new Vector3(0.034f, 0.19f, 0.018f), meshCube, matBoneCool, AnatomicalOrgan.None, BoneFractureFlags.RibCageSternum);
                AddXRayPart(rag.Chest, "ClavicleL", new Vector3(-0.095f, 0.150f, 0.032f), Quaternion.Euler(0f, 0f, 84f), new Vector3(0.018f, 0.075f, 0.018f), meshCyl, matBoneCool, AnatomicalOrgan.None, BoneFractureFlags.LeftShoulderClavicle);
                AddXRayPart(rag.Chest, "ClavicleR", new Vector3(0.095f, 0.150f, 0.032f), Quaternion.Euler(0f, 0f, -84f), new Vector3(0.018f, 0.075f, 0.018f), meshCyl, matBoneCool, AnatomicalOrgan.None, BoneFractureFlags.RightShoulderClavicle);
                AddXRayPart(rag.Chest, "ScapulaL", new Vector3(-0.105f, 0.065f, -0.092f), Quaternion.identity, new Vector3(0.08f, 0.12f, 0.018f), meshCube, matBoneCool, AnatomicalOrgan.None, BoneFractureFlags.Scapula);
                AddXRayPart(rag.Chest, "ScapulaR", new Vector3(0.105f, 0.065f, -0.092f), Quaternion.identity, new Vector3(0.08f, 0.12f, 0.018f), meshCube, matBoneCool, AnatomicalOrgan.None, BoneFractureFlags.Scapula);
                AddXRayPart(rag.Chest, "Spine", new Vector3(0f, 0f, -0.078f), Quaternion.identity, new Vector3(0.042f, 0.19f, 0.042f), meshCyl, matBoneCool, AnatomicalOrgan.ThoracicSpine, BoneFractureFlags.ThoracicVertebrae);
                AddXRayPart(rag.Chest, "Heart", new Vector3(-0.035f, -0.005f, 0.045f), Quaternion.identity, new Vector3(0.085f, 0.105f, 0.078f), meshSphere, matHeartTissue, AnatomicalOrgan.Heart);
                AddXRayPart(rag.Chest, "LungL", new Vector3(-0.092f, 0.038f, -0.008f), Quaternion.identity, new Vector3(0.095f, 0.19f, 0.10f), meshSphere, matLungTissue, AnatomicalOrgan.LeftLung);
                AddXRayPart(rag.Chest, "LungR", new Vector3(0.092f, 0.038f, -0.008f), Quaternion.identity, new Vector3(0.095f, 0.19f, 0.10f), meshSphere, matLungTissue, AnatomicalOrgan.RightLung);
                AddXRayPart(rag.Chest, "Diaphragm", new Vector3(0f, -0.105f, 0.005f), Quaternion.identity, new Vector3(0.24f, 0.022f, 0.14f), meshSphere, matCartilage, AnatomicalOrgan.Diaphragm);
                AddXRayPart(rag.Chest, "Aorta", new Vector3(-0.012f, -0.04f, -0.048f), Quaternion.identity, new Vector3(0.020f, 0.14f, 0.020f), meshCyl, matArteryRed, AnatomicalOrgan.Aorta);
                AddXRayPart(rag.Chest, "VenaCava", new Vector3(0.022f, -0.03f, -0.038f), Quaternion.identity, new Vector3(0.022f, 0.14f, 0.022f), meshCyl, matVeinDark, AnatomicalOrgan.VenaCava);
                AddXRayPart(rag.Chest, "SubclavianL", new Vector3(-0.095f, 0.135f, 0.014f), Quaternion.Euler(0f, 0f, 86f), new Vector3(0.014f, 0.075f, 0.014f), meshCyl, matArteryRed, AnatomicalOrgan.SubclavianArtery);
                AddXRayPart(rag.Chest, "SubclavianR", new Vector3(0.095f, 0.135f, 0.014f), Quaternion.Euler(0f, 0f, -86f), new Vector3(0.014f, 0.075f, 0.014f), meshCyl, matArteryRed, AnatomicalOrgan.SubclavianArtery);
                AddXRayPart(rag.Chest, "Liver", new Vector3(0.075f, -0.155f, 0.022f), Quaternion.identity, new Vector3(0.11f, 0.075f, 0.085f), meshSphere, matLiverTissue, AnatomicalOrgan.Liver);
                AddXRayPart(rag.Chest, "Spleen", new Vector3(-0.102f, -0.150f, -0.010f), Quaternion.identity, new Vector3(0.068f, 0.060f, 0.072f), meshSphere, matLungTissue, AnatomicalOrgan.Spleen);
                AddXRayPart(rag.Chest, "Stomach", new Vector3(-0.032f, -0.165f, 0.035f), Quaternion.identity, new Vector3(0.082f, 0.062f, 0.072f), meshSphere, matBrainTissue, AnatomicalOrgan.StomachGut);
            }

            // Pelvis: lumbar spine, pelvic girdle, kidneys, gut, iliac & upper femoral arteries
            if (rag.Pelvis != null)
            {
                AddXRayPart(rag.Pelvis, "LumbarSpine", new Vector3(0f, 0.02f, -0.085f), Quaternion.identity, new Vector3(0.042f, 0.13f, 0.042f), meshCyl, matBoneCool, AnatomicalOrgan.LumbarSpine, BoneFractureFlags.LumbarVertebrae);
                AddXRayPart(rag.Pelvis, "PelvisBone", new Vector3(0f, -0.075f, 0f), Quaternion.identity, new Vector3(0.22f, 0.095f, 0.125f), meshSphere, matBoneCool, AnatomicalOrgan.PelvisBone, BoneFractureFlags.PelvicGirdle);
                AddXRayPart(rag.Pelvis, "KidneyL", new Vector3(-0.076f, 0.082f, -0.055f), Quaternion.identity, new Vector3(0.048f, 0.072f, 0.044f), meshSphere, matLiverTissue, AnatomicalOrgan.Kidneys);
                AddXRayPart(rag.Pelvis, "KidneyR", new Vector3(0.076f, 0.082f, -0.055f), Quaternion.identity, new Vector3(0.048f, 0.072f, 0.044f), meshSphere, matLiverTissue, AnatomicalOrgan.Kidneys);
                AddXRayPart(rag.Pelvis, "PelvicGut", new Vector3(0f, 0.020f, 0.038f), Quaternion.identity, new Vector3(0.16f, 0.10f, 0.095f), meshSphere, matBrainTissue, AnatomicalOrgan.StomachGut);
                AddXRayPart(rag.Pelvis, "IliacL", new Vector3(-0.05f, -0.02f, 0.01f), Quaternion.Euler(0f, 0f, -22f), new Vector3(0.015f, 0.08f, 0.015f), meshCyl, matArteryRed, AnatomicalOrgan.IliacArtery);
                AddXRayPart(rag.Pelvis, "IliacR", new Vector3(0.05f, -0.02f, 0.01f), Quaternion.Euler(0f, 0f, 22f), new Vector3(0.015f, 0.08f, 0.015f), meshCyl, matArteryRed, AnatomicalOrgan.IliacArtery);
            }

            // Limbs: long bones, knee/elbow/ankle joints, arteries (tagged per side!)
            void AddLimbPair(HitZone[] arr, AnatomicalRegion reg, float rBone, float hBone, bool dual)
            {
                if (arr == null) return;
                for (int i = 0; i < arr.Length; i++)
                {
                    if (arr[i] == null || arr[i].Lost) continue;
                    bool left = i == 0;
                    BoneFractureFlags shaftBone = BoneFractureFlags.None;
                    BoneFractureFlags jointBone = BoneFractureFlags.None;
                    AnatomicalOrgan artOrg = AnatomicalOrgan.None;
                    AnatomicalOrgan boneOrg = AnatomicalOrgan.None;
                    Vector3 jointPos = Vector3.zero;
                    float jointScale = 0.05f;

                    if (reg == AnatomicalRegion.Thigh)
                    {
                        shaftBone = left ? BoneFractureFlags.LeftFemurShaft : BoneFractureFlags.RightFemurShaft;
                        jointBone = left ? BoneFractureFlags.LeftKneeJoint : BoneFractureFlags.RightKneeJoint;
                        artOrg = AnatomicalOrgan.FemoralArtery;
                        boneOrg = AnatomicalOrgan.FemurOrKnee;
                        jointPos = new Vector3(0f, -0.195f, 0.012f);
                        jointScale = 0.068f;
                    }
                    else if (reg == AnatomicalRegion.Shin)
                    {
                        shaftBone = left ? BoneFractureFlags.LeftTibiaShin : BoneFractureFlags.RightTibiaShin;
                        jointBone = left ? BoneFractureFlags.LeftAnkleJoint : BoneFractureFlags.RightAnkleJoint;
                        artOrg = AnatomicalOrgan.PoplitealArtery;
                        boneOrg = AnatomicalOrgan.FemurOrKnee;
                        jointPos = new Vector3(0f, -0.205f, 0.004f);
                        jointScale = 0.054f;
                    }
                    else if (reg == AnatomicalRegion.UpperArm)
                    {
                        shaftBone = left ? BoneFractureFlags.LeftHumerusForearm : BoneFractureFlags.RightHumerusForearm;
                        jointBone = left ? BoneFractureFlags.LeftElbowJoint : BoneFractureFlags.RightElbowJoint;
                        artOrg = AnatomicalOrgan.BrachialArtery;
                        boneOrg = AnatomicalOrgan.ArmShoulderBone;
                        jointPos = new Vector3(0f, -0.165f, 0f);
                        jointScale = 0.050f;
                    }
                    else if (reg == AnatomicalRegion.Forearm)
                    {
                        shaftBone = left ? BoneFractureFlags.LeftHumerusForearm : BoneFractureFlags.RightHumerusForearm;
                        jointBone = left ? BoneFractureFlags.LeftElbowJoint : BoneFractureFlags.RightElbowJoint;
                        artOrg = AnatomicalOrgan.RadialArtery;
                        boneOrg = AnatomicalOrgan.ArmShoulderBone;
                        jointPos = new Vector3(0f, 0.150f, 0f);
                        jointScale = 0.048f;
                    }

                    if (dual)
                    {
                        AddXRayPart(arr[i], reg + "_B1", new Vector3(-rBone * 0.7f, 0f, 0f), Quaternion.identity, new Vector3(rBone, hBone, rBone), meshCyl, matBoneCool, boneOrg, shaftBone);
                        AddXRayPart(arr[i], reg + "_B2", new Vector3(rBone * 0.7f, 0f, -rBone * 0.3f), Quaternion.identity, new Vector3(rBone * 0.65f, hBone * 0.94f, rBone * 0.65f), meshCyl, matBoneCool, boneOrg, shaftBone);
                    }
                    else
                    {
                        AddXRayPart(arr[i], reg + "_B", Vector3.zero, Quaternion.identity, new Vector3(rBone, hBone, rBone), meshCyl, matBoneCool, boneOrg, shaftBone);
                    }
                    if (jointBone != BoneFractureFlags.None)
                    {
                        AddXRayPart(arr[i], reg + "_Joint", jointPos, Quaternion.identity, Vector3.one * jointScale, meshSphere, matCartilage, AnatomicalOrgan.None, jointBone);
                    }
                    if (artOrg != AnatomicalOrgan.None)
                    {
                        AddXRayPart(arr[i], reg + "_Art", new Vector3(rBone * 0.65f, 0f, rBone * 0.55f), Quaternion.identity, new Vector3(0.012f, hBone * 0.92f, 0.012f), meshCyl, matArteryRed, artOrg);
                    }
                }
            }

            AddLimbPair(rag.Thighs, AnatomicalRegion.Thigh, 0.040f, 0.18f, dual: false);
            AddLimbPair(rag.Shins, AnatomicalRegion.Shin, 0.030f, 0.17f, dual: true);
            AddLimbPair(rag.UpperArms, AnatomicalRegion.UpperArm, 0.030f, 0.13f, dual: false);
            AddLimbPair(rag.Forearms, AnatomicalRegion.Forearm, 0.022f, 0.12f, dual: true);
        }
    }
}
