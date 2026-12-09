using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DummyWarMod.Diagnostics;
using UnityEngine;

namespace DummyWarMod.Weapons
{
    [Serializable]
    internal sealed class WeaponStoreBlob
    {
        public List<WeaponAttachmentConfig> Items = new List<WeaponAttachmentConfig>();
    }

    public static class WeaponLoadoutStore
    {
        private static readonly Dictionary<string, WeaponAttachmentConfig> saved = new Dictionary<string, WeaponAttachmentConfig>(StringComparer.OrdinalIgnoreCase);
        private static string filePath;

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
            cfg.Optic = Mathf.Clamp(cfg.Optic, 0, AttachmentCatalog.Optics.Length - 1);
            cfg.Muzzle = Mathf.Clamp(cfg.Muzzle, 0, AttachmentCatalog.MuzzleNamesRu.Length - 1);
            cfg.Laser = Mathf.Clamp(cfg.Laser, 0, AttachmentCatalog.LaserNamesRu.Length - 1);
            cfg.Flashlight = Mathf.Clamp(cfg.Flashlight, 0, AttachmentCatalog.FlashlightNamesRu.Length - 1);
            cfg.Grip = Mathf.Clamp(cfg.Grip, 0, AttachmentCatalog.GripNamesRu.Length - 1);
            cfg.MagAmmo = Mathf.Clamp(cfg.MagAmmo, 0, AttachmentCatalog.MagAmmoNamesRu.Length - 1);
            cfg.ThermalPalette = Mathf.Clamp(cfg.ThermalPalette, 0, 2);
        }

        public static void Load()
        {
            saved.Clear();
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;
            try
            {
                string json = File.ReadAllText(filePath, Encoding.UTF8);
                var blob = JsonUtility.FromJson<WeaponStoreBlob>(json);
                if (blob?.Items != null)
                {
                    foreach (var item in blob.Items)
                    {
                        if (item != null && !string.IsNullOrEmpty(item.WeaponId))
                        {
                            SanitizeConfig(item);
                            saved[item.WeaponId] = item;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Failed to load weapon presets: {ex.Message}");
            }
        }

        public static void Save()
        {
            if (string.IsNullOrEmpty(filePath)) return;
            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var blob = new WeaponStoreBlob();
                foreach (var kv in saved) blob.Items.Add(kv.Value);
                string json = JsonUtility.ToJson(blob, true);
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
