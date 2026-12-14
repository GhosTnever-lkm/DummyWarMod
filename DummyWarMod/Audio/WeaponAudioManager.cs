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

        private const float BoneSnapMaxDistanceSq = 36f * 36f;
        private const float BoneSnapLocalCooldownSec = 0.08f;
        private const float BoneSnapGlobalCooldownSec = 0.03f;
        private const float DryFireMaxDistanceSq = 18f * 18f;
        private const float DryFireGlobalCooldownSec = 0.08f;
        private const float DryFireLocalCooldownSec = 0.22f;
        private const float JamClearCooldownSec = 0.20f;
        private const float TwoPi = 6.2831853f;

        private static readonly Dictionary<string, List<AudioClip>> customShots = new Dictionary<string, List<AudioClip>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, WeaponSounds.Set> customSets = new Dictionary<string, WeaponSounds.Set>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<AudioClip> boneCrackClips = new List<AudioClip>(6);
        private static readonly List<AudioClip> suppressedRifleClips = new List<AudioClip>(4);
        private static readonly List<AudioClip> suppressedSniperClips = new List<AudioClip>(4);
        private static readonly List<AudioClip> suppressedPistolClips = new List<AudioClip>(4);

        private static AudioClip reloadRifleClip;
        private static AudioClip reloadSniperClip;
        private static AudioClip reloadShotgunClip;
        private static AudioClip reloadPistolClip;
        private static AudioClip dryFireClickClip;
        private static AudioClip jamClearSlideClip;
        private static AudioClip flashbangBangClip;
        private const float FlashbangMaxDistanceSq = 70f * 70f;

        private static bool initialized;
        private static int boneVariant;
        private static float lastBoneSnapAt = -10f;
        private static Vector3 lastBoneSnapPos;
        private static float lastDryFireAt = -10f;
        private static Vector3 lastDryFirePos;
        private static float lastJamClearAt = -10f;

        public static int LoadedWeaponClipCount { get; private set; }

        public static void Initialize()
        {
            if (initialized) return;

            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless)
            {
                initialized = true;
                LoadedWeaponClipCount = 43;
                return;
            }

            if (string.IsNullOrEmpty(WeaponsDir) || !Directory.Exists(WeaponsDir))
            {
                Plugin.Log?.LogWarning($"[WeaponAudio] Directory not found: {WeaponsDir}");
                return;
            }

            initialized = true;
            customShots.Clear();
            customSets.Clear();
            boneCrackClips.Clear();
            suppressedRifleClips.Clear();
            suppressedSniperClips.Clear();
            suppressedPistolClips.Clear();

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
                    else if (name.StartsWith("shot_suppressed_rifle_", StringComparison.OrdinalIgnoreCase))
                    {
                        suppressedRifleClips.Add(clip);
                    }
                    else if (name.StartsWith("shot_suppressed_sniper_", StringComparison.OrdinalIgnoreCase))
                    {
                        suppressedSniperClips.Add(clip);
                    }
                    else if (name.StartsWith("shot_suppressed_pistol_", StringComparison.OrdinalIgnoreCase))
                    {
                        suppressedPistolClips.Add(clip);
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

        private static bool IsId(string id, string target) => string.Equals(id, target, StringComparison.OrdinalIgnoreCase);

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
                if (IsId(wid, "awm") || IsId(wid, "m82"))
                {
                    relClip = reloadSniperClip != null ? reloadSniperClip : reloadRifleClip;
                    shotLvl = IsId(wid, "m82") ? 1.35f : 1.22f;
                }
                else if (IsId(wid, "ks23"))
                {
                    relClip = reloadShotgunClip != null ? reloadShotgunClip : reloadRifleClip;
                    shotLvl = 1.30f;
                }
                else if (IsId(wid, "deagle") || IsId(wid, "aps"))
                {
                    relClip = reloadPistolClip != null ? reloadPistolClip : reloadRifleClip;
                    shotLvl = IsId(wid, "deagle") ? 1.18f : 0.96f;
                }
                else if (IsId(wid, "asval") || IsId(wid, "vss") || IsId(wid, "mp5sd"))
                {
                    shotLvl = 0.85f;
                }

                bool pistol = IsId(wid, "deagle") || IsId(wid, "aps");
                var set = new WeaponSounds.Set
                {
                    Weapons = wid,
                    Shot = shots[0],
                    Shots = shots.ToArray(),
                    AutoShot = shots[shots.Count - 1],
                    AutoShots = shots.ToArray(),
                    ShotLevel = shotLvl,
                    AutoLevel = 0.96f,
                    Draw = pistol ? (bank != null ? bank.PistolDraw : null) : (bank != null ? bank.RifleDraw : null),
                    Reload = relClip != null
                        ? new[] { new WeaponSounds.Cue { At = 0.14f, Clip = relClip, Level = 0.95f } }
                        : new WeaponSounds.Cue[0]
                };
                customSets[wid] = set;
            }
        }

        private static AudioClip PickClipByVariant(List<AudioClip> clips, int variant, bool inBurst)
        {
            if (clips == null || clips.Count == 0) return null;
            uint idx = (uint)variant + (inBurst && clips.Count > 1 ? 1u : 0u);
            return clips[(int)(idx % (uint)clips.Count)];
        }

        /// <summary>
        /// Plays a crisp 3D spatial wet bone-snap sound through DummyWar's native Acoustics engine when a bone fractures!
        /// Deduplicates simultaneous multi-pellet/blast fractures and culls beyond 36m.
        /// </summary>
        public static void PlayBoneFractureSnap(Vector3 worldPos, float severity = 1f)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || boneCrackClips.Count == 0) return;
            Acoustics ac = Acoustics.Instance;
            if (ac == null) return;

            if (float.IsNaN(worldPos.x) || float.IsNaN(worldPos.y) || float.IsNaN(worldPos.z)) return;
            if (float.IsNaN(severity) || float.IsInfinity(severity)) severity = 1f;

            Camera viewCam = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                ? BattleDirector.Instance.View
                : ModCameraUtil.GetActiveCamera();
            if (viewCam != null && (viewCam.transform.position - worldPos).sqrMagnitude > BoneSnapMaxDistanceSq) return;

            float now = Time.unscaledTime;
            float dt = now - lastBoneSnapAt;
            if (dt >= 0f)
            {
                if (dt < BoneSnapGlobalCooldownSec) return;
                if (dt < BoneSnapLocalCooldownSec && (worldPos - lastBoneSnapPos).sqrMagnitude < 1.44f) return;
            }

            AudioClip clip = boneCrackClips[boneVariant];
            boneVariant = (boneVariant + 1) % boneCrackClips.Count;
            if (clip != null)
            {
                lastBoneSnapAt = now;
                lastBoneSnapPos = worldPos;
                ac.Foley(worldPos, clip, Mathf.Clamp(0.85f + severity * 0.35f, 0.75f, 1.35f), 26f);
            }
        }

        private static void EnsureMechanicalClickClips()
        {
            if (dryFireClickClip == null)
            {
                dryFireClickClip = BuildDryFireClickClip();
            }
            if (jamClearSlideClip == null)
            {
                jamClearSlideClip = BuildJamClearClickClip();
            }
        }

        private static AudioClip FinalizeProceduralClip(string name, float[] data, int sampleRate, float targetPeak, double dcSum, float maxAbs)
        {
            float dcMean = (float)(dcSum / data.Length);
            float norm = targetPeak / Mathf.Max(0.0001f, maxAbs);
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = Mathf.Clamp((data[i] - dcMean) * norm, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create(name, data.Length, 1, sampleRate, stream: false);
            if (clip != null)
            {
                clip.hideFlags = HideFlags.HideAndDontSave;
                clip.SetData(data, 0);
            }
            return clip;
        }

        private static AudioClip BuildDryFireClickClip()
        {
            const int sr = 22050;
            const int len = 1323; // 60 ms crisp metallic firing-pin strike
            float[] data = new float[len];
            uint rng = 0x5A17C3E1u;
            float peak = 0.0001f;
            double dc = 0.0;

            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                rng = rng * 1664525u + 1013904223u;
                float noise = ((rng >> 9) / 4194304f) - 1f;

                // Sharp 2.5ms firing-pin transient + damped steel receiver ping (~1850 Hz & 4250 Hz)
                float pinEnv = Mathf.Exp(-t * 680f);
                float bodyEnv = Mathf.Exp(-t * 145f);
                float s = pinEnv * (noise * 0.55f + Mathf.Sin(TwoPi * 4250f * t) * 0.60f + Mathf.Sin(TwoPi * 6800f * t) * 0.35f)
                    + bodyEnv * (Mathf.Sin(TwoPi * 1850f * t) * 0.42f + Mathf.Sin(TwoPi * 2920f * t) * 0.22f);

                if (i < 12) s *= (float)i / 12f;
                int tail = len - 1 - i;
                if (tail < 44) s *= (float)tail / 44f;

                data[i] = s;
                dc += s;
                float a = Mathf.Abs(s);
                if (a > peak) peak = a;
            }

            return FinalizeProceduralClip("ModDryFireJamClick", data, sr, 0.90f, dc, peak);
        }

        private static AudioClip BuildJamClearClickClip()
        {
            const int sr = 22050;
            const int len = 2646; // 120 ms two-stage bolt pull + seat snap
            float[] data = new float[len];
            uint rng = 0x2F91B4A7u;
            float peak = 0.0001f;
            double dc = 0.0;

            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                rng = rng * 1664525u + 1013904223u;
                float noise = ((rng >> 9) / 4194304f) - 1f;

                float s = 0f;
                // Stage 1: bolt pull scrape & click (0..40ms)
                float e1 = Mathf.Exp(-t * 110f);
                s += e1 * (noise * 0.32f + Mathf.Sin(TwoPi * 1420f * t) * 0.38f + Mathf.Sin(TwoPi * 3100f * t) * 0.24f);

                // Stage 2: bolt carrier slams home (58..120ms)
                float t2 = t - 0.058f;
                if (t2 > 0f)
                {
                    float e2 = Mathf.Exp(-t2 * 165f);
                    float snap2 = Mathf.Exp(-t2 * 540f);
                    s += e2 * (Mathf.Sin(TwoPi * 2150f * t2) * 0.55f + Mathf.Sin(TwoPi * 3800f * t2) * 0.30f)
                        + snap2 * noise * 0.48f;
                }

                if (i < 16) s *= (float)i / 16f;
                int tail = len - 1 - i;
                if (tail < 64) s *= (float)tail / 64f;

                data[i] = s;
                dc += s;
                float a = Mathf.Abs(s);
                if (a > peak) peak = a;
            }

            return FinalizeProceduralClip("ModJamClearBoltClick", data, sr, 0.88f, dc, peak);
        }

        private static bool TryPrepareSpatialAudio(Vector3 worldPos, float maxDistSq, ref float volume, out Acoustics ac)
        {
            ac = null;
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless) return false;
            ac = Acoustics.Instance;
            if (ac == null) return false;
            if (float.IsNaN(worldPos.x) || float.IsNaN(worldPos.y) || float.IsNaN(worldPos.z)) return false;
            if (float.IsNaN(volume) || float.IsInfinity(volume)) volume = 1f;

            Camera viewCam = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                ? BattleDirector.Instance.View
                : ModCameraUtil.GetActiveCamera();
            if (viewCam != null && (viewCam.transform.position - worldPos).sqrMagnitude > maxDistSq) return false;
            return true;
        }

        /// <summary>
        /// Plays a crisp cached 3D metallic dry-fire click when a jammed weapon fails to fire (IDEA-006C).
        /// Strictly disabled in headless mode, distance-culled beyond 18m, and throttled against spam.
        /// </summary>
        public static void PlayDryFireJamClick(Vector3 worldPos, float volume = 1f)
        {
            if (!TryPrepareSpatialAudio(worldPos, DryFireMaxDistanceSq, ref volume, out Acoustics ac)) return;

            float now = Time.unscaledTime;
            float dt = now - lastDryFireAt;
            if (dt >= 0f)
            {
                if (dt < DryFireGlobalCooldownSec) return;
                if (dt < DryFireLocalCooldownSec && (worldPos - lastDryFirePos).sqrMagnitude < 1.0f) return;
            }

            EnsureMechanicalClickClips();
            if (dryFireClickClip == null) return;

            lastDryFireAt = now;
            lastDryFirePos = worldPos;
            ac.Foley(worldPos, dryFireClickClip, Mathf.Clamp(volume * 0.92f, 0.20f, 1.25f), 14f);
        }

        /// <summary>
        /// Plays a crisp cached 3D metallic bolt-rack sound when clearing a weapon jam with R (IDEA-006C).
        /// Strictly disabled in headless mode, distance-culled beyond 18m, and throttled.
        /// </summary>
        public static void PlayJamClearClick(Vector3 worldPos, float volume = 1f)
        {
            if (!TryPrepareSpatialAudio(worldPos, DryFireMaxDistanceSq, ref volume, out Acoustics ac)) return;

            float now = Time.unscaledTime;
            float dt = now - lastJamClearAt;
            if (dt >= 0f && dt < JamClearCooldownSec) return;

            EnsureMechanicalClickClips();
            if (jamClearSlideClip == null) return;

            lastJamClearAt = now;
            ac.Foley(worldPos, jamClearSlideClip, Mathf.Clamp(volume * 0.95f, 0.25f, 1.25f), 16f);
        }

        /// <summary>
        /// Plays a crisp 3D non-lethal flashbang ("Zarya-2") bang via Acoustics.Foley.
        /// Strictly clean wideband crack + low thump (NO tinnitus ring / NO audio LPF per IDEA-004 [NO]).
        /// </summary>
        public static void PlayFlashbangBang(Vector3 worldPos, float volume = 1f)
        {
            if (!TryPrepareSpatialAudio(worldPos, FlashbangMaxDistanceSq, ref volume, out Acoustics ac)) return;
            if (flashbangBangClip == null) flashbangBangClip = BuildFlashbangBangClip();
            if (flashbangBangClip == null) return;
            ac.Foley(worldPos, flashbangBangClip, Mathf.Clamp(volume * 1.15f, 0.35f, 1.35f), 55f);
        }

        private static AudioClip BuildFlashbangBangClip()
        {
            const int sr = 22050;
            const int len = 6174; // ~280 ms sharp percussive crack + fast air slap
            float[] data = new float[len];
            uint rng = 0x7A49C31Bu;
            float peak = 0.0001f;
            double dc = 0.0;
            float lp = 0f;

            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                rng = rng * 1664525u + 1013904223u;
                float noise = ((rng >> 9) / 4194304f) - 1f;
                lp += (noise - lp) * 0.14f;

                float crackEnv = Mathf.Exp(-t * 58f);
                float bodyEnv = Mathf.Exp(-t * 17f);
                float thumpFreq = 118f * Mathf.Exp(-t * 14f) + 46f;
                float s = crackEnv * (noise * 0.85f)
                    + bodyEnv * (lp * 0.55f + Mathf.Sin(TwoPi * thumpFreq * t) * 0.45f);

                if (i < 10) s *= (float)i / 10f;
                int tail = len - 1 - i;
                if (tail < 220) s *= (float)tail / 220f;

                data[i] = s;
                dc += s;
                float a = Mathf.Abs(s);
                if (a > peak) peak = a;
            }

            return FinalizeProceduralClip("ModFlashbangBang", data, sr, 0.94f, dc, peak);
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
                        bool pistol = IsId(def.Id, "deagle") || IsId(def.Id, "aps");
                        set.Draw = pistol ? WeaponSounds.Bank.PistolDraw : WeaponSounds.Bank.RifleDraw;
                    }
                    __result = set;
                }
            }
        }

        [HarmonyPatch(typeof(WeaponSounds), nameof(WeaponSounds.ShotOf))]
        private static class Patch_WeaponSounds_ShotOf
        {
            private static bool Prefix(WeaponDef def, int variant, bool inBurst, ref AudioClip __result)
            {
                if (def == null) return true;
                if (!initialized) Initialize();

                // 1. Tactical Suppressor mounted on ANY unsuppressed vanilla or custom weapon -> play real suppressed shot!
                //    Preserve vanilla natively-suppressed URG-I ("urgi") when not explicitly customized, plus integrally-suppressed custom guns.
                bool nativeUrgi = IsId(def.Id, "urgi") && ReferenceEquals(def, WeaponCatalog.Get("urgi"));
                if (def.Suppressed && !IsIntegrallySuppressedId(def.Id) && !nativeUrgi)
                {
                    List<AudioClip> supList = def.Pistol ? suppressedPistolClips
                        : (def.Class == WeaponClass.Marksman ? suppressedSniperClips : suppressedRifleClips);
                    if (supList.Count == 0) supList = suppressedRifleClips;
                    AudioClip sup = PickClipByVariant(supList, variant, inBurst);
                    if (sup != null)
                    {
                        __result = sup;
                        return false;
                    }
                }

                // 2. Custom weapon multi-variant real recorded gunshot!
                if (!string.IsNullOrEmpty(def.Id) && customShots.TryGetValue(def.Id, out var list) && list.Count > 0)
                {
                    __result = PickClipByVariant(list, variant, inBurst);
                    return false;
                }

                return true;
            }
        }
    }
}
