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
        public BoxCollider HullCollider;
        public float MobilityLoss;
        public bool FriendlyNearby;
        public float FriendlyAdvance;
        public float AvoidanceTurn;
        public float AvoidUntil;
        public bool RearBlocked;
        public bool RightBarrel;
        public AudioSource EngineSource;
        public Light FireLight;
        public float TurretYawDeg;
        public float GunPitchDeg;
        public float NextFireAt;
        public float MuzzleFlashUntil;
        public float RecoilOffset;
        public Vector3 GunBaseLocalPos;
        public float NextRamProbeAt;
        public float NextWheelDustAt;
        public float LastSootApplied = -1f;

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
        public VehicleModelRig ModelRig;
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
        private readonly Stack<GameObject> spareTracers = new Stack<GameObject>(32);
        private AudioClip dieselLoop;
        private AudioClip cannonReport;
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
        private static Material matFireParticle;
        private static Material matSmokeParticle;
        private static Texture2D texArmorBump;
        private static MaterialPropertyBlock sootMpb;
        private static readonly int PropVehColor = Shader.PropertyToID("_Color");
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
            if (dieselLoop != null) Destroy(dieselLoop);
            if (cannonReport != null) Destroy(cannonReport);
            if (texArmorBump != null) { Destroy(texArmorBump); texArmorBump = null; }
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
            while (spareTracers.Count > 0)
            {
                GameObject tracer = spareTracers.Pop();
                if (tracer != null) Destroy(tracer);
            }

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
            if (texArmorBump == null && sh != null)
            {
                texArmorBump = BuildArmorMicroNormal128();
            }
            if (sootMpb == null) sootMpb = new MaterialPropertyBlock();
            ExternalVehicleMeshLoader.BeginWarmup();
            // Calibrated for Linear ColorSpace: matte painted armor + rolled steel micro-normal relief
            matOliveArmor = MakeMat(sh, new Color(0.25f, 0.29f, 0.20f), 0.18f, 0.22f);
            matDarkCamo = MakeMat(sh, new Color(0.20f, 0.23f, 0.18f), 0.20f, 0.24f);
            matGunmetal = MakeMat(sh, new Color(0.22f, 0.24f, 0.26f), 0.72f, 0.44f);
            matCharredWreck = MakeMat(sh, new Color(0.11f, 0.10f, 0.095f), 0.12f, 0.08f);
            ApplyArmorBump(matOliveArmor, 0.45f);
            ApplyArmorBump(matDarkCamo, 0.45f);
            ApplyArmorBump(matGunmetal, 0.30f);
            ApplyArmorBump(matCharredWreck, 0.85f);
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

            Shader psSh = Shader.Find("Sprites/Default");
            if (psSh == null) psSh = Shader.Find("UI/Default");
            if (psSh == null) psSh = sh;
            matFireParticle = MakeParticleMat(psSh, new Color(1.0f, 0.42f, 0.08f, 0.82f), "DW_VehFireParticle");
            matSmokeParticle = MakeParticleMat(psSh, new Color(0.14f, 0.13f, 0.12f, 0.68f), "DW_VehSmokeParticle");
        }

        private static void ApplyArmorBump(Material m, float scale)
        {
            if (m == null || texArmorBump == null || !m.HasProperty("_BumpMap")) return;
            m.SetTexture("_BumpMap", texArmorBump);
            m.SetTextureScale("_BumpMap", new Vector2(3f, 3f));
            if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", scale);
            m.EnableKeyword("_NORMALMAP");
        }

        private static Texture2D BuildArmorMicroNormal128()
        {
            const int S = 128;
            var heights = new float[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float n1 = Mathf.PerlinNoise(x * 0.16f + 1.3f, y * 0.16f + 4.7f);
                    float n2 = Mathf.PerlinNoise(x * 0.42f + 9.1f, y * 0.42f + 2.2f);
                    float weld = (x % 32 == 0 || y % 32 == 0) ? -0.14f : 0f;
                    heights[y * S + x] = n1 * 0.45f + n2 * 0.25f + weld;
                }
            }
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                int ym = (y - 1 + S) & (S - 1);
                int yp = (y + 1) & (S - 1);
                for (int x = 0; x < S; x++)
                {
                    int xm = (x - 1 + S) & (S - 1);
                    int xp = (x + 1) & (S - 1);
                    float dx = (heights[y * S + xm] - heights[y * S + xp]) * 2.1f;
                    float dy = (heights[ym * S + x] - heights[yp * S + x]) * 2.1f;
                    Vector3 n = new Vector3(dx, dy, 1f).normalized;
                    px[y * S + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255);
                }
            }
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true, true)
            {
                name = "DW_ArmorMicroNormal128",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            t.SetPixels32(px);
            t.Apply(true, true);
            return t;
        }

        private static Material MakeParticleMat(Shader sh, Color col, string matName)
        {
            if (sh == null) return null;
            var m = new Material(sh) { name = matName, color = col, hideFlags = HideFlags.HideAndDontSave };
            if (m.HasProperty("_TintColor")) m.SetColor("_TintColor", col);
            return m;
        }

        private static GameObject BuildEngineFireFx(Transform parent)
        {
            GameObject fireGo = new GameObject("EngineFire");
            fireGo.transform.SetParent(parent, false);
            fireGo.transform.localPosition = new Vector3(0f, 1.55f, -1.25f);

            // Warm rising flame plume (no blocky cube!)
            GameObject flameGo = new GameObject("EngineFlamePS");
            flameGo.transform.SetParent(fireGo.transform, false);
            ParticleSystem fps = flameGo.AddComponent<ParticleSystem>();
            var fMain = fps.main;
            fMain.loop = true;
            fMain.playOnAwake = true;
            fMain.simulationSpace = ParticleSystemSimulationSpace.World;
            fMain.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.52f);
            fMain.startSpeed = new ParticleSystem.MinMaxCurve(1.1f, 2.2f);
            fMain.startSize = new ParticleSystem.MinMaxCurve(0.38f, 0.72f);
            fMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.62f, 0.12f, 0.90f),
                new Color(1.0f, 0.24f, 0.04f, 0.75f));
            fMain.maxParticles = 40;
            var fEm = fps.emission;
            fEm.rateOverTime = 26f;
            var fShape = fps.shape;
            fShape.shapeType = ParticleSystemShapeType.Sphere;
            fShape.radius = 0.35f;
            var fCol = fps.colorOverLifetime;
            fCol.enabled = true;
            Gradient fg = new Gradient();
            fg.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.78f, 0.25f), 0f), new GradientColorKey(new Color(0.95f, 0.25f, 0.05f), 0.6f), new GradientColorKey(new Color(0.25f, 0.12f, 0.08f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.2f), new GradientAlphaKey(0f, 1f) });
            fCol.color = fg;
            var fRend = flameGo.GetComponent<ParticleSystemRenderer>();
            if (fRend != null && matFireParticle != null) fRend.sharedMaterial = matFireParticle;

            // Thick dark soot smoke column
            GameObject smokeGo = new GameObject("EngineSmokePS");
            smokeGo.transform.SetParent(fireGo.transform, false);
            smokeGo.transform.localPosition = new Vector3(0f, 0.35f, 0f);
            ParticleSystem sps = smokeGo.AddComponent<ParticleSystem>();
            var sMain = sps.main;
            sMain.loop = true;
            sMain.playOnAwake = true;
            sMain.simulationSpace = ParticleSystemSimulationSpace.World;
            sMain.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.4f);
            sMain.startSpeed = new ParticleSystem.MinMaxCurve(1.6f, 2.8f);
            sMain.startSize = new ParticleSystem.MinMaxCurve(0.65f, 1.45f);
            sMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.14f, 0.13f, 0.12f, 0.65f),
                new Color(0.22f, 0.21f, 0.20f, 0.50f));
            sMain.maxParticles = 48;
            var sEm = sps.emission;
            sEm.rateOverTime = 16f;
            var sShape = sps.shape;
            sShape.shapeType = ParticleSystemShapeType.Sphere;
            sShape.radius = 0.45f;
            var sCol = sps.colorOverLifetime;
            sCol.enabled = true;
            Gradient sg = new Gradient();
            sg.SetKeys(
                new[] { new GradientColorKey(new Color(0.14f, 0.13f, 0.12f), 0f), new GradientColorKey(new Color(0.20f, 0.20f, 0.20f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.58f, 0.22f), new GradientAlphaKey(0f, 1f) });
            sCol.color = sg;
            var sRend = smokeGo.GetComponent<ParticleSystemRenderer>();
            if (sRend != null && matSmokeParticle != null) sRend.sharedMaterial = matSmokeParticle;

            Light fl = fireGo.AddComponent<Light>();
            fl.type = LightType.Point;
            fl.color = new Color(1f, 0.42f, 0.08f);
            fl.range = 6.5f;
            fl.intensity = 2.4f;
            fl.shadows = LightShadows.None;
            fireGo.SetActive(false);
            return fireGo;
        }

        private static void GetGunPitchBounds(VehicleTypeId typeId, out float minPitchUpDeg, out float maxPitchDownDeg)
        {
            // Unity left-handed Euler X: negative tilts UP (elevation), positive tilts DOWN (depression).
            switch (typeId)
            {
                case VehicleTypeId.Tank_T72B3:
                    minPitchUpDeg = -14f;
                    maxPitchDownDeg = 5f;
                    break;
                case VehicleTypeId.IFV_BMP2M:
                    minPitchUpDeg = -38f;
                    maxPitchDownDeg = 5f;
                    break;
                case VehicleTypeId.APC_BTR82A:
                    minPitchUpDeg = -35f;
                    maxPitchDownDeg = 6f;
                    break;
                case VehicleTypeId.Guntruck_UralZU23:
                    minPitchUpDeg = -55f;
                    maxPitchDownDeg = 5f;
                    break;
                case VehicleTypeId.ArmoredCar_TigrM:
                default:
                    minPitchUpDeg = -35f;
                    maxPitchDownDeg = 10f;
                    break;
            }
        }

        private static void MoveVehicleWithCollision(TacticalVehicle v, float dt)
        {
            float speed = v.CurrentSpeedMps;
            if (Mathf.Abs(speed) < 0.02f) return;

            float dirSign = speed >= 0f ? 1f : -1f;
            Vector3 moveDir = v.transform.forward * dirSign;
            float moveDist = Mathf.Abs(speed) * dt;
            BoxCollider bc = v.HullCollider;
            float halfW = bc != null ? bc.size.x * 0.42f : 1.25f;
            float halfLen = bc != null ? bc.size.z * 0.48f : 2.6f;
            Vector3 origin = v.transform.position + Vector3.up * 1.15f;
            float probeRadius = Mathf.Min(halfW, 0.9f);
            float castDist = halfLen - probeRadius + moveDist;

            Vector3 delta = moveDir * moveDist;
            if (Physics.SphereCast(origin, probeRadius, moveDir, out RaycastHit hit, castDist, GroundMask, QueryTriggerInteraction.Ignore))
            {
                bool isSelf = hit.collider == null || hit.collider.GetComponentInParent<TacticalVehicle>() == v;
                if (!isSelf && hit.normal.y < 0.62f)
                {
                    float clearance = hit.distance + probeRadius - halfLen;
                    if (clearance <= 0.12f)
                    {
                        // Slide softly along wall tangent and damp speed instead of driving through buildings
                        Vector3 tangent = Vector3.ProjectOnPlane(moveDir, hit.normal);
                        tangent.y = 0f;
                        if (tangent.sqrMagnitude > 0.05f)
                        {
                            delta = tangent.normalized * (moveDist * 0.35f);
                        }
                        else
                        {
                            delta = Vector3.zero;
                        }
                        v.CurrentSpeedMps *= 0.45f;
                    }
                    else
                    {
                        delta = moveDir * Mathf.Min(moveDist, clearance);
                    }
                }
            }

            Vector3 nextPos = v.transform.position + delta;
            // Start inside the hull, not above it: the roof must not become our ground.
            if (!Physics.Raycast(nextPos + Vector3.up * 0.65f, Vector3.down, out RaycastHit gh, 1.6f, GroundMask, QueryTriggerInteraction.Ignore)
                || gh.normal.y < 0.65f || gh.collider == bc)
            {
                v.CurrentSpeedMps = 0f;
                return;
            }
            nextPos.y = gh.point.y;
            v.transform.position = nextPos;
        }

        private static Vector3 FindSafeExitPosition(TacticalVehicle v)
        {
            BoxCollider bc = v.HullCollider;
            float sideDist = (bc != null ? bc.size.x * 0.5f : 1.45f) + 1.1f;
            float endDist = (bc != null ? bc.size.z * 0.5f : 2.8f) + 1.3f;
            Vector3[] candidates =
            {
                v.transform.position + v.transform.right * sideDist,
                v.transform.position - v.transform.right * sideDist,
                v.transform.position - v.transform.forward * endDist,
                v.transform.position + v.transform.forward * endDist,
                v.transform.position + Vector3.up * (bc != null ? bc.size.y + 0.5f : 2.8f)
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                Vector3 c = candidates[i];
                Vector3 groundPos = c;
                if (Physics.Raycast(c + Vector3.up * 2.2f, Vector3.down, out RaycastHit gh, 5.5f, GroundMask, QueryTriggerInteraction.Ignore))
                {
                    groundPos.y = gh.point.y + 0.15f;
                }
                Vector3 p1 = groundPos + Vector3.up * 0.45f;
                Vector3 p2 = groundPos + Vector3.up * 1.65f;
                if (!Physics.CheckCapsule(p1, p2, 0.36f, GroundMask, QueryTriggerInteraction.Ignore))
                {
                    return groundPos + Vector3.up * 0.25f;
                }
            }
            return v.transform.position + Vector3.up * (bc != null ? bc.size.y + 0.6f : 3.0f);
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
                int oldest = drivenVehicle != null && vehicles[0] == drivenVehicle ? 1 : 0;
                if (vehicles[oldest] != null) Destroy(vehicles[oldest].gameObject);
                vehicles.RemoveAt(oldest);
            }

            if (!IsHeadless) EnsureAssets();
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
            veh.HullCollider = bc;
            bc.size = typeId == VehicleTypeId.Tank_T72B3 ? new Vector3(3.625f, 2.3f, 6.85f)
                : typeId == VehicleTypeId.IFV_BMP2M ? new Vector3(3.452f, 2.3f, 6.72f)
                : typeId == VehicleTypeId.APC_BTR82A ? new Vector3(2.9f, 2.5f, 7.65f)
                : typeId == VehicleTypeId.Guntruck_UralZU23 ? new Vector3(2.4f, 2.45f, 6.6f)
                : new Vector3(2.55f, 2.3f, 5.7f);
            bc.center = Vector3.up * (bc.size.y * 0.5f);
            veh.NextAiScanAt = Time.time + vehicles.Count * 0.018f;

            if (!IsHeadless)
            {
                // 1. Prefer multi-part textured DWM2 vehicle bundle (hull + turret + gun + pivots)
                ExternalVehicleMeshLoader.VehicleModelBundle bundle = ExternalVehicleMeshLoader.TryLoadBundle(typeId);
                if (bundle != null && bundle.HasMeta)
                {
                    bc.center = bundle.ColliderCenter;
                    bc.size = bundle.ColliderSize;
                }

                GameObject hullGo = new GameObject("HullVisual");
                hullGo.transform.SetParent(root.transform, false);
                veh.HullVisual = hullGo.transform;

                Transform[] wheelTransforms = null;
                if (bundle != null && bundle.Hull != null && bundle.Hull.Length > 0)
                {
                    ExternalVehicleMeshLoader.InstantiateHull(bundle, hullGo.transform, out wheelTransforms);
                    BuildRunningGearTrim(hullGo.transform, typeId, bc.size);
                }
                else if (typeId == VehicleTypeId.Guntruck_UralZU23)
                {
                    BuildOpenGuntruck(hullGo.transform, out wheelTransforms);
                }
                else
                {
                    Mesh objMesh = ObjMeshLoader.TryLoad(spec.ModelKey);
                    if (objMesh != null)
                    {
                        MeshFilter mf = hullGo.AddComponent<MeshFilter>();
                        mf.sharedMesh = objMesh;
                        MeshRenderer mr = hullGo.AddComponent<MeshRenderer>();
                        mr.sharedMaterial = (typeId == VehicleTypeId.APC_BTR82A || typeId == VehicleTypeId.IFV_BMP2M)
                            ? matDarkCamo : matOliveArmor;

                        if (typeId == VehicleTypeId.APC_BTR82A)
                            hullGo.transform.localScale = new Vector3(1.12f, 0.92f, 1.32f);
                        else if (typeId == VehicleTypeId.IFV_BMP2M)
                            hullGo.transform.localScale = new Vector3(0.88f, 0.85f, 0.96f);
                    }
                    else
                    {
                        MeshFilter mf = hullGo.AddComponent<MeshFilter>();
                        mf.sharedMesh = meshCube;
                        MeshRenderer mr = hullGo.AddComponent<MeshRenderer>();
                        mr.sharedMaterial = matOliveArmor;
                        hullGo.transform.localPosition = bc.center;
                        hullGo.transform.localScale = bc.size * 0.95f;
                    }
                }

                // 2. Rotating 360° Turret + Elevating Cannon Barrel + Muzzle Point
                GameObject turretGo = new GameObject("TurretPivot");
                turretGo.transform.SetParent(root.transform, false);
                turretGo.transform.localPosition = (bundle != null && bundle.HasMeta)
                    ? bundle.TurretPivot
                    : new Vector3(0f, spec.TurretPivotY, typeId == VehicleTypeId.Guntruck_UralZU23 ? -1.4f : 0.15f);
                veh.TurretPivot = turretGo.transform;

                float fallbackTurretLen = 0.85f;
                if (bundle != null && bundle.Turret != null && bundle.Turret.Length > 0)
                {
                    ExternalVehicleMeshLoader.InstantiateParts(bundle.Turret, turretGo.transform, "TurretMesh");
                }
                else if (typeId == VehicleTypeId.ArmoredCar_TigrM)
                {
                    // Roof ring, pintle and bent shield for the 12.7mm Kord: one shared detailed mesh, one draw call
                    GameObject mount = new GameObject("RoofMount");
                    mount.transform.SetParent(turretGo.transform, false);
                    mount.AddComponent<MeshFilter>().sharedMesh = ExternalVehicleMeshLoader.TigrRoofMountMesh();
                    mount.AddComponent<MeshRenderer>().sharedMaterial = matDarkCamo;
                }
                else if (typeId == VehicleTypeId.Guntruck_UralZU23)
                {
                    // Sculpted ZU-23-2 carriage, angled shield, ammo boxes and gunner seat (one shared mesh)
                    GameObject mount = new GameObject("Zu23Mount");
                    mount.transform.SetParent(turretGo.transform, false);
                    mount.AddComponent<MeshFilter>().sharedMesh = ExternalVehicleMeshLoader.Zu23MountMesh();
                    mount.AddComponent<MeshRenderer>().sharedMaterial = matDarkCamo;
                }
                else
                {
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
                    fallbackTurretLen = turretBody.transform.localScale.z;
                }

                // Gun pivot + barrel(s)
                GameObject gunPivot = new GameObject("GunPivot");
                gunPivot.transform.SetParent(turretGo.transform, false);
                gunPivot.transform.localPosition = (bundle != null && bundle.HasMeta)
                    ? bundle.GunPivot
                    : new Vector3(0f, 0.08f, fallbackTurretLen * 0.45f);
                veh.GunPivot = gunPivot.transform;
                veh.GunBaseLocalPos = gunPivot.transform.localPosition;

                if (bundle != null && bundle.Gun != null && bundle.Gun.Length > 0)
                {
                    ExternalVehicleMeshLoader.InstantiateGun(bundle, gunPivot.transform);
                }
                else
                {
                    float barrelRadius = typeId == VehicleTypeId.Tank_T72B3 ? 0.11f : (typeId == VehicleTypeId.ArmoredCar_TigrM ? 0.045f : 0.065f);
                    int barrelCount = typeId == VehicleTypeId.Guntruck_UralZU23 ? 2 : 1;
                    if (typeId == VehicleTypeId.ArmoredCar_TigrM)
                    {
                        // Detailed Kord (receiver, barrel, gas tube, muzzle brake, ammo box) as one shared mesh
                        GameObject kord = new GameObject("Kord");
                        kord.transform.SetParent(gunPivot.transform, false);
                        kord.AddComponent<MeshFilter>().sharedMesh = ExternalVehicleMeshLoader.KordMesh(
                            (bundle != null && bundle.HasMeta) ? bundle.MuzzleOffset.z : spec.BarrelLength + 0.15f);
                        kord.AddComponent<MeshRenderer>().sharedMaterial = matGunmetal;
                        barrelCount = 0;
                    }
                    else if (typeId == VehicleTypeId.Guntruck_UralZU23)
                    {
                        // Detailed twin 23mm 2A14 autocannons with cooling jackets, gas blocks & conical flash suppressors
                        GameObject barrels = new GameObject("Zu23Barrels");
                        barrels.transform.SetParent(gunPivot.transform, false);
                        barrels.AddComponent<MeshFilter>().sharedMesh = ExternalVehicleMeshLoader.Zu23BarrelsMesh(spec.BarrelLength);
                        barrels.AddComponent<MeshRenderer>().sharedMaterial = matGunmetal;
                        barrelCount = 0;
                    }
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
                }

                GameObject muzzle = new GameObject("MuzzlePoint");
                muzzle.transform.SetParent(gunPivot.transform, false);
                muzzle.transform.localPosition = (bundle != null && bundle.HasMeta)
                    ? bundle.MuzzleOffset
                    : new Vector3(0f, 0f, spec.BarrelLength + 0.15f);
                veh.MuzzlePoint = muzzle.transform;

                Light ml = muzzle.AddComponent<Light>();
                ml.type = LightType.Point;
                ml.color = new Color(1f, 0.72f, 0.30f);
                ml.range = 10f;
                ml.intensity = 4.5f;
                ml.shadows = LightShadows.None;
                ml.enabled = false;
                veh.MuzzleLight = ml;

                // Engine fire VFX (particles + light, hidden until HP <= 35%)
                veh.FireVisual = BuildEngineFireFx(root.transform);
                veh.FireVisual.transform.localPosition = new Vector3(0f, 1.45f,
                    bc.size.z * (VehicleModel.FrontEngine(typeId) ? 0.32f : -0.32f));
                veh.FireLight = veh.FireVisual.GetComponent<Light>();
                PrepareVehicleAudio(veh);

                veh.HullRenderers = root.GetComponentsInChildren<MeshRenderer>(true);
                if (bundle != null && bundle.Hull != null && bundle.Hull.Length > 0)
                    veh.ModelRig = VehicleModelRig.Attach(root, wheelTransforms, bundle,
                        typeId == VehicleTypeId.Tank_T72B3 || typeId == VehicleTypeId.IFV_BMP2M, null, true, veh);
                else if (typeId == VehicleTypeId.Guntruck_UralZU23 && wheelTransforms != null)
                    veh.ModelRig = VehicleModelRig.AttachProcedural(root, wheelTransforms, 0.54f, false, veh, true);
            }

            vehicles.Add(veh);
            return veh;
        }

        private static Transform AddPart(Transform parent, string name, Vector3 position, Vector3 size, Material material, bool round = false)
        {
            GameObject part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = size;
            part.AddComponent<MeshFilter>().sharedMesh = round ? meshCyl : meshCube;
            part.AddComponent<MeshRenderer>().sharedMaterial = material;
            return part.transform;
        }

        private static void BuildRunningGearTrim(Transform hull, VehicleTypeId id, Vector3 size)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * (size.x * 0.5f - 0.045f);
                if (id == VehicleTypeId.Tank_T72B3 || id == VehicleTypeId.IFV_BMP2M)
                {
                    float height = id == VehicleTypeId.Tank_T72B3 ? 0.43f : 0.25f;
                    AddPart(hull, "TrackSkirt", new Vector3(x, 0.93f, 0f), new Vector3(0.12f, height, size.z * 0.80f), matDarkCamo);
                }
                else if (id == VehicleTypeId.APC_BTR82A || id == VehicleTypeId.ArmoredCar_TigrM)
                {
                    bool apc = id == VehicleTypeId.APC_BTR82A;
                    AddPart(hull, "DoorStep", new Vector3(x, 0.54f, 0f), new Vector3(0.19f, 0.06f, apc ? 0.83f : 1.95f), matGunmetal);
                    AddPart(hull, "RearMudFlap", new Vector3(x * 0.88f, 0.53f, apc ? -3.18f : -2.32f), new Vector3(0.41f, 0.60f, 0.045f), matCharredWreck);
                }
            }
        }

        // Ural-4320 ZU-23-2 open flatbed: 3 shared sculpted hull meshes + 1 instanced wheel mesh x6.
        private static void BuildOpenGuntruck(Transform hull, out Transform[] wheelTransforms)
        {
            var body = new GameObject("UralBody");
            body.transform.SetParent(hull, false);
            body.AddComponent<MeshFilter>().sharedMesh = ExternalVehicleMeshLoader.UralBodyMesh();
            body.AddComponent<MeshRenderer>().sharedMaterial = matOliveArmor;

            var chassis = new GameObject("UralChassis");
            chassis.transform.SetParent(hull, false);
            chassis.AddComponent<MeshFilter>().sharedMesh = ExternalVehicleMeshLoader.UralChassisMesh();
            chassis.AddComponent<MeshRenderer>().sharedMaterial = matDarkCamo;

            var glass = new GameObject("UralGlass");
            glass.transform.SetParent(hull, false);
            glass.AddComponent<MeshFilter>().sharedMesh = ExternalVehicleMeshLoader.UralGlassMesh();
            glass.AddComponent<MeshRenderer>().sharedMaterial = matGunmetal;

            Mesh wheelMesh = ExternalVehicleMeshLoader.UralWheelMesh();
            float[] zs = { 2.37f, -1.11f, -2.42f };
            wheelTransforms = new Transform[6];
            int idx = 0;
            for (int side = -1; side <= 1; side += 2)
            {
                for (int axle = 0; axle < 3; axle++)
                {
                    var pivot = new GameObject("Wheel_" + idx).transform;
                    pivot.SetParent(hull, false);
                    pivot.localPosition = new Vector3(side * 1.02f, 0.54f, zs[axle]);
                    var mr = pivot.gameObject.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = matCharredWreck;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    pivot.gameObject.AddComponent<MeshFilter>().sharedMesh = wheelMesh;
                    wheelTransforms[idx++] = pivot;
                }
            }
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
                Vector3 exitPos = FindSafeExitPosition(v);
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
                if (dist > 0.2f && Physics.Raycast(center + hitDir * 0.05f, hitDir, out RaycastHit cover,
                    dist - 0.05f, GroundMask, QueryTriggerInteraction.Ignore) && cover.collider != v.HullCollider)
                    falloff *= 0.2f;
                float dotFwd = Vector3.Dot(-hitDir, v.transform.forward);
                ArmorFace face = VehicleModel.ClassifyHitFace(dotFwd, -hitDir.y);

                float penMm = blastPower * 95f * falloff;
                float dmg = blastPower * 240f * falloff;
                float height = (center.y - v.transform.position.y) / v.HullCollider.size.y;
                ApplyDamageToVehicle(v, face, penMm, dmg, height);
                if (!v.IsDestroyed && dmg >= 15f)
                {
                    Vector3 localHit = v.transform.InverseTransformDirection(hitDir);
                    VehicleRunningGearModel.ComputeImpactHullKick(localHit.x, localHit.z, dmg, v.Spec.MassTons, out float pKick, out float rKick);
                    v.HullRecoilPitchDeg = Mathf.Clamp(v.HullRecoilPitchDeg + pKick, -3.2f, 3.2f);
                    v.HullRecoilRollDeg = Mathf.Clamp(v.HullRecoilRollDeg + rKick, -3.2f, 3.2f);
                }
            }
        }

        private void ApplyDamageToVehicle(TacticalVehicle v, ArmorFace face, float penMm, float rawDamage, float height, float incidence = 1f)
        {
            if (v == null || v.IsDestroyed) return;
            VehicleDamageResult res = VehicleModel.EvaluateHit(v.Spec, face, penMm, rawDamage, v.CurrentHp, height, incidence);
            bool wasMobile = v.MobilityLoss < 1f;
            v.MobilityLoss = Mathf.Clamp01(v.MobilityLoss + res.MobilityLoss);
            if (v.MobilityLoss >= 1f) v.CurrentSpeedMps = 0f;
            if (wasMobile && v.MobilityLoss >= 1f && v == drivenVehicle && !res.EngineFireActive)
                BattleDirector.Instance?.Notice?.Invoke("Ходовая повреждена. Выйдите [F] и выполните ремонт [R].");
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
                    if (v.CachedTargetKind != VehicleAiTargetKind.None && v.MobilityLoss < 1f)
                        ProbeRoute(v, now);
                }

                float drive = VehicleModel.DriveScale(v.MobilityLoss);
                float phase = (now + i) % 10f;
                Vector3 origin = v.TurretPivot != null ? v.TurretPivot.position : v.transform.position;
                if (v.TurretPivot != null) origin.y += v.GunBaseLocalPos.y - v.Spec.TurretPivotY;

                var inp = new VehicleAiInput
                {
                    Spec = v.Spec,
                    CurrentHp = v.CurrentHp,
                    HullYawDeg = v.transform.eulerAngles.y,
                    TurretLocalYawDeg = v.TurretYawDeg,
                    GunPitchDeg = v.GunPitchDeg,
                    VehiclePos = new SimVec3(origin.x, origin.y, origin.z),
                    TargetKind = v.CachedTargetKind,
                    TargetPos = new SimVec3(v.CachedTargetPos.x, v.CachedTargetPos.y, v.CachedTargetPos.z),
                    TargetVel = new SimVec3(v.CachedTargetVel.x, v.CachedTargetVel.y, v.CachedTargetVel.z),
                    HasLineOfSight = v.CachedTargetLos,
                    NearestFriendlyToTargetDist = v.CachedNearestFriendlyDist,
                    ObstacleAhead = now < v.AvoidUntil,
                    RearBlocked = v.RearBlocked,
                    AvoidanceTurn = v.AvoidanceTurn,
                    Immobilized = drive <= 0f,
                    FriendlyNearby = v.FriendlyNearby,
                    FriendlyAdvance = v.FriendlyAdvance,
                    RelocationTurn = phase < 2f ? 1f : (phase >= 5f && phase < 7f ? -1f : 0f),
                    DeltaTime = dt
                };

                VehicleAiOutput cmd = VehicleAiModel.Step(in inp);
                v.TurretYawDeg = cmd.NewTurretLocalYawDeg;
                GetGunPitchBounds(v.Spec.TypeId, out float minPitch, out float maxPitch);
                v.GunPitchDeg = Mathf.Clamp(cmd.NewGunPitchDeg, minPitch, maxPitch);

                float targetSpeed = cmd.DesiredThrottle >= 0f
                    ? cmd.DesiredThrottle * v.Spec.MaxSpeedMps * 0.72f
                    : cmd.DesiredThrottle * v.Spec.MaxSpeedMps * 0.42f;
                bool braking = targetSpeed * v.CurrentSpeedMps <= 0f;
                v.CurrentSpeedMps = Mathf.MoveTowards(v.CurrentSpeedMps, targetSpeed * drive, (braking ? 18f : 6.5f) * dt);

                bool canPivot = v.Spec.TypeId == VehicleTypeId.Tank_T72B3 || v.Spec.TypeId == VehicleTypeId.IFV_BMP2M;
                // AI asks for hull yaw, not steering wheel angle. Backing up must not invert the escape turn.
                float steerFactor = canPivot ? 1f : Mathf.Clamp01(Mathf.Abs(v.CurrentSpeedMps) / 4f);
                float yaw = cmd.DesiredSteer * v.Spec.TurnRateDegPerSec * 0.85f * steerFactor * drive * dt;
                v.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * v.transform.rotation;
                v.TurretYawDeg = VehicleAiModel.NormalizeDeltaAngleDeg(v.TurretYawDeg - yaw);
                if (v.ModelRig != null && !canPivot)
                    v.ModelRig.VisualSteerDeg = Mathf.MoveTowards(v.ModelRig.VisualSteerDeg, cmd.DesiredSteer * 28f, 120f * dt);

                if (Mathf.Abs(v.CurrentSpeedMps) > 0.05f)
                {
                    MoveVehicleWithCollision(v, dt);
                }

                if (v.TurretPivot != null)
                {
                    v.TurretPivot.localRotation = Quaternion.Euler(0f, v.TurretYawDeg, 0f);
                }
                if (v.GunPivot != null)
                {
                    v.GunPivot.localRotation = Quaternion.Euler(v.GunPitchDeg, 0f, 0f);
                }

                if (cmd.ShouldFire && Mathf.Abs(v.GunPitchDeg - cmd.NewGunPitchDeg) < 0.5f && now >= v.NextFireAt)
                {
                    FireVehicleCannon(v);
                }
            }
        }

        private static void ProbeRoute(TacticalVehicle v, float now)
        {
            Vector3 origin = v.transform.position + Vector3.up * 0.95f;
            Vector3 forward = v.transform.forward;
            Vector3 edge = v.transform.right * (v.HullCollider.size.x * 0.41f);
            float length = v.HullCollider.size.z * 0.5f;
            float look = length + 1.4f + Mathf.Max(0f, v.CurrentSpeedMps) * 0.55f;
            v.RearBlocked = Physics.SphereCast(origin, 0.75f, -forward, out _, length + 1.8f, GroundMask, QueryTriggerInteraction.Ignore);
            if (now < v.AvoidUntil) return;
            bool left = Physics.Raycast(origin - edge, forward, look, GroundMask, QueryTriggerInteraction.Ignore);
            bool right = Physics.Raycast(origin + edge, forward, look, GroundMask, QueryTriggerInteraction.Ignore);
            if (!left && !right && !Physics.Raycast(origin, forward, look, GroundMask, QueryTriggerInteraction.Ignore)) return;
            if (left != right) v.AvoidanceTurn = left ? 1f : -1f;
            else if (v.AvoidanceTurn == 0f) v.AvoidanceTurn = 1f;
            v.AvoidUntil = now + 0.95f;
        }

        private static bool CanSee(Vector3 eye, Vector3 point, float distance, TacticalVehicle target)
        {
            if (distance < 0.01f) return false;
            if (Physics.Raycast(eye, (point - eye) / distance, out RaycastHit hit, distance, GroundMask, QueryTriggerInteraction.Ignore)
                && (target == null || hit.collider != target.HullCollider)) return false;
            return SmokeConcealmentSystem.Instance == null || !SmokeConcealmentSystem.Instance.IsSightBlockedBySmoke(eye, point, viewerHasThermal: false);
        }

        private void ScanAiTargetForVehicle(TacticalVehicle v)
        {
            v.CachedTargetKind = VehicleAiTargetKind.None;
            v.CachedTargetLos = false;
            v.CachedNearestFriendlyDist = 999f;
            v.FriendlyNearby = false;
            v.FriendlyAdvance = 0f;

            // Start inside the collider to avoid occluding the vehicle's own short-range sight lines.
            Vector3 eye = v.transform.position + Vector3.up * Mathf.Min(v.Spec.TurretPivotY, v.HullCollider.size.y - 0.08f);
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

                float score = VehicleAiModel.TargetCost(v.Spec.TypeId, VehicleAiTargetKind.EnemyVehicle, dist, true);
                if (score >= bestScore) continue;
                bool los = CanSee(eye, tPos, dist, other);
                if (!los) score = VehicleAiModel.TargetCost(v.Spec.TypeId, VehicleAiTargetKind.EnemyVehicle, dist, false);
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

                float score = VehicleAiModel.TargetCost(v.Spec.TypeId, VehicleAiTargetKind.Infantry, dist, true);
                if (score >= bestScore) continue;
                bool los = CanSee(eye, tPos, dist, null);
                if (!los) score = VehicleAiModel.TargetCost(v.Spec.TypeId, VehicleAiTargetKind.Infantry, dist, false);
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
                float minFriendSq = 999f * 999f;
                Vector3 advance = (v.CachedTargetPos - eye).normalized;
                float screenRadius = v.Spec.TypeId == VehicleTypeId.APC_BTR82A ? 9f : 24f;
                for (int i = 0; i < brains.Count; i++)
                {
                    CombatBrain b = brains[i];
                    if (b == null || !b.Alive || b.Body == null || b.Team != friendlyTeam) continue;
                    if (b.Body.Vehicle != null) continue;
                    Vector3 ally = b.Body.transform.position;
                    minFriendSq = Mathf.Min(minFriendSq, (ally - v.CachedTargetPos).sqrMagnitude);
                    Vector3 offset = ally - eye;
                    if (offset.sqrMagnitude > screenRadius * screenRadius) continue;
                    v.FriendlyNearby = true;
                    v.FriendlyAdvance = Mathf.Max(v.FriendlyAdvance, Vector3.Dot(offset, advance));
                }
                for (int i = 0; i < vehicles.Count; i++)
                {
                    TacticalVehicle ally = vehicles[i];
                    if (ally == null || ally == v || ally.Faction != v.Faction || ally.IsDestroyed) continue;
                    minFriendSq = Mathf.Min(minFriendSq, (ally.transform.position - v.CachedTargetPos).sqrMagnitude);
                }
                v.CachedNearestFriendlyDist = Mathf.Sqrt(minFriendSq);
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
                Vector3 anchor = pivotWorld + aimRot * new Vector3(0f, 1.35f, 0f);
                Vector3 desired = pivotWorld + aimRot * new Vector3(0f, 2.35f, -7.8f);
                Vector3 toCam = desired - anchor;
                float camDist = toCam.magnitude;
                if (camDist > 0.2f && Physics.SphereCast(anchor, 0.35f, toCam / camDist, out RaycastHit camHit, camDist, GroundMask, QueryTriggerInteraction.Ignore))
                {
                    if (camHit.collider == null || camHit.collider.GetComponentInParent<TacticalVehicle>() != drivenVehicle)
                    {
                        desired = anchor + (toCam / camDist) * Mathf.Max(1.2f, camHit.distance - 0.25f);
                    }
                }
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
            float drive = VehicleModel.DriveScale(v.MobilityLoss);
            targetSpeed *= drive;
            if (brake) targetSpeed = 0f;
            float accel = brake ? 18f : (Mathf.Abs(throttle) > 0.01f ? 9.5f : 5.5f);
            v.CurrentSpeedMps = Mathf.MoveTowards(v.CurrentSpeedMps, targetSpeed, accel * dt);

            // Steering (tanks can pivot in place!)
            bool canPivot = v.Spec.TypeId == VehicleTypeId.Tank_T72B3 || v.Spec.TypeId == VehicleTypeId.IFV_BMP2M;
            float steerFactor = canPivot ? 1f : Mathf.Clamp(v.CurrentSpeedMps / 4.5f, -1f, 1f);
            v.transform.rotation = Quaternion.Euler(0f, steer * drive * v.Spec.TurnRateDegPerSec * steerFactor * dt, 0f) * v.transform.rotation;
            if (v.ModelRig != null && !canPivot)
                v.ModelRig.VisualSteerDeg = Mathf.MoveTowards(v.ModelRig.VisualSteerDeg, steer * 28f, 140f * dt);

            // Forward/reverse movement with obstacle collision & ground hugging
            MoveVehicleWithCollision(v, dt);

            // Mouse turret aim & gun elevation (per-class safe bounds)
            float mx = Input.GetAxis("Mouse X");
            float my = Input.GetAxis("Mouse Y");
            v.TurretYawDeg += mx * (gunnerZoom ? 1.15f : 2.2f);
            GetGunPitchBounds(v.Spec.TypeId, out float minPitchUp, out float maxPitchDown);
            v.GunPitchDeg = Mathf.Clamp(v.GunPitchDeg - my * (gunnerZoom ? 0.9f : 1.7f), minPitchUp, maxPitchDown);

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
                BoxCollider vbc = v.HullCollider;
                float fwdProbe = (vbc != null ? vbc.size.z * 0.5f : 2.8f) + 0.45f;
                float dirSign = v.CurrentSpeedMps >= 0f ? 1f : -1f;
                Vector3 probeCenter = v.transform.position + v.transform.forward * (fwdProbe * dirSign) + Vector3.up * 1.1f;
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
                            float impulse = Mathf.Clamp(ramPower * 1.4f, 120f, v.Spec.MassTons * 45f);
                            soldier.Body.Pelvis.Body.AddForce((v.transform.forward * dirSign + Vector3.up * 0.45f) * impulse, ForceMode.Impulse);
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
                if (v == null || v.IsDestroyed || (v.CurrentHp >= v.Spec.MaxHp - 1f && v.MobilityLoss <= 0f)) continue;
                float d = Vector3.Distance(cam.transform.position, v.transform.position);
                if (d < bestDist) { bestDist = d; best = v; }
            }
            if (best == null) return false;

            best.MobilityLoss = Mathf.Max(0f, best.MobilityLoss - 0.65f);
            best.CurrentHp = CombatImmersionModel.ApplyVehicleFieldRepair(best.CurrentHp, best.Spec.MaxHp);
            if (best.CurrentHp > best.Spec.MaxHp * 0.35f)
            {
                best.EngineOnFire = false;
                if (best.FireVisual != null) best.FireVisual.SetActive(false);
            }
            Audio.CombatImmersionSystem.Instance?.PushRadioSitrep($"Полевой ремонт {best.Spec.DisplayNameRu}: {best.CurrentHp:0}/{best.Spec.MaxHp:0} HP");
            return true;
        }

        private void PrepareVehicleAudio(TacticalVehicle v)
        {
            // One shared integer-cycle diesel loop and one short report per system,
            // rather than allocating a new sound or emitter for each round.
            if (dieselLoop == null)
            {
                const int rate = 22050;
                float[] motor = new float[rate];
                float[] report = new float[rate / 2];
                var noise = new System.Random(107);
                for (int i = 0; i < motor.Length; i++)
                {
                    float t = i / (float)rate;
                    float phase = 2f * (float)Math.PI * t;
                    float pulse = 0.77f + 0.20f * Mathf.Sin(phase * 13f);
                    motor[i] = pulse * (0.40f * Mathf.Sin(phase * 52f) + 0.22f * Mathf.Sin(phase * 104f)
                        + 0.12f * Mathf.Sin(phase * 156f) + 0.09f * Mathf.Sin(phase * 247f));
                    if (i < report.Length)
                    {
                        float crack = (float)noise.NextDouble() * 2f - 1f;
                        report[i] = 0.53f * crack * (float)Math.Exp(-32f * t)
                            + 0.46f * Mathf.Sin(phase * (116f - 88f * t)) * (float)Math.Exp(-12f * t);
                    }
                }
                dieselLoop = AudioClip.Create("DW_Diesel", motor.Length, 1, rate, false);
                dieselLoop.SetData(motor, 0);
                cannonReport = AudioClip.Create("DW_Cannon", report.Length, 1, rate, false);
                cannonReport.SetData(report, 0);
            }
            AudioSource source = v.gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.clip = dieselLoop;
            source.loop = true;
            source.spatialBlend = 1f;
            source.minDistance = 3f;
            source.maxDistance = 75f;
            v.EngineSource = source;
        }

        private static void UpdateEngine(TacticalVehicle v, float dt)
        {
            AudioSource source = v.EngineSource;
            if (source == null) return;
            if (dt <= 0f || GameMenu.Blocking || v.IsDestroyed || v.MobilityLoss >= 1f || (!v.HasDriver && !v.AiControlled))
            {
                if (source.isPlaying) source.Stop();
                return;
            }
            float speed = Mathf.Clamp01(Mathf.Abs(v.CurrentSpeedMps) / v.Spec.MaxSpeedMps);
            source.pitch = (1.12f - v.Spec.MassTons * 0.009f) * (1f + 0.68f * speed);
            source.volume = (0.10f + 0.13f * speed) * Mathf.Clamp01(SimMath.Sanitize(GameSettings.EffectsVolume));
            if (!source.isPlaying) source.Play();
        }

        private void FireVehicleCannon(TacticalVehicle v)
        {
            v.NextFireAt = Time.time + v.Spec.CannonFireIntervalSec;
            v.MuzzleFlashUntil = Time.time + 0.08f;
            v.RecoilOffset = v.Spec.CannonCaliberMm >= 100f ? 0.22f
                : (v.Spec.CannonCaliberMm >= 25f ? 0.09f : 0.04f);
            var rec = CombatImmersionModel.ComputeVehicleGunRecoil(v.Spec.CannonCaliberMm, v.TurretYawDeg);
            v.HullRecoilPitchDeg = rec.PitchKickDeg;
            v.HullRecoilRollDeg = rec.RollKickDeg;
            if (v.HullVisual != null)
            {
                v.HullVisual.localRotation = Quaternion.Euler(v.HullRecoilPitchDeg, 0f, v.HullRecoilRollDeg);
            }
            if (v.MuzzleLight != null) v.MuzzleLight.enabled = true;

            if (v.Spec.TypeId == VehicleTypeId.Guntruck_UralZU23 && v.MuzzlePoint != null)
            {
                Vector3 offset = v.MuzzlePoint.localPosition;
                offset.x = v.RightBarrel ? 0.14f : -0.14f;
                v.MuzzlePoint.localPosition = offset;
                v.RightBarrel = !v.RightBarrel;
            }
            Vector3 dir = v.GunPivot != null ? v.GunPivot.forward
                : v.transform.rotation * Quaternion.Euler(v.GunPitchDeg, v.TurretYawDeg, 0f) * Vector3.forward;
            Vector3 muzzlePos = v.MuzzlePoint != null ? v.MuzzlePoint.position
                : v.transform.position + Vector3.up * v.Spec.TurretPivotY + dir * v.Spec.BarrelLength;

            GameObject shellGo = null;
            if (!IsHeadless)
            {
                EnsureAssets();
                float caliber = v.Spec.CannonCaliberMm;
                // Massive ground shockwave dust cloud & flash on main cannon firing
                if (ShotEffects.Instance != null)
                {
                    ShotEffects.Instance.MuzzleDust(muzzlePos, dir, caliber >= 100f ? 1.85f : (caliber >= 25f ? 0.90f : 0.42f));
                    ShotEffects.Instance.Flare(muzzlePos, caliber >= 100f ? 1.35f : 0.45f);
                }
                BattlefieldVfxSystem.Instance?.TriggerFlashLight(
                    muzzlePos + dir * 0.35f,
                    new Color(1.0f, 0.72f, 0.30f),
                    caliber >= 100f ? 6.5f : 2.8f,
                    caliber >= 100f ? 18f : 9f,
                    0.065f);
                Audio.TacticalAcousticsEngine.Instance?.ScheduleVoiceClip(0f, cannonReport, muzzlePos,
                    caliber > 100f ? 0.94f : 0.69f, caliber > 100f ? 0.68f : (caliber < 20f ? 1.32f : 1.05f),
                    15000f, 1f, v.HasDriver ? AudioBusPriority.NearShotOrPlayer : AudioBusPriority.MidShot);
                if (spareTracers.Count > 0) shellGo = spareTracers.Pop();
                if (shellGo == null)
                {
                    shellGo = new GameObject("DW_VehShell");
                    shellGo.transform.localScale = new Vector3(0.08f, 0.08f, 0.55f);
                    shellGo.AddComponent<MeshFilter>().sharedMesh = meshCube;
                    shellGo.AddComponent<MeshRenderer>().sharedMaterial = matTracerGold;
                }
                shellGo.transform.position = muzzlePos;
                shellGo.transform.rotation = ModCameraUtil.SafeLookRotation(dir);
                shellGo.SetActive(true);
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

        private void ReleaseShell(int index)
        {
            GameObject tracer = shells[index].Go;
            shells.RemoveAt(index);
            if (tracer == null) return;
            if (spareTracers.Count >= 32) Destroy(tracer);
            else
            {
                tracer.SetActive(false);
                spareTracers.Push(tracer);
            }
        }

        private void UpdateShells(float dt)
        {
            float now = Time.time;
            for (int i = shells.Count - 1; i >= 0; i--)
            {
                ActiveShell s = shells[i];
                if (now >= s.ExpireAt)
                {
                    ReleaseShell(i);
                    continue;
                }

                s.Vel += new Vector3(0f, -9.81f, 0f) * dt;
                Vector3 nextPos = s.Pos + s.Vel * dt;
                Vector3 seg = nextPos - s.Pos;
                float dist = seg.magnitude;

                if (dist > 0.01f && Physics.Raycast(s.Pos, seg / dist, out RaycastHit hit, dist, ~((1 << 2) | (1 << 29)), QueryTriggerInteraction.Ignore))
                {
                    TacticalVehicle hitVeh = hit.collider.GetComponentInParent<TacticalVehicle>();
                    if (s.Owner == null || hitVeh != s.Owner)
                    {
                        ReleaseShell(i);

                        // Direct vehicle hit?
                        if (hitVeh != null)
                        {
                            float dotFwd = Vector3.Dot(hit.normal, hitVeh.transform.forward);
                            ArmorFace face = VehicleModel.ClassifyHitFace(dotFwd, hit.normal.y);
                            float height = (hit.point.y - hitVeh.transform.position.y) / hitVeh.HullCollider.size.y;
                            ApplyDamageToVehicle(hitVeh, face, s.CaliberMm * 3.8f, s.BlastPower * 220f, height,
                                Vector3.Dot(hit.normal, -(seg / dist)));
                            if (!hitVeh.IsDestroyed)
                            {
                                Vector3 localDir = hitVeh.transform.InverseTransformDirection(seg / dist);
                                VehicleRunningGearModel.ComputeImpactHullKick(localDir.x, localDir.z, s.BlastPower * 220f, hitVeh.Spec.MassTons, out float pKick, out float rKick);
                                hitVeh.HullRecoilPitchDeg = Mathf.Clamp(hitVeh.HullRecoilPitchDeg + pKick, -3.2f, 3.2f);
                                hitVeh.HullRecoilRollDeg = Mathf.Clamp(hitVeh.HullRecoilRollDeg + rKick, -3.2f, 3.2f);
                            }
                            if (!IsHeadless) Audio.TacticalAcousticsEngine.Instance?.PlayMaterialImpact(hit.point, ImpactSurfaceKind.ArmorPlate);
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
                UpdateEngine(v, dt);
                if (v.MuzzleLight != null && v.MuzzleLight.enabled && now >= v.MuzzleFlashUntil)
                {
                    v.MuzzleLight.enabled = false;
                }
                if (!v.IsDestroyed && v.GunPivot != null && v.RecoilOffset > 0.0005f)
                {
                    v.RecoilOffset = Mathf.MoveTowards(v.RecoilOffset, 0f, 1.5f * dt);
                    v.GunPivot.localPosition = v.GunBaseLocalPos - (v.GunPivot.localRotation * Vector3.forward) * v.RecoilOffset;
                }
                if (!v.IsDestroyed && v.HullVisual != null && (Mathf.Abs(v.HullRecoilPitchDeg) > 0.01f || Mathf.Abs(v.HullRecoilRollDeg) > 0.01f))
                {
                    v.HullRecoilPitchDeg = Mathf.MoveTowards(v.HullRecoilPitchDeg, 0f, 6.5f * dt);
                    v.HullRecoilRollDeg = Mathf.MoveTowards(v.HullRecoilRollDeg, 0f, 6.5f * dt);
                    v.HullVisual.localRotation = Quaternion.Euler(v.HullRecoilPitchDeg, 0f, v.HullRecoilRollDeg);
                }
                if (v.EngineOnFire && v.FireVisual != null)
                {
                    Light fl = v.FireLight;
                    if (fl != null) fl.intensity = 2.0f + Mathf.Sin(now * 16f + i) * 0.55f;
                }

                // Dynamic wheel/track dust kicked up while driving + soot darkening when damaged
                if (!IsHeadless && !v.IsDestroyed && Math.Abs(v.CurrentSpeedMps) > 1.35f && now >= v.NextWheelDustAt && ShotEffects.Instance != null)
                {
                    v.NextWheelDustAt = now + 0.085f;
                    bool wet = DynamicWeatherAndAcousticsSystem.Instance != null && DynamicWeatherAndAcousticsSystem.Instance.CurrentWeather == WeatherMode.Rain;
                    Color dustTone = wet ? new Color(0.28f, 0.25f, 0.21f, 0.55f) : new Color(0.56f, 0.51f, 0.43f, 0.52f);
                    Vector3 right = v.transform.right * (v.HullCollider != null ? v.HullCollider.size.x * 0.44f : 1.3f);
                    Vector3 rear = -v.transform.forward * (v.HullCollider != null ? v.HullCollider.size.z * 0.36f : 1.8f);
                    Vector3 vel = (-v.transform.forward * (v.CurrentSpeedMps * 0.25f) + Vector3.up * 0.85f);
                    float sz = Mathf.Clamp(Mathf.Abs(v.CurrentSpeedMps) * 0.08f, 0.40f, 1.05f);
                    ShotEffects.Instance.WheelDust(v.transform.position + rear - right + Vector3.up * 0.25f, vel, sz, dustTone);
                    ShotEffects.Instance.WheelDust(v.transform.position + rear + right + Vector3.up * 0.25f, vel, sz, dustTone);
                }
                if (!IsHeadless && !v.IsDestroyed && v.HullRenderers != null && v.Spec.MaxHp > 1f && sootMpb != null)
                {
                    float hpFrac = Mathf.Clamp01(v.CurrentHp / v.Spec.MaxHp);
                    float soot = hpFrac < 0.60f ? Mathf.Clamp01((0.60f - hpFrac) / 0.60f) * 0.45f : 0f;
                    if (Mathf.Abs(soot - v.LastSootApplied) > 0.04f)
                    {
                        v.LastSootApplied = soot;
                        float mul = 1f - soot;
                        Color tint = new Color(mul, mul * 0.96f, mul * 0.92f, 1f);
                        sootMpb.Clear();
                        sootMpb.SetColor(PropVehColor, tint);
                        for (int r = 0; r < v.HullRenderers.Length; r++)
                        {
                            if (v.HullRenderers[r] != null) v.HullRenderers[r].SetPropertyBlock(sootMpb);
                        }
                    }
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
