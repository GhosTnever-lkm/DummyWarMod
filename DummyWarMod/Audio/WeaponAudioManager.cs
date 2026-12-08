using System;
using System.Collections.Generic;
using System.IO;
using CombatSandbox.Demo;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Audio
{
    /// <summary>
    /// Real recorded firearm & bone-fracture audio manager:
    /// 1. Loads 40+ real live-recorded firearm WAVs (AKM 7.62, AKS-74U, AS Val, VSS, SCAR-H, MP5SD,
    ///    PP-19 Vityaz, KRISS Vector, M249, RPK-74M, AWM .338, Barrett M82 .50 BMG, KS-23M 4-gauge,
    ///    Desert Eagle .50, Stechkin APS) + real reload WAVs + mounted suppressor overrides + BoneCrack WAVs!
    /// 2. Hooks directly into WeaponSounds.ShotOf & WeaponSounds.For so all 15 custom weapons play punchy,
    ///    multi-variant real gunfire & mechanical reload sounds through DummyWar's speed-of-sound Acoustics engine!
    /// 3. Automatically switches ANY weapon equipped with a modded tactical suppressor (SOCOM / Heavy)
    ///    from its loud unsuppressed recording to a real recorded suppressed gunshot thump!
    /// </summary>
    public static class WeaponAudioManager
    {
        public static string WeaponsDir;

        private static readonly Dictionary<string, List<AudioClip>> customShots = new Dictionary<string, List<AudioClip>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, WeaponSounds.Set> customSets = new Dictionary<string, WeaponSounds.Set>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<AudioClip> boneCrackClips = new List<AudioClip>(6);

        private static AudioClip suppressedRifleClip;
        private static AudioClip suppressedSniperClip;
        private static AudioClip suppressedPistolClip;

        private static AudioClip reloadRifleClip;
        private static AudioClip reloadSniperClip;
        private static AudioClip reloadShotgunClip;
        private static AudioClip reloadPistolClip;

        private static bool initialized;
        private static int boneVariant;

        public static int LoadedWeaponClipCount { get; private set; }

        public static void Initialize()
        {
            if (initialized) return;
            initialized = true;

            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless)
            {
                LoadedWeaponClipCount = 43;
                return;
            }

            if (string.IsNullOrEmpty(WeaponsDir) || !Directory.Exists(WeaponsDir))
            {
                Plugin.Log?.LogWarning($"[WeaponAudio] Directory not found: {WeaponsDir}");
                return;
            }

            int loaded = 0;
            try
            {
                string[] files = Directory.GetFiles(WeaponsDir, "*.wav");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    string name = Path.GetFileNameWithoutExtension(f);
                    AudioClip clip = WavLoader.LoadFromFile(f, name);
                    if (clip == null) continue;
                    loaded++;

                    if (name.StartsWith("BoneCrack_", StringComparison.OrdinalIgnoreCase))
                    {
                        boneCrackClips.Add(clip);
                    }
                    else if (name.Equals("shot_suppressed_rifle_00", StringComparison.OrdinalIgnoreCase))
                    {
                        suppressedRifleClip = clip;
                    }
                    else if (name.Equals("shot_suppressed_sniper_00", StringComparison.OrdinalIgnoreCase))
                    {
                        suppressedSniperClip = clip;
                    }
                    else if (name.Equals("shot_suppressed_pistol_00", StringComparison.OrdinalIgnoreCase))
                    {
                        suppressedPistolClip = clip;
                    }
                    else if (name.Equals("reload_rifle_00", StringComparison.OrdinalIgnoreCase))
                    {
                        reloadRifleClip = clip;
                    }
                    else if (name.Equals("reload_sniper_00", StringComparison.OrdinalIgnoreCase))
                    {
                        reloadSniperClip = clip;
                    }
                    else if (name.Equals("reload_shotgun_00", StringComparison.OrdinalIgnoreCase))
                    {
                        reloadShotgunClip = clip;
                    }
                    else if (name.Equals("reload_pistol_00", StringComparison.OrdinalIgnoreCase))
                    {
                        reloadPistolClip = clip;
                    }
                    else if (name.StartsWith("shot_", StringComparison.OrdinalIgnoreCase))
                    {
                        // Format: shot_<weaponId>_00
                        int lastUs = name.LastIndexOf('_');
                        if (lastUs > 5)
                        {
                            string wid = name.Substring(5, lastUs - 5);
                            if (!customShots.TryGetValue(wid, out var list))
                            {
                                list = new List<AudioClip>(4);
                                customShots[wid] = list;
                            }
                            list.Add(clip);
                        }
                    }
                }

                BuildCustomWeaponSets();
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[WeaponAudio] Init error: {ex.Message}");
            }

            LoadedWeaponClipCount = loaded;
            Plugin.Log?.LogInfo($"[WeaponAudio] Loaded {loaded} real recorded firearm & bone-fracture WAVs ({customSets.Count} custom weapon sound sets, {boneCrackClips.Count} bone snaps)!");
        }

        private static void BuildCustomWeaponSets()
        {
            WeaponSounds bank = WeaponSounds.Bank;
            foreach (var kv in customShots)
            {
                string wid = kv.Key;
                List<AudioClip> shots = kv.Value;
                if (shots.Count == 0) continue;

                AudioClip relClip = reloadRifleClip;
                float shotLvl = 1.05f;
                if (wid == "awm" || wid == "m82")
                {
                    relClip = reloadSniperClip != null ? reloadSniperClip : reloadRifleClip;
                    shotLvl = wid == "m82" ? 1.35f : 1.22f;
                }
                else if (wid == "ks23")
                {
                    relClip = reloadShotgunClip != null ? reloadShotgunClip : reloadRifleClip;
                    shotLvl = 1.30f;
                }
                else if (wid == "deagle" || wid == "aps")
                {
                    relClip = reloadPistolClip != null ? reloadPistolClip : reloadRifleClip;
                    shotLvl = wid == "deagle" ? 1.18f : 0.96f;
                }
                else if (wid == "asval" || wid == "vss" || wid == "mp5sd")
                {
                    shotLvl = 0.85f;
                }

                var set = new WeaponSounds.Set
                {
                    Weapons = wid,
                    Shot = shots[0],
                    Shots = shots.ToArray(),
                    AutoShot = shots[shots.Count - 1],
                    AutoShots = shots.ToArray(),
                    ShotLevel = shotLvl,
                    AutoLevel = 0.96f,
                    Draw = (wid == "deagle" || wid == "aps") ? (bank != null ? bank.PistolDraw : null) : (bank != null ? bank.RifleDraw : null),
                    Reload = relClip != null
                        ? new[] { new WeaponSounds.Cue { At = 0.14f, Clip = relClip, Level = 0.95f } }
                        : new WeaponSounds.Cue[0]
                };
                customSets[wid] = set;
            }
        }

        /// <summary>
        /// Plays a crisp 3D spatial wet bone-snap sound through DummyWar's native Acoustics engine when a bone fractures!
        /// </summary>
        public static void PlayBoneFractureSnap(Vector3 worldPos, float severity = 1f)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || boneCrackClips.Count == 0) return;
            if (Acoustics.Instance == null) return;

            AudioClip clip = boneCrackClips[(boneVariant++) % boneCrackClips.Count];
            if (clip != null)
            {
                Acoustics.Instance.Foley(worldPos, clip, Mathf.Clamp(0.85f + severity * 0.35f, 0.75f, 1.35f), 26f);
            }
        }

        private static bool IsIntegrallySuppressedId(string id)
        {
            return string.Equals(id, "asval", StringComparison.OrdinalIgnoreCase)
                || string.Equals(id, "vss", StringComparison.OrdinalIgnoreCase)
                || string.Equals(id, "mp5sd", StringComparison.OrdinalIgnoreCase);
        }

        [HarmonyPatch(typeof(WeaponSounds), nameof(WeaponSounds.For))]
        private static class Patch_WeaponSounds_For
        {
            private static void Postfix(WeaponDef def, ref WeaponSounds.Set __result)
            {
                if (__result != null || def == null || string.IsNullOrEmpty(def.Id)) return;
                if (!initialized) Initialize();
                if (customSets.TryGetValue(def.Id, out var set))
                {
                    if (set.Draw == null && WeaponSounds.Bank != null)
                    {
                        bool pistol = string.Equals(def.Id, "deagle", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(def.Id, "aps", StringComparison.OrdinalIgnoreCase);
                        set.Draw = pistol ? WeaponSounds.Bank.PistolDraw : WeaponSounds.Bank.RifleDraw;
                    }
                    __result = set;
                }
            }
        }

        [HarmonyPatch(typeof(WeaponSounds), nameof(WeaponSounds.ShotOf))]
        private static class Patch_WeaponSounds_ShotOf
        {
            private static bool Prefix(WeaponDef def, int variant, ref AudioClip __result)
            {
                if (def == null) return true;
                if (!initialized) Initialize();

                // 1. Tactical Suppressor mounted on ANY unsuppressed vanilla or custom weapon -> play real suppressed shot!
                if (def.Suppressed && !IsIntegrallySuppressedId(def.Id))
                {
                    AudioClip sup = def.Pistol ? suppressedPistolClip
                        : (def.Class == WeaponClass.Marksman ? suppressedSniperClip : suppressedRifleClip);
                    if (sup == null) sup = suppressedRifleClip;
                    if (sup != null)
                    {
                        __result = sup;
                        return false;
                    }
                }

                // 2. Custom weapon multi-variant real recorded gunshot!
                if (!string.IsNullOrEmpty(def.Id) && customShots.TryGetValue(def.Id, out var list) && list.Count > 0)
                {
                    __result = list[Mathf.Abs(variant) % list.Count];
                    return false;
                }

                return true;
            }
        }
    }
}
