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
    /// Runtime Parachute Supply Airdrop System ([Alt+Z] / [O]):
    /// - Marks landing zone with tactical smoke, drops a 3D parachute crate from 52m altitude
    ///   drifting with live wind (AdvancedWeaponRealismSystem.CurrentWind)
    /// - Detaches canopy on touchdown &amp; activates green beacon; press [E] within 3.2m for full
    ///   tactical resupply (magazines, ATGM missiles, stamina &amp; ATLS medical stabilization)
    /// </summary>
    public sealed class AirdropSupplySystem : MonoBehaviour
    {
        public static AirdropSupplySystem Instance { get; private set; }

        private sealed class ActiveAirdrop
        {
            public GameObject Root;
            public GameObject Canopy;
            public Light BeaconLight;
            public Vector3 Pos;
            public float GroundY;
            public float SpawnedAt;
            public AirdropPhase Phase;
            public int UsesLeft;
        }

        private const int MaxCrates = 3;
        private readonly List<ActiveAirdrop> crates = new List<ActiveAirdrop>(MaxCrates);
        private float nextCallAllowedAt;

        private Mesh meshCube;
        private Mesh meshSphere;
        private Material matCrate;
        private Material matCanopy;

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
            if (meshCube != null) { Destroy(meshCube); meshCube = null; }
            if (meshSphere != null) { Destroy(meshSphere); meshSphere = null; }
            if (matCrate != null) { Destroy(matCrate); matCrate = null; }
            if (matCanopy != null) { Destroy(matCanopy); matCanopy = null; }
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            for (int i = crates.Count - 1; i >= 0; i--)
            {
                if (crates[i].Root != null) Destroy(crates[i].Root);
            }
            crates.Clear();
            nextCallAllowedAt = 0f;
        }

        public int GetActiveDropPositions(Vector3[] buffer)
        {
            if (buffer == null) return 0;
            int n = 0;
            for (int i = 0; i < crates.Count && n < buffer.Length; i++)
            {
                if (crates[i].Root != null && crates[i].Phase != AirdropPhase.Depleted)
                    buffer[n++] = crates[i].Pos;
            }
            return n;
        }

        private void EnsureAssets()
        {
            if (meshCube != null) return;
            GameObject c = GameObject.CreatePrimitive(PrimitiveType.Cube);
            meshCube = Instantiate(c.GetComponent<MeshFilter>().sharedMesh);
            meshCube.hideFlags = HideFlags.HideAndDontSave;
            Destroy(c);

            GameObject s = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            meshSphere = Instantiate(s.GetComponent<MeshFilter>().sharedMesh);
            meshSphere.hideFlags = HideFlags.HideAndDontSave;
            Destroy(s);

            Shader sh = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            if (sh != null)
            {
                matCrate = new Material(sh) { name = "DW_AirdropCrate", color = new Color(0.24f, 0.34f, 0.22f), hideFlags = HideFlags.HideAndDontSave };
                if (matCrate.HasProperty("_Metallic")) matCrate.SetFloat("_Metallic", 0.10f);
                if (matCrate.HasProperty("_Glossiness")) matCrate.SetFloat("_Glossiness", 0.16f);

                matCanopy = new Material(sh) { name = "DW_AirdropCanopy", color = new Color(0.86f, 0.84f, 0.74f), hideFlags = HideFlags.HideAndDontSave };
                if (matCanopy.HasProperty("_Metallic")) matCanopy.SetFloat("_Metallic", 0.0f);
                if (matCanopy.HasProperty("_Glossiness")) matCanopy.SetFloat("_Glossiness", 0.06f);
            }
        }

        public bool CallSupplyAirdropAhead()
        {
            if (TestLabConfig.IsHeadless) return false;
            float now = Time.time;
            if (now < nextCallAllowedAt)
            {
                float rem = nextCallAllowedAt - now;
                CombatImmersionSystem.Instance?.PushRadioSitrep($"Сброс снабжения перезаряжается: {rem:0} с");
                return false;
            }

            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return false;

            Vector3 lz = cam.transform.position + cam.transform.forward * 16f;
            if (Physics.Raycast(cam.transform.position + cam.transform.forward * 1.2f, cam.transform.forward, out RaycastHit hit, 85f, ~((1 << 2) | (1 << 8))))
            {
                lz = hit.point;
            }
            else if (Physics.Raycast(lz + Vector3.up * 20f, Vector3.down, out RaycastHit gh, 60f, ~((1 << 2) | (1 << 8))))
            {
                lz = gh.point;
            }

            if (crates.Count >= MaxCrates)
            {
                if (crates[0].Root != null) Destroy(crates[0].Root);
                crates.RemoveAt(0);
            }

            EnsureAssets();
            nextCallAllowedAt = now + AirdropSupplyModel.CooldownSec;
            SmokeConcealmentSystem.Instance?.SpawnCustomSmokeCloud(lz, 3.8f, 14f);

            float wx = AdvancedWeaponRealismSystem.Instance != null ? AdvancedWeaponRealismSystem.Instance.CurrentWind.WindX : 0f;
            float wz = AdvancedWeaponRealismSystem.Instance != null ? AdvancedWeaponRealismSystem.Instance.CurrentWind.WindZ : 0f;
            if (float.IsNaN(wx) || float.IsInfinity(wx)) wx = 0f;
            if (float.IsNaN(wz) || float.IsInfinity(wz)) wz = 0f;
            Vector3 spawnPos = new Vector3(lz.x, lz.y + AirdropSupplyModel.DropAltitudeMeters, lz.z);
            SimVec3 predLanding = AirdropSupplyModel.PredictLandingPoint(new SimVec3(spawnPos.x, spawnPos.y, spawnPos.z), lz.y, wx, wz, out _, out _);
            Vector3 predPos = new Vector3(predLanding.X, predLanding.Y, predLanding.Z);
            float nearestEnemyDistSq = 999f * 999f;
            int pTeam = BattleDirector.Instance != null && BattleDirector.Instance.Possessed != null ? (int)BattleDirector.Instance.Possessed.Team : 0;
            var brains = CombatBrain.All;
            for (int i = 0; i < brains.Count; i++)
            {
                CombatBrain b = brains[i];
                if (b == null || !b.Alive || b.Team == pTeam || b.Body == null || b.Body.Body == null || b.Body.Body.Pelvis == null || b.Body.Body.Pelvis.Body == null) continue;
                float dSq = (b.Body.Body.Pelvis.Body.position - predPos).sqrMagnitude;
                if (dSq < nearestEnemyDistSq) nearestEnemyDistSq = dSq;
            }
            float nearestEnemyDist = (nearestEnemyDistSq >= 0f && nearestEnemyDistSq < 999f * 999f && !float.IsNaN(nearestEnemyDistSq) && !float.IsInfinity(nearestEnemyDistSq))
                ? Mathf.Sqrt(nearestEnemyDistSq)
                : 999f;
            var lzSafety = AirdropSupplyModel.EvaluateLandingZoneSafety(new SimVec3(spawnPos.x, spawnPos.y, spawnPos.z), lz.y, wx, wz, false, false, nearestEnemyDist);
            var root = new GameObject("DW_SupplyAirdrop");
            root.transform.position = spawnPos;

            var crateBody = new GameObject("Crate");
            crateBody.transform.SetParent(root.transform, false);
            crateBody.transform.localScale = new Vector3(1.15f, 0.85f, 0.95f);
            crateBody.AddComponent<MeshFilter>().sharedMesh = meshCube;
            crateBody.AddComponent<MeshRenderer>().sharedMaterial = matCrate;

            var canopy = new GameObject("ParachuteCanopy");
            canopy.transform.SetParent(root.transform, false);
            canopy.transform.localPosition = new Vector3(0f, 3.4f, 0f);
            canopy.transform.localScale = new Vector3(3.6f, 1.3f, 3.6f);
            canopy.AddComponent<MeshFilter>().sharedMesh = meshSphere;
            canopy.AddComponent<MeshRenderer>().sharedMaterial = matCanopy;

            var beacon = root.AddComponent<Light>();
            beacon.type = LightType.Point;
            beacon.color = new Color(0.25f, 1f, 0.42f);
            beacon.range = 7.5f;
            beacon.intensity = 1.6f;

            crates.Add(new ActiveAirdrop
            {
                Root = root,
                Canopy = canopy,
                BeaconLight = beacon,
                Pos = spawnPos,
                GroundY = lz.y,
                SpawnedAt = now,
                Phase = AirdropPhase.Descending,
                UsesLeft = AirdropSupplyModel.UsesPerCrate
            });

            CombatImmersionSystem.Instance?.PushRadioSitrep(!lzSafety.IsSafeToDrop ? $"Сброс снабжения! ВНИМАНИЕ: враг рядом с зоной приземления ({nearestEnemyDist:0} м) — [E] у ящика" : (lzSafety.Status == AirdropLandingZoneStatus.MarginalWindDrift ? $"Сброс снабжения! Снос ветром ~{lzSafety.TotalDriftMeters:0} м — [E] у ящика" : "Запрошен парашютный сброс снабжения! Зона отмечена дымом — [E] у ящика"));
            return true;
        }

        private void Update()
        {
            if (TestLabConfig.IsHeadless) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            float now = Time.time;

            if (!GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing)
            {
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (alt && Input.GetKeyDown(KeyCode.Z))
                {
                    CallSupplyAirdropAhead();
                }
            }

            float windX = 0f;
            float windZ = 0f;
            if (AdvancedWeaponRealismSystem.Instance != null)
            {
                windX = AdvancedWeaponRealismSystem.Instance.CurrentWind.WindX;
                windZ = AdvancedWeaponRealismSystem.Instance.CurrentWind.WindZ;
            }

            for (int i = crates.Count - 1; i >= 0; i--)
            {
                ActiveAirdrop c = crates[i];
                if (c.Root == null) { crates.RemoveAt(i); continue; }

                if (c.Phase == AirdropPhase.Descending)
                {
                    var step = AirdropSupplyModel.StepParachuteDescent(
                        new SimVec3(c.Pos.x, c.Pos.y, c.Pos.z),
                        c.GroundY,
                        windX,
                        windZ,
                        now - c.SpawnedAt,
                        dt);
                    c.Pos = new Vector3(step.Position.X, step.Position.Y, step.Position.Z);
                    c.Root.transform.position = c.Pos;
                    c.Root.transform.rotation = Quaternion.Euler(step.SwayPitchDeg, 0f, step.SwayRollDeg);

                    if (step.JustLanded)
                    {
                        c.Phase = AirdropPhase.Landed;
                        if (c.Canopy != null)
                        {
                            Destroy(c.Canopy);
                            c.Canopy = null;
                        }
                        CombatImmersionSystem.Instance?.PushRadioSitrep($"Груз снабжения приземлился! Подойдите и нажмите [{DummyWarMod.Weapons.WeaponDropPickupSystem.GetEffectivePickupKeyLabel()}] для пополнения");
                    }
                }
                else if (c.Phase == AirdropPhase.Landed && c.BeaconLight != null)
                {
                    c.BeaconLight.intensity = 1.2f + Mathf.Abs(Mathf.Sin(now * 3.5f)) * 1.4f;
                }
            }

            // Player resupply interaction with landed crates (uses safe Pickup key — never Lean E/Q)
            KeyCode interactKey = DummyWarMod.Weapons.WeaponDropPickupSystem.GetEffectivePickupKey();
            bool interactPressed = interactKey != KeyCode.None
                && Input.GetKeyDown(interactKey)
                && PickupKeybindModel.ShouldTriggerPickup(
                    (int)interactKey,
                    (int)Keys.Of(Keys.Act.LeanLeft),
                    (int)Keys.Of(Keys.Act.LeanRight),
                    (int)interactKey);
            if (!GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing && interactPressed)
            {
                TryResupplyPlayerFromNearestCrate();
            }
        }

        private void TryResupplyPlayerFromNearestCrate()
        {
            BattleDirector dir = BattleDirector.Instance;
            ArenaTarget player = dir != null && dir.Possessed != null ? dir.Possessed.Body : null;
            if (player == null || player.DeadFor > 0f || player.Body == null || player.Body.Pelvis == null || player.Body.Pelvis.Body == null) return;

            Vector3 pPos = player.Body.Pelvis.Body.position;
            for (int i = 0; i < crates.Count; i++)
            {
                ActiveAirdrop c = crates[i];
                if (c.Root == null || c.Phase != AirdropPhase.Landed || c.UsesLeft <= 0) continue;
                float interactR = AirdropSupplyModel.InteractRadiusM;
                if ((pPos - c.Pos).sqrMagnitude > interactR * interactR) continue;

                c.UsesLeft--;
                int curSpare = player.Rifle != null && player.Rifle.Spare != null ? player.Rifle.Spare.Count : 0;
                int curAtgm = AtgmSystem.Instance != null ? AtgmSystem.Instance.MissilesRemaining : 3;
                var outcome = AirdropSupplyModel.ComputeResupply(curSpare, 6, curAtgm, 3, true);

                if (player.Rifle != null && player.Rifle.Spare != null && player.Rifle.Def != null)
                {
                    int magSize = Mathf.Max(8, player.Rifle.Def.Magazine);
                    for (int m = 0; m < outcome.MagazinesAdded; m++)
                        player.Rifle.Spare.Add(magSize);
                    for (int m = 0; m < player.Rifle.Spare.Count; m++)
                        player.Rifle.Spare[m] = magSize;
                }
                AtgmSystem.Instance?.RestockMissiles();
                UnderbarrelLauncherSystem.Instance?.RestockRounds();
                BallisticShieldSystem.Instance?.ClearAll();
                CombatStaminaSystem.Instance?.ClearAll();
                NightVisionSystem.Instance?.ClearAll();
                DeepPhysiologyRuntime.Instance?.HealTarget(player);

                CombatImmersionSystem.Instance?.PushRadioSitrep(
                    $"Снабжение получено: +{outcome.MagazinesAdded} маг., ПТРК=3, медстабилизация (осталось наборов: {c.UsesLeft})");

                if (c.UsesLeft <= 0)
                {
                    c.Phase = AirdropPhase.Depleted;
                    if (c.BeaconLight != null) c.BeaconLight.enabled = false;
                }
                return;
            }
        }
    }
}
