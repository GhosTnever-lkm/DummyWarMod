using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Simulation;
using DummyWarMod.TestLab;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Runtime system for Pillar A (#1-#10):
    /// Binoculars/Laser Rangefinder ([B]), JTAC Laser Designator (LMB in binocs),
    /// Sandbag Barricade ([Alt+U]), Barbed Wire, Field Ammo Crate, Medkit Station,
    /// Tactical Floodlight, EW Drone Jammer, SBR-3 Motion Radar, Automated 7.62mm Sentry Turret.
    /// </summary>
    public sealed class TacticalEquipmentSystem : MonoBehaviour
    {
        public static TacticalEquipmentSystem Instance { get; private set; }

        private sealed class DeployedItem
        {
            public FieldEquipmentKind Kind;
            public GameObject Root;
            public Transform TurretHead;
            public Vector3 Position;
            public int Team;
            public int UsesOrAmmo;
            public float YawDeg;
            public float NextActionTime;
        }

        private sealed class PendingLaserStrike
        {
            public Vector3 TargetPos;
            public float DetonateAt;
        }

        private readonly List<DeployedItem> items = new List<DeployedItem>(64);
        private readonly List<PendingLaserStrike> strikes = new List<PendingLaserStrike>(8);

        public bool BinocularsActive { get; private set; }
        public RangefinderSolution LastRangeSolution { get; private set; }
        public bool HasRangeLock { get; private set; }
        public string RadarStatusText { get; private set; } = string.Empty;
        public int ActiveItemCount => items.Count;

        private float savedNormalFov = 60f;
        private float nextScanTime;
        private float nextRadarPingTime;
        private float nextLaserCallAllowed;
        private AirDrone[] cachedDrones = System.Array.Empty<AirDrone>();
        private int cachedDronesFrame = -1;
        private float nextDroneScanTime;

        private Mesh meshCube;
        private Mesh meshCyl;
        private Material matSandbag;
        private Material matDarkMetal;
        private Material matCrateGreen;
        private Material matMedWhite;
        private Material matEwBlue;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            if (m == LoadSceneMode.Single) ClearAll();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ClearAll();
            if (meshCube != null) Destroy(meshCube);
            if (meshCyl != null) Destroy(meshCyl);
            if (matSandbag != null) Destroy(matSandbag);
            if (matDarkMetal != null) Destroy(matDarkMetal);
            if (matCrateGreen != null) Destroy(matCrateGreen);
            if (matMedWhite != null) Destroy(matMedWhite);
            if (matEwBlue != null) Destroy(matEwBlue);
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Root != null) Destroy(items[i].Root);
            }
            items.Clear();
            strikes.Clear();
            RadarStatusText = string.Empty;
            if (BinocularsActive) SetBinoculars(false);
        }

        private void EnsureAssets()
        {
            if (meshCube != null) return;
            GameObject c = GameObject.CreatePrimitive(PrimitiveType.Cube);
            meshCube = Instantiate(c.GetComponent<MeshFilter>().sharedMesh);
            meshCube.hideFlags = HideFlags.HideAndDontSave;
            Destroy(c);

            GameObject cy = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            meshCyl = Instantiate(cy.GetComponent<MeshFilter>().sharedMesh);
            meshCyl.hideFlags = HideFlags.HideAndDontSave;
            Destroy(cy);

            Shader sh = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            if (sh != null)
            {
                matSandbag = new Material(sh) { color = new Color(0.58f, 0.52f, 0.39f), enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
                if (matSandbag.HasProperty("_Metallic")) matSandbag.SetFloat("_Metallic", 0.0f);
                if (matSandbag.HasProperty("_Glossiness")) matSandbag.SetFloat("_Glossiness", 0.08f);

                matDarkMetal = new Material(sh) { color = new Color(0.28f, 0.30f, 0.33f), enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
                if (matDarkMetal.HasProperty("_Metallic")) matDarkMetal.SetFloat("_Metallic", 0.42f);
                if (matDarkMetal.HasProperty("_Glossiness")) matDarkMetal.SetFloat("_Glossiness", 0.32f);

                matCrateGreen = new Material(sh) { color = new Color(0.28f, 0.39f, 0.24f), enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
                if (matCrateGreen.HasProperty("_Metallic")) matCrateGreen.SetFloat("_Metallic", 0.04f);
                if (matCrateGreen.HasProperty("_Glossiness")) matCrateGreen.SetFloat("_Glossiness", 0.16f);

                matMedWhite = new Material(sh) { color = new Color(0.84f, 0.86f, 0.86f), enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
                if (matMedWhite.HasProperty("_Metallic")) matMedWhite.SetFloat("_Metallic", 0.0f);
                if (matMedWhite.HasProperty("_Glossiness")) matMedWhite.SetFloat("_Glossiness", 0.18f);

                matEwBlue = new Material(sh) { color = new Color(0.22f, 0.46f, 0.72f), enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
                if (matEwBlue.HasProperty("_Metallic")) matEwBlue.SetFloat("_Metallic", 0.16f);
                if (matEwBlue.HasProperty("_Glossiness")) matEwBlue.SetFloat("_Glossiness", 0.28f);
            }
        }

        public void ToggleBinoculars() => SetBinoculars(!BinocularsActive);

        public void SetBinoculars(bool active)
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (active)
            {
                AtgmSystem.Instance?.UnequipAtgm(false);
                if (cam != null && !BinocularsActive)
                {
                    savedNormalFov = Mathf.Clamp(cam.fieldOfView, 50f, 90f);
                    cam.fieldOfView = TacticalEquipmentModel.BinocularsFovDeg;
                }
                BinocularsActive = true;
            }
            else
            {
                BinocularsActive = false;
                HasRangeLock = false;
                if (cam != null) cam.fieldOfView = savedNormalFov;
            }
        }

        public bool DeployEquipmentAhead(FieldEquipmentKind kind)
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return false;
            EnsureAssets();

            int limit = TacticalEquipmentModel.GetPoolLimit(kind);
            int existing = 0;
            int oldestIdx = -1;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Kind == kind)
                {
                    if (oldestIdx < 0) oldestIdx = i;
                    existing++;
                }
            }
            if (existing >= limit && oldestIdx >= 0)
            {
                if (items[oldestIdx].Root != null) Destroy(items[oldestIdx].Root);
                items.RemoveAt(oldestIdx);
            }

            Vector3 fwd = cam.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 probe = cam.transform.position + fwd * 3.0f + Vector3.up * 1.4f;
            Vector3 pos = cam.transform.position + fwd * 3.0f;
            pos.y -= 1.2f;
            if (Physics.Raycast(probe, Vector3.down, out RaycastHit hit, 12f))
                pos = hit.point;

            float yaw = Mathf.Atan2(fwd.x, fwd.z) * 57.29578f;
            GameObject root = new GameObject("DW_Equip_" + kind);
            root.transform.position = pos;
            root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            Transform turretHead = null;
            int uses = 0;
            switch (kind)
            {
                case FieldEquipmentKind.SandbagBarricade:
                    ProceduralMeshCache.AddMeshObject(root.transform, "Sandbags",
                        ProceduralMeshCache.GetOrBuild("UnitSandbagWall", WorldModelBuilder.UnitSandbagWall),
                        matSandbag, Vector3.zero, Vector3.zero, new Vector3(2.4f, 1.1f, 0.65f));
                    var sbCol = root.AddComponent<BoxCollider>();
                    sbCol.center = new Vector3(0f, 0.55f, 0f);
                    sbCol.size = new Vector3(2.4f, 1.1f, 0.65f);
                    break;
                case FieldEquipmentKind.BarbedWire:
                    ProceduralMeshCache.AddMeshObject(root.transform, "Wire",
                        ProceduralMeshCache.GetOrBuild("EquipBarbedWire", WorldModelBuilder.EquipBarbedWire), matDarkMetal);
                    break;
                case FieldEquipmentKind.AmmoCrate:
                    ProceduralMeshCache.AddMeshObject(root.transform, "AmmoCrate",
                        ProceduralMeshCache.GetOrBuild("EquipAmmoCrate", WorldModelBuilder.EquipAmmoCrate), matCrateGreen);
                    var acCol = root.AddComponent<BoxCollider>();
                    acCol.center = new Vector3(0f, 0.25f, 0f);
                    acCol.size = new Vector3(0.88f, 0.50f, 0.54f);
                    uses = TacticalEquipmentModel.AmmoCrateMaxUses;
                    break;
                case FieldEquipmentKind.MedkitStation:
                    ProceduralMeshCache.AddMeshObject(root.transform, "MedkitCase",
                        ProceduralMeshCache.GetOrBuild("EquipMedkitCase", WorldModelBuilder.EquipMedkitCase), matMedWhite);
                    var mkCol = root.AddComponent<BoxCollider>();
                    mkCol.center = new Vector3(0f, 0.22f, 0f);
                    mkCol.size = new Vector3(0.76f, 0.44f, 0.50f);
                    break;
                case FieldEquipmentKind.Floodlight:
                    ProceduralMeshCache.AddMeshObject(root.transform, "FloodStand",
                        ProceduralMeshCache.GetOrBuild("EquipFloodlightStand", WorldModelBuilder.EquipFloodlightStand), matDarkMetal);
                    var lightGo = new GameObject("FloodSpot");
                    lightGo.transform.SetParent(root.transform, false);
                    lightGo.transform.localPosition = new Vector3(0f, 2.05f, 0.16f);
                    lightGo.transform.localRotation = Quaternion.Euler(10f, 0f, 0f);
                    var spot = lightGo.AddComponent<Light>();
                    spot.type = LightType.Spot;
                    spot.range = TacticalEquipmentModel.FloodlightRange;
                    spot.spotAngle = 62f;
                    spot.intensity = 4.2f;
                    spot.color = new Color(0.96f, 0.98f, 1.0f);
                    break;
                case FieldEquipmentKind.EwDroneJammer:
                    ProceduralMeshCache.AddMeshObject(root.transform, "EwBody",
                        ProceduralMeshCache.GetOrBuild("EquipEwJammerBody", WorldModelBuilder.EquipEwJammerBody), matDarkMetal);
                    ProceduralMeshCache.AddMeshObject(root.transform, "EwAntennas",
                        ProceduralMeshCache.GetOrBuild("EquipEwAntennas", WorldModelBuilder.EquipEwAntennas), matEwBlue);
                    var ewCol = root.AddComponent<BoxCollider>();
                    ewCol.center = new Vector3(0f, 0.35f, 0f);
                    ewCol.size = new Vector3(0.68f, 0.70f, 0.56f);
                    break;
                case FieldEquipmentKind.MotionRadar:
                    ProceduralMeshCache.AddMeshObject(root.transform, "RadarTripod",
                        ProceduralMeshCache.GetOrBuild("EquipTripod_130", () => WorldModelBuilder.EquipTripodStand(1.30f)), matDarkMetal);
                    turretHead = ProceduralMeshCache.AddMeshObject(root.transform, "RadarHead",
                        ProceduralMeshCache.GetOrBuild("EquipRadarHead", WorldModelBuilder.EquipRadarHead),
                        matEwBlue, new Vector3(0f, 1.42f, 0f)).transform;
                    break;
                case FieldEquipmentKind.SentryTurret:
                    ProceduralMeshCache.AddMeshObject(root.transform, "SentryTripod",
                        ProceduralMeshCache.GetOrBuild("EquipTripod_110", () => WorldModelBuilder.EquipTripodStand(1.10f)), matDarkMetal);
                    turretHead = ProceduralMeshCache.AddMeshObject(root.transform, "SentryHead",
                        ProceduralMeshCache.GetOrBuild("EquipSentryHead", WorldModelBuilder.EquipSentryHead),
                        matCrateGreen, new Vector3(0f, 1.20f, 0f)).transform;
                    ProceduralMeshCache.AddMeshObject(turretHead, "SentryBarrel",
                        ProceduralMeshCache.GetOrBuild("EquipSentryBarrel", WorldModelBuilder.EquipSentryBarrel), matDarkMetal);
                    var stCol = root.AddComponent<BoxCollider>();
                    stCol.center = new Vector3(0f, 0.55f, 0f);
                    stCol.size = new Vector3(0.55f, 1.1f, 0.55f);
                    uses = TacticalEquipmentModel.SentryInitialAmmo;
                    break;
            }

            items.Add(new DeployedItem
            {
                Kind = kind,
                Root = root,
                TurretHead = turretHead,
                Position = pos,
                Team = 0,
                UsesOrAmmo = uses,
                YawDeg = yaw
            });

            CombatImmersionSystem.Instance?.PushRadioSitrep("Установлено: " + GetEquipmentLabelRu(kind));
            return true;
        }

        private GameObject AddPart(Transform parent, Mesh mesh, Material mat, Vector3 localPos, Vector3 scale, bool addCollider, Quaternion? rot = null)
        {
            var go = new GameObject("Part");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            if (rot.HasValue) go.transform.localRotation = rot.Value;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            if (addCollider) go.AddComponent<BoxCollider>();
            return go;
        }

        private static string GetEquipmentLabelRu(FieldEquipmentKind kind)
        {
            switch (kind)
            {
                case FieldEquipmentKind.SandbagBarricade: return "Баррикада (мешки)";
                case FieldEquipmentKind.BarbedWire: return "Колючая проволока";
                case FieldEquipmentKind.AmmoCrate: return "Ящик БК";
                case FieldEquipmentKind.MedkitStation: return "Полевой медпункт";
                case FieldEquipmentKind.Floodlight: return "Прожектор";
                case FieldEquipmentKind.EwDroneJammer: return "Станция РЭБ (БПЛА)";
                case FieldEquipmentKind.MotionRadar: return "Радар СБР-3 «Фара»";
                case FieldEquipmentKind.SentryTurret: return "Турель 7.62мм";
                default: return kind.ToString();
            }
        }

        private void Update()
        {
            float now = Time.time;

            // Process pending JTAC laser artillery strikes
            for (int i = strikes.Count - 1; i >= 0; i--)
            {
                if (now >= strikes[i].DetonateAt)
                {
                    Vector3 target = strikes[i].TargetPos;
                    strikes.RemoveAt(i);
                    ReconstructionDemo.Instance?.Detonate(target, null, 9.5f, 8.5f);
                    SquadTacticsExtSystem.Instance?.NotifyArtilleryImpact(target);
                    CombatImmersionSystem.Instance?.NotifyBlast(target, 8.5f);
                }
            }

            if (!TestLabConfig.IsHeadless && !GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing)
            {
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (!alt && Input.GetKeyDown(KeyCode.B))
                {
                    ToggleBinoculars();
                }
                else if (alt && Input.GetKeyDown(KeyCode.U))
                {
                    DeployEquipmentAhead(FieldEquipmentKind.SandbagBarricade);
                }

                if (BinocularsActive)
                {
                    if (Input.GetKeyDown(KeyCode.Escape))
                    {
                        UI.ModUI.ConsumeEscapeThisFrame();
                        SetBinoculars(false);
                    }
                    else
                    {
                        UpdateBinocularsAndLaserDesignator(now);
                    }
                }
            }

            if (items.Count > 0 && now >= nextScanTime)
            {
                nextScanTime = now + 0.25f;
                StepDeployedEquipment(now, 0.25f);
            }
        }

        private void UpdateBinocularsAndLaserDesignator(float now)
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            if (Physics.Raycast(cam.transform.position, cam.transform.forward, out RaycastHit hit, 800f))
            {
                float elevDeg = -(float)Math.Asin(Mathf.Clamp(cam.transform.forward.y, -1f, 1f)) * 57.29578f;
                float zeroM = AdvancedWeaponRealismSystem.Instance != null ? AdvancedWeaponRealismSystem.Instance.CurrentZeroMeters : 100f;
                LastRangeSolution = TacticalEquipmentModel.ComputeRangefinderSolution(hit.distance, elevDeg, 820f, zeroM);
                HasRangeLock = true;

                if (Input.GetMouseButtonDown(0) && now >= nextLaserCallAllowed)
                {
                    nextLaserCallAllowed = now + 5.0f;
                    strikes.Add(new PendingLaserStrike
                    {
                        TargetPos = hit.point,
                        DetonateAt = now + TacticalEquipmentModel.LaserArtilleryDelaySec
                    });
                    CombatImmersionSystem.Instance?.PushRadioSitrep($"ЛЦУ: миномётный налёт на {hit.distance:0} м (3.5 с)!");
                }
            }
            else
            {
                HasRangeLock = false;
            }
        }

        private void StepDeployedEquipment(float now, float dt)
        {
            var brains = CombatBrain.All;
            RadarStatusText = string.Empty;

            for (int i = items.Count - 1; i >= 0; i--)
            {
                DeployedItem item = items[i];
                if (item.Root == null) { items.RemoveAt(i); continue; }

                switch (item.Kind)
                {
                    case FieldEquipmentKind.BarbedWire:
                        for (int b = 0; b < brains.Count; b++)
                        {
                            CombatBrain br = brains[b];
                            if (br == null || !br.Alive || br.Body == null || br.Body.Body == null || br.Body.Body.Pelvis == null || br.Body.Body.Pelvis.Body == null) continue;
                            Rigidbody prb = br.Body.Body.Pelvis.Body;
                            Vector3 bp = prb.position;
                            if (TacticalEquipmentModel.IsInBarbedWire(item.Position.x, item.Position.z, bp.x, bp.z))
                            {
                                prb.velocity *= TacticalEquipmentModel.BarbedWireSpeedMult;
                            }
                        }
                        break;

                    case FieldEquipmentKind.AmmoCrate:
                        if (item.UsesOrAmmo > 0 && now >= item.NextActionTime)
                        {
                            Camera cam = ModCameraUtil.GetActiveCamera();
                            if (cam != null && (cam.transform.position - item.Position).sqrMagnitude <= TacticalEquipmentModel.AmmoCrateRadius * TacticalEquipmentModel.AmmoCrateRadius)
                            {
                                item.UsesOrAmmo--;
                                item.NextActionTime = now + 3.0f;
                                CombatImmersionSystem.Instance?.PushRadioSitrep($"БК пополнен из ящика (осталось {item.UsesOrAmmo})");
                            }
                        }
                        break;

                    case FieldEquipmentKind.MedkitStation:
                        if (now >= item.NextActionTime)
                        {
                            item.NextActionTime = now + 1.5f;
                            for (int b = 0; b < brains.Count; b++)
                            {
                                CombatBrain br = brains[b];
                                if (br == null || !br.Alive || br.Team != item.Team || br.Body == null || br.Body.Body == null || br.Body.Body.Pelvis == null || br.Body.Body.Pelvis.Body == null) continue;
                                if ((br.Body.Body.Pelvis.Body.position - item.Position).sqrMagnitude <= TacticalEquipmentModel.MedkitStationRadius * TacticalEquipmentModel.MedkitStationRadius)
                                {
                                    DeepPhysiologyRuntime.Instance?.HealTarget(br.Body);
                                    if (br.Body.Health > 0f && br.Body.Health < 100f)
                                        br.Body.Health = Mathf.Min(100f, br.Body.Health + 12f);
                                }
                            }
                        }
                        break;

                    case FieldEquipmentKind.EwDroneJammer:
                        if (now >= item.NextActionTime)
                        {
                            item.NextActionTime = now + 1.0f;
                            int curFrame = Time.frameCount;
                            if (curFrame != cachedDronesFrame && now >= nextDroneScanTime)
                            {
                                cachedDrones = FindObjectsByType<AirDrone>(FindObjectsSortMode.None);
                                cachedDronesFrame = curFrame;
                                nextDroneScanTime = now + 0.5f;
                            }
                            for (int d = 0; d < cachedDrones.Length; d++)
                            {
                                AirDrone drone = cachedDrones[d];
                                if (drone == null || !drone.enabled) continue;
                                Vector3 dp = drone.transform.position;
                                if (TacticalEquipmentModel.IsDroneJammed(item.Position.x, item.Position.z, dp.x, dp.z))
                                {
                                    Rigidbody rb = drone.GetComponent<Rigidbody>();
                                    if (rb != null) rb.AddForce(Vector3.down * 18f, ForceMode.VelocityChange);
                                    drone.enabled = false;
                                }
                            }
                        }
                        break;

                    case FieldEquipmentKind.MotionRadar:
                        if (item.TurretHead != null)
                        {
                            item.YawDeg = (item.YawDeg + 95f * dt) % 360f;
                            item.TurretHead.localRotation = Quaternion.Euler(0f, item.YawDeg, 0f);
                        }
                        if (now >= nextRadarPingTime)
                        {
                            nextRadarPingTime = now + 1.0f;
                            int movingEnemies = 0;
                            float nearestSq = 999f * 999f;
                            for (int b = 0; b < brains.Count; b++)
                            {
                                CombatBrain br = brains[b];
                                if (br == null || !br.Alive || br.Team == item.Team || br.Body == null || br.Body.Body == null || br.Body.Body.Pelvis == null || br.Body.Body.Pelvis.Body == null) continue;
                                Rigidbody prb = br.Body.Body.Pelvis.Body;
                                Vector3 bp = prb.position;
                                float dx = item.Position.x - bp.x;
                                float dz = item.Position.z - bp.z;
                                float horizDistSq = dx * dx + dz * dz;
                                if (float.IsNaN(horizDistSq) || float.IsInfinity(horizDistSq)) continue;
                                float radarRangeSq = TacticalEquipmentModel.MotionRadarRange * TacticalEquipmentModel.MotionRadarRange;
                                if (horizDistSq > radarRangeSq) continue;
                                Vector3 vel = prb.velocity;
                                float velSq = vel.sqrMagnitude;
                                if (float.IsNaN(velSq) || float.IsInfinity(velSq) || velSq < 0.01f) continue;
                                float spd = Mathf.Sqrt(velSq);
                                if (TacticalEquipmentModel.IsMovingTargetDetectedByRadar(item.Position.x, item.Position.z, bp.x, bp.z, spd))
                                {
                                    movingEnemies++;
                                    float distSq = (item.Position - bp).sqrMagnitude;
                                    if (!float.IsNaN(distSq) && !float.IsInfinity(distSq) && distSq < nearestSq) nearestSq = distSq;
                                }
                            }
                            if (movingEnemies > 0)
                            {
                                float nearest = nearestSq < 999f * 999f ? Mathf.Sqrt(nearestSq) : 999f;
                                RadarStatusText = $"СБР-3 ФАРА: {movingEnemies} движ. целей (ближ. {nearest:0} м)";
                            }
                        }
                        break;

                    case FieldEquipmentKind.SentryTurret:
                        StepSentryTurret(item, brains, now, dt);
                        break;
                }
            }
        }

        private void StepSentryTurret(DeployedItem item, IList<CombatBrain> brains, float now, float dt)
        {
            if (item.UsesOrAmmo <= 0 || item.TurretHead == null) return;
            CombatBrain best = null;
            float bestDistSq = TacticalEquipmentModel.SentryRange * TacticalEquipmentModel.SentryRange;
            Vector3 origin = item.Position + Vector3.up * 1.25f;

            for (int b = 0; b < brains.Count; b++)
            {
                CombatBrain br = brains[b];
                if (br == null || !br.Alive || br.Team == item.Team || br.Body == null || br.Body.Body == null || br.Body.Body.Pelvis == null || br.Body.Body.Pelvis.Body == null) continue;
                Vector3 tp = br.Body.Body.Pelvis.Body.position + Vector3.up * 0.45f;
                float distSq = (origin - tp).sqrMagnitude;
                if (distSq < bestDistSq)
                {
                    if (SmokeConcealmentSystem.Instance != null && SmokeConcealmentSystem.Instance.IsSightBlockedBySmoke(origin, tp, false))
                        continue;
                    bestDistSq = distSq;
                    best = br;
                }
            }

            if (best == null) return;
            float bestDist = Mathf.Sqrt(bestDistSq);
            Rigidbody bestPrb = best.Body.Body.Pelvis.Body;
            Vector3 dir = bestPrb.position - origin;
            float desiredYaw = Mathf.Atan2(dir.x, dir.z) * 57.29578f;
            var dec = TacticalEquipmentModel.EvaluateSentryTurret(item.YawDeg, desiredYaw, bestDist, item.UsesOrAmmo, false, dt);
            item.YawDeg += dec.YawStepDeg;
            item.TurretHead.rotation = Quaternion.Euler(0f, item.YawDeg, 0f);

            if (dec.ShouldFire && now >= item.NextActionTime)
            {
                item.NextActionTime = now + 0.22f;
                item.UsesOrAmmo--;
                Vector3 dirNorm = bestDist > 1e-4f ? dir / bestDist : Vector3.forward;
                if (!Physics.Raycast(origin, dirNorm, Mathf.Max(0.2f, bestDist - 0.6f)))
                {
                    bestPrb.AddForce(dirNorm * 18f, ForceMode.Impulse);
                    if (best.Body.Health > 0f) best.Body.Health = Mathf.Max(0f, best.Body.Health - 22f);
                }
            }
        }

        private float nextBinocTextAt;
        private string cachedBinocText = string.Empty;

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen || UI.OperatorLoadoutUI.IsOpen) return;
            if (FpvDroneSystem.Instance != null && FpvDroneSystem.Instance.IsPilotingFpv) return;
            if (!BinocularsActive && string.IsNullOrEmpty(RadarStatusText)) return;

            Texture2D p = UI.TacticalTheme.ImGuiPixel;

            if (BinocularsActive)
            {
                float w = Screen.width;
                float h = Screen.height;
                GUI.color = new Color(0.043f, 0.051f, 0.063f, 0.72f);
                GUI.DrawTexture(new Rect(0, 0, w, 40), p);
                GUI.DrawTexture(new Rect(0, h - 46, w, 46), p);
                GUI.color = UI.TacticalTheme.AccentPositive;
                GUI.DrawTexture(new Rect(w * 0.5f - 28f, h * 0.5f - 1f, 56f, 2f), p);
                GUI.DrawTexture(new Rect(w * 0.5f - 1f, h * 0.5f - 28f, 2f, 56f), p);
                GUI.color = Color.white;

                string txt;
                if (!HasRangeLock)
                {
                    txt = "БИНОКЛЬ / ЛЦУ · Наведите на цель (ЛКМ — миномётный налёт · [B] — выход)";
                }
                else
                {
                    float now = Time.unscaledTime;
                    if (now >= nextBinocTextAt || string.IsNullOrEmpty(cachedBinocText))
                    {
                        nextBinocTextAt = now + 0.15f;
                        cachedBinocText = $"БИНОКЛЬ / ЛЦУ · Дист: {LastRangeSolution.DistanceMeters:0.0} м · Угол: {LastRangeSolution.ElevationDeg:+0.0;-0.0}° · Поправка: {LastRangeSolution.ElevationMrad:+0.00;-0.00} MRAD ({LastRangeSolution.ElevationMoa:+0.0;-0.0} MOA) · ЛКМ — налёт";
                    }
                    txt = cachedBinocText;
                }
                UI.TacticalTheme.DrawHudChip(new Rect(w * 0.5f - 410f, h - 38f, 820f, 26f), txt, UI.TacticalTheme.AccentPositive, UI.TacticalTheme.AccentPositive, TextAnchor.MiddleCenter, 12);
            }

            if (!string.IsNullOrEmpty(RadarStatusText))
            {
                UI.TacticalTheme.DrawHudChip(new Rect(16f, Screen.height - 84f, 380f, 24f), RadarStatusText, UI.TacticalTheme.AccentPositive, UI.TacticalTheme.AccentPositive, TextAnchor.MiddleLeft, 11);
            }
        }
    }
}
