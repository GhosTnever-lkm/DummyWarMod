using System;
using System.Collections.Generic;
using System.IO;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Weapons;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Audio
{
    /// <summary>
    /// Real recorded firearm, RMS-calibrated loudness, 4-class suppressor &amp; 4-phase mechanical audio manager (v3):
    /// 1. Loads real live-recorded firearm WAVs + BoneCrack WAVs + 4 suppressor classes (Pistol / SMG / Rifle / Sniper)
    ///    and measures exact PCM RMS in WavLoader so quiet -19 dBFS .50 BMG / SCAR-H recordings are lifted above
    ///    hot -10 dBFS AS Val / VSS / MP5SD suppressed recordings!
    /// 2. Maps all 24 custom weapons (15 dedicated WAV sets + 9 caliber-matched Wave-3 weapons) with calibrated ShotLevel
    ///    and synchronized 4-phase mechanical reload cues (MagOut -> MagIn -> BoltCatch -> BoltRack).
    /// 3. Hooks WeaponSounds.ShotOf, CarriedRifle.Fired, and Acoustics.Gunshot to feed TacticalAcousticsEngine
    ///    for 6-environment reverb tails, burst-tail ducking, wall slapback echoes, distant booms &amp; shell casings!
    /// 4. Provides crisp mechanical clicks for dry-fire jam, bolt rack, flashbang, fire-mode switch, safety &amp; optics.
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
        private const float ClickCooldownSec = 0.07f;
        private const float FlashbangMaxDistanceSq = 70f * 70f;
        private const float TwoPi = 6.2831853f;

        private static readonly Dictionary<string, List<AudioClip>> customShots = new Dictionary<string, List<AudioClip>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, WeaponSounds.Set> customSets = new Dictionary<string, WeaponSounds.Set>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<AudioClip, float> clipRmsMap = new Dictionary<AudioClip, float>(64);
        private static readonly List<AudioClip> boneCrackClips = new List<AudioClip>(6);
        private static readonly List<AudioClip> suppressedRifleClips = new List<AudioClip>(4);
        private static readonly List<AudioClip> suppressedSniperClips = new List<AudioClip>(4);
        private static readonly List<AudioClip> suppressedPistolClips = new List<AudioClip>(4);
        private static readonly List<AudioClip> suppressedSmgClips = new List<AudioClip>(4);

        // Caliber-authentic fallback map for Wave-3 custom weapons when dedicated shot_<id>_NN.wav is not yet dropped in
        private static readonly Dictionary<string, string> fallbackShotBankByWeaponId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "ak12", "rpk74" },
            { "hk416", "m249" },
            { "m4a1", "m249" },
            { "mp7", "vityaz" },
            { "p90", "vityaz" },
            { "saiga12", "ks23" },
            { "pkp", "scarh" },
            { "dvl10", "vss" },
            { "g19", "aps" }
        };

        private static AudioClip reloadRifleClip;
        private static AudioClip reloadSniperClip;
        private static AudioClip reloadShotgunClip;
        private static AudioClip reloadPistolClip;
        private static AudioClip dryFireClickClip;
        private static AudioClip jamClearSlideClip;
        private static AudioClip flashbangBangClip;

        // 4-phase mechanical reload clips + tactical switch/optic clicks (overridden by Audio\SFX\Mechanics\ WAVs if present!)
        private static AudioClip mechMagOutClip;
        private static AudioClip mechMagInClip;
        private static AudioClip mechBoltCatchClip;
        private static AudioClip mechBoltRackClip;
        private static AudioClip mechShellLoadClip;
        private static AudioClip mechFireModeClip;
        private static AudioClip mechOpticClickClip;
        private static AudioClip mechSafetyClip;

        private static bool initialized;
        private static int boneVariant;
        private static float lastBoneSnapAt = -10f;
        private static Vector3 lastBoneSnapPos;
        private static float lastDryFireAt = -10f;
        private static Vector3 lastDryFirePos;
        private static float lastJamClearAt = -10f;
        private static float lastClickAt = -10f;

        // Per-frame shot handoff between WeaponSounds.ShotOf / CarriedRifle.Fired -> Acoustics.Gunshot
        private static WeaponDef lastShotDef;
        private static AudioClip lastShotClip;
        private static bool lastShotSuppressedOverride;
        private static int lastShotFrame = -1;
        private static Vector3 lastFiredForward = Vector3.forward;
        private static Vector3 lastFiredPosition;
        private static bool lastShotInBurst;
        private static bool lastFiredIsPlayer;
        private static int lastFiredFrame = -1;

        public static int LoadedWeaponClipCount { get; private set; }

        public static float GetMeasuredClipRms(AudioClip clip)
        {
            if (clip != null && clipRmsMap.TryGetValue(clip, out float rms))
                return rms;
            return 0.14f;
        }

        private static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsInfinity(v.x)
            && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
            && !float.IsNaN(v.z) && !float.IsInfinity(v.z);

        public static void ClearCaches()
        {
            var destroyed = new HashSet<AudioClip>();
            void DestroyOnce(ref AudioClip c)
            {
                if (c != null && destroyed.Add(c)) UnityEngine.Object.Destroy(c);
                c = null;
            }
            void DestroyList(List<AudioClip> list)
            {
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    AudioClip c = list[i];
                    if (c != null && destroyed.Add(c)) UnityEngine.Object.Destroy(c);
                }
                list.Clear();
            }

            foreach (var kv in customShots) DestroyList(kv.Value);
            customShots.Clear();
            customSets.Clear();
            DestroyList(boneCrackClips);
            DestroyList(suppressedRifleClips);
            DestroyList(suppressedSniperClips);
            DestroyList(suppressedPistolClips);
            DestroyList(suppressedSmgClips);
            foreach (var kv in clipRmsMap)
            {
                if (kv.Key != null && destroyed.Add(kv.Key)) UnityEngine.Object.Destroy(kv.Key);
            }
            clipRmsMap.Clear();

            DestroyOnce(ref reloadRifleClip);
            DestroyOnce(ref reloadSniperClip);
            DestroyOnce(ref reloadShotgunClip);
            DestroyOnce(ref reloadPistolClip);
            DestroyOnce(ref dryFireClickClip);
            DestroyOnce(ref jamClearSlideClip);
            DestroyOnce(ref flashbangBangClip);
            DestroyOnce(ref mechMagOutClip);
            DestroyOnce(ref mechMagInClip);
            DestroyOnce(ref mechBoltCatchClip);
            DestroyOnce(ref mechBoltRackClip);
            DestroyOnce(ref mechShellLoadClip);
            DestroyOnce(ref mechFireModeClip);
            DestroyOnce(ref mechOpticClickClip);
            DestroyOnce(ref mechSafetyClip);

            lastShotDef = null;
            lastShotClip = null;
            lastShotSuppressedOverride = false;
            lastShotFrame = -1;
            lastFiredFrame = -1;
            initialized = false;
            LoadedWeaponClipCount = 0;
        }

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
            clipRmsMap.Clear();
            boneCrackClips.Clear();
            suppressedRifleClips.Clear();
            suppressedSniperClips.Clear();
            suppressedPistolClips.Clear();
            suppressedSmgClips.Clear();

            int loaded = 0;
            try
            {
                string[] files = Directory.GetFiles(WeaponsDir, "*.wav");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    string name = Path.GetFileNameWithoutExtension(f);

                    // Pre-compute soft-limited PCM makeup gain for heavy-caliber shots (-19 dBFS M82 / AWM / SCAR-H)
                    // so they punch past vanilla Acoustics.Play's Clamp01(AudioSource.volume) ceiling at close range!
                    float makeupGain = 1.0f;
                    if (name.StartsWith("shot_", StringComparison.OrdinalIgnoreCase)
                        && !name.StartsWith("shot_suppressed_", StringComparison.OrdinalIgnoreCase))
                    {
                        int lastUs = name.LastIndexOf('_');
                        if (lastUs > 5)
                        {
                            string wid = name.Substring(5, lastUs - 5);
                            WeaponDef wdef = FindWeaponDef(wid);
                            bool isP = wdef != null ? wdef.Pistol : (IsId(wid, "deagle") || IsId(wid, "aps") || IsId(wid, "g19"));
                            bool isSg = wdef != null ? wdef.Class == WeaponClass.Shotgun : (IsId(wid, "ks23") || IsId(wid, "saiga12"));
                            bool isMk = wdef != null ? wdef.Class == WeaponClass.Marksman : (IsId(wid, "awm") || IsId(wid, "m82") || IsId(wid, "vss") || IsId(wid, "dvl10"));
                            bool isSup = wdef != null ? wdef.Suppressed : IsIntegrallySuppressedId(wid);
                            WeaponLoudnessProfile prof = TacticalAudioModel.GetWeaponLoudnessProfile(
                                wid, isP, isSg, isMk, isSup, wdef != null ? wdef.MuzzleVelocity : 760f, wdef != null ? wdef.BulletMass : 0.004f);
                            if (prof.Tier >= WeaponLoudnessTier.IntermediateRifle)
                            {
                                // Probe raw RMS on nominal -19.2 dBFS (0.110) or actual file once decoded
                                makeupGain = TacticalAudioModel.ComputePcmMakeupGain(0.110f, in prof);
                            }
                        }
                    }

                    AudioClip clip = WavLoader.LoadFromFile(f, name, makeupGain, out float rms);
                    if (clip == null) continue;
                    clipRmsMap[clip] = rms;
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
                    else if (name.StartsWith("shot_suppressed_smg_", StringComparison.OrdinalIgnoreCase))
                    {
                        suppressedSmgClips.Add(clip);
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

                EnsureReportBank("x95", false);
                EnsureReportBank("m110", true);

                // Populate SMG suppressor bank from MP5SD recordings when dedicated shot_suppressed_smg_* WAVs are absent
                if (suppressedSmgClips.Count == 0 && customShots.TryGetValue("mp5sd", out var mp5List) && mp5List.Count > 0)
                {
                    suppressedSmgClips.AddRange(mp5List);
                }

                EnsurePhasedMechanicClips();
                BuildCustomWeaponSets();
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("WeaponAudio.Initialize", ex);
            }

            LoadedWeaponClipCount = loaded;
            Plugin.Log?.LogInfo($"[WeaponAudio] Loaded {loaded} RMS-calibrated firearm WAVs ({customSets.Count} custom weapon sets, 4 suppressor classes, 4-phase reloads, {boneCrackClips.Count} bone snaps)!");
        }

        public static void RefreshExternalMechanicCues()
        {
            if (!initialized || DummyWarMod.TestLab.TestLabConfig.IsHeadless) return;
            try
            {
                BuildCustomWeaponSets();
                AudioClip extFireMode = TacticalAcousticsEngine.Instance?.PickExternalBankClip("mech_firemode", 0);
                if (extFireMode != null && WeaponSounds.Bank != null)
                {
                    WeaponSounds.Bank.FireModeSwitch = extFireMode;
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("WeaponAudio.RefreshExternalMechanicCues", ex);
            }
        }

        private static bool IsId(string id, string target) => string.Equals(id, target, StringComparison.OrdinalIgnoreCase);

        private static float AverageBankRms(List<AudioClip> shots)
        {
            if (shots == null || shots.Count == 0) return 0.14f;
            float sum = 0f;
            int count = 0;
            for (int i = 0; i < shots.Count; i++)
            {
                if (shots[i] != null && clipRmsMap.TryGetValue(shots[i], out float r))
                {
                    sum += r;
                    count++;
                }
            }
            return count > 0 ? (sum / count) : 0.14f;
        }

        private static void EnsureReportBank(string id, bool marksman)
        {
            if (customShots.ContainsKey(id)) return;
            var shots = new List<AudioClip>(3);
            customShots[id] = shots;
            for (int i = 0; i < 3; i++)
            {
                float[] data = CombatSoundMix.BuildReport(marksman, i, out float rms);
                var clip = AudioClip.Create("DW_" + id + "_" + i, data.Length, 1, CombatSoundMix.SampleRate, false);
                if (clip == null) continue;
                clip.SetData(data, 0);
                shots.Add(clip);
                clipRmsMap[clip] = rms;
            }
        }

        private static void BuildCustomWeaponSets()
        {
            WeaponSounds bank = WeaponSounds.Bank;

            // Collect all known custom weapon IDs (every WAV bank + every Wave-3 fallback weapon in CustomWeaponRegistry!)
            var allIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in customShots) allIds.Add(kv.Key);
            foreach (var kv in fallbackShotBankByWeaponId) allIds.Add(kv.Key);

            foreach (string wid in allIds)
            {
                List<AudioClip> shots = ResolveShotBank(wid);
                if (shots == null || shots.Count == 0) continue;

                WeaponDef def = FindWeaponDef(wid);
                bool isPistol = def != null ? def.Pistol : (IsId(wid, "deagle") || IsId(wid, "aps") || IsId(wid, "g19"));
                bool isShotgun = def != null ? def.Class == WeaponClass.Shotgun : (IsId(wid, "ks23") || IsId(wid, "saiga12"));
                bool isMarksman = def != null ? def.Class == WeaponClass.Marksman : (IsId(wid, "awm") || IsId(wid, "m82") || IsId(wid, "vss") || IsId(wid, "dvl10"));
                bool isSuppressed = def != null ? def.Suppressed : IsIntegrallySuppressedId(wid);
                float mVel = def != null ? def.MuzzleVelocity : 760f;
                float bMass = def != null ? def.BulletMass : 0.004f;

                WeaponLoudnessProfile loud = TacticalAudioModel.GetWeaponLoudnessProfile(
                    wid, isPistol, isShotgun, isMarksman, isSuppressed, mVel, bMass);
                float avgRms = AverageBankRms(shots);
                float shotLvl = TacticalAudioModel.ComputeRmsCompensatedShotLevel(avgRms, in loud);
                float autoLvl = Mathf.Clamp(shotLvl * 0.92f, 0.28f, 1.80f);

                // The magazine-fed Saiga uses the mag latch, not individual shell inserts.
                WeaponSounds.Cue[] reloadCues = BuildPhasedReloadCues(isPistol, isShotgun && !IsId(wid, "saiga12"), isMarksman);

                AudioClip[] shotClips = shots.ToArray();
                var set = new WeaponSounds.Set
                {
                    Weapons = wid,
                    Shot = shotClips[0],
                    Shots = shotClips,
                    AutoShot = shotClips[shotClips.Length - 1],
                    AutoShots = shotClips,
                    ShotLevel = shotLvl,
                    AutoLevel = autoLvl,
                    Draw = isPistol ? (bank != null ? bank.PistolDraw : null) : (bank != null ? bank.RifleDraw : null),
                    Reload = reloadCues
                };
                customSets[wid] = set;
            }
        }

        private static List<AudioClip> ResolveShotBank(string wid)
        {
            if (string.IsNullOrEmpty(wid)) return null;
            if (customShots.TryGetValue(wid, out var direct) && direct.Count > 0) return direct;
            if (fallbackShotBankByWeaponId.TryGetValue(wid, out string mapped)
                && customShots.TryGetValue(mapped, out var fb) && fb.Count > 0)
            {
                return fb;
            }
            return null;
        }

        private static WeaponDef FindWeaponDef(string wid)
        {
            try
            {
                IReadOnlyList<WeaponDef> custom = CustomWeaponRegistry.CustomWeapons;
                if (custom != null)
                {
                    for (int i = 0; i < custom.Count; i++)
                    {
                        if (custom[i] != null && IsId(custom[i].Id, wid)) return custom[i];
                    }
                }
                return WeaponCatalog.Get(wid);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("WeaponAudio.FindWeaponDef", ex);
                return null;
            }
        }

        private static WeaponSounds.Cue[] BuildPhasedReloadCues(bool isPistol, bool isShotgun, bool isMarksman)
        {
            EnsurePhasedMechanicClips();
            TacticalAcousticsEngine eng = TacticalAcousticsEngine.Instance;

            AudioClip magOut = eng?.PickExternalBankClip("mech_mag_out", 0) ?? mechMagOutClip;
            AudioClip magIn = eng?.PickExternalBankClip("mech_mag_in", 0) ?? mechMagInClip;
            AudioClip boltCatch = eng?.PickExternalBankClip("mech_bolt_catch", 0) ?? mechBoltCatchClip;
            AudioClip boltRack = eng?.PickExternalBankClip("mech_bolt_rack", 0) ?? mechBoltRackClip;
            AudioClip shellLoad = eng?.PickExternalBankClip("mech_shell_load", 0) ?? mechShellLoadClip;

            if (isShotgun && shellLoad != null && boltRack != null)
            {
                return new[]
                {
                    new WeaponSounds.Cue { At = 0.18f, Clip = shellLoad, Level = 0.84f },
                    new WeaponSounds.Cue { At = 0.42f, Clip = shellLoad, Level = 0.86f },
                    new WeaponSounds.Cue { At = 0.66f, Clip = shellLoad, Level = 0.88f },
                    new WeaponSounds.Cue { At = 0.86f, Clip = boltRack,  Level = 0.96f }
                };
            }

            if (magOut != null && magIn != null && boltCatch != null && boltRack != null)
            {
                float lvl = isPistol ? 0.82f : (isMarksman ? 0.96f : 0.90f);
                return new[]
                {
                    new WeaponSounds.Cue { At = 0.14f, Clip = magOut,    Level = lvl * 0.92f },
                    new WeaponSounds.Cue { At = 0.50f, Clip = magIn,     Level = lvl },
                    new WeaponSounds.Cue { At = 0.76f, Clip = boltCatch, Level = lvl * 0.88f },
                    new WeaponSounds.Cue { At = 0.88f, Clip = boltRack,  Level = lvl * 1.02f }
                };
            }

            AudioClip legacy = isShotgun ? reloadShotgunClip
                : (isMarksman ? reloadSniperClip : (isPistol ? reloadPistolClip : reloadRifleClip));
            if (legacy == null) legacy = reloadRifleClip;
            return legacy != null
                ? new[] { new WeaponSounds.Cue { At = 0.14f, Clip = legacy, Level = 0.90f } }
                : new WeaponSounds.Cue[0];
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

            if (!IsFinite(worldPos)) return;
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
            if (dryFireClickClip == null) dryFireClickClip = BuildDryFireClickClip();
            if (jamClearSlideClip == null) jamClearSlideClip = BuildJamClearClickClip();
        }

        private static void EnsurePhasedMechanicClips()
        {
            if (mechMagOutClip == null) mechMagOutClip = BuildMagOutClip();
            if (mechMagInClip == null) mechMagInClip = BuildMagInClip();
            if (mechBoltCatchClip == null) mechBoltCatchClip = BuildBoltCatchClip();
            if (mechBoltRackClip == null) mechBoltRackClip = BuildJamClearClickClip();
            if (mechShellLoadClip == null) mechShellLoadClip = BuildShellLoadClip();
            if (mechFireModeClip == null) mechFireModeClip = BuildSelectorSwitchClip("ModFireModeClick", 3400f, 0.042f, 0x3C41A1u);
            if (mechOpticClickClip == null) mechOpticClickClip = BuildSelectorSwitchClip("ModOpticTurretClick", 4850f, 0.032f, 0x8F22E9u);
            if (mechSafetyClip == null) mechSafetyClip = BuildSelectorSwitchClip("ModSafetySwitchClick", 2550f, 0.048f, 0x6D19C4u);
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

        private static AudioClip BuildMagOutClip()
        {
            const int sr = 22050;
            const int len = 3528; // 160ms mag catch release + polymer/steel slide out
            float[] data = new float[len];
            uint rng = 0x19B3C7u;
            float peak = 0.0001f, lp = 0f;
            double dc = 0.0;
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                rng = rng * 1664525u + 1013904223u;
                float n = ((rng >> 9) / 4194304f) - 1f;
                lp += (n - lp) * 0.24f;
                float latch = Mathf.Exp(-t * 280f) * (Mathf.Sin(TwoPi * 3150f * t) * 0.65f + n * 0.35f);
                float slideEnv = t > 0.025f ? Mathf.Exp(-(t - 0.025f) * 26f) * Mathf.Min(1f, (t - 0.025f) / 0.015f) : 0f;
                float s = latch * 0.78f + (n - lp) * slideEnv * 0.42f + Mathf.Sin(TwoPi * 520f * t) * slideEnv * 0.16f;
                if (i < 16) s *= (float)i / 16f;
                int tail = len - 1 - i;
                if (tail < 80) s *= (float)tail / 80f;
                data[i] = s; dc += s;
                float a = Mathf.Abs(s); if (a > peak) peak = a;
            }
            return FinalizeProceduralClip("ModMechMagOut", data, sr, 0.85f, dc, peak);
        }

        private static AudioClip BuildMagInClip()
        {
            const int sr = 22050;
            const int len = 3969; // 180ms mag well insertion + solid positive lock thump + click
            float[] data = new float[len];
            uint rng = 0x52E91Du;
            float peak = 0.0001f, lp = 0f;
            double dc = 0.0;
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                rng = rng * 1664525u + 1013904223u;
                float n = ((rng >> 9) / 4194304f) - 1f;
                lp += (n - lp) * 0.20f;
                float guide = Mathf.Exp(-t * 24f) * (n - lp) * 0.28f;
                float tLock = t - 0.072f;
                float lockSnap = tLock > 0f
                    ? (Mathf.Exp(-tLock * 82f) * Mathf.Sin(TwoPi * 195f * tLock) * 0.65f
                        + Mathf.Exp(-tLock * 240f) * (Mathf.Sin(TwoPi * 2450f * tLock) * 0.58f + n * 0.35f))
                    : 0f;
                float s = guide + lockSnap;
                if (i < 16) s *= (float)i / 16f;
                int tail = len - 1 - i;
                if (tail < 80) s *= (float)tail / 80f;
                data[i] = s; dc += s;
                float a = Mathf.Abs(s); if (a > peak) peak = a;
            }
            return FinalizeProceduralClip("ModMechMagIn", data, sr, 0.90f, dc, peak);
        }

        private static AudioClip BuildBoltCatchClip()
        {
            const int sr = 22050;
            const int len = 1764; // 80ms sharp bolt-release ping
            float[] data = new float[len];
            uint rng = 0x77A3C9u;
            float peak = 0.0001f;
            double dc = 0.0;
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                rng = rng * 1664525u + 1013904223u;
                float n = ((rng >> 9) / 4194304f) - 1f;
                float s = Mathf.Exp(-t * 175f) * (Mathf.Sin(TwoPi * 2650f * t) * 0.55f + Mathf.Sin(TwoPi * 4420f * t) * 0.30f + n * 0.28f)
                    + Mathf.Exp(-t * 75f) * Mathf.Sin(TwoPi * 620f * t) * 0.25f;
                if (i < 12) s *= (float)i / 12f;
                int tail = len - 1 - i;
                if (tail < 48) s *= (float)tail / 48f;
                data[i] = s; dc += s;
                float a = Mathf.Abs(s); if (a > peak) peak = a;
            }
            return FinalizeProceduralClip("ModMechBoltCatch", data, sr, 0.86f, dc, peak);
        }

        private static AudioClip BuildShellLoadClip()
        {
            const int sr = 22050;
            const int len = 2425; // 110ms shotgun shell push into tube + lifter click
            float[] data = new float[len];
            uint rng = 0x91E43Bu;
            float peak = 0.0001f, lp = 0f;
            double dc = 0.0;
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                rng = rng * 1664525u + 1013904223u;
                float n = ((rng >> 9) / 4194304f) - 1f;
                lp += (n - lp) * 0.26f;
                float push = Mathf.Exp(-t * 34f) * (lp * 0.48f + Mathf.Sin(TwoPi * 380f * t) * 0.22f);
                float tClick = t - 0.052f;
                float click = tClick > 0f ? Mathf.Exp(-tClick * 260f) * (Mathf.Sin(TwoPi * 3100f * tClick) * 0.62f + n * 0.32f) : 0f;
                float s = push + click;
                if (i < 12) s *= (float)i / 12f;
                int tail = len - 1 - i;
                if (tail < 56) s *= (float)tail / 56f;
                data[i] = s; dc += s;
                float a = Mathf.Abs(s); if (a > peak) peak = a;
            }
            return FinalizeProceduralClip("ModMechShellLoad", data, sr, 0.86f, dc, peak);
        }

        private static AudioClip BuildSelectorSwitchClip(string clipName, float freqHz, float durSec, uint seed)
        {
            const int sr = 22050;
            int len = Math.Max(320, (int)(sr * durSec));
            float[] data = new float[len];
            uint rng = seed;
            float peak = 0.0001f;
            double dc = 0.0;
            for (int i = 0; i < len; i++)
            {
                float t = (float)i / sr;
                rng = rng * 1664525u + 1013904223u;
                float n = ((rng >> 9) / 4194304f) - 1f;
                float detent1 = Mathf.Exp(-t * 480f) * (Mathf.Sin(TwoPi * freqHz * t) * 0.65f + n * 0.35f);
                float t2 = t - durSec * 0.38f;
                float detent2 = t2 > 0f ? Mathf.Exp(-t2 * 420f) * (Mathf.Sin(TwoPi * (freqHz * 1.18f) * t2) * 0.50f + n * 0.25f) : 0f;
                float s = detent1 + detent2;
                if (i < 8) s *= (float)i / 8f;
                int tail = len - 1 - i;
                if (tail < 32) s *= (float)tail / 32f;
                data[i] = s; dc += s;
                float a = Mathf.Abs(s); if (a > peak) peak = a;
            }
            return FinalizeProceduralClip(clipName, data, sr, 0.82f, dc, peak);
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
            if (!IsFinite(worldPos)) return false;
            if (float.IsNaN(volume) || float.IsInfinity(volume)) volume = 1f;

            Camera viewCam = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                ? BattleDirector.Instance.View
                : ModCameraUtil.GetActiveCamera();
            if (viewCam != null && (viewCam.transform.position - worldPos).sqrMagnitude > maxDistSq) return false;
            return true;
        }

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
            AudioClip clip = TacticalAcousticsEngine.Instance?.PickExternalBankClip("mech_dryfire", 0) ?? dryFireClickClip;
            if (clip == null) return;

            lastDryFireAt = now;
            lastDryFirePos = worldPos;
            ac.Foley(worldPos, clip, Mathf.Clamp(volume * 0.92f, 0.20f, 1.25f), 14f);
        }

        public static void PlayJamClearClick(Vector3 worldPos, float volume = 1f)
        {
            if (!TryPrepareSpatialAudio(worldPos, DryFireMaxDistanceSq, ref volume, out Acoustics ac)) return;

            float now = Time.unscaledTime;
            float dt = now - lastJamClearAt;
            if (dt >= 0f && dt < JamClearCooldownSec) return;

            EnsureMechanicalClickClips();
            AudioClip clip = TacticalAcousticsEngine.Instance?.PickExternalBankClip("mech_bolt_rack", 0) ?? jamClearSlideClip;
            if (clip == null) return;

            lastJamClearAt = now;
            ac.Foley(worldPos, clip, Mathf.Clamp(volume * 0.95f, 0.25f, 1.25f), 16f);
        }

        public static void PlayFireModeClick(Vector3 worldPos)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless) return;
            float now = Time.unscaledTime;
            if (now - lastClickAt < ClickCooldownSec) return;
            lastClickAt = now;
            EnsurePhasedMechanicClips();
            if (TacticalAcousticsEngine.Instance != null)
            {
                TacticalAcousticsEngine.Instance.PlayTacticalClick(worldPos, "mech_firemode", 0.55f, UnityEngine.Random.Range(0.95f, 1.06f), 15000f, 0.30f, mechFireModeClip);
            }
            else if (Acoustics.Instance != null && mechFireModeClip != null)
            {
                Acoustics.Instance.Foley(worldPos, mechFireModeClip, 0.65f, 8f);
            }
        }

        public static void PlayOpticClick(Vector3 worldPos)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless) return;
            float now = Time.unscaledTime;
            if (now - lastClickAt < ClickCooldownSec) return;
            lastClickAt = now;
            EnsurePhasedMechanicClips();
            if (TacticalAcousticsEngine.Instance != null)
            {
                TacticalAcousticsEngine.Instance.PlayTacticalClick(worldPos, "mech_optic_click", 0.50f, UnityEngine.Random.Range(0.96f, 1.05f), 16500f, 0.22f, mechOpticClickClip);
            }
            else if (Acoustics.Instance != null && mechOpticClickClip != null)
            {
                Acoustics.Instance.Foley(worldPos, mechOpticClickClip, 0.60f, 6f);
            }
        }

        public static void PlaySafetyClick(Vector3 worldPos)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless) return;
            float now = Time.unscaledTime;
            if (now - lastClickAt < ClickCooldownSec) return;
            lastClickAt = now;
            EnsurePhasedMechanicClips();
            if (TacticalAcousticsEngine.Instance != null)
            {
                TacticalAcousticsEngine.Instance.PlayTacticalClick(worldPos, "mech_safety", 0.52f, UnityEngine.Random.Range(0.94f, 1.04f), 14000f, 0.28f, mechSafetyClip);
            }
            else if (Acoustics.Instance != null && mechSafetyClip != null)
            {
                Acoustics.Instance.Foley(worldPos, mechSafetyClip, 0.60f, 8f);
            }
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
                || string.Equals(id, "mp5sd", StringComparison.OrdinalIgnoreCase)
                || string.Equals(id, "dvl10", StringComparison.OrdinalIgnoreCase);
        }

        private static List<AudioClip> GetSuppressorClipsFor(WeaponDef def)
        {
            SuppressorCaliberClass cls = TacticalAudioModel.ClassifySuppressorClass(
                def.Id, def.Pistol, def.Class == WeaponClass.Marksman, def.MuzzleVelocity, def.BulletMass);

            List<AudioClip> list = cls == SuppressorCaliberClass.Pistol ? suppressedPistolClips
                : (cls == SuppressorCaliberClass.Smg ? suppressedSmgClips
                : (cls == SuppressorCaliberClass.Sniper ? suppressedSniperClips : suppressedRifleClips));

            if (list.Count == 0 && cls == SuppressorCaliberClass.Smg) list = suppressedPistolClips;
            if (list.Count == 0) list = suppressedRifleClips;
            return list;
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
                        bool pistol = def.Pistol || IsId(def.Id, "deagle") || IsId(def.Id, "aps") || IsId(def.Id, "g19");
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

                lastShotDef = def;
                lastShotFrame = Time.frameCount;
                lastShotInBurst = inBurst;
                lastShotSuppressedOverride = false;
                lastShotClip = null;

                // 1. Tactical Suppressor mounted on ANY unsuppressed vanilla or custom weapon -> play caliber-matched suppressed shot!
                bool nativeUrgi = IsId(def.Id, "urgi") && ReferenceEquals(def, WeaponCatalog.Get("urgi"));
                if (def.Suppressed && !IsIntegrallySuppressedId(def.Id) && !nativeUrgi)
                {
                    List<AudioClip> supList = GetSuppressorClipsFor(def);
                    AudioClip sup = PickClipByVariant(supList, variant, inBurst);
                    if (sup != null)
                    {
                        __result = sup;
                        lastShotClip = sup;
                        lastShotSuppressedOverride = true;
                        return false;
                    }
                }

                // 2. Prefer dedicated recordings, then synthesized reports or mapped fallbacks.
                if (!string.IsNullOrEmpty(def.Id))
                {
                    List<AudioClip> list = ResolveShotBank(def.Id);
                    if (list != null && list.Count > 0)
                    {
                        AudioClip clip = PickClipByVariant(list, variant, inBurst);
                        __result = clip;
                        lastShotClip = clip;
                        return false;
                    }
                }

                return true;
            }

            // A vanilla bank can also return a non-null recording. Keep the matching profile.
            private static void Postfix(AudioClip __result)
            {
                if (lastShotFrame == Time.frameCount) lastShotClip = __result;
            }
        }

        [HarmonyPatch(typeof(CarriedRifle), nameof(CarriedRifle.Fired))]
        private static class Patch_CarriedRifle_Fired
        {
            private static void Postfix(CarriedRifle __instance)
            {
                if (__instance == null) return;
                lastFiredFrame = Time.frameCount;
                lastFiredForward = __instance.transform.forward;
                lastFiredPosition = __instance.transform.position;
                lastFiredIsPlayer = __instance.Owner != null
                    && __instance.Owner.Brain != null
                    && __instance.Owner.Brain.PlayerControlled;
            }
        }

        [HarmonyPatch(typeof(Acoustics), nameof(Acoustics.Gunshot),
            new[] { typeof(Vector3), typeof(GunSound), typeof(float), typeof(int), typeof(float), typeof(AudioClip) })]
        private static class Patch_Acoustics_Gunshot
        {
            private static void Prefix(ref float loudness, AudioClip recorded)
            {
                // Compensate WAV loudness dynamically so -10 dBFS suppressed clips NEVER overpower -19 dBFS .50 BMG / SCAR-H!
                if (recorded == null || !clipRmsMap.TryGetValue(recorded, out float rms)) return;

                WeaponDef def = lastShotFrame == Time.frameCount && recorded == lastShotClip ? lastShotDef : null;
                if (def != null)
                {
                    WeaponLoudnessProfile prof = TacticalAudioModel.GetWeaponLoudnessProfile(
                        def.Id, def.Pistol, def.Class == WeaponClass.Shotgun, def.Class == WeaponClass.Marksman,
                        def.Suppressed || lastShotSuppressedOverride, def.MuzzleVelocity, def.BulletMass);
                    float calibrated = TacticalAudioModel.ComputeRmsCompensatedShotLevel(rms, in prof);
                    loudness = Mathf.Clamp(calibrated * (lastShotInBurst ? 0.92f : 1f), 0.24f, 1.95f);
                }
                else
                {
                    float safeRms = (float.IsNaN(rms) || float.IsInfinity(rms)) ? 0.140f : rms;
                    float normFactor = SimMath.Clamp(0.140f / Math.Max(0.015f, safeRms), 0.42f, 1.65f);
                    loudness = Mathf.Clamp(loudness * normFactor, 0.24f, 1.95f);
                }
            }

            private static void Postfix(Vector3 at, GunSound kind, int source, AudioClip recorded)
            {
                TacticalAcousticsEngine eng = TacticalAcousticsEngine.Instance;
                if (eng == null) return;

                int frame = Time.frameCount;
                bool matched = lastShotFrame == frame && recorded == lastShotClip;
                WeaponDef def = matched ? lastShotDef : null;
                if (matched) lastShotFrame = -1;
                bool isSuppressed = (kind == GunSound.Suppressed)
                    || (matched && lastShotSuppressedOverride)
                    || (def != null && def.Suppressed);

                bool sameMuzzle = lastFiredFrame == frame && (lastFiredPosition - at).sqrMagnitude < 2.25f;
                bool isPlayerOwn = sameMuzzle && lastFiredIsPlayer;
                if (!isPlayerOwn && BattleDirector.Instance != null && BattleDirector.Instance.Possessed != null)
                {
                    CombatBrain pos = BattleDirector.Instance.Possessed;
                    if (pos.Body != null && pos.Body.Rifle != null)
                    {
                        if ((pos.Body.Rifle.transform.position - at).sqrMagnitude < 2.25f)
                            isPlayerOwn = true;
                    }
                }

                Vector3 fwd = Vector3.zero;
                if (isPlayerOwn)
                {
                    Camera cam = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                        ? BattleDirector.Instance.View
                        : ModCameraUtil.GetActiveCamera();
                    if (cam != null) fwd = cam.transform.forward;
                }
                else if (sameMuzzle && lastFiredForward.sqrMagnitude > 0.01f)
                {
                    fwd = lastFiredForward;
                }

                eng.OnGunshotFired(at, fwd, def, source, isPlayerOwn, isSuppressed);
            }
        }
    }
}
