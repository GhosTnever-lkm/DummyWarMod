using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Interactive tactical minefield &amp; engineering system:
    /// - PMN-2 Anti-Personnel Mine
    /// - MON-50 Directional Claymore-style Mine with visible tripwire
    /// - TM-62M Heavy Anti-Tank Mine (ignores infantry, detonates under vehicles &amp; blows turrets!)
    /// Supports defusing nearby mines ([G] or [O] menu), bounded pool (MaxMines=32), 8 Hz scan.
    /// </summary>
    public sealed class TacticalMinefieldSystem : MonoBehaviour
    {
        public static TacticalMinefieldSystem Instance { get; private set; }

        private sealed class ActiveMine
        {
            public GameObject Go;
            public MineSpec Spec;
            public int OwnerTeam; // 0 = Alpha (Player), 1 = Bravo, -1 = Neutral (triggers on everyone)
            public Vector3 Position;
            public Vector3 Forward;
            public float PlantedAt;
            public bool Detonated;
        }

        private const int MaxMines = 32;
        private const int GroundMask = ~((1 << 2) | (1 << 8) | (1 << 29));

        private readonly List<ActiveMine> mines = new List<ActiveMine>(MaxMines);
        private float nextScanAt;

        private static Mesh meshCyl;
        private static Mesh meshCube;
        private static Material matOliveMine;
        private static Material matDarkMetal;
        private static Material matTripwire;
        private static Material matArmedLed;

        public int ActiveMineCount => mines.Count;

        private static bool IsHeadless => DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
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

        private static void ReleaseSharedAssets()
        {
            if (meshCyl != null) { Destroy(meshCyl); meshCyl = null; }
            if (meshCube != null) { Destroy(meshCube); meshCube = null; }
            if (matOliveMine != null) { Destroy(matOliveMine); matOliveMine = null; }
            if (matDarkMetal != null) { Destroy(matDarkMetal); matDarkMetal = null; }
            if (matTripwire != null) { Destroy(matTripwire); matTripwire = null; }
            if (matArmedLed != null) { Destroy(matArmedLed); matArmedLed = null; }
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            if (m == LoadSceneMode.Single) ClearAll();
        }

        public void ClearAll()
        {
            for (int i = 0; i < mines.Count; i++)
            {
                if (mines[i].Go != null) Destroy(mines[i].Go);
            }
            mines.Clear();
        }

        private static void EnsureAssets()
        {
            if (meshCyl != null) return;
            GameObject cy = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            meshCyl = Instantiate(cy.GetComponent<MeshFilter>().sharedMesh);
            meshCyl.hideFlags = HideFlags.HideAndDontSave;
            Destroy(cy);

            GameObject cu = GameObject.CreatePrimitive(PrimitiveType.Cube);
            meshCube = Instantiate(cu.GetComponent<MeshFilter>().sharedMesh);
            meshCube.hideFlags = HideFlags.HideAndDontSave;
            Destroy(cu);

            Shader sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Legacy Shaders/Diffuse");
            matOliveMine = MakeMat(sh, new Color(0.24f, 0.30f, 0.18f), 0.15f, 0.20f);
            matDarkMetal = MakeMat(sh, new Color(0.22f, 0.23f, 0.22f), 0.38f, 0.30f);
            matTripwire = MakeMat(sh, new Color(0.68f, 0.66f, 0.52f), 0.35f, 0.32f);
            matArmedLed = MakeMat(sh, new Color(0.15f, 0.95f, 0.25f), 0f, 0.75f);
            if (matArmedLed != null && matArmedLed.HasProperty("_EmissionColor"))
            {
                matArmedLed.EnableKeyword("_EMISSION");
                matArmedLed.SetColor("_EmissionColor", new Color(0.25f, 1.3f, 0.35f));
            }
        }

        private static Material MakeMat(Shader sh, Color col, float metallic, float gloss)
        {
            if (sh == null) return null;
            Material m = new Material(sh) { color = col, enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
            return m;
        }

        public bool PlantMineAhead(MineKind kind, int ownerTeam = 0)
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            CombatBrain player = PlayerSandboxController.GetPlayer();
            Vector3 origin = player != null && player.Body != null
                ? player.Body.transform.position
                : (cam != null ? cam.transform.position : Vector3.zero);
            Vector3 fwd = cam != null ? cam.transform.forward : Vector3.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();

            Vector3 probe = origin + fwd * 1.9f + Vector3.up * 1.2f;
            Vector3 pos = origin + fwd * 1.9f;
            if (Physics.Raycast(probe, Vector3.down, out RaycastHit gh, 6.0f, GroundMask, QueryTriggerInteraction.Ignore))
            {
                pos = gh.point + Vector3.up * 0.02f;
            }

            return SpawnMine(kind, pos, fwd, ownerTeam);
        }

        public bool SpawnMine(MineKind kind, Vector3 pos, Vector3 forward, int ownerTeam = 0)
        {
            if (mines.Count >= MaxMines)
            {
                if (mines[0].Go != null) Destroy(mines[0].Go);
                mines.RemoveAt(0);
            }

            EnsureAssets();
            MineSpec spec = MinefieldModel.GetSpec(kind);

            GameObject go = new GameObject($"DW_Mine_{kind}");
            go.transform.position = pos;
            Vector3 flatFwd = new Vector3(forward.x, 0f, forward.z);
            if (flatFwd.sqrMagnitude < 0.01f) flatFwd = Vector3.forward;
            flatFwd.Normalize();
            go.transform.rotation = ModCameraUtil.SafeLookRotation(flatFwd, Vector3.up);

            if (!IsHeadless)
            {
                BuildMineVisual(go.transform, kind);
            }

            mines.Add(new ActiveMine
            {
                Go = go,
                Spec = spec,
                OwnerTeam = ownerTeam,
                Position = pos,
                Forward = flatFwd,
                PlantedAt = Time.time,
                Detonated = false
            });

            BattleDirector.Instance?.Notice?.Invoke($"Установлена мина: {spec.DisplayNameRu} (взвод {spec.ArmDelaySec:0.0}с)");
            return true;
        }

        private static void BuildMineVisual(Transform root, MineKind kind)
        {
            if (kind == MineKind.TM62M_AntiTank)
            {
                ProceduralMeshCache.AddMeshObject(root, "Body",
                    ProceduralMeshCache.GetOrBuild("MineTm62Body", WorldModelBuilder.MineTm62Body), matOliveMine,
                    Vector3.zero, Vector3.zero, null, UnityEngine.Rendering.ShadowCastingMode.Off, true);
                ProceduralMeshCache.AddMeshObject(root, "Fuze",
                    ProceduralMeshCache.GetOrBuild("MineTm62Fuze", WorldModelBuilder.MineTm62Fuze), matDarkMetal,
                    Vector3.zero, Vector3.zero, null, UnityEngine.Rendering.ShadowCastingMode.Off, true);
                AddPart(root, "Led", meshCube, matArmedLed, new Vector3(0f, 0.165f, 0f), new Vector3(0.028f, 0.014f, 0.028f));
            }
            else if (kind == MineKind.MON50_Directional)
            {
                ProceduralMeshCache.AddMeshObject(root, "Case",
                    ProceduralMeshCache.GetOrBuild("MineMon50Body", WorldModelBuilder.MineMon50Body), matOliveMine,
                    Vector3.zero, Vector3.zero, null, UnityEngine.Rendering.ShadowCastingMode.Off, true);
                ProceduralMeshCache.AddMeshObject(root, "Legs",
                    ProceduralMeshCache.GetOrBuild("MineMon50Legs", WorldModelBuilder.MineMon50Legs), matDarkMetal,
                    Vector3.zero, Vector3.zero, null, UnityEngine.Rendering.ShadowCastingMode.Off, true);
                // Subtle tripwire stretching 3.5m ahead
                AddPart(root, "Tripwire", meshCube, matTripwire, new Vector3(0f, 0.14f, 1.75f), new Vector3(0.008f, 0.008f, 3.5f));
                AddPart(root, "Led", meshCube, matArmedLed, new Vector3(0f, 0.255f, 0.01f), new Vector3(0.022f, 0.018f, 0.022f));
            }
            else
            {
                ProceduralMeshCache.AddMeshObject(root, "Body",
                    ProceduralMeshCache.GetOrBuild("MinePmn2Body", WorldModelBuilder.MinePmn2Body), matOliveMine,
                    Vector3.zero, Vector3.zero, null, UnityEngine.Rendering.ShadowCastingMode.Off, true);
                ProceduralMeshCache.AddMeshObject(root, "Cap",
                    ProceduralMeshCache.GetOrBuild("MinePmn2Cap", WorldModelBuilder.MinePmn2Cap), matDarkMetal,
                    Vector3.zero, Vector3.zero, null, UnityEngine.Rendering.ShadowCastingMode.Off, true);
                AddPart(root, "Led", meshCube, matArmedLed, new Vector3(0f, 0.082f, 0f), new Vector3(0.018f, 0.012f, 0.018f));
            }
        }

        private static void AddPart(Transform parent, string name, Mesh mesh, Material mat, Vector3 localPos, Vector3 localScale)
        {
            GameObject p = new GameObject(name);
            p.transform.SetParent(parent, false);
            p.transform.localPosition = localPos;
            p.transform.localScale = localScale;
            p.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = p.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        public bool TryDefuseNearestMine()
        {
            if (mines.Count == 0) return false;
            CombatBrain player = PlayerSandboxController.GetPlayer();
            Camera cam = ModCameraUtil.GetActiveCamera();
            Vector3 pPos = player != null && player.Body != null
                ? player.Body.transform.position
                : (cam != null ? cam.transform.position : Vector3.zero);

            int bestIdx = -1;
            float bestDsq = 2.8f * 2.8f;
            for (int i = 0; i < mines.Count; i++)
            {
                if (mines[i].Detonated) continue;
                float dsq = (mines[i].Position - pPos).sqrMagnitude;
                if (dsq < bestDsq)
                {
                    bestDsq = dsq;
                    bestIdx = i;
                }
            }

            if (bestIdx < 0) return false;
            ActiveMine m = mines[bestIdx];
            if (m.Go != null) Destroy(m.Go);
            mines.RemoveAt(bestIdx);
            BattleDirector.Instance?.Notice?.Invoke($"Мина обезврежена: {m.Spec.DisplayNameRu}");
            return true;
        }

        private void Update()
        {
            if (mines.Count == 0) return;
            float now = Time.time;
            if (now < nextScanAt) return;
            nextScanAt = now + 0.125f; // 8 Hz

            var brains = CombatBrain.All;
            var vehicles = TacticalVehicleSystem.Instance != null ? TacticalVehicleSystem.Instance.Vehicles : null;

            for (int i = mines.Count - 1; i >= 0; i--)
            {
                ActiveMine m = mines[i];
                if (m.Detonated)
                {
                    mines.RemoveAt(i);
                    continue;
                }

                float age = now - m.PlantedAt;
                if (age < m.Spec.ArmDelaySec) continue;

                SimVec3 mPos = new SimVec3(m.Position.x, m.Position.y, m.Position.z);
                SimVec3 mFwd = new SimVec3(m.Forward.x, m.Forward.y, m.Forward.z);

                bool triggered = false;
                TacticalVehicle hitVehicle = null;
                MineTriggerResult trigRes = default;

                // 1. Check vehicles
                if (vehicles != null && m.Spec.TriggersOnVehicle)
                {
                    for (int vi = 0; vi < vehicles.Count; vi++)
                    {
                        TacticalVehicle v = vehicles[vi];
                        if (v == null || v.IsDestroyed) continue;
                        bool hostile = m.OwnerTeam < 0
                            || (m.OwnerTeam == 0 && v.Faction != VehicleFaction.Alpha)
                            || (m.OwnerTeam == 1 && v.Faction != VehicleFaction.Bravo);
                        Vector3 vp = v.transform.position;
                        trigRes = MinefieldModel.EvaluateTrigger(
                            m.Spec, age, mPos, mFwd, new SimVec3(vp.x, vp.y, vp.z), isVehicle: true, isHostileOrNeutral: hostile);
                        if (trigRes.Detonated)
                        {
                            triggered = true;
                            hitVehicle = v;
                            break;
                        }
                    }
                }

                // 2. Check infantry (TM-62M automatically ignores infantry via MinefieldModel!)
                if (!triggered && m.Spec.TriggersOnInfantry)
                {
                    float visibility01 = DynamicWeatherAndAcousticsSystem.Instance != null
                        ? DynamicWeatherAndAcousticsSystem.Instance.CurrentWeatherProfile.AiVisibilityMultiplier
                        : 1f;
                    for (int bi = 0; bi < brains.Count; bi++)
                    {
                        CombatBrain b = brains[bi];
                        if (b == null || !b.Alive || b.Body == null) continue;
                        bool hostile = m.OwnerTeam < 0 || b.Team != m.OwnerTeam;
                        Vector3 bp = b.Body.transform.position;
                        Rigidbody brb = b.Body.GetComponent<Rigidbody>();
                        float speedMs = brb != null ? brb.velocity.magnitude : 0f;
                        bool isCivilian = b.GetComponent<DummyWarMod.Civilians.CivilianAgent>() != null;
                        if (isCivilian && !MinefieldModel.ShouldTriggerForCivilian(m.Spec, speedMs, age))
                            continue;
                        if (hostile && !isCivilian && speedMs <= 2.2f)
                        {
                            float distSq = (m.Position - bp).sqrMagnitude;
                            if (distSq <= 9.5f * 9.5f)
                            {
                                float distM = Mathf.Sqrt(distSq);
                                if (MinefieldModel.ComputeMineDetectionChance01(m.Spec.Kind, distM, false, true, visibility01) >= 0.72f)
                                    continue;
                            }
                        }
                        trigRes = MinefieldModel.EvaluateTrigger(
                            m.Spec, age, mPos, mFwd, new SimVec3(bp.x, bp.y, bp.z), isVehicle: false, isHostileOrNeutral: hostile);
                        if (trigRes.Detonated)
                        {
                            triggered = true;
                            break;
                        }
                    }
                }

                if (triggered)
                {
                    DetonateMine(m, trigRes, hitVehicle);
                    mines.RemoveAt(i);
                }
            }
        }

        private void DetonateMine(ActiveMine m, MineTriggerResult res, TacticalVehicle directVehicle)
        {
            m.Detonated = true;
            if (m.Go != null) Destroy(m.Go);

            // For MON-50 directional mine, shift blast center 2.2m forward along the cone!
            Vector3 blastCenter = m.Spec.IsDirectionalCone
                ? (m.Position + m.Forward * 2.2f + Vector3.up * 0.55f)
                : (m.Position + Vector3.up * 0.35f);

            try
            {
                ReconstructionDemo.Instance?.Detonate(blastCenter, null, res.BlastRadiusM, res.BlastPower);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("TacticalMinefield.Detonate", ex);
            }

            // Direct under-belly anti-tank hit on triggering vehicle!
            if (directVehicle != null && TacticalVehicleSystem.Instance != null)
            {
                TacticalVehicleSystem.Instance.ApplyExplosionDamage(m.Position + Vector3.up * 0.4f, res.BlastRadiusM, res.BlastPower * 1.45f);
            }
        }
    }
}
