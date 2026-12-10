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
            UISound.Click();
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
            UISound.Click();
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
            UISound.Tick();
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

            // === B. MUZZLE ===
            if (cfg.MuzzleEnum != MuzzleType.Stock)
            {
                AttachmentMeshFactory.BuildMuzzle(root.transform, cfg.MuzzleEnum, muzzlePos, modDef.Pistol, out float addLen);
                modKit.Muzzle = muzzlePos + new Vector3(0f, 0f, addLen);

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

        private void HideConflictingStockOptic(CarriedRifle rifle, RifleModState st)
        {
            foreach (Transform child in rifle.transform)
            {
                if (child.name == "ModAttachments" || child.name == "Optic") continue;
                string lower = child.name.ToLowerInvariant();
                if (lower.Contains("scope") || lower.Contains("optic") || lower.Contains("sight")
                    || lower.Contains("reflex") || lower.Contains("holo") || lower.Contains("pso") || lower.Contains("razor"))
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
            muzzle = kit.Muzzle;

            // Measure Receiver bounds AND iron sights so top rail ALWAYS clears front sight / receiver cleanly!
            float sightTopY = Mathf.Max(kit.RearSight.y, kit.FrontSight.y);
            float receiverTopY = Mathf.Max(sightTopY - 0.012f, kit.Muzzle.y + (def.Pistol ? 0.018f : 0.036f));
            float receiverHalfW = def.Pistol ? 0.015f : 0.023f;
            float handguardBotY = kit.Muzzle.y - (def.Pistol ? 0.022f : 0.032f);

            Transform recv = rifle.transform.Find("Receiver");
            if (recv != null)
            {
                MeshFilter mf = recv.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    Bounds b = mf.sharedMesh.bounds;
                    float meshTop = recv.localPosition.y + b.max.y;
                    float maxReasonableTop = kit.Muzzle.y + (def.Pistol ? 0.038f : 0.068f);
                    float minReasonableTop = Mathf.Max(kit.Muzzle.y + (def.Pistol ? 0.014f : 0.030f), sightTopY - 0.014f);
                    // On guns that ALREADY had a built-in tall scope baked into Receiver, cap below scope height while clearing irons
                    float candidate = (kit.HasOptic && sightTopY < 0.01f) ? Mathf.Min(meshTop, kit.LensRear.y - 0.032f) : Mathf.Max(meshTop - 0.008f, sightTopY - 0.012f);
                    receiverTopY = Mathf.Clamp(candidate, minReasonableTop, maxReasonableTop);
                }
            }

            float railZ;
            if (def.Pistol)
            {
                railZ = Mathf.Clamp(kit.RearSight.z + 0.02f, -0.02f, 0.08f);
            }
            else if (def.Class == WeaponClass.MachineGun)
            {
                railZ = Mathf.Clamp(kit.RearSight.z - 0.02f, 0.04f, 0.22f);
            }
            else
            {
                railZ = Mathf.Clamp((kit.RearSight.z + 0.08f) * 0.5f, 0.04f, 0.19f);
            }

            topRail = new Vector3(0f, receiverTopY, railZ);

            float tacZ = def.Pistol
                ? Mathf.Max(0.06f, kit.Muzzle.z - 0.055f)
                : Mathf.Clamp(kit.Support.z + 0.09f, 0.22f, kit.Muzzle.z - 0.08f);

            if (def.Pistol)
            {
                // Under-slide rail on pistols
                sideRight = new Vector3(0f, kit.Muzzle.y - 0.024f, tacZ);
                sideLeft = new Vector3(0f, kit.Muzzle.y - 0.036f, tacZ);
            }
            else
            {
                sideRight = new Vector3(receiverHalfW + 0.014f, kit.Muzzle.y + 0.004f, tacZ);
                sideLeft = new Vector3(-(receiverHalfW + 0.014f), kit.Muzzle.y + 0.004f, tacZ);
            }

            float gripZ = Mathf.Clamp(kit.Support.z + 0.02f, 0.18f, kit.Muzzle.z - 0.12f);
            under = new Vector3(0f, handguardBotY, gripZ);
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

                    if (isPlayerManual && res.NewlyJammed)
                    {
                        dir.Notice?.Invoke($"Клин оружия! Нажмите [{Keys.Label(Keys.Act.Reload)}]");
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
