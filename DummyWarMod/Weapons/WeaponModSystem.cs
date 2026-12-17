using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// Core weapon customization manager.
    /// Safely clones WeaponDef & RifleKit per customized CarriedRifle (never mutating WeaponCatalog!),
    /// computes exact local rail/muzzle/side/underbarrel mounts from RifleKit & receiver bounds,
    /// spawns 3D attachment models, updates PiP ScopeSight / Thermal / NVG / Laser / Flashlight,
    /// and restores 100% vanilla state when reset to Stock.
    /// </summary>
    [DefaultExecutionOrder(250)]
    public sealed class WeaponModSystem : MonoBehaviour
    {
        public static WeaponModSystem Instance { get; private set; }

        private sealed class RifleModState
        {
            public CarriedRifle Rifle;
            public WeaponDef OriginalDef;
            public RifleKit OriginalKit;
            public RifleKit ClonedKit;
            public WeaponAttachmentConfig Config;
            public GameObject AttachmentRoot;
            public readonly List<GameObject> HiddenStockPieces = new List<GameObject>();
            public Vector3 OriginalMagScale = Vector3.one;
            public bool MagScaled;
        }

        private static readonly string[] ThermalPaletteNames =
        {
            "WHITE-HOT (Белый горячий)",
            "BLACK-HOT (Чёрный горячий)",
            "IRON AMBER (Янтарный)"
        };

        private readonly Dictionary<int, RifleModState> states = new Dictionary<int, RifleModState>();
        private static readonly Dictionary<int, WeaponReliabilityState> reliabilityStates = new Dictionary<int, WeaponReliabilityState>();
        private static float lastJamClickSoundAt = -10f;
        private static int suppressReloadKeyFrame = -1;
        private readonly List<int> pruneIds = new List<int>(16);
        private float nextPruneAt = 10f;
        private CarriedRifle lastPossessedRifle;
        private Camera lastScopeCam;
        private ThermalScopeCameraHook cachedScopeHook;

        private static readonly FieldInfo fiDef = AccessTools.Field(typeof(CarriedRifle), "def");
        private static readonly FieldInfo fiKit = AccessTools.Field(typeof(CarriedRifle), "kit");
        private static readonly FieldInfo fiShapeKnown = AccessTools.Field(typeof(CarriedRifle), "shapeKnown");
        private static readonly FieldInfo fiScopeView = AccessTools.Field(typeof(ScopeSight), "view");
        private static readonly AccessTools.FieldRef<Camera> refScopeView = BindStaticFieldRef<Camera>(fiScopeView);

        private static AccessTools.FieldRef<T> BindStaticFieldRef<T>(FieldInfo fi)
        {
            if (fi == null) return null;
            try { return AccessTools.StaticFieldRefAccess<T>(fi); }
            catch (Exception ex) { ModDiagnostics.LogCaught("WeaponModSystem.BindScopeView", ex); return null; }
        }

        public bool HasMods(CarriedRifle rifle)
        {
            if (rifle == null) return false;
            return states.TryGetValue(rifle.GetInstanceID(), out var st) && st.Config != null && !st.Config.IsStock();
        }

        public void OnWeaponSwapped(CarriedRifle rifle)
        {
            if (rifle == null) return;
            int id = rifle.GetInstanceID();
            // Preserve existing mods on picked-up/switched weapons (SetWeapon already clears state on weapon replacement)
            if (states.TryGetValue(id, out RifleModState existing))
            {
                if (existing.Rifle == rifle && existing.Config != null && !existing.Config.IsStock())
                {
                    return;
                }
                ReleaseState(existing);
                states.Remove(id);
            }
            if (!rifle.Launcher && rifle.Def != null && ModConfig.AutoApplySavedAttachments.Value && WeaponLoadoutStore.HasSaved(rifle.Def.Id))
            {
                ApplyAttachments(rifle, WeaponLoadoutStore.GetOrDefault(rifle.Def.Id), savePreset: false);
            }
        }

        private static void ReleaseState(RifleModState st)
        {
            if (st == null) return;
            if (st.AttachmentRoot != null)
            {
                Destroy(st.AttachmentRoot);
                st.AttachmentRoot = null;
            }
            if (st.ClonedKit != null)
            {
                Destroy(st.ClonedKit);
                st.ClonedKit = null;
            }
            if (st.Rifle != null)
            {
                TacticalModules tm = st.Rifle.GetComponent<TacticalModules>();
                if (tm != null)
                {
                    tm.ClearModules();
                    Destroy(tm);
                }
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            foreach (var kv in states)
            {
                ReleaseState(kv.Value);
            }
            states.Clear();
            lastPossessedRifle = null;
            lastScopeCam = null;
            cachedScopeHook = null;
            if (Instance == this) Instance = null;
        }

        public void PruneDeadStates()
        {
            if (states.Count == 0) return;
            pruneIds.Clear();
            foreach (var kv in states)
            {
                if (kv.Value == null || kv.Value.Rifle == null)
                {
                    if (kv.Value != null && kv.Value.ClonedKit != null)
                    {
                        Destroy(kv.Value.ClonedKit);
                        kv.Value.ClonedKit = null;
                    }
                    pruneIds.Add(kv.Key);
                }
            }
            for (int i = 0; i < pruneIds.Count; i++) states.Remove(pruneIds[i]);
            pruneIds.Clear();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            lastScopeCam = null;
            cachedScopeHook = null;
            if (mode == LoadSceneMode.Single)
            {
                foreach (var kv in states)
                {
                    if (kv.Value != null && kv.Value.ClonedKit != null)
                    {
                        Destroy(kv.Value.ClonedKit);
                        kv.Value.ClonedKit = null;
                    }
                }
                states.Clear();
                reliabilityStates.Clear();
                lastPossessedRifle = null;
                return;
            }

            PruneDeadStates();
        }

        private void Update()
        {
            if (Time.unscaledTime >= nextPruneAt)
            {
                nextPruneAt = Time.unscaledTime + 10f;
                if (states.Count > 16) PruneDeadStates();
            }

            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
            {
                lastPossessedRifle = null;
                return;
            }

            CarriedRifle rifle = dir.Possessed.Body != null ? dir.Possessed.Body.Rifle : null;
            if (rifle != lastPossessedRifle)
            {
                lastPossessedRifle = rifle;
                if (rifle != null && !rifle.Launcher)
                {
                    if (states.TryGetValue(rifle.GetInstanceID(), out var existingSt) && existingSt.Config != null && !existingSt.Config.IsStock())
                    {
                        // If player took over or picked up an AI-equipped scoped rifle, lazily build PiP ScopeSight now!
                        if (rifle.Def != null && rifle.Def.Sight == SightKind.Scope && rifle.transform.Find("Optic") == null)
                        {
                            RebuildScopeSight(rifle);
                        }
                    }
                    else if (ModConfig.AutoApplySavedAttachments.Value)
                    {
                        string baseId = GetBaseWeaponId(rifle);
                        if (WeaponLoadoutStore.HasSaved(baseId) && !states.ContainsKey(rifle.GetInstanceID()))
                        {
                            ApplyAttachments(rifle, WeaponLoadoutStore.GetOrDefault(baseId), savePreset: false);
                        }
                    }
                }
            }

            // Hotkeys (only when not typing / paused / menu open / autopilot locked)
            if (!GameMenu.Blocking && !SandboxEditor.Editing && !SandboxEditor.Typing && !TreatmentScreen.Active && !UI.ModUI.IsAnyWindowOpen
                && !Autopilot.AutopilotManager.IsActive && rifle != null && !rifle.Launcher)
            {
                if (Input.GetKeyDown(ModConfig.FlashlightKey.Value))
                {
                    ToggleFlashlight(rifle);
                }
                if (Input.GetKeyDown(ModConfig.LaserKey.Value))
                {
                    ToggleLaser(rifle);
                }
                if (Input.GetKeyDown(ModConfig.ThermalModeKey.Value))
                {
                    CycleThermalPalette(rifle);
                }
                if (rifle.ReloadProgress > 0.01f && IsWeaponJammed(rifle))
                {
                    TryClearJam(rifle, showNotice: false);
                }
            }
        }

        public static void NotifyWeaponDroppedToGround(CarriedRifle rifle)
        {
            if (rifle == null || rifle.Launcher) return;
            int id = rifle.GetInstanceID();
            if (reliabilityStates.Count >= 512 && !reliabilityStates.ContainsKey(id))
            {
                reliabilityStates.Clear();
            }
            reliabilityStates.TryGetValue(id, out WeaponReliabilityState st);
            WeaponReliabilityModel.OnDroppedToGround(ref st, 0.25f);
            reliabilityStates[id] = st;
        }

        public static void NotifyWeaponPickedUp(CarriedRifle rifle)
        {
            if (rifle == null || rifle.Launcher) return;
            int id = rifle.GetInstanceID();
            if (reliabilityStates.TryGetValue(id, out WeaponReliabilityState st))
            {
                WeaponReliabilityModel.OnPickedUp(ref st, Time.time);
                reliabilityStates[id] = st;
            }
        }

        public static bool IsWeaponJammed(CarriedRifle rifle)
        {
            if (rifle == null) return false;
            if (ModConfig.WeaponJamMode != null && ModConfig.WeaponJamMode.Value <= 0) return false;
            return reliabilityStates.TryGetValue(rifle.GetInstanceID(), out WeaponReliabilityState st) && st.IsJammed;
        }

        public static bool TryClearJam(CarriedRifle rifle, bool showNotice = false)
        {
            if (rifle == null) return false;
            int id = rifle.GetInstanceID();
            if (!reliabilityStates.TryGetValue(id, out WeaponReliabilityState st) || !st.IsJammed) return false;
            float grace = (ModConfig.WeaponJamMode != null && ModConfig.WeaponJamMode.Value >= 2)
                ? WeaponReliabilityModel.PostClearGraceRealismSec
                : WeaponReliabilityModel.PostClearGraceRareSec;
            bool cleared = WeaponReliabilityModel.ClearJam(ref st, reduceDirt: true, nowSec: Time.time, graceSec: grace);
            reliabilityStates[id] = st;
            if (cleared && showNotice)
            {
                BattleDirector.Instance?.Notice?.Invoke("Задержка оружия устранена");
            }
            return cleared;
        }

        public static string ActiveJamPromptText()
        {
            if (ModConfig.WeaponJamMode != null && ModConfig.WeaponJamMode.Value <= 0)
                return null;
            if (PlayerSandboxController.InfiniteAmmoEnabled)
                return null;
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
                return null;
            CarriedRifle r = dir.Possessed.Body != null ? dir.Possessed.Body.Rifle : null;
            if (r == null || !IsWeaponJammed(r)) return null;
            return $"[КЛИН ОРУЖИЯ!] Нажмите [{Keys.Label(Keys.Act.Reload)}] — устранить задержку";
        }

        private void LateUpdate()
        {
            UpdateThermalHook();
        }

        public string GetBaseWeaponId(CarriedRifle rifle)
        {
            if (rifle == null) return "";
            if (states.TryGetValue(rifle.GetInstanceID(), out var st) && st.OriginalDef != null)
                return st.OriginalDef.Id;
            return rifle.Def != null ? rifle.Def.Id : "";
        }

        public WeaponDef GetOriginalDef(CarriedRifle rifle)
        {
            if (rifle == null) return null;
            if (states.TryGetValue(rifle.GetInstanceID(), out var st) && st.OriginalDef != null)
                return st.OriginalDef;
            return rifle.Def;
        }

        public WeaponAttachmentConfig GetConfig(CarriedRifle rifle)
        {
            if (rifle == null) return new WeaponAttachmentConfig();
            if (states.TryGetValue(rifle.GetInstanceID(), out var st) && st.Config != null)
                return st.Config.Clone();
            return WeaponLoadoutStore.GetOrDefault(GetBaseWeaponId(rifle));
        }

        public void ToggleFlashlight(CarriedRifle rifle)
        {
            if (rifle == null) return;
            var tm = rifle.GetComponent<TacticalModules>();
            if (tm == null || tm.FlashlightKind == FlashlightType.None)
            {
                BattleDirector.Instance?.Notice?.Invoke($"Фонарик не установлен (нажмите {ModConfig.WorkbenchKey.Value})");
                return;
            }
            bool next = !tm.FlashlightEnabled;
            tm.SetFlashlight(next);
            if (states.TryGetValue(rifle.GetInstanceID(), out var st) && st.Config != null)
            {
                st.Config.FlashlightOn = next;
                WeaponLoadoutStore.SetAndSave(st.Config);
            }
            WeaponAudioManager.PlaySafetyClick(rifle.transform.position);
            BattleDirector.Instance?.Notice?.Invoke(next ? "Фонарик: ВКЛ" : "Фонарик: ВЫКЛ");
        }

        public void ToggleLaser(CarriedRifle rifle)
        {
            if (rifle == null) return;
            var tm = rifle.GetComponent<TacticalModules>();
            if (tm == null || tm.LaserKind == LaserType.None)
            {
                BattleDirector.Instance?.Notice?.Invoke($"Лазер не установлен (нажмите {ModConfig.WorkbenchKey.Value})");
                return;
            }
            bool next = !tm.LaserEnabled;
            tm.SetLaser(next);
            if (states.TryGetValue(rifle.GetInstanceID(), out var st) && st.Config != null)
            {
                st.Config.LaserOn = next;
                WeaponLoadoutStore.SetAndSave(st.Config);
            }
            WeaponAudioManager.PlaySafetyClick(rifle.transform.position);
            BattleDirector.Instance?.Notice?.Invoke(next ? "Лазер (ЛЦУ): ВКЛ" : "Лазер (ЛЦУ): ВЫКЛ");
        }

        public void CycleThermalPalette(CarriedRifle rifle)
        {
            if (rifle == null) return;
            if (!states.TryGetValue(rifle.GetInstanceID(), out var st) || st.Config == null) return;
            OpticSpec spec = AttachmentCatalog.GetOptic(st.Config.OpticEnum);
            if (!spec.IsThermal) return;

            int next = ((st.Config.ThermalPalette + 1) % 3 + 3) % 3;
            st.Config.ThermalPalette = next;
            WeaponLoadoutStore.SetAndSave(st.Config);
            WeaponAudioManager.PlayOpticClick(rifle.transform.position);
            BattleDirector.Instance?.Notice?.Invoke("Тепловизор: " + ThermalPaletteNames[next]);
        }

        public void ApplyAttachments(CarriedRifle rifle, WeaponAttachmentConfig cfg, bool savePreset = true)
        {
            if (rifle == null || rifle.Launcher || cfg == null) return;
            if (states.Count > 32) PruneDeadStates();

            bool isNonPlayerAi = rifle.Owner != null && rifle.Owner.Brain != null && !rifle.Owner.Brain.PlayerControlled;

            int id = rifle.GetInstanceID();
            if (!states.TryGetValue(id, out var st))
            {
                st = new RifleModState
                {
                    Rifle = rifle,
                    OriginalDef = rifle.Def,
                    OriginalKit = rifle.Kit
                };
                states[id] = st;
            }
            else
            {
                st.Rifle = rifle;
            }

            // Ensure WeaponId is set & enum indices are sanitized
            cfg = cfg.Clone();
            WeaponLoadoutStore.SanitizeConfig(cfg);
            cfg.WeaponId = st.OriginalDef != null ? st.OriginalDef.Id : "";
            st.Config = cfg;

            if (savePreset)
            {
                WeaponLoadoutStore.SetAndSave(cfg);
            }

            // 1. Clean previous mod attachment meshes & restore hidden stock parts
            if (st.AttachmentRoot != null)
            {
                Destroy(st.AttachmentRoot);
                st.AttachmentRoot = null;
            }
            foreach (GameObject hidden in st.HiddenStockPieces)
            {
                if (hidden != null) hidden.SetActive(true);
            }
            st.HiddenStockPieces.Clear();

            // Restore magazine scale if previously scaled
            Transform magTf = rifle.transform.Find("Magazine");
            if (st.MagScaled && magTf != null)
            {
                magTf.localScale = st.OriginalMagScale;
                st.MagScaled = false;
            }

            // Clean old cloned kit
            if (st.ClonedKit != null)
            {
                Destroy(st.ClonedKit);
                st.ClonedKit = null;
            }

            // If back to pure stock -> restore exact original Def & Kit & ScopeSight!
            if (cfg.IsStock())
            {
                TacticalModules oldTm = rifle.GetComponent<TacticalModules>();
                if (oldTm != null)
                {
                    oldTm.ClearModules();
                    Destroy(oldTm);
                }
                fiDef?.SetValue(rifle, st.OriginalDef);
                fiKit?.SetValue(rifle, st.OriginalKit);
                fiShapeKnown?.SetValue(rifle, false);
                if (st.OriginalDef != null)
                {
                    ClampAmmoToMagazine(rifle, st.OriginalDef.Magazine);
                }
                if (!isNonPlayerAi) RebuildScopeSight(rifle);
                return;
            }

            // 2. Clone WeaponDef safely (never mutates shared WeaponCatalog!)
            WeaponDef modDef = CloneWeaponDef(st.OriginalDef);

            // 3. Clone RifleKit safely so LensRear / LensFront / LensRadius / Muzzle are per-rifle!
            RifleKit baseKit = st.OriginalKit;
            RifleKit modKit = baseKit != null ? Instantiate(baseKit) : ScriptableObject.CreateInstance<RifleKit>();
            modKit.hideFlags = HideFlags.HideAndDontSave;
            if (!modKit.Measured)
            {
                // Populate AK-74 / fallback geometry measurements cleanly
                modKit.Measured = true;
                modKit.Muzzle = new Vector3(0f, 0.055f, 0.65f);
                modKit.Support = new Vector3(0f, 0f, 0.28f);
                modKit.EjectionPort = new Vector3(0.018f, 0.06f, 0.15f);
                modKit.RearSight = CarriedRifle.RearSightTop;
                modKit.FrontSight = CarriedRifle.FrontSightTip;
                modKit.BoltTravel = 0.09f;
            }
            st.ClonedKit = modKit;

            // Compute exact local mount points on this weapon
            ComputeMounts(rifle, modKit, modDef, out Vector3 topRailPos, out Vector3 muzzlePos, out Vector3 sideRightPos, out Vector3 sideLeftPos, out Vector3 underPos);

            // Create attachment container
            GameObject root = new GameObject("ModAttachments");
            root.transform.SetParent(rifle.transform, false);
            st.AttachmentRoot = root;

            // === A. OPTIC ===
            OpticSpec optic = AttachmentCatalog.GetOptic(cfg.OpticEnum);
            if (cfg.OpticEnum != OpticType.Stock)
            {
                // Hide stock optic/scope child pieces if the gun already has a built-in scope mesh (e.g. urgi, svd, uar10, ak74m)
                HideConflictingStockOptic(rifle, st);

                AttachmentMeshFactory.BuildOptic(root.transform, optic, topRailPos);

                modDef.Sight = optic.SightKind;
                modDef.Reticle = optic.Reticle;
                modDef.MinZoom = optic.MinZoom;
                modDef.MaxZoom = optic.MaxZoom;
                modDef.EyeRelief = modDef.Pistol && optic.IsReflex ? Mathf.Max(0.42f, optic.EyeRelief) : optic.EyeRelief;

                if (optic.SightKind == SightKind.Scope)
                {
                    float rearOffsetZ = GetScopeRearOffsetZ(optic);
                    float frontOffsetZ = GetScopeFrontOffsetZ(optic);
                    modKit.LensRadius = optic.LensRadius;
                    modKit.LensRear = topRailPos + new Vector3(0f, optic.SightRiseY, rearOffsetZ);
                    modKit.LensFront = topRailPos + new Vector3(0f, optic.SightRiseY, frontOffsetZ);
                }
                else if (optic.SightKind == SightKind.Reflex)
                {
                    modKit.LensRadius = optic.LensRadius;
                    modKit.LensRear = topRailPos + new Vector3(0f, optic.SightRiseY, 0.005f);
                    modKit.LensFront = modKit.LensRear;
                }
                else // IronTritium
                {
                    modKit.LensRadius = 0f;
                    modKit.RearSight = topRailPos + new Vector3(0f, optic.SightRiseY, -0.02f);
                }
            }

            // === B0. BARREL ===
            Vector3 effectiveMuzzlePos = muzzlePos;
            if (cfg.BarrelEnum != BarrelType.Stock && AttachmentCatalog.IsBarrelCompatible(st.OriginalDef, cfg.BarrelEnum))
            {
                AttachmentMeshFactory.BuildBarrelUnit(root.transform, cfg.BarrelEnum, muzzlePos, modDef.Pistol, out float barrelAddLen);
                effectiveMuzzlePos = muzzlePos + new Vector3(0f, 0f, barrelAddLen);
                modKit.Muzzle = effectiveMuzzlePos;
                switch (cfg.BarrelEnum)
                {
                    case BarrelType.Short_CQB:
                        modDef.MuzzleVelocity *= 0.90f;
                        modDef.Dispersion *= 1.12f;
                        modDef.Recoil *= 1.07f;
                        modDef.Mass = Mathf.Max(0.7f, modDef.Mass - 0.32f);
                        break;
                    case BarrelType.Heavy_Long:
                        modDef.MuzzleVelocity *= 1.09f;
                        modDef.Dispersion *= 0.85f;
                        modDef.Recoil *= 0.90f;
                        modDef.Mass += 0.48f;
                        break;
                    case BarrelType.Fluted_Match:
                        modDef.MuzzleVelocity *= 1.04f;
                        modDef.Dispersion *= 0.89f;
                        modDef.Recoil *= 0.94f;
                        modDef.Mass = Mathf.Max(0.75f, modDef.Mass - 0.08f);
                        break;
                }
            }

            // === B. MUZZLE ===
            if (cfg.MuzzleEnum != MuzzleType.Stock && AttachmentCatalog.IsMuzzleCompatible(st.OriginalDef, cfg.MuzzleEnum))
            {
                AttachmentMeshFactory.BuildMuzzle(root.transform, cfg.MuzzleEnum, effectiveMuzzlePos, modDef.Pistol, out float addLen);
                modKit.Muzzle = effectiveMuzzlePos + new Vector3(0f, 0f, addLen);

                switch (cfg.MuzzleEnum)
                {
                    case MuzzleType.Suppressor_SOCOM:
                        modDef.Suppressed = true;
                        modDef.Sound = GunSound.Suppressed;
                        modDef.Loudness *= 0.38f;
                        modDef.Flash *= 0.12f;
                        modDef.Recoil *= 0.90f;
                        modDef.Dispersion *= 0.92f;
                        modDef.Mass += 0.35f;
                        break;
                    case MuzzleType.Suppressor_Heavy:
                        modDef.Suppressed = true;
                        modDef.Sound = GunSound.Suppressed;
                        modDef.Loudness *= 0.22f;
                        modDef.Flash = 0.02f;
                        modDef.Recoil *= 0.82f;
                        modDef.Dispersion *= 0.85f;
                        modDef.MuzzleVelocity *= 1.05f;
                        modDef.Mass += 0.55f;
                        break;
                    case MuzzleType.Compensator_DTK:
                        modDef.Recoil *= 0.72f;
                        modDef.Dispersion *= 0.90f;
                        modDef.Loudness *= 1.12f;
                        modDef.Flash *= 1.15f;
                        modDef.Mass += 0.12f;
                        break;
                    case MuzzleType.FlashHider:
                        modDef.Flash *= 0.15f;
                        modDef.Recoil *= 0.90f;
                        modDef.Dispersion *= 0.94f;
                        break;
                }
            }

            // === C. LASER & FLASHLIGHT ===
            Transform laserEmitter = null;
            if (cfg.LaserEnum != LaserType.None)
            {
                AttachmentMeshFactory.BuildLaserUnit(root.transform, cfg.LaserEnum, sideRightPos, out laserEmitter);
                modDef.Mass += 0.18f;
            }

            Transform lightOrigin = null;
            if (cfg.FlashlightEnum != FlashlightType.None)
            {
                AttachmentMeshFactory.BuildFlashlightUnit(root.transform, cfg.FlashlightEnum, sideLeftPos, out lightOrigin);
                modDef.Mass += 0.20f;
            }

            if (cfg.LaserEnum != LaserType.None || cfg.FlashlightEnum != FlashlightType.None)
            {
                // Reuse existing TacticalModules to avoid Unity deferred-Destroy GetComponent race!
                TacticalModules tm = rifle.GetComponent<TacticalModules>();
                if (tm == null) tm = rifle.gameObject.AddComponent<TacticalModules>();
                tm.Configure(rifle, cfg.LaserEnum, cfg.LaserOn, laserEmitter, cfg.FlashlightEnum, cfg.FlashlightOn, lightOrigin);
            }
            else
            {
                TacticalModules oldTm = rifle.GetComponent<TacticalModules>();
                if (oldTm != null)
                {
                    oldTm.ClearModules();
                    Destroy(oldTm);
                }
            }

            // === D. GRIP / BIPOD ===
            if (cfg.GripEnum != GripType.None && !modDef.Pistol)
            {
                AttachmentMeshFactory.BuildGripUnit(root.transform, cfg.GripEnum, underPos);
                switch (cfg.GripEnum)
                {
                    case GripType.Vertical_Grip:
                        modDef.Recoil *= 0.80f;
                        modDef.Dispersion *= 0.92f;
                        break;
                    case GripType.Angled_AFG:
                        modDef.Recoil *= 0.88f;
                        modDef.Mass = Mathf.Max(1.2f, modDef.Mass * 0.82f); // Faster ADS speed in BattleDirector!
                        break;
                    case GripType.Bipod:
                        modDef.Recoil *= 0.85f;
                        modDef.Mass += 0.45f;
                        break;
                }
            }

            // === E. MAG & AMMO ===
            switch (cfg.MagAmmoEnum)
            {
                case MagAmmoType.ExtendedMag:
                    modDef.Magazine = Mathf.Max(modDef.Magazine + 4, Mathf.RoundToInt(modDef.Magazine * 1.5f));
                    modDef.Reload *= 1.12f;
                    if (magTf != null)
                    {
                        st.OriginalMagScale = magTf.localScale;
                        magTf.localScale = new Vector3(st.OriginalMagScale.x * 1.1f, st.OriginalMagScale.y * 1.32f, st.OriginalMagScale.z * 1.06f);
                        st.MagScaled = true;
                    }
                    break;
                case MagAmmoType.Tracers_Red:
                    modDef.TracerEvery = 1;
                    modDef.Tracer = new Color(1f, 0.22f, 0.1f);
                    break;
                case MagAmmoType.Tracers_Green:
                    modDef.TracerEvery = 1;
                    modDef.Tracer = new Color(0.28f, 1f, 0.22f);
                    break;
                case MagAmmoType.Subsonic_Stealth:
                    modDef.MuzzleVelocity = Mathf.Min(modDef.MuzzleVelocity, 320f);
                    modDef.Loudness *= 0.55f;
                    modDef.Recoil *= 0.78f;
                    modDef.Flash *= 0.4f;
                    break;
            }

            // === F. STOCK & HANDGUARD ===
            if (cfg.StockEnum != StockType.Stock && AttachmentCatalog.IsStockCompatible(st.OriginalDef, cfg.StockEnum))
            {
                Vector3 stockAnchor = new Vector3(0f, topRailPos.y - 0.048f, topRailPos.z - 0.21f);
                AttachmentMeshFactory.BuildStockUnit(root.transform, cfg.StockEnum, stockAnchor);
                switch (cfg.StockEnum)
                {
                    case StockType.Skeleton_Folded:
                        modDef.Recoil *= 1.08f;
                        modDef.Mass = Mathf.Max(0.9f, modDef.Mass - 0.24f);
                        break;
                    case StockType.Tactical_Buffer:
                        modDef.Recoil *= 0.86f;
                        modDef.Mass += 0.14f;
                        break;
                    case StockType.Sniper_CheekRest:
                        modDef.Recoil *= 0.89f;
                        modDef.Dispersion *= 0.88f;
                        modDef.Mass += 0.28f;
                        break;
                }
            }

            if (cfg.HandguardEnum != HandguardType.Stock && AttachmentCatalog.IsHandguardCompatible(st.OriginalDef, cfg.HandguardEnum))
            {
                Vector3 hgAnchor = new Vector3(0f, (topRailPos.y + underPos.y) * 0.5f, underPos.z);
                AttachmentMeshFactory.BuildHandguardUnit(root.transform, cfg.HandguardEnum, hgAnchor);
                switch (cfg.HandguardEnum)
                {
                    case HandguardType.Lightweight_MLOK:
                        modDef.Recoil *= 0.97f;
                        modDef.Mass = Mathf.Max(0.9f, modDef.Mass - 0.18f);
                        break;
                    case HandguardType.Tactical_QuadRail:
                        modDef.Recoil *= 0.91f;
                        modDef.Mass += 0.22f;
                        break;
                    case HandguardType.Carbon_FreeFloat:
                        modDef.Dispersion *= 0.91f;
                        modDef.Recoil *= 0.95f;
                        modDef.Mass = Mathf.Max(0.9f, modDef.Mass - 0.14f);
                        break;
                }
            }

            // Commit cloned Def & Kit onto this CarriedRifle instance ONLY
            fiDef?.SetValue(rifle, modDef);
            fiKit?.SetValue(rifle, modKit);
            fiShapeKnown?.SetValue(rifle, false);

            // Top off ammo if extended mag was equipped, or clamp if switching back to standard mag
            if (cfg.MagAmmoEnum == MagAmmoType.ExtendedMag && rifle.Rounds < modDef.Magazine)
            {
                rifle.Rounds = modDef.Magazine;
                rifle.IssueMagazines();
            }
            else
            {
                ClampAmmoToMagazine(rifle, modDef.Magazine);
            }

            // Rebuild PiP ScopeSight cleanly for player rifles only (AI never renders PiP scopes!)
            if (!isNonPlayerAi)
            {
                RebuildScopeSight(rifle);
            }
        }

        private static void ClampAmmoToMagazine(CarriedRifle rifle, int magCap)
        {
            if (rifle == null || magCap <= 0) return;
            if (rifle.Rounds > magCap) rifle.Rounds = magCap;
            if (rifle.Spare != null)
            {
                for (int i = 0; i < rifle.Spare.Count; i++)
                {
                    if (rifle.Spare[i] > magCap) rifle.Spare[i] = magCap;
                }
            }
        }

        public static bool IsStockOpticPieceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string lower = name.ToLowerInvariant();
            return lower.Contains("scope") || lower.Contains("optic") || lower.Contains("sight")
                || lower.Contains("reflex") || lower.Contains("holo") || lower.Contains("pso")
                || lower.Contains("razor") || lower.Contains("reddot") || lower.Contains("collimator")
                || lower.Contains("acog") || lower.Contains("eotech") || lower.Contains("rmr")
                || lower.Contains("okp") || lower.Contains("kobra") || lower.Contains("aimpoint");
        }

        private void HideConflictingStockOptic(CarriedRifle rifle, RifleModState st)
        {
            foreach (Transform child in rifle.transform)
            {
                if (child.name == "ModAttachments" || child.name == "Optic") continue;
                if (IsStockOpticPieceName(child.name))
                {
                    if (child.gameObject.activeSelf)
                    {
                        child.gameObject.SetActive(false);
                        st.HiddenStockPieces.Add(child.gameObject);
                    }
                }
            }
        }

        private static float GetScopeRearOffsetZ(OpticSpec spec)
        {
            switch (spec.Type)
            {
                // Always positioned cleanly inside the HOLLOW rear eyepiece ring and >= 15mm BEHIND any solid tube cap!
                case OpticType.ACOG_4x: return -0.068f;
                case OpticType.Vortex_Razor_1_6x: return -0.116f;
                case OpticType.PSO1_4x: return -0.118f;
                case OpticType.Leupold_3_12x: return -0.145f;
                case OpticType.Nightforce_4_16x: return -0.164f;
                case OpticType.FLIR_Thermal_2_8x: return -0.106f;
                case OpticType.NVG_1PN93_1_6x: return -0.100f;
                default: return -spec.Length * 0.48f;
            }
        }

        private static float GetScopeFrontOffsetZ(OpticSpec spec)
        {
            switch (spec.Type)
            {
                // Always strictly IN FRONT of objective lens / bell so ScopeSight.view camera NEVER clips its own scope housing!
                case OpticType.ACOG_4x: return 0.088f;
                case OpticType.Vortex_Razor_1_6x: return 0.132f;
                case OpticType.PSO1_4x: return 0.140f;
                case OpticType.Leupold_3_12x: return 0.165f;
                case OpticType.Nightforce_4_16x: return 0.185f;
                case OpticType.FLIR_Thermal_2_8x: return 0.120f;
                case OpticType.NVG_1PN93_1_6x: return 0.118f;
                default: return spec.Length * 0.54f;
            }
        }

        private static void ComputeMounts(CarriedRifle rifle, RifleKit kit, WeaponDef def,
            out Vector3 topRail, out Vector3 muzzle, out Vector3 sideRight, out Vector3 sideLeft, out Vector3 under)
        {
            ComputeSurfaceMounts(kit, def, hideStockOptics: true, out topRail, out muzzle, out sideRight, out sideLeft, out under, out _);
        }

        /// <summary>
        /// Precision mesh-surface mount solver shared by live gameplay (WeaponModSystem) and the 3D Gunsmith Studio.
        /// Measures actual RifleKit piece vertices in Z-slices across the receiver, handguard, and barrel tip so optics,
        /// foregrips, suppressors, lasers, and flashlights sit flush with zero floating gaps across all 39 weapons.
        /// </summary>
        public static void ComputeSurfaceMounts(
            RifleKit kit,
            WeaponDef def,
            bool hideStockOptics,
            out Vector3 topRail,
            out Vector3 muzzle,
            out Vector3 sideRight,
            out Vector3 sideLeft,
            out Vector3 under,
            out Vector3 magAnchor)
        {
            muzzle = kit != null ? kit.Muzzle : new Vector3(0f, 0.05f, 0.55f);
            bool isPistol = def != null && def.Pistol;
            bool isMg = def != null && def.Class == WeaponClass.MachineGun;

            float gunMinZ = float.MaxValue;
            float gunMaxZ = float.MinValue;
            bool foundMagPiece = false;
            Vector3 magPieceCenter = new Vector3(0f, muzzle.y - 0.08f, 0.08f);

            var bodyVerts = new List<Vector3>(2048);
            if (kit != null && kit.Pieces != null)
            {
                for (int pi = 0; pi < kit.Pieces.Length; pi++)
                {
                    RifleKit.Piece piece = kit.Pieces[pi];
                    if (piece == null || piece.Mesh == null) continue;
                    string pName = piece.Name ?? "";

                    if (string.Equals(pName, "Magazine", StringComparison.OrdinalIgnoreCase))
                    {
                        foundMagPiece = true;
                        magPieceCenter = piece.Position + piece.Mesh.bounds.center;
                        continue;
                    }
                    if (hideStockOptics && IsStockOpticPieceName(pName)) continue;
                    if (pName == "TritiumSights" || pName == "ChamberBrass" || pName == "ChamberBullet"
                        || pName == "Internals" || pName == "BoreAndPort" || pName == "Bolt")
                    {
                        continue;
                    }

                    Vector3[] verts = piece.Mesh.vertices;
                    if (verts == null || verts.Length == 0) continue;
                    Vector3 offset = piece.Position;
                    int stride = verts.Length > 3600 ? (verts.Length / 1800) : 1;
                    for (int vi = 0; vi < verts.Length; vi += stride)
                    {
                        Vector3 v = verts[vi] + offset;
                        bodyVerts.Add(v);
                        if (v.z < gunMinZ) gunMinZ = v.z;
                        if (v.z > gunMaxZ) gunMaxZ = v.z;
                    }
                }
            }

            if (bodyVerts.Count < 12 || gunMaxZ <= gunMinZ + 0.05f)
            {
                float fallbackTopY = muzzle.y + (isPistol ? 0.020f : 0.036f);
                float fallbackRailZ = isPistol ? 0.02f : 0.09f;
                topRail = new Vector3(0f, fallbackTopY, fallbackRailZ);
                float fallbackTacZ = isPistol ? Mathf.Max(0.06f, muzzle.z - 0.045f) : Mathf.Clamp(muzzle.z - 0.14f, 0.20f, muzzle.z - 0.08f);
                sideRight = isPistol ? new Vector3(0f, muzzle.y - 0.024f, fallbackTacZ) : new Vector3(0.024f, muzzle.y, fallbackTacZ);
                sideLeft = isPistol ? new Vector3(0f, muzzle.y - 0.032f, fallbackTacZ) : new Vector3(-0.024f, muzzle.y, fallbackTacZ);
                under = new Vector3(0f, muzzle.y - 0.028f, Mathf.Clamp(muzzle.z - 0.20f, 0.16f, muzzle.z - 0.11f));
                magAnchor = magPieceCenter;
                return;
            }

            float gunLen = Mathf.Max(0.16f, gunMaxZ - gunMinZ);

            // 1. EXACT MUZZLE TIP (frontmost 1.8cm of barrel crown near centerline)
            float tipMinY = float.MaxValue;
            float tipMaxY = float.MinValue;
            int tipCount = 0;
            float tipSliceStart = gunMaxZ - Mathf.Clamp(gunLen * 0.022f, 0.008f, 0.020f);
            for (int i = 0; i < bodyVerts.Count; i++)
            {
                Vector3 v = bodyVerts[i];
                if (v.z < tipSliceStart) continue;
                if (Mathf.Abs(v.x) > 0.035f) continue;
                if (kit != null && kit.Muzzle.sqrMagnitude > 1e-4f && Mathf.Abs(v.y - kit.Muzzle.y) > 0.075f) continue;
                if (v.y < tipMinY) tipMinY = v.y;
                if (v.y > tipMaxY) tipMaxY = v.y;
                tipCount++;
            }
            if (tipCount >= 4 && tipMaxY >= tipMinY)
            {
                // Seat muzzle devices 4mm onto barrel threads so there is never a visible gap
                muzzle = new Vector3(0f, 0.5f * (tipMinY + tipMaxY), gunMaxZ - 0.004f);
            }

            // 2. EXACT TOP RAIL (5-bin median max-Y along receiver rail, ignoring tall front sight posts & iron blades!)
            float railZ;
            if (isPistol)
            {
                railZ = Mathf.Clamp(gunMinZ + gunLen * 0.36f, -0.02f, 0.08f);
            }
            else if (isMg)
            {
                railZ = Mathf.Clamp(kit != null ? kit.RearSight.z - 0.01f : 0.10f, gunMinZ + gunLen * 0.34f, gunMinZ + gunLen * 0.54f);
            }
            else
            {
                float hintZ = kit != null ? (kit.RearSight.z + 0.07f) * 0.5f : (gunMinZ + gunLen * 0.44f);
                railZ = Mathf.Clamp(hintZ, gunMinZ + gunLen * 0.36f, gunMinZ + gunLen * 0.54f);
            }

            float railHalfSpan = isPistol ? 0.024f : 0.048f;
            float railSurfaceY = SampleBinMedianExtremeY(bodyVerts, railZ - railHalfSpan, railZ + railHalfSpan, 0.024f, -10f, 10f, findMax: true, out bool hasRail);
            if (!hasRail)
            {
                railSurfaceY = muzzle.y + (isPistol ? 0.018f : 0.034f);
            }
            float minReasonableTop = muzzle.y + (isPistol ? 0.008f : 0.016f);
            float maxReasonableTop = muzzle.y + (isPistol ? 0.042f : 0.078f);
            railSurfaceY = Mathf.Clamp(railSurfaceY, minReasonableTop, maxReasonableTop);
            // Seat optics 2.5mm into top rail teeth so rail clamps sit flush without floating
            topRail = new Vector3(0f, railSurfaceY - 0.0025f, railZ);

            // 3. EXACT UNDER-HANDGUARD GRIP MOUNT (5-bin median min-Y strictly above magazine depth!)
            float gripMinZ = gunMinZ + gunLen * 0.56f;
            float gripMaxZ = Mathf.Max(gripMinZ + 0.02f, muzzle.z - (isPistol ? 0.04f : 0.11f));
            float gripHintZ = kit != null ? kit.Support.z + 0.02f : (gunMinZ + gunLen * 0.64f);
            float gripZ = Mathf.Clamp(gripHintZ, gripMinZ, gripMaxZ);

            float handguardBotY = SampleBinMedianExtremeY(bodyVerts, gripZ - 0.042f, gripZ + 0.042f, 0.026f, muzzle.y - 0.062f, railSurfaceY - 0.005f, findMax: false, out bool hasUnder);
            if (!hasUnder)
            {
                handguardBotY = muzzle.y - (isPistol ? 0.020f : 0.028f);
            }
            handguardBotY = Mathf.Clamp(handguardBotY, muzzle.y - 0.058f, muzzle.y - 0.008f);
            // Seat grips/bipods 4.5mm up into the lower rail so clamps never float below curved handguards
            under = new Vector3(0f, handguardBotY + 0.0045f, gripZ);

            // 4. EXACT SIDE RAILS (actual handguard half-width at tacZ)
            float tacZ = isPistol
                ? Mathf.Clamp(muzzle.z - 0.045f, gunMinZ + gunLen * 0.58f, muzzle.z - 0.020f)
                : Mathf.Clamp(gripZ + 0.065f, gripZ + 0.020f, Mathf.Max(gripZ + 0.020f, muzzle.z - 0.075f));

            if (isPistol)
            {
                float dustY = SampleBinMedianExtremeY(bodyVerts, tacZ - 0.018f, tacZ + 0.018f, 0.020f, muzzle.y - 0.042f, muzzle.y, findMax: false, out bool hasDust);
                if (!hasDust) dustY = muzzle.y - 0.022f;
                sideRight = new Vector3(0f, dustY - 0.004f, tacZ);
                sideLeft = new Vector3(0f, dustY - 0.012f, tacZ);
            }
            else
            {
                float maxX = 0.016f;
                float minX = -0.016f;
                bool hasSide = false;
                for (int i = 0; i < bodyVerts.Count; i++)
                {
                    Vector3 v = bodyVerts[i];
                    if (v.z < tacZ - 0.040f || v.z > tacZ + 0.040f) continue;
                    if (v.y < handguardBotY - 0.006f || v.y > railSurfaceY + 0.004f) continue;
                    if (!hasSide)
                    {
                        maxX = v.x;
                        minX = v.x;
                        hasSide = true;
                    }
                    else
                    {
                        if (v.x > maxX) maxX = v.x;
                        if (v.x < minX) minX = v.x;
                    }
                }
                float rightX = hasSide ? Mathf.Clamp(maxX, 0.012f, 0.038f) : 0.020f;
                float leftX = hasSide ? Mathf.Clamp(-minX, 0.012f, 0.038f) : 0.020f;
                float sideY = Mathf.Clamp(Mathf.Lerp(handguardBotY, railSurfaceY, 0.50f), muzzle.y - 0.016f, muzzle.y + 0.012f);
                // Seat PEQ-15 & flashlight 3.5mm into the side rail so they hug tapered handguards cleanly
                sideRight = new Vector3(Mathf.Max(0.008f, rightX - 0.0035f), sideY, tacZ);
                sideLeft = new Vector3(-Mathf.Max(0.008f, leftX - 0.0035f), sideY, tacZ);
            }

            // 5. MAGAZINE ANCHOR
            if (foundMagPiece)
            {
                magAnchor = magPieceCenter;
            }
            else
            {
                float sumY = 0f, sumZ = 0f;
                int magCount = 0;
                float magZMin = gunMinZ + gunLen * 0.36f;
                float magZMax = gunMinZ + gunLen * 0.62f;
                for (int i = 0; i < bodyVerts.Count; i++)
                {
                    Vector3 v = bodyVerts[i];
                    if (v.z < magZMin || v.z > magZMax) continue;
                    if (v.y > muzzle.y - 0.055f) continue;
                    sumY += v.y;
                    sumZ += v.z;
                    magCount++;
                }
                magAnchor = magCount >= 6
                    ? new Vector3(0f, sumY / magCount, sumZ / magCount)
                    : new Vector3(0f, muzzle.y - 0.08f, railZ + 0.03f);
            }
        }

        private static float SampleBinMedianExtremeY(
            List<Vector3> verts,
            float zMin,
            float zMax,
            float maxAbsX,
            float minAllowedY,
            float maxAllowedY,
            bool findMax,
            out bool found)
        {
            const int Bins = 5;
            float binWidth = Mathf.Max(1e-4f, (zMax - zMin) / Bins);
            float[] binVals = new float[Bins];
            bool[] binHas = new bool[Bins];
            for (int b = 0; b < Bins; b++)
            {
                binVals[b] = findMax ? float.MinValue : float.MaxValue;
            }

            for (int i = 0; i < verts.Count; i++)
            {
                Vector3 v = verts[i];
                if (v.z < zMin || v.z > zMax) continue;
                if (Mathf.Abs(v.x) > maxAbsX) continue;
                if (v.y < minAllowedY || v.y > maxAllowedY) continue;
                int bi = Mathf.Clamp((int)((v.z - zMin) / binWidth), 0, Bins - 1);
                if (findMax)
                {
                    if (v.y > binVals[bi]) { binVals[bi] = v.y; binHas[bi] = true; }
                }
                else
                {
                    if (v.y < binVals[bi]) { binVals[bi] = v.y; binHas[bi] = true; }
                }
            }

            float[] valid = new float[Bins];
            int count = 0;
            for (int b = 0; b < Bins; b++)
            {
                if (binHas[b]) valid[count++] = binVals[b];
            }

            if (count == 0)
            {
                found = false;
                return 0f;
            }

            Array.Sort(valid, 0, count);
            found = true;
            return valid[count / 2];
        }

        private static void RebuildScopeSight(CarriedRifle rifle)
        {
            // Destroy existing ScopeSight / Optic quad(s)
            for (int i = rifle.transform.childCount - 1; i >= 0; i--)
            {
                Transform c = rifle.transform.GetChild(i);
                if (c.name == "Optic" || c.GetComponent<ScopeSight>() != null)
                {
                    c.name = "(old) Optic";
                    c.gameObject.SetActive(false);
                    Destroy(c.gameObject);
                }
            }

            if (rifle.Def != null && rifle.Def.Sight == SightKind.Scope && rifle.Kit != null && rifle.Kit.HasOptic)
            {
                ScopeSight.Fit(rifle);
            }
        }

        private void UpdateThermalHook()
        {
            ScopeSight current = ScopeSight.Current;
            Camera scopeCam = refScopeView != null ? refScopeView() : (fiScopeView?.GetValue(null) as Camera);
            if (scopeCam == null) return;

            if (scopeCam != lastScopeCam)
            {
                lastScopeCam = scopeCam;
                cachedScopeHook = scopeCam.GetComponent<ThermalScopeCameraHook>();
            }
            ThermalScopeCameraHook hook = cachedScopeHook;

            bool thermal = false;
            bool nvg = false;
            ThermalPalette pal = ThermalPalette.WhiteHot;

            if (current != null && current.Live && current.Rifle != null)
            {
                if (states.TryGetValue(current.Rifle.GetInstanceID(), out var st) && st.Config != null)
                {
                    OpticSpec spec = AttachmentCatalog.GetOptic(st.Config.OpticEnum);
                    thermal = spec.IsThermal;
                    nvg = spec.IsNvg;
                    pal = st.Config.ThermalPaletteEnum;
                }
            }

            if (thermal || nvg)
            {
                if (hook == null)
                {
                    hook = scopeCam.gameObject.AddComponent<ThermalScopeCameraHook>();
                    cachedScopeHook = hook;
                }
                hook.ThermalActive = thermal;
                hook.NvgActive = nvg;
                hook.Palette = pal;
                hook.enabled = true;
            }
            else if (hook != null)
            {
                hook.ThermalActive = false;
                hook.NvgActive = false;
                hook.enabled = false;
            }
        }

        public bool HasBipodBonus(CarriedRifle rifle)
        {
            if (rifle == null) return false;
            if (states.TryGetValue(rifle.GetInstanceID(), out var st) && st.Config != null)
            {
                return st.Config.GripEnum == GripType.Bipod && (rifle.Rested || (rifle.Owner != null && rifle.Owner.Prone));
            }
            return false;
        }

        public bool HasActiveLaserBonus(CarriedRifle rifle)
        {
            if (rifle == null) return false;
            var tm = rifle.GetComponent<TacticalModules>();
            return tm != null && tm.LaserEnabled && tm.LaserKind != LaserType.None;
        }

        private static WeaponDef CloneWeaponDef(WeaponDef src)
        {
            return new WeaponDef
            {
                Id = src.Id,
                Name = src.Name,
                Caliber = src.Caliber,
                Blurb = src.Blurb,
                KitPath = src.KitPath,
                Class = src.Class,
                MuzzleVelocity = src.MuzzleVelocity,
                BulletMass = src.BulletMass,
                Drag = src.Drag,
                Rpm = src.Rpm,
                Reload = src.Reload,
                Magazine = src.Magazine,
                Auto = src.Auto,
                Semi = src.Semi,
                Recoil = src.Recoil,
                Dispersion = src.Dispersion,
                Mass = src.Mass,
                Zero = src.Zero,
                TracerEvery = src.TracerEvery,
                Tracer = src.Tracer,
                Sound = src.Sound,
                Pitch = src.Pitch,
                Loudness = src.Loudness,
                Suppressed = src.Suppressed,
                Flash = src.Flash,
                CaseKit = src.CaseKit,
                CaseScale = src.CaseScale,
                Eject = src.Eject,
                EjectSpeed = src.EjectSpeed,
                Sight = src.Sight,
                Reticle = src.Reticle,
                MinZoom = src.MinZoom,
                MaxZoom = src.MaxZoom,
                EyeRelief = src.EyeRelief,
                Burst = src.Burst,
                EffectiveRange = src.EffectiveRange,
                Pellets = src.Pellets,
                PelletSpread = src.PelletSpread,
                Lobbed = src.Lobbed,
                BoxMagazine = src.BoxMagazine
            };
        }

        // Harmony patches for bipod/laser gameplay bonuses & safe weapon swap cleanup
        [HarmonyPatch(typeof(CarriedRifle), nameof(CarriedRifle.Fired))]
        private static class Patch_CarriedRifle_Fired
        {
            private static void Prefix(CarriedRifle __instance, ref float strength)
            {
                if (Instance != null && Instance.HasBipodBonus(__instance))
                {
                    strength *= 0.58f; // Bipod dramatically reduces recoil when prone or rested!
                }
            }
        }

        [HarmonyPatch(typeof(CombatBrain), "Shoot")]
        private static class Patch_CombatBrain_Shoot_LaserBonus
        {
            private struct LaserShotState
            {
                public WeaponDef Def;
                public float SavedDisp;
            }

            private static bool Prefix(CombatBrain __instance, out LaserShotState __state)
            {
                __state = default;
                if (Instance == null || __instance == null || __instance.Body == null) return true;
                CarriedRifle r = __instance.Body.Rifle;
                if (r == null || r.Def == null) return true;

                float dispFactor = 1f;

                if (!r.Launcher && r.Held && !r.Empty && r.ReloadProgress <= 0.01f
                    && ModConfig.WeaponJamMode != null && ModConfig.WeaponJamMode.Value > 0)
                {
                    int id = r.GetInstanceID();
                    if (reliabilityStates.Count >= 512 && !reliabilityStates.ContainsKey(id))
                    {
                        reliabilityStates.Clear();
                    }
                    reliabilityStates.TryGetValue(id, out WeaponReliabilityState relState);

                    BattleDirector dir = BattleDirector.Instance;
                    bool isPossessed = dir != null && dir.Mode == BattleDirector.ViewMode.Possessed && dir.Possessed == __instance;
                    bool isPlayerManual = isPossessed && !Autopilot.AutopilotManager.IsActive;
                    bool infAmmo = isPossessed && PlayerSandboxController.InfiniteAmmoEnabled;

                    WeaponDef def = r.Def;
                    var inp = new WeaponShotReliabilityInput
                    {
                        Mode = (WeaponJamMode)Mathf.Clamp(ModConfig.WeaponJamMode.Value, 0, 2),
                        ExternalHeat01 = r.Heat,
                        NowSec = Time.time,
                        Rpm = def.Rpm,
                        IsSuppressed = def.Suppressed,
                        IsMachineGun = def.Class == WeaponClass.MachineGun,
                        IsBoltOrShotgun = def.Class == WeaponClass.Shotgun || (!def.Auto && def.Rpm < 160f),
                        IsPlayerControlled = isPlayerManual,
                        InfiniteAmmo = infAmmo,
                        Rng01 = UnityEngine.Random.value,
                        AiClearRng01 = UnityEngine.Random.value
                    };

                    WeaponShotReliabilityResult res = WeaponReliabilityModel.EvaluateShot(ref relState, in inp);
                    reliabilityStates[id] = relState;

                    if (res.NewlyJammed)
                    {
                        if (isPlayerManual)
                        {
                            dir.Notice?.Invoke($"Клин оружия! Нажмите [{Keys.Label(Keys.Act.Reload)}]");
                        }
                        else
                        {
                            Audio.VoiceSoundManager.Instance?.TryPlaySoldierVoice(__instance, Simulation.VoiceCategory.WeaponJammed);
                        }
                    }

                    if (res.ShotBlockedByJam)
                    {
                        if (isPlayerManual && !TestLab.TestLabConfig.IsHeadless && Time.unscaledTime - lastJamClickSoundAt >= 0.35f)
                        {
                            lastJamClickSoundAt = Time.unscaledTime;
                            try { WeaponAudioManager.PlayDryFireJamClick(r.transform.position); } catch (Exception ex) { ModDiagnostics.LogCaught("WeaponModSystem.JamClick", ex); }
                        }
                        return false;
                    }

                    if (res.DispersionMultiplier > 1.001f)
                    {
                        dispFactor *= res.DispersionMultiplier;
                    }
                }

                if (Instance.HasActiveLaserBonus(r))
                {
                    dispFactor *= 0.65f; // Active laser tightens spread by 35%!
                }

                if (Mathf.Abs(dispFactor - 1f) > 0.001f)
                {
                    __state.Def = r.Def;
                    __state.SavedDisp = r.Def.Dispersion;
                    r.Def.Dispersion = __state.SavedDisp * dispFactor;
                }
                return true;
            }

            private static void Finalizer(LaserShotState __state)
            {
                if (__state.Def != null)
                {
                    __state.Def.Dispersion = __state.SavedDisp;
                }
            }
        }

        // Suppress vanilla reload for the rest of the frame when clearing a jam on a non-empty magazine
        [HarmonyPatch(typeof(Keys), nameof(Keys.Down))]
        private static class Patch_Keys_Down_WeaponMod
        {
            private static bool Prefix(Keys.Act a, ref bool __result)
            {
                if (a == Keys.Act.Reload && suppressReloadKeyFrame == Time.frameCount)
                {
                    __result = false;
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(BattleDirector), "Control")]
        private static class Patch_BattleDirector_Control_JamClear
        {
            private static void Prefix(BattleDirector __instance)
            {
                suppressReloadKeyFrame = -1;
                if (__instance == null || __instance.Mode != BattleDirector.ViewMode.Possessed
                    || __instance.Possessed == null || !__instance.Possessed.Alive)
                {
                    return;
                }
                if (GameMenu.Blocking || SandboxEditor.Editing || SandboxEditor.Typing
                    || TreatmentScreen.Active || UI.ModUI.IsAnyWindowOpen || Autopilot.AutopilotManager.IsActive)
                {
                    return;
                }
                CarriedRifle rifle = __instance.Possessed.Body != null ? __instance.Possessed.Body.Rifle : null;
                if (rifle == null || rifle.Launcher || !IsWeaponJammed(rifle))
                {
                    return;
                }
                if (Keys.Down(Keys.Act.Reload))
                {
                    bool hadLoadedRounds = rifle.Loaded > 0;
                    if (TryClearJam(rifle, showNotice: true))
                    {
                        if (hadLoadedRounds)
                        {
                            suppressReloadKeyFrame = Time.frameCount;
                        }
                        if (!TestLab.TestLabConfig.IsHeadless)
                        {
                            try { WeaponAudioManager.PlayJamClearClick(rifle.transform.position); } catch (Exception ex) { ModDiagnostics.LogCaught("WeaponModSystem.JamClearClick", ex); }
                        }
                    }
                }
            }
        }

        [HarmonyPatch(typeof(CarriedRifle), nameof(CarriedRifle.SetWeapon))]
        private static class Patch_CarriedRifle_SetWeapon
        {
            private static void Prefix(CarriedRifle __instance)
            {
                if (Instance != null && __instance != null)
                {
                    int id = __instance.GetInstanceID();
                    reliabilityStates.Remove(id);
                    if (Instance.states.TryGetValue(id, out var st))
                    {
                        if (st.MagScaled)
                        {
                            Transform magTf = __instance.transform.Find("Magazine");
                            if (magTf != null) magTf.localScale = st.OriginalMagScale;
                            st.MagScaled = false;
                        }
                        ReleaseState(st);
                        Instance.states.Remove(id);
                    }
                    else
                    {
                        TacticalModules orphanTm = __instance.GetComponent<TacticalModules>();
                        if (orphanTm != null)
                        {
                            orphanTm.ClearModules();
                            Destroy(orphanTm);
                        }
                    }
                }
            }
        }
    }
}
