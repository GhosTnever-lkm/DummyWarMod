using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Maps;
using DummyWarMod.Missions;
using DummyWarMod.Simulation;
using DummyWarMod.TestLab;
using DummyWarMod.UI;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Runtime manager for the player's custom Operator Loadout:
    /// - Persists 5 preset slots to `BepInEx/config/DummyWarMod_Operator.cfg`.
    /// - Spawns and immediately possesses the player's customized operator in any battle/sandbox (`[F10]` or UI button).
    /// - Applies uniform camo tint, armor tier HP, primary + sidearm weapons, full Gunsmith attachments,
    ///   weapon finish coating, grenades, and tactical gear (ballistic shield, NVG/GP-25/FPV/ATGM readiness).
    /// </summary>
    public sealed class OperatorLoadoutSystem : MonoBehaviour
    {
        public static OperatorLoadoutSystem Instance { get; private set; }

        private static readonly Color[] CamoTints =
        {
            new Color(0.86f, 0.84f, 0.72f), // 0: Multicam OCP
            new Color(0.58f, 0.70f, 0.54f), // 1: EMR Digital Forest
            new Color(0.28f, 0.30f, 0.34f), // 2: Black Spetsnaz
            new Color(0.92f, 0.82f, 0.64f), // 3: Desert Coyote
            new Color(0.94f, 0.96f, 0.98f), // 4: Arctic White
            new Color(0.56f, 0.64f, 0.46f), // 5: Olive Tactical
            new Color(0.36f, 0.42f, 0.32f), // 6: Ranger Green
            new Color(0.46f, 0.48f, 0.50f)  // 7: Urban Grey
        };

        private static readonly Color[] WeaponFinishTints =
        {
            Color.white,                    // 0: Factory
            new Color(0.22f, 0.23f, 0.26f), // 1: Matte Black
            new Color(0.76f, 0.65f, 0.48f), // 2: FDE Desert
            new Color(0.45f, 0.52f, 0.38f), // 3: Tactical Olive
            new Color(0.36f, 0.44f, 0.34f), // 4: Forest Camo
            new Color(0.88f, 0.90f, 0.92f)  // 5: Arctic White
        };

        private const int CamoTexSize = 64;
        private static readonly Texture2D[] camoTextureCache = new Texture2D[8];

        private readonly List<Material> ownedMaterials = new List<Material>(16);
        private string configPath;
        private OperatorPresetStoreData store;
        private CombatBrain lastSpawnedOperator;
        private bool pendingAutoSpawn;
        private float autoSpawnAt;
        private readonly FiringRangeSession firingRange = new FiringRangeSession();
        private float firingRangeSetupAt;

        public OperatorPresetStoreData Store
        {
            get
            {
                if (store == null)
                {
                    store = new OperatorPresetStoreData();
                    store.EnsureSlots();
                }
                return store;
            }
        }

        public OperatorProfile ActiveProfile => Store.ActiveProfile;

        public static Color GetCamoPreviewColor(int idx)
        {
            if (idx < 0 || idx >= CamoTints.Length) return CamoTints[0];
            return CamoTints[idx];
        }

        public static Texture2D GetCamoTexture(int idx)
        {
            if (idx < 0 || idx >= camoTextureCache.Length) idx = 0;
            Texture2D tex = camoTextureCache[idx];
            if (tex == null) { tex = BuildCamoTexture64(idx); camoTextureCache[idx] = tex; }
            return tex;
        }

        public static void ClearCamoCache()
        {
            for (int i = 0; i < camoTextureCache.Length; i++)
                if (camoTextureCache[i] != null) { Destroy(camoTextureCache[i]); camoTextureCache[i] = null; }
        }

        private static uint Hash2D(int x, int y, int seed)
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }

        private static float TileValueNoise(int x, int y, int period, int seed)
        {
            int px = x / period, py = y / period;
            int cells = CamoTexSize / period;
            if (cells < 1) cells = 1;
            int x0 = px % cells, y0 = py % cells, x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells;
            float fx = (x - px * period) / (float)period, fy = (y - py * period) / (float)period;
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
            float v00 = (Hash2D(x0, y0, seed) & 0xFFFFu) / 65535f;
            float v10 = (Hash2D(x1, y0, seed) & 0xFFFFu) / 65535f;
            float v01 = (Hash2D(x0, y1, seed) & 0xFFFFu) / 65535f;
            float v11 = (Hash2D(x1, y1, seed) & 0xFFFFu) / 65535f;
            float top = v00 + (v10 - v00) * fx, bot = v01 + (v11 - v01) * fx;
            return top + (bot - top) * fy;
        }

        private static Color ClampColor(Color c) => new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), 1f);

        private static Texture2D BuildCamoTexture64(int camoIndex)
        {
            Color baseCol = GetCamoPreviewColor(camoIndex);
            Color32[] pixels = new Color32[CamoTexSize * CamoTexSize];
            Color cA, cB, cC, cD;
            switch (camoIndex)
            {
                case 0: cA = new Color(0.62f, 0.56f, 0.39f); cB = new Color(0.42f, 0.45f, 0.28f); cC = new Color(0.31f, 0.24f, 0.16f); cD = ClampColor(baseCol * 1.06f); break;
                case 1: cA = new Color(0.20f, 0.29f, 0.18f); cB = new Color(0.36f, 0.46f, 0.29f); cC = new Color(0.14f, 0.19f, 0.12f); cD = ClampColor(baseCol * 0.96f); break;
                case 2: cA = new Color(0.16f, 0.18f, 0.21f); cB = new Color(0.22f, 0.24f, 0.28f); cC = new Color(0.11f, 0.12f, 0.14f); cD = ClampColor(baseCol * 1.12f); break;
                case 3: cA = new Color(0.76f, 0.63f, 0.44f); cB = new Color(0.58f, 0.45f, 0.30f); cC = new Color(0.84f, 0.74f, 0.56f); cD = ClampColor(baseCol); break;
                case 4: cA = new Color(0.78f, 0.83f, 0.88f); cB = new Color(0.56f, 0.62f, 0.68f); cC = new Color(0.95f, 0.97f, 0.99f); cD = ClampColor(baseCol); break;
                case 6: cA = new Color(0.28f, 0.34f, 0.25f); cB = new Color(0.22f, 0.27f, 0.20f); cC = new Color(0.36f, 0.42f, 0.31f); cD = ClampColor(baseCol); break;
                case 7: cA = new Color(0.34f, 0.36f, 0.39f); cB = new Color(0.25f, 0.27f, 0.30f); cC = new Color(0.50f, 0.52f, 0.55f); cD = ClampColor(baseCol); break;
                default: cA = new Color(0.38f, 0.45f, 0.30f); cB = new Color(0.28f, 0.34f, 0.22f); cC = new Color(0.49f, 0.56f, 0.39f); cD = ClampColor(baseCol); break;
            }
            int seed = 17 + camoIndex * 97;
            for (int y = 0; y < CamoTexSize; y++)
            {
                for (int x = 0; x < CamoTexSize; x++)
                {
                    Color col;
                    if (camoIndex == 1)
                    {
                        float nv = ((Hash2D(x >> 2, y >> 2, seed) & 0xFFu) / 255f) * 0.62f + ((Hash2D(x >> 1, y >> 1, seed + 13) & 0xFFu) / 255f) * 0.38f;
                        col = nv < 0.24f ? cC : (nv < 0.52f ? cA : (nv < 0.78f ? cB : cD));
                    }
                    else if (camoIndex == 2)
                    {
                        float nv = TileValueNoise(x, y, 16, seed) * 0.65f + TileValueNoise(x, y, 8, seed + 7) * 0.35f;
                        col = nv < 0.34f ? cC : (nv < 0.66f ? cA : (nv < 0.86f ? cB : cD));
                        if ((x & 7) == 0 || (y & 7) == 0) col *= 1.09f;
                    }
                    else if (camoIndex == 5)
                    {
                        float nv = TileValueNoise(x, y, 16, seed) * 0.6f + TileValueNoise(x, y, 8, seed + 5) * 0.4f;
                        col = nv < 0.35f ? cB : (nv < 0.72f ? cA : cC);
                        float tw = (((x + y) & 3) == 0) ? 0.94f : 1.03f;
                        col = new Color(col.r * tw, col.g * tw, col.b * tw, 1f);
                    }
                    else
                    {
                        float bl = TileValueNoise(x, y, 16, seed) * 0.52f + TileValueNoise(x, y, 8, seed + 19) * 0.33f + TileValueNoise(x, y, 4, seed + 37) * 0.15f;
                        col = bl < 0.28f ? cC : (bl < 0.52f ? cB : (bl < 0.76f ? cA : cD));
                    }
                    float gr = 0.96f + (((x * 3 + y * 5) & 3) * 0.025f);
                    pixels[y * CamoTexSize + x] = ClampColor(new Color(col.r * gr, col.g * gr, col.b * gr, 1f));
                }
            }
            Texture2D tex = new Texture2D(CamoTexSize, CamoTexSize, TextureFormat.RGBA32, true)
            {
                name = "OpCamo64_" + camoIndex,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Repeat,
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixels32(pixels);
            tex.Apply(true, false);
            return tex;
        }

        public static Color GetWeaponFinishColor(int idx)
        {
            if (idx < 0 || idx >= WeaponFinishTints.Length) return WeaponFinishTints[0];
            return WeaponFinishTints[idx];
        }

        public void InitializeStore(string configDir)
        {
            if (string.IsNullOrEmpty(configDir)) return;
            // Visual QA can open and close the editor (which saves its current profile).
            // Keep those writes away from the player's actual loadout.
            configPath = Path.Combine(configDir, TestLabConfig.AutoRunEnabled
                ? "DummyWarMod_Operator.testlab.cfg" : "DummyWarMod_Operator.cfg");
            Load();
        }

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
            CleanupOwnedMaterials();
            ClearCamoCache();
            if (Instance == this)
            {
                firingRange.Reset(ref PlayerSandboxController.InfiniteAmmoEnabled, ref PlayerSandboxController.DisableBotAI);
                Instance = null;
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single) return;
            bool setupRange = firingRange.ReplaceScene(scene.name == "CombatZone",
                ref PlayerSandboxController.InfiniteAmmoEnabled, ref PlayerSandboxController.DisableBotAI);
            firingRangeSetupAt = 0f;
            CleanupOwnedMaterials();
            ClearCamoCache();
            lastSpawnedOperator = null;
            pendingAutoSpawn = false;

            if (TestLabConfig.AutoRunEnabled) return;
            if (setupRange)
            {
                firingRangeSetupAt = Time.unscaledTime + 1.5f;
                return;
            }
            if (ActiveProfile != null && ActiveProfile.AutoSpawnOnBattleStart && !IsMainMenuScene(scene.name))
            {
                pendingAutoSpawn = true;
                autoSpawnAt = Time.unscaledTime + 1.6f;
            }
        }

        private static bool IsMainMenuScene(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            return name.IndexOf("menu", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void CleanupOwnedMaterials()
        {
            for (int i = 0; i < ownedMaterials.Count; i++)
            {
                if (ownedMaterials[i] != null) Destroy(ownedMaterials[i]);
            }
            ownedMaterials.Clear();
        }

        public void Load()
        {
            try
            {
                if (!string.IsNullOrEmpty(configPath) && File.Exists(configPath))
                {
                    string txt = File.ReadAllText(configPath, Encoding.UTF8);
                    store = OperatorLoadoutModel.DeserializeStore(txt);
                    Plugin.Log?.LogInfo($"[Operator] Loaded operator profile '{store.ActiveProfile.Callsign}' (slot {store.ActiveSlot + 1}).");
                    return;
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("OperatorLoadoutSystem.Load", ex);
            }

            store = new OperatorPresetStoreData();
            store.EnsureSlots();
        }

        internal static void FitProfile(OperatorProfile profile, WeaponDef weapon)
        {
            if (profile == null || weapon == null || !string.Equals(weapon.Id, profile.PrimaryWeaponId, StringComparison.OrdinalIgnoreCase)) return;
            var cfg = new WeaponAttachmentConfig
            {
                Optic = profile.Optic, Muzzle = profile.Muzzle, Grip = profile.Grip,
                Barrel = profile.Barrel, Stock = profile.Stock, Handguard = profile.Handguard,
                MagAmmo = profile.MagAmmo, Accessory = profile.Accessory,
                Underbarrel = profile.HasUnderbarrelGp25
            };
            cfg.FitTo(weapon);
            profile.Optic = cfg.Optic; profile.Muzzle = cfg.Muzzle; profile.Grip = cfg.Grip;
            profile.Barrel = cfg.Barrel; profile.Stock = cfg.Stock; profile.Handguard = cfg.Handguard;
            profile.MagAmmo = cfg.MagAmmo; profile.Accessory = cfg.Accessory;
            profile.HasUnderbarrelGp25 = cfg.Underbarrel;
        }

        public void Save()
        {
            try
            {
                Store.EnsureSlots();
                FitProfile(ActiveProfile, FindWeaponDef(ActiveProfile.PrimaryWeaponId));
                if (string.IsNullOrEmpty(configPath)) return;
                string dir = Path.GetDirectoryName(configPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(configPath, OperatorLoadoutModel.SerializeStore(Store), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("OperatorLoadoutSystem.Save", ex);
            }
        }

        public void SelectSlot(int slotIndex)
        {
            Store.EnsureSlots();
            if (slotIndex < 0 || slotIndex >= OperatorLoadoutModel.PresetSlotCount) return;
            Store.ActiveSlot = slotIndex;
            Save();
        }

        public void ResetActiveSlotToDefault()
        {
            Store.EnsureSlots();
            var defaults = OperatorLoadoutModel.CreateDefaultPresets();
            int idx = Store.ActiveSlot;
            if (idx >= 0 && idx < defaults.Length)
            {
                Store.Slots[idx] = defaults[idx];
                Save();
            }
        }

        private void Update()
        {
            if (TestLabConfig.AutoRunEnabled) return;

            if (firingRangeSetupAt > 0f && Time.unscaledTime >= firingRangeSetupAt)
            {
                if (BattleDirector.Instance != null)
                {
                    firingRangeSetupAt = 0f;
                    if (TestRoomBuilder.ActiveArenaKind == PendingArenaKind.TrenchRedoubt)
                        SetupFiringRangeEntities();
                }
            }

            if (pendingAutoSpawn && Time.unscaledTime >= autoSpawnAt)
            {
                pendingAutoSpawn = false;
                if (BattleDirector.Instance != null && !GameMenu.Blocking && !OperatorLoadoutUI.IsOpen)
                {
                    SpawnAndPossessOperator();
                }
            }

            if (GameMenu.Blocking || ModUI.IsAnyWindowOpen || SandboxEditor.Typing || OperatorLoadoutUI.IsOpen) return;

            if (Input.GetKeyDown(KeyCode.F10))
            {
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (shift)
                {
                    OperatorLoadoutUI.Toggle();
                }
                else
                {
                    SpawnAndPossessOperator();
                }
            }
        }

        public static CombatBrain.Role MapRole(int roleIndex)
        {
            switch (roleIndex)
            {
                case 1: return CombatBrain.Role.Sniper;
                case 2: return CombatBrain.Role.Gunner;
                case 3: return CombatBrain.Role.Medic;
                case 4: return CombatBrain.Role.Commander;
                case 5: return CombatBrain.Role.Grenadier;
                case 6: return CombatBrain.Role.Operator;
                default: return CombatBrain.Role.Rifleman;
            }
        }

        /// <summary>
        /// 1-click Arena Breakout-style Firing Range: launches empty daytime sandbox,
        /// enables infinite ammo + passive target dummies at 12m / 25m / 45m, and spawns the custom operator.
        /// </summary>
        public void LaunchFiringRange()
        {
            if (LoadingScreen.Busy || TestLabConfig.AutoRunEnabled) return;
            Save();
            MissionDirector.LaunchEmptySandbox(MissionMapKind.TrenchRedoubt, lighting: 0);
            // Launch schedules an asynchronous Single load. Arm only after it succeeds.
            firingRange.Request();
            firingRangeSetupAt = 0f;
        }

        private void SetupFiringRangeEntities()
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null) return;

            CombatBrain op = SpawnAndPossessOperator();
            if (op == null) return;

            Vector3 origin = TacticalCombatManager.SafePos(op);
            Vector3 fwd = op.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;

            int enemyTeam = op.Team == 0 ? 1 : 0;
            float[] distances = { 12f, 25f, 45f };
            float[] lateral = { -1.8f, 0f, 2.2f };
            float[] targetHps = { 100f, 145f, 210f };
            string[] targetNames = { "Мишень 12м (Лёгкая)", "Мишень 25м (Броня)", "Мишень 45м (Тяжёлая)" };

            for (int i = 0; i < distances.Length; i++)
            {
                Vector3 desired = origin + fwd * distances[i] + right * lateral[i];
                Vector3 pos = desired;
                if (NavMesh.SamplePosition(desired, out NavMeshHit hit, 6f, -1))
                    pos = hit.position;
                else if (Physics.Raycast(desired + Vector3.up * 20f, Vector3.down, out RaycastHit gh, 50f))
                    pos = gh.point;

                try
                {
                    CombatBrain dummy = dir.Spawn(enemyTeam, pos, CombatBrain.Role.Rifleman);
                    if (dummy != null)
                    {
                        dummy.gameObject.name = targetNames[i];
                        if (dummy.Body != null) dummy.Body.Health = targetHps[i];
                        dummy.transform.LookAt(new Vector3(origin.x, dummy.transform.position.y, origin.z));
                    }
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("OperatorLoadoutSystem.SpawnRangeTarget", ex);
                }
            }

            firingRange.Enter(ref PlayerSandboxController.InfiniteAmmoEnabled, ref PlayerSandboxController.DisableBotAI);
            PlayerSandboxController.SetDisableBotAI(true); // Clear orders for existing bots, including the new targets.
            dir.Notice?.Invoke("ТИР ГОТОВ: ∞ патроны · 3 мишени (12м / 25м / 45м) · [Shift+F10] вернуть редактор");
            Plugin.Log?.LogInfo("[Operator] Firing Range initialized with 3 stationary targets (12m/25m/45m).");
        }

        /// <summary>
        /// Spawns the player's customized operator near the camera / allied line and takes direct control.
        /// </summary>
        public CombatBrain SpawnAndPossessOperator()
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null)
            {
                Plugin.Log?.LogWarning("[Operator] Cannot spawn operator: BattleDirector.Instance is null (not in battle).");
                return null;
            }

            OperatorProfile p = ActiveProfile.Clone();
            Vector3 spawnPos = FindSafeOperatorSpawnPos(dir, p.Team);
            CombatBrain.Role role = MapRole(p.RoleIndex);

            CombatBrain brain = null;
            try
            {
                brain = dir.Spawn(p.Team, spawnPos, role);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("OperatorLoadoutSystem.Spawn", ex);
            }

            if (brain == null)
            {
                dir.Notice?.Invoke("Не удалось заспавнить своего бойца на этой карте.");
                return null;
            }

            ApplyToSoldier(brain, p);
            lastSpawnedOperator = brain;

            try
            {
                TacticalReflectionCache.DirectorPossess?.Invoke(dir, brain);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("OperatorLoadoutSystem.Possess", ex);
            }

            // Equip ballistic shield if enabled in profile
            if (p.HasRiotShield && BallisticShieldSystem.Instance != null && !BallisticShieldSystem.Instance.IsShieldDeployed)
            {
                try { BallisticShieldSystem.Instance.ToggleShield(); }
                catch (Exception ex) { ModDiagnostics.LogCaught("OperatorLoadoutSystem.EquipShield", ex); }
            }

            WeaponDef wDef = FindWeaponDef(p.PrimaryWeaponId);
            string wName = wDef != null ? wDef.Name : p.PrimaryWeaponId;
            dir.Notice?.Invoke($"Ваш боец «{p.Callsign}» в бою! ({wName} · {OperatorLoadoutModel.ArmorNamesRu[p.ArmorTier].Split('(')[0].Trim()})");
            Plugin.Log?.LogInfo($"[Operator] Spawned & possessed custom operator '{p.Callsign}' (Team={p.Team}, Role={role}, Weapon={p.PrimaryWeaponId}).");
            return brain;
        }

        /// <summary>
        /// Applies the active OperatorProfile to the currently possessed soldier (or spawns one if spectator).
        /// </summary>
        public bool ApplyToCurrentOrSpawn()
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null) return false;

            if (dir.Mode == BattleDirector.ViewMode.Possessed && dir.Possessed != null && dir.Possessed.Alive)
            {
                OperatorProfile p = ActiveProfile.Clone();
                ApplyToSoldier(dir.Possessed, p);
                dir.Notice?.Invoke($"Снаряжение «{p.Callsign}» применено к текущему бойцу!");
                return true;
            }
            return SpawnAndPossessOperator() != null;
        }

        public void ApplyToSoldier(CombatBrain brain, OperatorProfile p)
        {
            if (brain == null || p == null) return;
            p.Sanitize();

            try
            {
                brain.gameObject.name = p.Callsign;
                brain.Duty = MapRole(p.RoleIndex);
                brain.Grenades = p.GrenadeCount;
                brain.GrenadesIssued = Math.Max(brain.GrenadesIssued, p.GrenadeCount);

                // Armor Tier HP scaling
                OperatorStatSummary stats = OperatorLoadoutModel.EvaluateStats(p);
                if (brain.Body != null)
                {
                    brain.Body.Health = stats.EffectiveMaxHp;
                }

                // Uniform camo tint (non-destructive per-operator cloned material) + modular 3D gear
                ApplyUniformCamoTint(brain, p.CamoIndex);
                if (brain.Body != null && brain.Body.Body != null)
                {
                    RagdollBody rag = brain.Body.Body;
                    OperatorGearVisualBuilder.ClearExistingGear(brain.transform);
                    OperatorGearVisualBuilder.AttachGearToRig(
                        rag.Head != null ? rag.Head.transform : null,
                        rag.Chest != null ? rag.Chest.transform : null,
                        rag.Pelvis != null ? rag.Pelvis.transform : null,
                        p, ownedMaterials, isStudio: false);
                }

                // Primary weapon + Gunsmith attachments + finish
                WeaponDef primaryDef = FindWeaponDef(p.PrimaryWeaponId);
                CarriedRifle primary = brain.Primary != null ? brain.Primary : (brain.Body != null ? brain.Body.Rifle : null);
                if (primaryDef != null && primary != null)
                {
                    primary.SetWeapon(primaryDef);
                    primary.Rounds = primaryDef.Magazine;
                    primary.IssueMagazines();
                    SoldierLook look = brain.GetComponent<SoldierLook>();
                    if (look != null) look.FitMagazines(primary);

                    if (WeaponModSystem.Instance != null)
                    {
                        var cfg = new WeaponAttachmentConfig
                        {
                            WeaponId = primaryDef.Id,
                            Optic = p.Optic,
                            Muzzle = p.Muzzle,
                            Laser = p.Laser,
                            Flashlight = p.Flashlight,
                            Grip = p.Grip,
                            Underbarrel = p.HasUnderbarrelGp25,
                            MagAmmo = p.MagAmmo,
                            Barrel = p.Barrel,
                            Stock = p.Stock,
                            Handguard = p.Handguard,
                            Accessory = p.Accessory,
                            LaserOn = p.LaserOn,
                            FlashlightOn = p.FlashlightOn,
                            ThermalPalette = p.ThermalPalette
                        };
                        cfg.Sanitize();
                        WeaponModSystem.Instance.ApplyAttachments(primary, cfg, savePreset: false);
                    }

                    ApplyWeaponFinishTint(primary, p.WeaponFinishIndex);
                }

                // Sidearm weapon
                WeaponDef sideDef = FindWeaponDef(p.SidearmWeaponId);
                if (sideDef != null && brain.Sidearm != null)
                {
                    brain.Sidearm.SetWeapon(sideDef);
                    brain.Sidearm.Rounds = sideDef.Magazine;
                    brain.Sidearm.IssueMagazines();
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("OperatorLoadoutSystem.ApplyToSoldier", ex);
            }
        }

        private void ApplyUniformCamoTint(CombatBrain brain, int camoIndex)
        {
            if (brain == null || camoIndex < 0 || camoIndex >= CamoTints.Length) return;
            Color tint = CamoTints[camoIndex];
            Texture2D camoTex = GetCamoTexture(camoIndex);

            Renderer[] rends = brain.GetComponentsInChildren<Renderer>(true);
            var clonedByOrig = new Dictionary<Material, Material>(4);
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                bool changed = false;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material src = mats[m];
                    if (src == null) continue;
                    string n = src.name ?? "";
                    bool isClothOrGear = n.IndexOf("Clothing", StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("Uniform", StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("Helmet", StringComparison.OrdinalIgnoreCase) >= 0
                        || r.gameObject.name.IndexOf("UniformSkin", StringComparison.OrdinalIgnoreCase) >= 0
                        || r.gameObject.name.IndexOf("Helmet", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!isClothOrGear) continue;

                    if (!clonedByOrig.TryGetValue(src, out Material inst))
                    {
                        inst = new Material(src)
                        {
                            name = src.name + "_OpCamo",
                            hideFlags = HideFlags.HideAndDontSave
                        };
                        bool hasMainTex = camoTex != null && inst.HasProperty("_MainTex");
                        if (hasMainTex)
                        {
                            inst.mainTexture = camoTex;
                            inst.mainTextureScale = new Vector2(3f, 3f);
                        }
                        if (inst.HasProperty("_Color"))
                        {
                            inst.color = hasMainTex ? Color.white : tint;
                        }
                        clonedByOrig[src] = inst;
                        ownedMaterials.Add(inst);
                    }
                    mats[m] = inst;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        private void ApplyWeaponFinishTint(CarriedRifle rifle, int finishIndex)
        {
            if (rifle == null || finishIndex <= 0 || finishIndex >= WeaponFinishTints.Length) return;
            Color tint = WeaponFinishTints[finishIndex];

            Transform modules = rifle.transform.Find("ModAttachments");
            Renderer[] rends = rifle.GetComponentsInChildren<Renderer>(true);
            var clonedByOrig = new Dictionary<Material, Material>(4);
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                if (r == null) continue;
                // As in the studio, finish applies to the weapon, not glass, dots or add-on modules.
                if (modules != null && r.transform.IsChildOf(modules)) continue;
                string goName = r.gameObject.name ?? "";
                if (goName.IndexOf("Lens", StringComparison.OrdinalIgnoreCase) >= 0
                    || goName.IndexOf("Reticle", StringComparison.OrdinalIgnoreCase) >= 0
                    || goName.IndexOf("Tritium", StringComparison.OrdinalIgnoreCase) >= 0
                    || goName.IndexOf("Laser", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;

                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                bool changed = false;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material src = mats[m];
                    if (src == null || !src.HasProperty("_Color")) continue;
                    if (!clonedByOrig.TryGetValue(src, out Material inst))
                    {
                        inst = new Material(src)
                        {
                            name = src.name + "_OpFinish",
                            hideFlags = HideFlags.HideAndDontSave
                        };
                        Color orig = src.color;
                        inst.color = new Color(
                            Mathf.Lerp(orig.r, tint.r, 0.72f),
                            Mathf.Lerp(orig.g, tint.g, 0.72f),
                            Mathf.Lerp(orig.b, tint.b, 0.72f),
                            orig.a);
                        clonedByOrig[src] = inst;
                        ownedMaterials.Add(inst);
                    }
                    mats[m] = inst;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        public static WeaponDef FindWeaponDef(string weaponId)
        {
            if (string.IsNullOrEmpty(weaponId) || WeaponCatalog.All == null) return null;
            for (int i = 0; i < WeaponCatalog.All.Length; i++)
            {
                WeaponDef w = WeaponCatalog.All[i];
                if (w != null && string.Equals(w.Id, weaponId, StringComparison.OrdinalIgnoreCase))
                    return w;
            }
            return WeaponCatalog.All.Length > 0 ? WeaponCatalog.All[0] : null;
        }

        private static Vector3 FindSafeOperatorSpawnPos(BattleDirector dir, int team)
        {
            // 1. Prefer spawning cleanly near an alive teammate if any exist
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b != null && b.Alive && b.Team == team && b.Captive == CombatBrain.Captivity.None)
                {
                    Vector3 basePos = TacticalCombatManager.SafePos(b);
                    Vector3 candidate = basePos + new Vector3(1.8f, 0f, -1.4f);
                    if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 5f, -1))
                        return hit.position;
                    return basePos + Vector3.right * 1.5f;
                }
            }

            // 2. Otherwise spawn in front of the active camera on the NavMesh / ground
            Camera cam = dir != null && dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
            Vector3 desired = cam != null
                ? cam.transform.position + Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized * 6f
                : Vector3.zero;

            if (NavMesh.SamplePosition(desired, out NavMeshHit navHit, 12f, -1))
                return navHit.position;

            if (Physics.Raycast(desired + Vector3.up * 20f, Vector3.down, out RaycastHit groundHit, 60f))
                return groundHit.point;

            return new Vector3(desired.x, 0.2f, desired.z);
        }
    }
}
