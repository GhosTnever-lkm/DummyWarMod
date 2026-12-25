using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Weapons
{
    [Serializable]
    public sealed class SquadLoadoutPreset
    {
        public string Id = "";
        public string NameRu = "";
        public string WeaponId = "ak74";
        public WeaponAttachmentConfig Config = new WeaponAttachmentConfig();

        public SquadLoadoutPreset Clone()
        {
            return new SquadLoadoutPreset
            {
                Id = Id ?? "",
                NameRu = NameRu ?? "",
                WeaponId = WeaponId ?? "ak74",
                Config = Config != null ? Config.Clone() : new WeaponAttachmentConfig()
            };
        }
    }

    public static class WeaponLoadoutStore
    {
        private static readonly Dictionary<string, WeaponAttachmentConfig> saved = new Dictionary<string, WeaponAttachmentConfig>(StringComparer.OrdinalIgnoreCase);
        private static SquadLoadoutPreset customPreset;
        private static string filePath;

        public static readonly SquadLoadoutPreset[] BuiltInPresets =
        {
            new SquadLoadoutPreset
            {
                Id = "cqb",
                NameRu = "Штурм CQB",
                WeaponId = "ak74",
                Config = new WeaponAttachmentConfig
                {
                    WeaponId = "ak74",
                    Optic = (int)OpticType.EOTech_Holo,
                    Muzzle = (int)MuzzleType.Compensator_DTK,
                    Laser = (int)LaserType.Red_PEQ15,
                    LaserOn = true,
                    Flashlight = (int)FlashlightType.Tactical_SureFire,
                    FlashlightOn = true,
                    Grip = (int)GripType.Vertical_Grip,
                    MagAmmo = (int)MagAmmoType.ExtendedMag
                }
            },
            new SquadLoadoutPreset
            {
                Id = "night",
                NameRu = "Ночной ПНВ/ИК",
                WeaponId = "asval",
                Config = new WeaponAttachmentConfig
                {
                    WeaponId = "asval",
                    Optic = (int)OpticType.NVG_1PN93_1_6x,
                    Muzzle = (int)MuzzleType.Stock,
                    Laser = (int)LaserType.IR_Tactical,
                    LaserOn = true,
                    Flashlight = (int)FlashlightType.Tactical_SureFire,
                    FlashlightOn = false,
                    Grip = (int)GripType.Angled_AFG,
                    MagAmmo = (int)MagAmmoType.Subsonic_Stealth
                }
            },
            new SquadLoadoutPreset
            {
                Id = "sniper",
                NameRu = "Снайпер",
                WeaponId = "svd",
                Config = new WeaponAttachmentConfig
                {
                    WeaponId = "svd",
                    Optic = (int)OpticType.Leupold_3_12x,
                    Muzzle = (int)MuzzleType.Suppressor_Heavy,
                    Laser = (int)LaserType.None,
                    LaserOn = false,
                    Flashlight = (int)FlashlightType.None,
                    FlashlightOn = false,
                    Grip = (int)GripType.Bipod,
                    MagAmmo = (int)MagAmmoType.Stock
                }
            }
        };

        public static SquadLoadoutPreset GetCustomPreset()
        {
            if (customPreset != null && !string.IsNullOrEmpty(customPreset.WeaponId))
            {
                var copy = customPreset.Clone();
                copy.Id = "custom";
                copy.NameRu = "Свой";
                SanitizeConfig(copy.Config);
                return copy;
            }
            return new SquadLoadoutPreset
            {
                Id = "custom",
                NameRu = "Свой",
                WeaponId = "ak74",
                Config = new WeaponAttachmentConfig
                {
                    WeaponId = "ak74",
                    Optic = (int)OpticType.MicroT2_RedDot,
                    Muzzle = (int)MuzzleType.Suppressor_SOCOM,
                    Grip = (int)GripType.Angled_AFG
                }
            };
        }

        public static bool HasSavedCustomPreset => customPreset != null && !string.IsNullOrEmpty(customPreset.WeaponId);

        public static void SaveCustomPreset(string weaponId, WeaponAttachmentConfig cfg)
        {
            if (string.IsNullOrEmpty(weaponId)) return;
            var clean = cfg != null ? cfg.Clone() : new WeaponAttachmentConfig();
            clean.WeaponId = weaponId;
            SanitizeConfig(clean);
            customPreset = new SquadLoadoutPreset
            {
                Id = "custom",
                NameRu = "Свой",
                WeaponId = weaponId,
                Config = clean
            };
            Save();
        }

        public static SquadLoadoutPreset GetPresetById(string id)
        {
            if (string.Equals(id, "custom", StringComparison.OrdinalIgnoreCase))
                return GetCustomPreset();
            for (int i = 0; i < BuiltInPresets.Length; i++)
            {
                if (string.Equals(BuiltInPresets[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    return BuiltInPresets[i].Clone();
            }
            return BuiltInPresets[0].Clone();
        }

        public static void Init(string configDir)
        {
            filePath = Path.Combine(configDir, "DummyWarMod_Weapons.json");
            Load();
        }

        public static WeaponAttachmentConfig GetOrDefault(string weaponId)
        {
            if (string.IsNullOrEmpty(weaponId)) return new WeaponAttachmentConfig();
            if (saved.TryGetValue(weaponId, out var cfg))
            {
                var copy = cfg.Clone();
                SanitizeConfig(copy);
                return copy;
            }
            var defCfg = new WeaponAttachmentConfig { WeaponId = weaponId, ThermalPalette = ModConfig.DefaultThermalPalette.Value };
            SanitizeConfig(defCfg);
            return defCfg;
        }

        public static bool HasSaved(string weaponId)
        {
            return !string.IsNullOrEmpty(weaponId) && saved.TryGetValue(weaponId, out var cfg) && !cfg.IsStock();
        }

        public static void SetAndSave(WeaponAttachmentConfig cfg)
        {
            if (cfg == null || string.IsNullOrEmpty(cfg.WeaponId)) return;
            var clean = cfg.Clone();
            SanitizeConfig(clean);
            if (clean.IsStock())
            {
                saved.Remove(clean.WeaponId);
            }
            else
            {
                saved[clean.WeaponId] = clean;
            }
            Save();
        }

        public static void SanitizeConfig(WeaponAttachmentConfig cfg)
        {
            if (cfg == null) return;
            if (cfg.WeaponId == null) cfg.WeaponId = "";
            cfg.Optic = Mathf.Clamp(cfg.Optic, 0, AttachmentCatalog.Optics.Length - 1);
            cfg.Muzzle = Mathf.Clamp(cfg.Muzzle, 0, AttachmentCatalog.MuzzleNamesRu.Length - 1);
            cfg.Laser = Mathf.Clamp(cfg.Laser, 0, AttachmentCatalog.LaserNamesRu.Length - 1);
            cfg.Flashlight = Mathf.Clamp(cfg.Flashlight, 0, AttachmentCatalog.FlashlightNamesRu.Length - 1);
            cfg.Grip = Mathf.Clamp(cfg.Grip, 0, AttachmentCatalog.GripNamesRu.Length - 1);
            cfg.MagAmmo = Mathf.Clamp(cfg.MagAmmo, 0, AttachmentCatalog.MagAmmoNamesRu.Length - 1);
            cfg.Barrel = Mathf.Clamp(cfg.Barrel, 0, AttachmentCatalog.BarrelNamesRu.Length - 1);
            cfg.Stock = Mathf.Clamp(cfg.Stock, 0, AttachmentCatalog.StockNamesRu.Length - 1);
            cfg.Handguard = Mathf.Clamp(cfg.Handguard, 0, AttachmentCatalog.HandguardNamesRu.Length - 1);
            cfg.Accessory = Mathf.Clamp(cfg.Accessory, 0, AttachmentCatalog.AccessoryNamesRu.Length - 1);
            cfg.ThermalPalette = Mathf.Clamp(cfg.ThermalPalette, 0, 2);
        }

        public static void Load()
        {
            saved.Clear();
            customPreset = null;
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;
            try
            {
                string json = File.ReadAllText(filePath, Encoding.UTF8);
                var root = SaveJson.Read(json) as Dictionary<string, object>;
                List<object> items = SaveJson.GetList(root, "Items");
                if (items != null)
                {
                    foreach (object item in items)
                    {
                        WeaponAttachmentConfig cfg = FromMap(item as Dictionary<string, object>);
                        if (cfg.WeaponId.Length > 0) saved[cfg.WeaponId] = cfg;
                    }
                }
                Dictionary<string, object> preset = SaveJson.GetMap(root, "CustomPreset");
                string presetWeapon = SaveJson.GetString(preset, "WeaponId", "");
                if (presetWeapon.Length > 0)
                {
                    customPreset = new SquadLoadoutPreset
                    {
                        Id = "custom",
                        NameRu = "Свой",
                        WeaponId = presetWeapon,
                        Config = FromMap(SaveJson.GetMap(preset, "Config"))
                    };
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Failed to load weapon presets: {ex.Message}");
                KeepDamagedFile(filePath);
            }
        }

        /// <summary>The next save would overwrite a file that could not be read, so set it aside.</summary>
        internal static void KeepDamagedFile(string path)
        {
            try { File.Copy(path, path + ".bad", overwrite: true); }
            catch (Exception ex) { ModDiagnostics.LogCaught("WeaponLoadoutStore.KeepDamagedFile", ex); }
        }

        private static Dictionary<string, object> ToMap(WeaponAttachmentConfig c) => new Dictionary<string, object>
        {
            ["WeaponId"] = c.WeaponId,
            ["Optic"] = c.Optic,
            ["Muzzle"] = c.Muzzle,
            ["Laser"] = c.Laser,
            ["Flashlight"] = c.Flashlight,
            ["Grip"] = c.Grip,
            ["MagAmmo"] = c.MagAmmo,
            ["Barrel"] = c.Barrel,
            ["Stock"] = c.Stock,
            ["Handguard"] = c.Handguard,
            ["Accessory"] = c.Accessory,
            ["LaserOn"] = c.LaserOn,
            ["FlashlightOn"] = c.FlashlightOn,
            ["ThermalPalette"] = c.ThermalPalette
        };

        private static WeaponAttachmentConfig FromMap(Dictionary<string, object> m)
        {
            var c = new WeaponAttachmentConfig
            {
                WeaponId = SaveJson.GetString(m, "WeaponId", ""),
                Optic = SaveJson.GetInt(m, "Optic", 0),
                Muzzle = SaveJson.GetInt(m, "Muzzle", 0),
                Laser = SaveJson.GetInt(m, "Laser", 0),
                Flashlight = SaveJson.GetInt(m, "Flashlight", 0),
                Grip = SaveJson.GetInt(m, "Grip", 0),
                MagAmmo = SaveJson.GetInt(m, "MagAmmo", 0),
                Barrel = SaveJson.GetInt(m, "Barrel", 0),
                Stock = SaveJson.GetInt(m, "Stock", 0),
                Handguard = SaveJson.GetInt(m, "Handguard", 0),
                Accessory = SaveJson.GetInt(m, "Accessory", 0),
                LaserOn = SaveJson.GetBool(m, "LaserOn", true),
                FlashlightOn = SaveJson.GetBool(m, "FlashlightOn", false),
                ThermalPalette = SaveJson.GetInt(m, "ThermalPalette", 0)
            };
            SanitizeConfig(c);
            return c;
        }

        public static void Save()
        {
            if (string.IsNullOrEmpty(filePath)) return;
            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var items = new List<object>();
                foreach (var kv in saved) items.Add(ToMap(kv.Value));
                var root = new Dictionary<string, object> { ["Items"] = items };
                if (customPreset != null)
                {
                    root["CustomPreset"] = new Dictionary<string, object>
                    {
                        ["WeaponId"] = customPreset.WeaponId,
                        ["Config"] = ToMap(customPreset.Config)
                    };
                }
                string json = SaveJson.Write(root);
                string tmp = filePath + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                File.Copy(tmp, filePath, overwrite: true);
                try { File.Delete(tmp); }
                catch (Exception ex) { ModDiagnostics.LogCaught("WeaponLoadoutStore.DeleteTemp", ex); }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Failed to save weapon presets: {ex.Message}");
            }
        }
    }
}
