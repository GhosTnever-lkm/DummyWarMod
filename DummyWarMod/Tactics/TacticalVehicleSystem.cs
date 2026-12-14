using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Weapons;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Drivable &amp; combat-capable military vehicle component (Tank T-72B3, BTR-82A, BMP-2M, Tigr-M/HMMWV, Ural ZU-23-2).
    /// Supports real 3D .obj hulls, 360° rotating turret &amp; elevating gun barrel, directional armor,
    /// wall/barrier ramming destruction, main cannon HE/autocannon shells, engine fire &amp; ammo-rack cook-off!
    /// </summary>
    public sealed class TacticalVehicle : MonoBehaviour
    {
        public VehicleSpec Spec;
        public float CurrentHp;
        public bool IsDestroyed;
        public bool EngineOnFire;

        public Transform HullVisual;
        public Transform TurretPivot;
        public Transform GunPivot;
        public Transform MuzzlePoint;
        public MeshRenderer[] HullRenderers;
        public Light MuzzleLight;
        public GameObject FireVisual;

        public float CurrentSpeedMps;
        public float TurretYawDeg;
        public float GunPitchDeg;
        public float NextFireAt;
        public float MuzzleFlashUntil;
        public float RecoilOffset;
        public float NextRamProbeAt;

        public bool HasDriver;
        public VehicleFaction Faction;
        public bool AiControlled;
        public float NextAiScanAt;
        public VehicleAiTargetKind CachedTargetKind;
        public Vector3 CachedTargetPos;
        public Vector3 CachedTargetVel;
        public bool CachedTargetLos;
        public float CachedNearestFriendlyDist;
        public int SmokeSalvosRemaining = CombatImmersionModel.VehicleSmokeMaxSalvos;
        public float HullRecoilPitchDeg;
        public float HullRecoilRollDeg;
    }

    /// <summary>
    /// Manages all spawned military vehicles, player enter/exit (F), driving (WASD + Space),
    /// mouse turret aiming, main cannon firing (LMB), gunner zoom (RMB), ramming destruction,
    /// directional armor penetration, and ammo-rack turret blow-off!
    /// </summary>
    public sealed class TacticalVehicleSystem : MonoBehaviour
    {
        public static TacticalVehicleSystem Instance { get; private set; }

        private const int MaxVehicles = 10;
        private const int GroundMask = ~((1 << 2) | (1 << 8) | (1 << 29));

        private struct ActiveShell
        {
            public GameObject Go;
            public Vector3 Pos;
            public Vector3 Vel;
            public float SplashRadius;
            public float BlastPower;
            public float CaliberMm;
            public float ExpireAt;
            public TacticalVehicle Owner;
        }

        private readonly List<TacticalVehicle> vehicles = new List<TacticalVehicle>(MaxVehicles + 2);
        private readonly List<ActiveShell> shells = new List<ActiveShell>(32);
        private readonly Collider[] ramBuf = new Collider[12];
        private readonly List<GameObject> blownTurrets = new List<GameObject>(8);

        private TacticalVehicle drivenVehicle;
        private CombatBrain driverBrain;
        private Vector3 savedCamPos;
        private Quaternion savedCamRot;
        private float savedCamFov = 60f;
        private bool gunnerZoom;

        private static Material matOliveArmor;
        private static Material matDarkCamo;
        private static Material matGunmetal;
        private static Material matCharredWreck;
        private static Material matTracerGold;
        private static Material matFireGlow;
        private static Mesh meshCube;
        private static Mesh meshCyl;

        public bool IsPlayerInVehicle => drivenVehicle != null;
        public TacticalVehicle DrivenVehicle => drivenVehicle;
        public IReadOnlyList<TacticalVehicle> Vehicles => vehicles;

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
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            ClearAll();
        }

        public void ClearAll()
        {
            if (drivenVehicle != null) ExitVehicle();

            for (int i = 0; i < vehicles.Count; i++)
            {
                if (vehicles[i] != null) Destroy(vehicles[i].gameObject);
            }
            vehicles.Clear();

            for (int i = 0; i < shells.Count; i++)
            {
                if (shells[i].Go != null) Destroy(shells[i].Go);
            }
            shells.Clear();

            for (int i = 0; i < blownTurrets.Count; i++)
            {
                if (blownTurrets[i] != null) Destroy(blownTurrets[i]);
            }
            blownTurrets.Clear();
        }

        private static bool IsHeadless => DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode;

        private static void EnsureAssets()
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

            Shader sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Legacy Shaders/Diffuse");
            matOliveArmor = MakeMat(sh, new Color(0.24f, 0.28f, 0.19f), 0.35f, 0.25f);
            matDarkCamo = MakeMat(sh, new Color(0.18f, 0.21f, 0.16f), 0.40f, 0.28f);
            matGunmetal = MakeMat(sh, new Color(0.14f, 0.15f, 0.16f), 0.78f, 0.42f);
            matCharredWreck = MakeMat(sh, new Color(0.08f, 0.07f, 0.07f), 0.2f, 0.08f);
            matTracerGold = MakeMat(sh, new Color(1.0f, 0.72f, 0.18f), 0.0f, 0.9f);
            matFireGlow = MakeMat(sh, new Color(1.0f, 0.36f, 0.06f), 0.0f, 0.9f);
            if (matTracerGold != null)
            {
                matTracerGold.EnableKeyword("_EMISSION");
                matTracerGold.SetColor("_EmissionColor", new Color(2.4f, 1.4f, 0.25f));
            }
            if (matFireGlow != null)
            {
                matFireGlow.EnableKeyword("_EMISSION");
                matFireGlow.SetColor("_EmissionColor", new Color(2.2f, 0.65f, 0.10f));
            }
        }

        private static Material MakeMat(Shader sh, Color col, float metallic, float gloss)
        {
            if (sh == null) return null;
            Material m = new Material(sh) { color = col, enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Glossiness", gloss);
            return m;
        }

        /// <summary>
        /// Spawns a military vehicle right in front of the player (or camera).
        /// </summary>
        public TacticalVehicle SpawnVehicleInFrontOfPlayer(
            VehicleTypeId typeId,
            VehicleFaction faction = VehicleFaction.Neutral,
            bool aiControlled = false)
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

            Vector3 spawnPos = origin + fwd * 8.5f + Vector3.up * 2.0f;
            if (Physics.Raycast(spawnPos, Vector3.down, out RaycastHit gh, 14f, GroundMask, QueryTriggerInteraction.Ignore))
            {
                spawnPos = gh.point;
            }
            else
            {
                spawnPos.y = origin.y;
            }

            Quaternion rot = ModCameraUtil.SafeLookRotation(fwd, Vector3.up);
            TacticalVehicle v = SpawnVehicle(typeId, spawnPos, rot, faction, aiControlled);
            if (v != null)
            {
                string roleTag = aiControlled
                    ? (faction == VehicleFaction.Alpha ? " [ИИ Союзник]" : (faction == VehicleFaction.Bravo ? " [ИИ Враг]" : " [ИИ]"))
                    : " — подойдите и нажмите [F] чтобы сесть.";
                BattleDirector.Instance?.Notice?.Invoke($"Техника заспавнена: {v.Spec.DisplayNameRu}{roleTag}");
            }
            return v;
        }

        public TacticalVehicle SpawnVehicle(
            VehicleTypeId typeId,
            Vector3 position,
            Quaternion rotation,
            VehicleFaction faction = VehicleFaction.Neutral,
            bool aiControlled = false)
        {
            if (vehicles.Count >= MaxVehicles)
            {
                if (vehicles[0] != null && vehicles[0] != drivenVehicle)
                {
                    Destroy(vehicles[0].gameObject);
                    vehicles.RemoveAt(0);
                }
            }

            EnsureAssets();
            VehicleSpec spec = VehicleModel.GetSpec(typeId);

            GameObject root = new GameObject("DW_Vehicle_" + typeId);
            root.transform.position = position;
            root.transform.rotation = rotation;

            TacticalVehicle veh = root.AddComponent<TacticalVehicle>();
            veh.Spec = spec;
            veh.CurrentHp = spec.MaxHp;
            veh.Faction = faction;
            veh.AiControlled = aiControlled;

            // Hull collider (sized cleanly to vehicle class)
            BoxCollider bc = root.AddComponent<BoxCollider>();
            if (typeId == VehicleTypeId.Tank_T72B3 || typeId == VehicleTypeId.IFV_BMP2M)
            {
                bc.center = new Vector3(0f, 1.15f, 0f);
                bc.size = new Vector3(3.4f, 2.2f, 6.4f);
            }
            else if (typeId == VehicleTypeId.Guntruck_UralZU23)
            {
                bc.center = new Vector3(0f, 1.35f, 0f);
                bc.size = new Vector3(2.4f, 2.6f, 6.4f);
            }
            else
            {
                bc.center = new Vector3(0f, 1.15f, 0f);
                bc.size = new Vector3(2.5f, 2.2f, 4.8f);
            }

            if (!IsHeadless)
            {
                // 1. Load real downloaded 3D .OBJ mesh for the vehicle hull!
                GameObject hullGo = new GameObject("HullVisual");
                hullGo.transform.SetParent(root.transform, false);
                veh.HullVisual = hullGo.transform;

                Mesh objMesh = ObjMeshLoader.TryLoad(spec.ModelKey);
                if (objMesh != null)
                {
                    MeshFilter mf = hullGo.AddComponent<MeshFilter>();
                    mf.sharedMesh = objMesh;
                    MeshRenderer mr = hullGo.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = (typeId == VehicleTypeId.APC_BTR82A || typeId == VehicleTypeId.IFV_BMP2M)
                        ? matDarkCamo : matOliveArmor;

                    // Fine-tune silhouette proportions per variant
                    if (typeId == VehicleTypeId.APC_BTR82A)
                        hullGo.transform.localScale = new Vector3(1.12f, 0.92f, 1.32f);
                    else if (typeId == VehicleTypeId.IFV_BMP2M)
                        hullGo.transform.localScale = new Vector3(0.88f, 0.85f, 0.96f);
                }
                else
                {
                    // Fallback procedural armored hull if .obj not found
                    MeshFilter mf = hullGo.AddComponent<MeshFilter>();
                    mf.sharedMesh = meshCube;
                    MeshRenderer mr = hullGo.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = matOliveArmor;
                    hullGo.transform.localPosition = bc.center;
                    hullGo.transform.localScale = bc.size * 0.95f;
                }

                // 2. Rotating 360° Turret + Elevating Cannon Barrel + Muzzle Point
                GameObject turretGo = new GameObject("TurretPivot");
                turretGo.transform.SetParent(root.transform, false);
                turretGo.transform.localPosition = new Vector3(0f, spec.TurretPivotY, typeId == VehicleTypeId.Guntruck_UralZU23 ? -1.4f : 0.15f);
                veh.TurretPivot = turretGo.transform;

                // Turret housing
                GameObject turretBody = new GameObject("TurretHousing");
                turretBody.transform.SetParent(turretGo.transform, false);
                MeshFilter tmf = turretBody.AddComponent<MeshFilter>();
                tmf.sharedMesh = meshCube;
                MeshRenderer tmr = turretBody.AddComponent<MeshRenderer>();
                tmr.sharedMaterial = matDarkCamo;
                if (typeId == VehicleTypeId.Tank_T72B3)
                    turretBody.transform.localScale = new Vector3(2.15f, 0.62f, 2.35f);
                else if (typeId == VehicleTypeId.APC_BTR82A || typeId == VehicleTypeId.IFV_BMP2M)
                    turretBody.transform.localScale = new Vector3(1.35f, 0.55f, 1.45f);
                else
                    turretBody.transform.localScale = new Vector3(0.75f, 0.42f, 0.85f);

                // Gun pivot + barrel(s)
                GameObject gunPivot = new GameObject("GunPivot");
                gunPivot.transform.SetParent(turretGo.transform, false);
                gunPivot.transform.localPosition = new Vector3(0f, 0.08f, turretBody.transform.localScale.z * 0.45f);
                veh.GunPivot = gunPivot.transform;

                float barrelRadius = typeId == VehicleTypeId.Tank_T72B3 ? 0.11f : (typeId == VehicleTypeId.ArmoredCar_TigrM ? 0.045f : 0.065f);
                int barrelCount = typeId == VehicleTypeId.Guntruck_UralZU23 ? 2 : 1;
                for (int b = 0; b < barrelCount; b++)
                {
                    GameObject barrel = new GameObject("Barrel_" + b);
                    barrel.transform.SetParent(gunPivot.transform, false);
                    float xOff = barrelCount == 2 ? (b == 0 ? -0.14f : 0.14f) : 0f;
                    barrel.transform.localPosition = new Vector3(xOff, 0f, spec.BarrelLength * 0.5f);
                    barrel.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    barrel.transform.localScale = new Vector3(barrelRadius * 2f, spec.BarrelLength * 0.5f, barrelRadius * 2f);
                    MeshFilter bmf = barrel.AddComponent<MeshFilter>();
                    bmf.sharedMesh = meshCyl;
                    MeshRenderer bmr = barrel.AddComponent<MeshRenderer>();
                    bmr.sharedMaterial = matGunmetal;
                }

                GameObject muzzle = new GameObject("MuzzlePoint");
                muzzle.transform.SetParent(gunPivot.transform, false);
                muzzle.transform.localPosition = new Vector3(0f, 0f, spec.BarrelLength + 0.15f);
                veh.MuzzlePoint = muzzle.transform;

                Light ml = muzzle.AddComponent<Light>();
                ml.type = LightType.Point;
                ml.color = new Color(1f, 0.72f, 0.30f);
                ml.range = 10f;
                ml.intensity = 4.5f;
                ml.enabled = false;
                veh.MuzzleLight = ml;

                // Engine fire visual (hidden until HP <= 35%)
                GameObject fireGo = new GameObject("EngineFire");
                fireGo.transform.SetParent(root.transform, false);
                fireGo.transform.localPosition = new Vector3(0f, 1.85f, -1.2f);
                fireGo.transform.localScale = new Vector3(0.85f, 1.1f, 0.85f);
                MeshFilter fmf = fireGo.AddComponent<MeshFilter>();
                fmf.sharedMesh = meshCube;
                MeshRenderer fmr = fireGo.AddComponent<MeshRenderer>();
                fmr.sharedMaterial = matFireGlow;
                Light fl = fireGo.AddComponent<Light>();
                fl.type = LightType.Point;
                fl.color = new Color(1f, 0.42f, 0.08f);
                fl.range = 6.5f;
                fl.intensity = 2.6f;
                fireGo.SetActive(false);
                veh.FireVisual = fireGo;

                veh.HullRenderers = root.GetComponentsInChildren<MeshRenderer>(true);
            }

            vehicles.Add(veh);
            return veh;
        }

        public bool TryToggleEnterExitNearestVehicle()
        {
            if (drivenVehicle != null)
            {
                ExitVehicle();
                return true;
            }

            CombatBrain player = PlayerSandboxController.GetPlayer();
            if (player == null || player.Body == null) return false;
            Vector3 pPos = player.Body.transform.position;

            TacticalVehicle best = null;
            float bestDsq = 5.2f * 5.2f;
            for (int i = 0; i < vehicles.Count; i++)
            {
                TacticalVehicle v = vehicles[i];
                if (v == null || v.IsDestroyed) continue;
                float dsq = (v.transform.position - pPos).sqrMagnitude;
                if (dsq < bestDsq)
                {
                    bestDsq = dsq;
                    best = v;
                }
            }

            if (best == null) return false;
            EnterVehicle(best, player);
            return true;
        }

        private void EnterVehicle(TacticalVehicle v, CombatBrain player)
        {
            AtgmSystem.Instance?.UnequipAtgm(false);
            TacticalEquipmentSystem.Instance?.SetBinoculars(false);
            drivenVehicle = v;
            driverBrain = player;
            v.HasDriver = true;
            gunnerZoom = false;

            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam != null)
            {
                savedCamPos = cam.transform.position;
                savedCamRot = cam.transform.rotation;
                savedCamFov = Mathf.Clamp(cam.fieldOfView, 50f, 90f);
            }

            // Safely hold player inside armored hull
            if (player != null && player.Body != null)
            {
                player.Body.gameObject.SetActive(false);
            }

            BattleDirector.Instance?.Notice?.Invoke(
                $"Вы внутри: {v.Spec.DisplayNameRu} | WASD — ехать, Мышь — башня, ЛКМ — огонь ({v.Spec.CannonCaliberMm:0.#}мм), ПКМ — оптика, [F] — выйти");
        }

        public void ExitVehicle()
        {
            if (drivenVehicle == null) return;
            TacticalVehicle v = drivenVehicle;
            v.HasDriver = false;
            v.CurrentSpeedMps = 0f;
            drivenVehicle = null;
            gunnerZoom = false;

            if (driverBrain != null && driverBrain.Body != null)
            {
                Vector3 exitPos = v.transform.position + v.transform.right * 3.1f + Vector3.up * 0.9f;
                driverBrain.Body.transform.position = exitPos;
                driverBrain.Body.gameObject.SetActive(true);
            }
            driverBrain = null;

            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam != null) cam.fieldOfView = savedCamFov;

            BattleDirector.Instance?.Notice?.Invoke("Вы вышли из техники.");
        }

        public void ApplyExplosionDamage(Vector3 center, float radius, float blastPower)
        {
            for (int i = 0; i < vehicles.Count; i++)
            {
                TacticalVehicle v = vehicles[i];
                if (v == null || v.IsDestroyed) continue;
                Vector3 toVeh = v.transform.position + Vector3.up * 1.1f - center;
                float dist = toVeh.magnitude;
                if (dist > radius) continue;

                float falloff = Mathf.Clamp01(1f - dist / Math.Max(0.5f, radius));
                Vector3 hitDir = toVeh.sqrMagnitude > 1e-4f ? toVeh.normalized : Vector3.up;
                float dotFwd = Vector3.Dot(-hitDir, v.transform.forward);
                ArmorFace face = VehicleModel.ClassifyHitFace(dotFwd, hitDir.y);

                float penMm = blastPower * 95f * falloff;
                float dmg = blastPower * 240f * falloff;
                ApplyDamageToVehicle(v, face, penMm, dmg);
            }
        }

        private void ApplyDamageToVehicle(TacticalVehicle v, ArmorFace face, float penMm, float rawDamage)
        {
            if (v == null || v.IsDestroyed) return;
            VehicleDamageResult res = VehicleModel.EvaluateHit(v.Spec, face, penMm, rawDamage, v.CurrentHp);
            v.CurrentHp = res.NewHp;

            if (res.EngineFireActive && !v.EngineOnFire)
            {
                v.EngineOnFire = true;
                if (v.FireVisual != null) v.FireVisual.SetActive(true);
                if (v == drivenVehicle)
                {
                    BattleDirector.Instance?.Notice?.Invoke("ПОЖАР ДВИГАТЕЛЯ! Покиньте машину [F]!");
                }
            }

            if (res.AmmoCookOffNow)
            {
                TriggerAmmoCookOff(v);
            }
        }

        private void TriggerAmmoCookOff(TacticalVehicle v)
        {
            v.IsDestroyed = true;
            if (v == drivenVehicle) ExitVehicle();

            if (!IsHeadless)
            {
                if (v.HullRenderers != null && matCharredWreck != null)
                {
                    for (int i = 0; i < v.HullRenderers.Length; i++)
                    {
                        if (v.HullRenderers[i] != null) v.HullRenderers[i].sharedMaterial = matCharredWreck;
                    }
                }
                if (v.FireVisual != null) v.FireVisual.SetActive(true);

                // Detach & launch turret into the air (ammo-rack cook-off!)
                if (v.TurretPivot != null)
                {
                    v.TurretPivot.SetParent(null, true);
                    Rigidbody trb = v.TurretPivot.gameObject.AddComponent<Rigidbody>();
                    trb.mass = 1800f;
                    trb.velocity = Vector3.up * 11.5f + UnityEngine.Random.insideUnitSphere * 3.5f;
                    trb.angularVelocity = UnityEngine.Random.insideUnitSphere * 6.0f;
                    BoxCollider tbc = v.TurretPivot.gameObject.AddComponent<BoxCollider>();
                    tbc.size = new Vector3(1.6f, 0.55f, 1.8f);
                    blownTurrets.Add(v.TurretPivot.gameObject);
                    v.TurretPivot = null;
                }
            }

            try
            {
                ReconstructionDemo.Instance?.Detonate(v.transform.position + Vector3.up * 1.4f, null, 7.5f, 3.2f);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("TacticalVehicle.CookOff", ex);
            }
            BattleDirector.Instance?.Notice?.Invoke($"ДЕТОНАЦИЯ БК: {v.Spec.DisplayNameRu} уничтожен!");
        }

        private void Update()
        {
            if (!IsHeadless && !GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing)
            {
                if (Input.GetKeyDown(KeyCode.F))
                    TryToggleEnterExitNearestVehicle();
                else if (drivenVehicle != null && Input.GetKeyDown(KeyCode.N))
                    Audio.CombatImmersionSystem.Instance?.CycleVehicleOptics();
                else if (drivenVehicle != null && Input.GetKeyDown(KeyCode.X))
                    TryFireVehicleSmokeLaunchers(drivenVehicle);
                else if (drivenVehicle == null && Input.GetKeyDown(KeyCode.R))
                    TryFieldRepairNearestVehicle();
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            UpdateDrivenVehicle(dt);
            UpdateAiVehicles(dt);
            UpdateShells(dt);
            UpdateMuzzleAndFireEffects(dt);
        }

        private void UpdateAiVehicles(float dt)
        {
            if (vehicles.Count == 0) return;
            if (PlayerSandboxController.DisableBotAI || PlayerSandboxController.FreezeAllExceptPlayer) return;

            float now = Time.time;
            for (int i = 0; i < vehicles.Count; i++)
            {
                TacticalVehicle v = vehicles[i];
                if (v == null || v.IsDestroyed || v.HasDriver || !v.AiControlled) continue;
                if (v.Faction == VehicleFaction.Neutral) continue;

                if (now >= v.NextAiScanAt)
                {
                    v.NextAiScanAt = now + 0.22f;
                    ScanAiTargetForVehicle(v);
                }

                bool obstacleAhead = Physics.Raycast(
                    v.transform.position + Vector3.up * 1.15f + v.transform.forward * 2.4f,
                    v.transform.forward,
                    3.2f,
                    GroundMask,
                    QueryTriggerInteraction.Ignore);

                var inp = new VehicleAiInput
                {
                    Spec = v.Spec,
                    CurrentHp = v.CurrentHp,
                    HullYawDeg = v.transform.eulerAngles.y,
                    TurretLocalYawDeg = v.TurretYawDeg,
                    GunPitchDeg = v.GunPitchDeg,
                    VehiclePos = new SimVec3(v.transform.position.x, v.transform.position.y, v.transform.position.z),
                    TargetKind = v.CachedTargetKind,
                    TargetPos = new SimVec3(v.CachedTargetPos.x, v.CachedTargetPos.y, v.CachedTargetPos.z),
                    TargetVel = new SimVec3(v.CachedTargetVel.x, v.CachedTargetVel.y, v.CachedTargetVel.z),
                    HasLineOfSight = v.CachedTargetLos,
                    NearestFriendlyToTargetDist = v.CachedNearestFriendlyDist,
                    ObstacleAhead = obstacleAhead,
                    DeltaTime = dt
                };

                VehicleAiOutput cmd = VehicleAiModel.Step(in inp);
                v.TurretYawDeg = cmd.NewTurretLocalYawDeg;
                v.GunPitchDeg = cmd.NewGunPitchDeg;

                float targetSpeed = cmd.DesiredThrottle >= 0f
                    ? cmd.DesiredThrottle * v.Spec.MaxSpeedMps * 0.72f
                    : cmd.DesiredThrottle * v.Spec.MaxSpeedMps * 0.42f;
                v.CurrentSpeedMps = Mathf.MoveTowards(v.CurrentSpeedMps, targetSpeed, 6.5f * dt);

                bool canPivot = v.Spec.TypeId == VehicleTypeId.Tank_T72B3 || v.Spec.TypeId == VehicleTypeId.IFV_BMP2M;
                float steerFactor = canPivot ? 1f : Mathf.Clamp(v.CurrentSpeedMps / 4.0f, -1f, 1f);
                v.transform.rotation = Quaternion.Euler(0f, cmd.DesiredSteer * v.Spec.TurnRateDegPerSec * 0.85f * steerFactor * dt, 0f) * v.transform.rotation;

                if (Mathf.Abs(v.CurrentSpeedMps) > 0.05f)
                {
                    Vector3 nextPos = v.transform.position + v.transform.forward * (v.CurrentSpeedMps * dt);
                    if (Physics.Raycast(nextPos + Vector3.up * 2.5f, Vector3.down, out RaycastHit gh, 6.0f, GroundMask, QueryTriggerInteraction.Ignore))
                    {
                        nextPos.y = gh.point.y;
                    }
                    v.transform.position = nextPos;
                }

                if (v.TurretPivot != null)
                {
                    v.TurretPivot.localRotation = Quaternion.Euler(0f, v.TurretYawDeg, 0f);
                }
                if (v.GunPivot != null)
                {
                    v.RecoilOffset = Mathf.MoveTowards(v.RecoilOffset, 0f, 1.8f * dt);
                    v.GunPivot.localRotation = Quaternion.Euler(v.GunPitchDeg, 0f, 0f);
                }

                if (cmd.ShouldFire && now >= v.NextFireAt)
                {
                    FireVehicleCannon(v);
                }
            }
        }

        private void ScanAiTargetForVehicle(TacticalVehicle v)
        {
            v.CachedTargetKind = VehicleAiTargetKind.None;
            v.CachedTargetLos = false;
            v.CachedNearestFriendlyDist = 999f;

            Vector3 eye = v.transform.position + Vector3.up * (v.Spec.TurretPivotY + 0.55f);
            float bestScore = float.MaxValue;

            // 1. Priority: hostile vehicles
            for (int i = 0; i < vehicles.Count; i++)
            {
                TacticalVehicle other = vehicles[i];
                if (other == null || other == v || other.IsDestroyed) continue;
                if (other.Faction == VehicleFaction.Neutral || other.Faction == v.Faction) continue;

                Vector3 tPos = other.transform.position + Vector3.up * 1.25f;
                float dist = Vector3.Distance(eye, tPos);
                if (dist > 115f) continue;

                bool los = !Physics.Linecast(eye, tPos, GroundMask, QueryTriggerInteraction.Ignore)
                    && (SmokeConcealmentSystem.Instance == null || !SmokeConcealmentSystem.Instance.IsSightBlockedBySmoke(eye, tPos, viewerHasThermal: false));
                float score = dist * (los ? 0.55f : 1.15f);
                if (score < bestScore)
                {
                    bestScore = score;
                    v.CachedTargetKind = VehicleAiTargetKind.EnemyVehicle;
                    v.CachedTargetPos = tPos;
                    v.CachedTargetVel = other.transform.forward * other.CurrentSpeedMps;
                    v.CachedTargetLos = los;
                }
            }

            // 2. Hostile infantry
            int friendlyTeam = v.Faction == VehicleFaction.Alpha ? 0 : 1;
            var brains = CombatBrain.All;
            for (int i = 0; i < brains.Count; i++)
            {
                CombatBrain b = brains[i];
                if (b == null || !b.Alive || b.Body == null) continue;
                if (b.Team == friendlyTeam) continue;

                Vector3 tPos = b.Body.transform.position + Vector3.up * 0.95f;
                float dist = Vector3.Distance(eye, tPos);
                if (dist > 105f) continue;

                bool los = !Physics.Linecast(eye, tPos, GroundMask, QueryTriggerInteraction.Ignore)
                    && (SmokeConcealmentSystem.Instance == null || !SmokeConcealmentSystem.Instance.IsSightBlockedBySmoke(eye, tPos, viewerHasThermal: false));
                float score = dist * (los ? 1.0f : 1.8f);
                if (score < bestScore)
                {
                    bestScore = score;
                    v.CachedTargetKind = VehicleAiTargetKind.Infantry;
                    v.CachedTargetPos = tPos;
                    v.CachedTargetVel = Vector3.zero;
                    v.CachedTargetLos = los;
                }
            }

            // 3. Friendly-fire splash safety check around chosen target
            if (v.CachedTargetKind != VehicleAiTargetKind.None)
            {
                float minFriendD = 999f;
                for (int i = 0; i < brains.Count; i++)
                {
                    CombatBrain b = brains[i];
                    if (b == null || !b.Alive || b.Body == null || b.Team != friendlyTeam) continue;
                    float fd = Vector3.Distance(b.Body.transform.position, v.CachedTargetPos);
                    if (fd < minFriendD) minFriendD = fd;
                }
                v.CachedNearestFriendlyDist = minFriendD;
            }
        }

        private void LateUpdate()
        {
            if (drivenVehicle == null || IsHeadless) return;
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            Transform tp = drivenVehicle.TurretPivot != null ? drivenVehicle.TurretPivot : drivenVehicle.transform;
            Vector3 pivotWorld = tp.position;
            Quaternion aimRot = Quaternion.Euler(drivenVehicle.GunPitchDeg, drivenVehicle.transform.eulerAngles.y + drivenVehicle.TurretYawDeg, 0f);

            if (gunnerZoom)
            {
                cam.fieldOfView = 34f;
                cam.transform.position = pivotWorld + aimRot * new Vector3(0f, 0.65f, 1.1f);
                cam.transform.rotation = aimRot;
            }
            else
            {
                cam.fieldOfView = 64f;
                Vector3 desired = pivotWorld + aimRot * new Vector3(0f, 2.35f, -7.8f);
                cam.transform.position = desired;
                cam.transform.rotation = ModCameraUtil.SafeLookRotation((pivotWorld + aimRot * Vector3.forward * 28f) - desired, Vector3.up);
            }
        }

        private void UpdateDrivenVehicle(float dt)
        {
            if (drivenVehicle == null || drivenVehicle.IsDestroyed) return;
            if (UI.ModUI.IsAnyWindowOpen) return;

            TacticalVehicle v = drivenVehicle;
            float throttle = (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f);
            float steer = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
            bool brake = Input.GetKey(KeyCode.Space);

            float targetSpeed = throttle >= 0f ? throttle * v.Spec.MaxSpeedMps : throttle * (v.Spec.MaxSpeedMps * 0.45f);
            if (brake) targetSpeed = 0f;
            float accel = brake ? 18f : (Mathf.Abs(throttle) > 0.01f ? 9.5f : 5.5f);
            v.CurrentSpeedMps = Mathf.MoveTowards(v.CurrentSpeedMps, targetSpeed, accel * dt);

            // Steering (tanks can pivot in place!)
            bool canPivot = v.Spec.TypeId == VehicleTypeId.Tank_T72B3 || v.Spec.TypeId == VehicleTypeId.IFV_BMP2M;
            float steerFactor = canPivot ? 1f : Mathf.Clamp(v.CurrentSpeedMps / 4.5f, -1f, 1f);
            v.transform.rotation = Quaternion.Euler(0f, steer * v.Spec.TurnRateDegPerSec * steerFactor * dt, 0f) * v.transform.rotation;

            // Forward movement + ground hugging raycast
            Vector3 nextPos = v.transform.position + v.transform.forward * (v.CurrentSpeedMps * dt);
            if (Physics.Raycast(nextPos + Vector3.up * 2.5f, Vector3.down, out RaycastHit gh, 6.0f, GroundMask, QueryTriggerInteraction.Ignore))
            {
                nextPos.y = gh.point.y;
            }
            v.transform.position = nextPos;

            // Mouse turret aim & gun elevation
            float mx = Input.GetAxis("Mouse X");
            float my = Input.GetAxis("Mouse Y");
            v.TurretYawDeg += mx * (gunnerZoom ? 1.15f : 2.2f);
            v.GunPitchDeg = Mathf.Clamp(v.GunPitchDeg - my * (gunnerZoom ? 0.9f : 1.7f), -22f, 12f);

            if (v.TurretPivot != null)
                v.TurretPivot.localRotation = Quaternion.Euler(0f, v.TurretYawDeg, 0f);
            if (v.GunPivot != null)
                v.GunPivot.localRotation = Quaternion.Euler(v.GunPitchDeg, 0f, 0f);

            // RMB optics zoom toggle
            if (Input.GetMouseButtonDown(1)) gunnerZoom = !gunnerZoom;

            // LMB fire main cannon / autocannon / HMG
            if (Input.GetMouseButton(0) && Time.time >= v.NextFireAt)
            {
                FireVehicleCannon(v);
            }

            // Vehicle ramming destruction of walls, fences, crates, barriers & enemies!
            if (Mathf.Abs(v.CurrentSpeedMps) > 2.4f && Time.time >= v.NextRamProbeAt)
            {
                v.NextRamProbeAt = Time.time + 0.12f;
                float ramPower = VehicleModel.ComputeRamPower(v.Spec, Mathf.Abs(v.CurrentSpeedMps));
                Vector3 probeCenter = v.transform.position + v.transform.forward * 3.3f + Vector3.up * 1.1f;
                int hits = Physics.OverlapSphereNonAlloc(probeCenter, 1.65f, ramBuf, ~((1 << 2) | (1 << 29)), QueryTriggerInteraction.Ignore);
                for (int i = 0; i < hits; i++)
                {
                    Collider c = ramBuf[i];
                    if (c == null || c.transform == v.transform || c.GetComponentInParent<TacticalVehicle>() == v) continue;

                    ArenaTarget soldier = c.GetComponentInParent<ArenaTarget>();
                    if (soldier != null && soldier.Body != null && !soldier.Body.Dead)
                    {
                        if (soldier.Body.Pelvis != null && soldier.Body.Pelvis.Body != null)
                        {
                            soldier.Body.Pelvis.Body.AddForce((v.transform.forward + Vector3.up * 0.45f) * (v.Spec.MassTons * 35f), ForceMode.Impulse);
                        }
                        continue;
                    }
                }
            }
        }

        public bool TryFireVehicleSmokeLaunchers(TacticalVehicle v)
        {
            if (v == null || v.IsDestroyed) return false;
            int salvos = v.SmokeSalvosRemaining;
            if (!CombatImmersionModel.CanFireVehicleSmokeSalvo(ref salvos)) return false;
            v.SmokeSalvosRemaining = salvos;

            if (SmokeConcealmentSystem.Instance != null)
            {
                Vector3 fwd = v.transform.forward;
                Vector3 right = v.transform.right;
                Vector3 center = v.transform.position + fwd * 8.5f;
                SmokeConcealmentSystem.Instance.SpawnCustomSmokeCloud(center, 5.5f, 22f);
                SmokeConcealmentSystem.Instance.SpawnCustomSmokeCloud(center - right * 4.5f, 5.0f, 22f);
                SmokeConcealmentSystem.Instance.SpawnCustomSmokeCloud(center + right * 4.5f, 5.0f, 22f);
            }
            Audio.CombatImmersionSystem.Instance?.PushRadioSitrep($"ТУЧА: дымовая завеса поставлена (осталось залпов: {v.SmokeSalvosRemaining})");
            return true;
        }

        public bool TryFieldRepairNearestVehicle()
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return false;
            TacticalVehicle best = null;
            float bestDist = 6.5f;
            for (int i = 0; i < vehicles.Count; i++)
            {
                TacticalVehicle v = vehicles[i];
                if (v == null || v.IsDestroyed || v.CurrentHp >= v.Spec.MaxHp - 1f) continue;
                float d = Vector3.Distance(cam.transform.position, v.transform.position);
                if (d < bestDist) { bestDist = d; best = v; }
            }
            if (best == null) return false;

            best.CurrentHp = CombatImmersionModel.ApplyVehicleFieldRepair(best.CurrentHp, best.Spec.MaxHp);
            if (best.CurrentHp > best.Spec.MaxHp * 0.35f)
            {
                best.EngineOnFire = false;
                if (best.FireVisual != null) best.FireVisual.SetActive(false);
            }
            Audio.CombatImmersionSystem.Instance?.PushRadioSitrep($"Полевой ремонт {best.Spec.DisplayNameRu}: {best.CurrentHp:0}/{best.Spec.MaxHp:0} HP");
            return true;
        }

        private void FireVehicleCannon(TacticalVehicle v)
        {
            v.NextFireAt = Time.time + v.Spec.CannonFireIntervalSec;
            v.MuzzleFlashUntil = Time.time + 0.08f;
            v.RecoilOffset = 0.25f;
            var rec = CombatImmersionModel.ComputeVehicleGunRecoil(v.Spec.CannonCaliberMm, v.TurretYawDeg);
            v.HullRecoilPitchDeg = rec.PitchKickDeg;
            v.HullRecoilRollDeg = rec.RollKickDeg;
            if (v.HullVisual != null)
            {
                v.HullVisual.localRotation = Quaternion.Euler(v.HullRecoilPitchDeg, 0f, v.HullRecoilRollDeg);
            }
            if (v.MuzzleLight != null) v.MuzzleLight.enabled = true;

            Vector3 muzzlePos = v.MuzzlePoint != null ? v.MuzzlePoint.position : (v.transform.position + Vector3.up * 2.2f + v.transform.forward * 3.5f);
            Vector3 dir = v.GunPivot != null ? v.GunPivot.forward : v.transform.forward;

            GameObject shellGo = null;
            if (!IsHeadless)
            {
                EnsureAssets();
                shellGo = new GameObject("DW_VehShell");
                shellGo.transform.position = muzzlePos;
                shellGo.transform.rotation = ModCameraUtil.SafeLookRotation(dir);
                shellGo.transform.localScale = new Vector3(0.08f, 0.08f, 0.55f);
                MeshFilter mf = shellGo.AddComponent<MeshFilter>();
                mf.sharedMesh = meshCube;
                MeshRenderer mr = shellGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = matTracerGold;
            }

            shells.Add(new ActiveShell
            {
                Go = shellGo,
                Pos = muzzlePos,
                Vel = dir * v.Spec.CannonMuzzleSpeed,
                SplashRadius = v.Spec.CannonSplashRadius,
                BlastPower = v.Spec.CannonBlastPower,
                CaliberMm = v.Spec.CannonCaliberMm,
                ExpireAt = Time.time + 4.0f,
                Owner = v
            });
        }

        private void UpdateShells(float dt)
        {
            float now = Time.time;
            for (int i = shells.Count - 1; i >= 0; i--)
            {
                ActiveShell s = shells[i];
                if (now >= s.ExpireAt)
                {
                    if (s.Go != null) Destroy(s.Go);
                    shells.RemoveAt(i);
                    continue;
                }

                s.Vel += new Vector3(0f, -9.81f, 0f) * dt;
                Vector3 nextPos = s.Pos + s.Vel * dt;
                Vector3 seg = nextPos - s.Pos;
                float dist = seg.magnitude;

                if (dist > 0.01f && Physics.Raycast(s.Pos, seg / dist, out RaycastHit hit, dist, ~((1 << 2) | (1 << 29)), QueryTriggerInteraction.Ignore))
                {
                    if (s.Owner == null || hit.collider.GetComponentInParent<TacticalVehicle>() != s.Owner)
                    {
                        if (s.Go != null) Destroy(s.Go);
                        shells.RemoveAt(i);

                        // Direct vehicle hit?
                        TacticalVehicle hitVeh = hit.collider.GetComponentInParent<TacticalVehicle>();
                        if (hitVeh != null)
                        {
                            float dotFwd = Vector3.Dot(-(seg / dist), hitVeh.transform.forward);
                            ArmorFace face = VehicleModel.ClassifyHitFace(dotFwd, hit.normal.y);
                            ApplyDamageToVehicle(hitVeh, face, s.CaliberMm * 3.8f, s.BlastPower * 220f);
                        }

                        // Explosive blast!
                        try
                        {
                            ReconstructionDemo.Instance?.Detonate(hit.point, null, Mathf.Max(2.2f, s.SplashRadius), Mathf.Clamp(s.BlastPower, 0.7f, 3.4f));
                        }
                        catch (Exception ex)
                        {
                            ModDiagnostics.LogCaught("TacticalVehicle.ShellDetonate", ex);
                        }
                        continue;
                    }
                }

                s.Pos = nextPos;
                if (s.Go != null)
                {
                    s.Go.transform.position = s.Pos;
                    if (s.Vel.sqrMagnitude > 1f) s.Go.transform.rotation = ModCameraUtil.SafeLookRotation(s.Vel.normalized);
                }
                shells[i] = s;
            }
        }

        private void UpdateMuzzleAndFireEffects(float dt)
        {
            float now = Time.time;
            for (int i = 0; i < vehicles.Count; i++)
            {
                TacticalVehicle v = vehicles[i];
                if (v == null) continue;
                if (v.MuzzleLight != null && v.MuzzleLight.enabled && now >= v.MuzzleFlashUntil)
                {
                    v.MuzzleLight.enabled = false;
                }
                if (v.EngineOnFire && v.FireVisual != null)
                {
                    float pulse = 0.85f + Mathf.Sin(now * 14f + i) * 0.22f;
                    v.FireVisual.transform.localScale = new Vector3(0.85f * pulse, 1.15f * pulse, 0.85f * pulse);
                }
            }
        }
    }

    internal static class TacticalVehicleBlastPatches
    {
        [HarmonyPatch(typeof(ReconstructionDemo), nameof(ReconstructionDemo.Detonate))]
        private static class Patch_Detonate_VehicleDamage
        {
            private static void Postfix(Vector3 centre, float power)
            {
                float clamped = Mathf.Clamp(power, 0.5f, 4.5f);
                float radius = 3.8f * Mathf.Sqrt(clamped);
                TacticalVehicleSystem.Instance?.ApplyExplosionDamage(centre, radius * 1.25f, clamped);
            }
        }
    }
}
