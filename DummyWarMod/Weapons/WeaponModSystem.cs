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
            public readonly Dictionary<MeshFilter, Mesh> RestorableMeshes = new Dictionary<MeshFilter, Mesh>();
            public Vector3 OriginalMagScale = Vector3.one;
            public bool MagScaled;
            public GameObject MagExtra;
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

        internal bool HasAccessory(CarriedRifle rifle, AccessoryType accessory)
        {
            return rifle != null && states.TryGetValue(rifle.GetInstanceID(), out var st) && st.Config != null && st.Config.AccessoryEnum == accessory;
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

        private static void RestoreGeometry(RifleModState st)
        {
            foreach (GameObject hidden in st.HiddenStockPieces)
                if (hidden != null) hidden.SetActive(true);
            st.HiddenStockPieces.Clear();
            foreach (var pair in st.RestorableMeshes)
                if (pair.Key != null && pair.Value != null) pair.Key.sharedMesh = pair.Value;
            st.RestorableMeshes.Clear();
        }

        private static void ReleaseState(RifleModState st)
        {
            if (st == null) return;
            RestoreGeometry(st);
            if (st.MagExtra != null) { Destroy(st.MagExtra); st.MagExtra = null; }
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
            pruneIds.Clear();
            lastPossessedRifle = null;
            lastScopeCam = null;
            cachedScopeHook = null;
            if (Instance == this)
            {
                reliabilityStates.Clear();
                WeaponMountLayout.ClearCache();
                Instance = null;
            }
        }

        public void PruneDeadStates()
        {
            if (states.Count == 0) return;
            pruneIds.Clear();
            foreach (var kv in states)
            {
                if (kv.Value == null || kv.Value.Rifle == null)
                {
                    if (kv.Value != null) ReleaseState(kv.Value);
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
                    ReleaseState(kv.Value);
                }
                states.Clear();
                pruneIds.Clear();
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
            cfg.FitTo(st.OriginalDef);
            cfg.WeaponId = st.OriginalDef != null ? st.OriginalDef.Id : "";
            st.Config = cfg;

            if (savePreset)
            {
                WeaponLoadoutStore.SetAndSave(cfg);
            }

            // 1. Clean previous mod attachment meshes immediately (handles deferred Destroy & orphaned ModAttachments)
            if (st.AttachmentRoot != null)
            {
                st.AttachmentRoot.name = "(old) ModAttachments";
                st.AttachmentRoot.SetActive(false);
                Destroy(st.AttachmentRoot);
                st.AttachmentRoot = null;
            }
            for (int i = rifle.transform.childCount - 1; i >= 0; i--)
            {
                Transform ch = rifle.transform.GetChild(i);
                if (ch.name == "ModAttachments")
                {
                    ch.name = "(old) ModAttachments";
                    ch.gameObject.SetActive(false);
                    Destroy(ch.gameObject);
                }
            }
            RestoreGeometry(st);

            if (st.MagExtra != null)
            {
                st.MagExtra.SetActive(false);
                Destroy(st.MagExtra);
                st.MagExtra = null;
            }

            // Restore magazine scale if previously scaled
            Transform magTf = FindMagazineTransform(rifle.transform);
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
                    PreserveAmmoAcrossCapacityChange(rifle, st.OriginalDef.Magazine);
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

            bool stripBakedOptic = cfg.OpticEnum != OpticType.Stock;
            bool stripBakedStock = cfg.StockEnum != StockType.Stock;
            var fit = WeaponMountLayout.For(baseKit, st.OriginalDef, stripBakedOptic, cfg.HandguardEnum);
            bool replaceTip = (cfg.Barrel != 0 && AttachmentCatalog.IsBarrelCompatible(st.OriginalDef, cfg.BarrelEnum)) ||
                (cfg.Muzzle != 0 && AttachmentCatalog.IsMuzzleCompatible(st.OriginalDef, cfg.MuzzleEnum));
            Vector3 topRailPos = fit.Top, muzzlePos = fit.BarrelSeat(replaceTip), underPos = fit.Bottom;
            Vector3 sideRightPos = fit.Right, sideLeftPos = fit.Left;
            bool stripGrip = cfg.Grip != 0 || cfg.Underbarrel;
            if (fit.Assembly != null)
            {
                if (stripGrip || cfg.Handguard != 0) HideMatchingStockPieces(rifle, st, IsFixedGrip);
                if (replaceTip) HideMatchingStockPieces(rifle, st, IsFactoryTip);
            }
            else if (stripBakedOptic || stripBakedStock || stripGrip)
            {
                foreach (Transform child in rifle.transform)
                {
                    if (child == magTf || child.name == "Magazine" || child.name == "Optic" || !child.gameObject.activeSelf) continue;
                    MeshFilter mf = child.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null || baseKit?.Pieces == null) continue;
                    Mesh orig = mf.sharedMesh;
                    // Never reshape accessories, hands, effects or another mod's children.
                    foreach (var part in baseKit.Pieces)
                    {
                        if (part == null || part.Mesh != orig) continue;
                        Mesh replacement = WeaponMeshRegionStripper.Fit(orig, part.Position, fit, stripBakedOptic, stripBakedStock, stripGrip);
                        if (replacement != orig)
                        {
                            st.RestorableMeshes[mf] = orig;
                            mf.sharedMesh = replacement;
                        }
                        break;
                    }
                }
            }

            // Restore TacticalWeaponFeelSystem base poses BEFORE mutating/rebuilding children
            // so newly attached optics/sights are never cached with residual sway offset.
            TacticalWeaponFeelSystem.Instance?.NotifyRifleAttachmentsRebuilt(rifle);

            // Create attachment container
            GameObject root = new GameObject("ModAttachments");
            root.transform.SetParent(rifle.transform, false);
            st.AttachmentRoot = root;

            if (fit.Pistol && (cfg.Laser != 0 || cfg.Flashlight != 0))
                AttachmentMeshFactory.BuildPistolShoe(root.transform, fit);

            // === A. OPTIC ===
            OpticSpec optic = AttachmentCatalog.GetOptic(cfg.OpticEnum);
            if (cfg.OpticEnum != OpticType.Stock)
            {
                // Hide stock optic/scope child pieces if the gun already has a built-in scope mesh (e.g. urgi, svd, uar10, ak74m)
                HideConflictingStockOptic(rifle, st);

                GameObject housing = AttachmentMeshFactory.BuildOptic(root.transform, optic, topRailPos);

                modDef.Sight = optic.SightKind;
                modDef.Reticle = optic.Reticle;
                modDef.MinZoom = optic.MinZoom;
                modDef.MaxZoom = optic.MaxZoom;
                modDef.EyeRelief = modDef.Pistol && optic.IsReflex ? Mathf.Max(0.42f, optic.EyeRelief) : optic.EyeRelief;

                if (optic.SightKind == SightKind.Scope)
                {
                    if (OpticCalibrationModel.TryGetScopeCalibration((int)optic.Type, out var cal))
                    {
                        modKit.LensRadius = cal.LensRadius;
                        modKit.LensRear = topRailPos + new Vector3(0f, cal.LensY, cal.LensRearZ);
                        modKit.LensFront = topRailPos + new Vector3(0f, cal.LensY, cal.LensFrontZ);
                    }
                    else
                    {
                        float rearOffsetZ = GetScopeRearOffsetZ(optic);
                        float frontOffsetZ = GetScopeFrontOffsetZ(optic);
                        modKit.LensRadius = optic.LensRadius;
                        modKit.LensRear = topRailPos + new Vector3(0f, optic.SightRiseY, rearOffsetZ);
                        modKit.LensFront = topRailPos + new Vector3(0f, optic.SightRiseY, frontOffsetZ);
                    }
                }
                else if (optic.SightKind == SightKind.Reflex)
                {
                    modKit.LensRadius = optic.LensRadius;
                    modKit.LensRear = topRailPos + AttachmentMeshFactory.ReflexCenter(housing.transform, optic);
                    modKit.LensFront = modKit.LensRear;
                }
                else // IronTritium
                {
                    modKit.LensRadius = 0f;
                    modKit.RearSight = topRailPos + new Vector3(0f, optic.SightRiseY, -0.02f);
                    float frontZ = Mathf.Max(topRailPos.z + 0.25f, muzzlePos.z - 0.05f);
                    modKit.FrontSight = new Vector3(topRailPos.x, modKit.RearSight.y, frontZ);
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
                    case BarrelType.Shrouded:
                        modDef.Recoil *= 0.88f;
                        modDef.Dispersion *= 0.96f;
                        modDef.Mass += 0.30f;
                        break;
                }
            }

            // === B. MUZZLE ===
            if (cfg.MuzzleEnum != MuzzleType.Stock && AttachmentCatalog.IsMuzzleCompatible(st.OriginalDef, cfg.MuzzleEnum))
            {
                // Seat muzzle device strictly onto the effective barrel crown (handles Short_CQB/Heavy_Long/Fluted_Match)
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
                    case MuzzleType.Suppressor_Box:
                        modDef.Suppressed = true;
                        modDef.Sound = GunSound.Suppressed;
                        modDef.Loudness *= 0.30f;
                        modDef.Flash *= 0.08f;
                        modDef.Recoil *= 0.88f;
                        modDef.Dispersion *= 0.90f;
                        modDef.Mass += 0.42f;
                        break;
                    case MuzzleType.Suppressor_Compact:
                        modDef.Suppressed = true;
                        modDef.Sound = GunSound.Suppressed;
                        modDef.Loudness *= 0.52f;
                        modDef.Flash *= 0.22f;
                        modDef.Recoil *= 0.95f;
                        modDef.Mass += 0.22f;
                        break;
                    case MuzzleType.Brake_ThreePort:
                        modDef.Recoil *= 0.66f;
                        modDef.Loudness *= 1.22f;
                        modDef.Flash *= 1.35f;
                        modDef.Mass += 0.18f;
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
            if (cfg.Underbarrel) AttachmentMeshFactory.BuildUnderbarrel(root.transform, underPos, null);
            else if (cfg.GripEnum != GripType.None && !modDef.Pistol)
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
                    case GripType.Stubby:
                        modDef.Recoil *= 0.88f;
                        modDef.Mass += 0.085f;
                        break;
                    case GripType.HandStop:
                        modDef.Recoil *= 0.96f;
                        modDef.Dispersion *= 0.95f;
                        modDef.Mass += 0.035f;
                        break;
                    case GripType.Skeleton_Vertical:
                        modDef.Recoil *= 0.84f;
                        modDef.Dispersion *= 0.95f;
                        modDef.Mass += 0.07f;
                        break;
                    case GripType.Compact_Angled:
                        modDef.Recoil *= 0.90f;
                        modDef.Mass = Mathf.Max(1.2f, modDef.Mass * 0.88f);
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
                        magTf.localScale = fit.MagazineScale(magTf.name, st.OriginalMagScale);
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
                    DummyWarMod.Tactics.TerminalBallistics.RoundSpecs.SetVariant(modDef, AmmoVariantKind.Subsonic);
                    modDef.Loudness *= 0.55f;
                    modDef.Recoil *= 0.78f;
                    modDef.Flash *= 0.4f;
                    break;
                case MagAmmoType.ArmorPiercing:
                    modDef.MuzzleVelocity *= 1.02f;
                    DummyWarMod.Tactics.TerminalBallistics.RoundSpecs.SetVariant(modDef, AmmoVariantKind.AP);
                    modDef.Recoil *= 1.05f;
                    break;
                case MagAmmoType.Speed_Mag:
                    modDef.Reload *= 0.75f;
                    break;
            }
            if (cfg.MagAmmoEnum != MagAmmoType.Stock)
            {
                BuildMagazineAmmoBand(root.transform, magTf, cfg.MagAmmoEnum);
            }

            // === F. STOCK & HANDGUARD ===
            if (cfg.StockEnum != StockType.Stock && AttachmentCatalog.IsStockCompatible(st.OriginalDef, cfg.StockEnum))
            {
                HideMatchingStockPieces(rifle, st, IsStockButtstockPieceName);
                AttachmentMeshFactory.BuildStockUnit(root.transform, cfg.StockEnum, fit.StockAnchor(cfg.StockEnum), fit.StockLength, fit.StockRadius);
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
                    case StockType.Wire_PDW:
                        modDef.Recoil *= 1.11f;
                        modDef.Mass = Mathf.Max(0.9f, modDef.Mass - 0.32f);
                        break;
                    case StockType.Adjustable_DMR:
                        modDef.Recoil *= 0.85f;
                        modDef.Dispersion *= 0.92f;
                        modDef.Mass += 0.22f;
                        break;
                }
            }

            if (cfg.HandguardEnum != HandguardType.Stock && AttachmentCatalog.IsHandguardCompatible(st.OriginalDef, cfg.HandguardEnum))
            {
                HideMatchingStockPieces(rifle, st, IsStockHandguardPieceName);
                AttachmentMeshFactory.BuildHandguardUnit(root.transform, cfg.HandguardEnum, fit.Guard, fit.GuardLength, fit.GuardRadius);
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
                    case HandguardType.Skeleton_Frame:
                        modDef.Mass = Mathf.Max(0.9f, modDef.Mass - 0.24f);
                        break;
                    case HandguardType.Ribbed_Polymer:
                        modDef.Recoil *= 0.94f;
                        modDef.Mass += 0.05f;
                        break;
                }
            }

            // === G. ACCESSORY & CATALOGUE MODULES ===
            if (cfg.AccessoryEnum != AccessoryType.None) AttachmentMeshFactory.BuildAccessoryUnit(root.transform, cfg.AccessoryEnum, fit.Accessory);
            MeshFilter magMesh = cfg.MagAmmoEnum == MagAmmoType.Drum && magTf != null ? magTf.GetComponent<MeshFilter>() : null;
            if (magMesh != null) st.RestorableMeshes[magMesh] = magMesh.sharedMesh; // the drum shortens it
            st.MagExtra = AttachmentMeshFactory.BuildMagazineExtra(magTf, cfg.MagAmmoEnum);
            ApplyModule(modDef, GunsmithModuleModel.Muzzle, cfg.Muzzle);
            ApplyModule(modDef, GunsmithModuleModel.Grip, cfg.Grip);
            ApplyModule(modDef, GunsmithModuleModel.Laser, cfg.Laser);
            ApplyModule(modDef, GunsmithModuleModel.Flashlight, cfg.Flashlight);
            ApplyModule(modDef, GunsmithModuleModel.MagAmmo, cfg.MagAmmo);
            ApplyModule(modDef, GunsmithModuleModel.Barrel, cfg.Barrel);
            ApplyModule(modDef, GunsmithModuleModel.Stock, cfg.Stock);
            ApplyModule(modDef, GunsmithModuleModel.Handguard, cfg.Handguard);
            ApplyModule(modDef, GunsmithModuleModel.Accessory, cfg.Accessory);
            ApplyModule(modDef, GunsmithModuleModel.Optic, cfg.Optic);

            // Commit cloned Def & Kit onto this CarriedRifle instance ONLY
            fiDef?.SetValue(rifle, modDef);
            fiKit?.SetValue(rifle, modKit);
            fiShapeKnown?.SetValue(rifle, false);

            // Never create ammunition when changing attachments. Preserve overflow as a spare magazine.
            PreserveAmmoAcrossCapacityChange(rifle, modDef.Magazine);

            if (!isNonPlayerAi)
            {
                RebuildScopeSight(rifle);
            }
            TacticalWeaponFeelSystem.Instance?.NotifyRifleAttachmentsRebuilt(rifle);
        }

        private static void ApplyModule(WeaponDef def, int slot, int option)
        {
            GunsmithModule m = GunsmithModuleModel.Find(slot, option);
            if (m == null) return;
            def.Recoil *= m.Recoil;
            def.Dispersion *= m.Dispersion;
            def.MuzzleVelocity *= m.Velocity;
            def.Loudness *= m.Loudness;
            def.Flash *= m.Flash;
            def.Reload *= m.Reload;
            def.Rpm *= m.FireRate;
            if (m.Magazine != 1f) def.Magazine = GunsmithModuleModel.MagazineCapacity(option, def.Magazine);
            def.Mass = Mathf.Max(0.7f, def.Mass * m.Handling + m.MassKg); // lighter = faster ADS in BattleDirector
            if (m.Suppressor)
            {
                def.Suppressed = true;
                def.Sound = GunSound.Suppressed;
            }
        }

        private static Transform FindMagazineTransform(Transform rifleRoot)
        {
            if (rifleRoot == null) return null;
            Transform exact = rifleRoot.Find("Magazine");
            if (exact != null) return exact;
            for (int i = 0; i < rifleRoot.childCount; i++)
            {
                Transform c = rifleRoot.GetChild(i);
                string n = c.name;
                if (string.IsNullOrEmpty(n) || n == "ModAttachments" || n == "Optic"
                    || n.StartsWith("(old)", StringComparison.Ordinal)
                    || n.StartsWith("MagAmmoBand_", StringComparison.Ordinal))
                {
                    continue;
                }
                if (c.GetComponent<MeshFilter>() == null) continue;
                string lower = n.ToLowerInvariant();
                if (lower.Contains("button") || lower.Contains("catch") || lower.Contains("well") || lower.Contains("release"))
                {
                    continue;
                }
                if (lower.Contains("mag") || lower.Contains("drum") || lower.Contains("box"))
                {
                    return c;
                }
            }
            return null;
        }

        private static void PreserveAmmoAcrossCapacityChange(CarriedRifle rifle, int magCap)
        {
            if (rifle == null || magCap <= 0) return;
            int overflow = Math.Max(0, rifle.Rounds - magCap);
            if (overflow > 0) rifle.Rounds = magCap;
            if (rifle.Spare == null) return;
            for (int i = 0; i < rifle.Spare.Count; i++)
            {
                if (rifle.Spare[i] <= magCap) continue;
                overflow += rifle.Spare[i] - magCap;
                rifle.Spare[i] = magCap;
            }
            for (; overflow > 0; overflow -= magCap) rifle.Spare.Add(Math.Min(magCap, overflow));
        }

        private static readonly Dictionary<MagAmmoType, Material> magBandMaterials = new Dictionary<MagAmmoType, Material>();

        private static Material GetMagBandMaterial(MagAmmoType magType)
        {
            if (magBandMaterials.TryGetValue(magType, out Material cached) && cached != null)
            {
                return cached;
            }
            Color albedo;
            Color emission;
            switch (magType)
            {
                case MagAmmoType.Tracers_Red:
                    albedo = new Color(0.88f, 0.11f, 0.08f, 1f);
                    emission = new Color(0.28f, 0.025f, 0.015f, 1f);
                    break;
                case MagAmmoType.Tracers_Green:
                    albedo = new Color(0.11f, 0.84f, 0.18f, 1f);
                    emission = new Color(0.02f, 0.26f, 0.035f, 1f);
                    break;
                case MagAmmoType.Subsonic_Stealth:
                    albedo = new Color(0.20f, 0.36f, 0.56f, 1f);
                    emission = new Color(0.04f, 0.08f, 0.14f, 1f);
                    break;
                case MagAmmoType.ArmorPiercing:
                    albedo = new Color(0.10f, 0.10f, 0.11f, 1f);
                    emission = Color.black;
                    break;
                case MagAmmoType.Speed_Mag:
                    albedo = new Color(0.86f, 0.42f, 0.10f, 1f);
                    emission = new Color(0.10f, 0.04f, 0.01f, 1f);
                    break;
                case MagAmmoType.Match:
                    albedo = new Color(0.72f, 0.70f, 0.62f, 1f);
                    emission = new Color(0.05f, 0.05f, 0.04f, 1f);
                    break;
                case MagAmmoType.Overpressure:
                    albedo = new Color(0.62f, 0.10f, 0.30f, 1f);
                    emission = new Color(0.10f, 0.01f, 0.04f, 1f);
                    break;
                case MagAmmoType.ExtendedMag:
                    albedo = new Color(0.78f, 0.56f, 0.18f, 1f);
                    emission = new Color(0.12f, 0.08f, 0.02f, 1f);
                    break;
                default:
                    return null;
            }

            Shader sh = Shader.Find("Standard") ?? Shader.Find("Diffuse") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
            if (sh == null) return null;
            Material mat = new Material(sh);
            mat.hideFlags = HideFlags.HideAndDontSave;
            mat.color = albedo;
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", albedo);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.08f);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.28f);
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission);
            }
            magBandMaterials[magType] = mat;
            return mat;
        }

        private static void BuildMagazineAmmoBand(Transform parentRoot, Transform magTf, MagAmmoType magType)
        {
            if (parentRoot == null || magTf == null) return;
            Material mat = GetMagBandMaterial(magType);
            if (mat == null) return;

            MeshFilter mf = magTf.GetComponent<MeshFilter>();
            if (mf == null) mf = magTf.GetComponentInChildren<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return;

            Bounds b = mf.sharedMesh.bounds;
            Vector3 sz = b.size;
            if (sz.x <= 0.002f || sz.y <= 0.005f || sz.z <= 0.002f) return;

            Vector3 magScale = magTf.localScale;
            float w = Mathf.Max(0.018f, sz.x * Mathf.Abs(magScale.x)) + 0.005f;
            float h = Mathf.Max(0.04f, sz.y * Mathf.Abs(magScale.y));
            float d = Mathf.Max(0.032f, sz.z * Mathf.Abs(magScale.z)) + 0.005f;

            // Attach under parentRoot so ReleaseState cleans it up cleanly, placed using magTf local transform.
            GameObject holder = new GameObject("MagAmmoBand_" + magType);
            holder.layer = parentRoot.gameObject.layer;
            holder.transform.SetParent(parentRoot, false);
            holder.transform.localPosition = magTf.localPosition;
            holder.transform.localRotation = magTf.localRotation;

            float[] yFractions = { -0.18f, -0.36f };
            float[] bandHeights = { Mathf.Clamp(h * 0.14f, 0.014f, 0.028f), Mathf.Clamp(h * 0.10f, 0.010f, 0.020f) };
            for (int i = 0; i < yFractions.Length; i++)
            {
                GameObject band = GameObject.CreatePrimitive(PrimitiveType.Cube);
                band.name = i == 0 ? "BandUpper" : "BandBase";
                band.layer = parentRoot.gameObject.layer;
                Collider col = band.GetComponent<Collider>();
                if (col != null) Destroy(col);
                band.transform.SetParent(holder.transform, false);
                band.transform.localPosition = new Vector3(
                    b.center.x * magScale.x,
                    (b.center.y + sz.y * yFractions[i]) * magScale.y,
                    b.center.z * magScale.z);
                band.transform.localScale = new Vector3(w, bandHeights[i], d);
                MeshRenderer mr = band.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    mr.sharedMaterial = mat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
            }
        }

        internal static bool IsFixedGrip(string name) => name != null && name.StartsWith("FixedGrip_", StringComparison.Ordinal);
        internal static bool IsFactoryTip(string name) => name != null && name.StartsWith("FactoryTip_", StringComparison.Ordinal);

        public static bool IsStockOpticPieceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string lower = name.ToLowerInvariant();
            if (lower.Contains("frontsight") || lower.Contains("front_sight")) return false;
            // Mechanical parts whose names merely contain an optic keyword (Spring, String, Bearing...) must never be hidden
            if (lower.Contains("spring") || lower.Contains("string") || lower.Contains("bearing")) return false;
            return lower.Contains("scope") || lower.Contains("optic") || lower.Contains("sight")
                || lower.Contains("reflex") || lower.Contains("holo") || lower.Contains("pso")
                || lower.Contains("razor") || lower.Contains("reddot") || lower.Contains("collimator")
                || lower.Contains("acog") || lower.Contains("eotech") || lower.Contains("rmr")
                || lower.Contains("okp") || lower.Contains("kobra") || lower.Contains("aimpoint")
                || lower.Contains("lens") || lower.Contains("reticle") || lower.Contains("eyepiece")
                || lower.Contains("magnifier") || lower.Contains("rearsight") || lower.Contains("rear_sight")
                || lower.Contains("ironsight") || lower.Contains("flip") || lower.Contains("carryhandle")
                || lower.Contains("vortex") || lower.Contains("leupold") || lower.Contains("nightforce")
                || lower.Contains("elcan") || lower.Contains("trijicon") || lower.Contains("pka")
                || lower.Contains("1p") || lower.Contains("mount") || lower.Contains("ring")
                || lower.Contains("bracket") || lower.Contains("dovetail");
        }

        public static bool IsStockButtstockPieceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string lower = name.ToLowerInvariant();
            // "butt" must not swallow mechanical names such as MagButton or ButtonRelease
            if (lower.Contains("button")) return false;
            return lower.Contains("stock") || lower.Contains("butt") || lower.Contains("cheek")
                || lower.Contains("buffer") || lower.Contains("shoulder");
        }

        public static bool IsStockHandguardPieceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string lower = name.ToLowerInvariant();
            return lower.Contains("handguard") || lower.Contains("forend") || lower.Contains("foregrip")
                || lower.Contains("shroud") || lower.Contains("heatshield");
        }

        private void HideMatchingStockPieces(CarriedRifle rifle, RifleModState st, Func<string, bool> predicate)
        {
            if (rifle == null || st == null || predicate == null) return;
            foreach (Transform child in rifle.transform)
            {
                if (child.name == "ModAttachments") continue;
                if (predicate(child.name))
                {
                    if (child.gameObject.activeSelf)
                    {
                        child.gameObject.SetActive(false);
                        st.HiddenStockPieces.Add(child.gameObject);
                    }
                }
            }
        }

        private void HideConflictingStockOptic(CarriedRifle rifle, RifleModState st)
        {
            HideMatchingStockPieces(rifle, st, IsStockOpticPieceName);
        }

        private static float GetScopeRearOffsetZ(OpticSpec spec)
        {
            if (OpticCalibrationModel.TryGetScopeCalibration((int)spec.Type, out var cal))
                return cal.LensRearZ;
            return -spec.Length * 0.48f;
        }

        private static float GetScopeFrontOffsetZ(OpticSpec spec)
        {
            if (OpticCalibrationModel.TryGetScopeCalibration((int)spec.Type, out var cal))
                return cal.LensFrontZ;
            return spec.Length * 0.54f;
        }

        public static void ComputeSurfaceMounts(RifleKit kit, WeaponDef def, bool hideStockOptics,
            out Vector3 topRail, out Vector3 muzzle, out Vector3 sideRight, out Vector3 sideLeft, out Vector3 under, out Vector3 magAnchor)
        {
            var fit = WeaponMountLayout.For(kit, def, hideStockOptics);
            topRail = fit.Top; muzzle = fit.Muzzle; sideRight = fit.Right; sideLeft = fit.Left;
            under = fit.Bottom; magAnchor = fit.Mag;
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
