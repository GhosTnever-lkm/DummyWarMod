using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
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
            if (saved.TryGetValue(weaponId, out var cfg)) return cfg.Clone();
            return new WeaponAttachmentConfig { WeaponId = weaponId, ThermalPalette = ModConfig.DefaultThermalPalette.Value };
        }

        public static bool HasSaved(string weaponId)
        {
            return !string.IsNullOrEmpty(weaponId) && saved.TryGetValue(weaponId, out var cfg) && !cfg.IsStock();
        }

        public static void SetAndSave(WeaponAttachmentConfig cfg)
        {
            if (cfg == null || string.IsNullOrEmpty(cfg.WeaponId)) return;
            if (cfg.IsStock())
            {
                saved.Remove(cfg.WeaponId);
            }
            else
            {
                saved[cfg.WeaponId] = cfg.Clone();
            }
            Save();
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
                var blob = new WeaponStoreBlob();
                foreach (var kv in saved) blob.Items.Add(kv.Value);
                string json = JsonUtility.ToJson(blob, true);
                File.WriteAllText(filePath, json, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Failed to save weapon presets: {ex.Message}");
            }
        }
    }
}
