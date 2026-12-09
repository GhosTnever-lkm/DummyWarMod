using System;
using System.Collections.Generic;
using System.IO;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Audio
{
    /// <summary>
    /// 3D spatial battlefield voice & physiological audio manager (v2.4.0 Real Audio & True 3D Distance Physics):
    /// - Loads 160+ real human combat & physiological WAVs (zero TTS/neuroslop!)
    /// - Uses flat CustomRolloff + explicit per-frame VoiceDirectorModel.Compute3dVoiceAcoustics attenuation
    ///   (exactly like DummyWar's native Acoustics engine!) so a soldier 40m away is faint (~2-3% volume)
    ///   and air-muffled (~1750 Hz), NEVER sounding point-blank or right behind the listener!
    /// - Sharp 4-degree 3D directional spread + SteamSound compatibility + active camera AudioListener sync
    /// - Enforces Mouth/Jaw (muffled groan only), Throat (wet choke only), and Lung (quiet breathless cough/gasp) physiology!
    /// </summary>
    public sealed class VoiceSoundManager : MonoBehaviour
    {
        public static VoiceSoundManager Instance { get; private set; }
        public static string VoicesDir;

        private static readonly AnimationCurve FlatOneCurve = AnimationCurve.Constant(0f, 1f, 1f);

        private sealed class VoiceChannelSlot
        {
            public GameObject Go;
            public AudioSource Source;
            public AudioLowPassFilter LowPass;
            public Behaviour Steam;
            public int OwnerId;
            public CombatBrain OwnerBrain;
            public Transform FollowTransform;
            public VoiceCategory Category;
            public float BaseGain;
            public float VolumeMult;
            public float RangeMult;
            public float PendingPlayAt;
            public float EndsAt;
        }

        private readonly VoiceDirectorModel director = new VoiceDirectorModel();
        private readonly Dictionary<string, List<AudioClip>> clipBank = new Dictionary<string, List<AudioClip>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<VoiceChannelSlot> pool = new List<VoiceChannelSlot>(VoiceDirectorModel.MaxChannels);
        private readonly Dictionary<int, float> speakerPitchCache = new Dictionary<int, float>(256);
        private readonly RaycastHit[] occHits = new RaycastHit[1];

        private AudioListener cachedListener;
        private float nextListenerCheckAt;
        private float nextOcclusionAt;
        private bool audioReady;
        public int LoadedClipCount { get; private set; }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;

            if (!DummyWarMod.TestLab.TestLabConfig.IsHeadless)
            {
                BuildChannelPool();
                LoadVoiceClips();
            }
            else
            {
                RegisterHeadlessCounts();
            }
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            foreach (var kv in clipBank)
            {
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    if (kv.Value[i] != null) Destroy(kv.Value[i]);
                }
            }
            clipBank.Clear();
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            cachedListener = null;
            ResetRuntime();
        }

        public void ResetRuntime()
        {
            director.Reset();
            speakerPitchCache.Clear();
            for (int i = 0; i < pool.Count; i++)
            {
                var slot = pool[i];
                if (slot.Source != null && slot.Source.isPlaying) slot.Source.Stop();
                slot.OwnerId = 0;
                slot.OwnerBrain = null;
                slot.FollowTransform = null;
                slot.PendingPlayAt = 0f;
                slot.EndsAt = 0f;
            }
        }

        private void BuildChannelPool()
        {
            for (int i = 0; i < VoiceDirectorModel.MaxChannels; i++)
            {
                GameObject go = new GameObject("ModVoiceChannel_" + i);
                go.transform.SetParent(transform, false);

                AudioSource src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = false;
                // Strictly 100% 3D spatialized with tight 4-deg spread (NO 2D ear bleed -> never sounds right behind your head!)
                src.spatialBlend = 1.0f;
                src.dopplerLevel = 0.0f;
                src.spread = 4f;
                // Use flat CustomRolloff and compute exact physical 1/r^1.18 + air + wall attenuation ourselves (matching DummyWar Acoustics.cs!)
                src.rolloffMode = AudioRolloffMode.Custom;
                src.SetCustomCurve(AudioSourceCurveType.CustomRolloff, FlatOneCurve);
                src.minDistance = 1.0f;
                src.maxDistance = 500f;
                src.priority = 92;

                AudioLowPassFilter lp = go.AddComponent<AudioLowPassFilter>();
                lp.cutoffFrequency = 18000f;
                lp.lowpassResonanceQ = 1.0f;

                Behaviour steam = null;
                try { steam = SteamSound.Attach(src, reflections: false, volumetric: false); }
                catch (Exception ex) { ModDiagnostics.LogCaught("VoiceSound.SteamAttach", ex); }

                pool.Add(new VoiceChannelSlot
                {
                    Go = go,
                    Source = src,
                    LowPass = lp,
                    Steam = steam
                });
            }
        }

        private void LoadVoiceClips()
        {
            if (string.IsNullOrEmpty(VoicesDir) || !Directory.Exists(VoicesDir))
            {
                Plugin.Log?.LogWarning($"[Voice] Voices directory not found: {VoicesDir}");
                return;
            }

            int loaded = 0;
            try
            {
                string[] files = Directory.GetFiles(VoicesDir, "*.wav");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    string name = Path.GetFileNameWithoutExtension(f);
                    int lastUs = name.LastIndexOf('_');
                    if (lastUs <= 0) continue;
                    string key = name.Substring(0, lastUs);

                    AudioClip clip = WavLoader.LoadFromFile(f, name);
                    if (clip == null) continue;

                    if (!clipBank.TryGetValue(key, out List<AudioClip> list))
                    {
                        list = new List<AudioClip>(12);
                        clipBank[key] = list;
                    }
                    list.Add(clip);
                    loaded++;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[Voice] Load error: {ex.Message}");
            }

            LoadedClipCount = loaded;
            audioReady = loaded > 0;
            Plugin.Log?.LogInfo($"[Voice] Loaded {loaded} real human combat & physiological WAV clips across {clipBank.Count} banks!");
        }

        private readonly Dictionary<string, int> headlessCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        private void RegisterHeadlessCounts()
        {
            headlessCounts["BoneShatterScream"] = 10;
            headlessCounts["ThroatChoke"] = 8;
            headlessCounts["MouthMuffledGroan"] = 8;
            headlessCounts["LungWheezeCough"] = 10;
            headlessCounts["PainHit"] = 12;
            headlessCounts["WoundAgonyGroan"] = 8;
            headlessCounts["SpinalShock"] = 6;
            headlessCounts["MedicHelpCall"] = 8;
            headlessCounts["PleadMercy"] = 7;
            headlessCounts["DefensiveCowerPlead"] = 8;
            headlessCounts["SquadContactCallout"] = 11;
            headlessCounts["CommanderNoSurrender"] = 7;
            headlessCounts["CommanderFlankAttack"] = 7;
            headlessCounts["SuppressionPinned"] = 6;
            headlessCounts["GrenadeThrow"] = 7;
            headlessCounts["GrenadeWarning"] = 6;
            headlessCounts["WitnessExecutionRage"] = 6;
            headlessCounts["PerfidyAmbush"] = 5;
            headlessCounts["CivilianPanic_m"] = 4;
            headlessCounts["CivilianPanic_f"] = 5;
            headlessCounts["CivilianPanic_c"] = 3;
            headlessCounts["CivilianPanic_e"] = 3;
            headlessCounts["CivilianPlead_m"] = 3;
            headlessCounts["CivilianPlead_f"] = 4;
            headlessCounts["CivilianPlead_c"] = 2;
            headlessCounts["CivilianPlead_e"] = 2;
            headlessCounts["PowDemandSurrender"] = 4;
            headlessCounts["PowCmdFollow"] = 2;
            headlessCounts["PowCmdKneel"] = 1;
            headlessCounts["PowCmdProne"] = 1;
            headlessCounts["PowCmdDisarm"] = 1;
            headlessCounts["PowCmdRear"] = 2;
            headlessCounts["PowCmdRelease"] = 1;
            LoadedClipCount = 178;
            audioReady = true;
        }

        private string ResolveBankKey(VoiceCategory cat, SpeakerGenderAge kind)
        {
            if (cat == VoiceCategory.CivilianPanic || cat == VoiceCategory.CivilianPlead)
            {
                string suffix = kind == SpeakerGenderAge.AdultFemale ? "_f"
                    : (kind == SpeakerGenderAge.Child ? "_c"
                    : (kind == SpeakerGenderAge.Elderly ? "_e" : "_m"));
                string specific = cat.ToString() + suffix;
                if (GetVariantCount(specific) > 0) return specific;
                return cat.ToString() + "_m";
            }
            return cat.ToString();
        }

        private int GetVariantCount(string bankKey)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless)
                return headlessCounts.TryGetValue(bankKey, out int c) ? c : 0;
            return clipBank.TryGetValue(bankKey, out var list) ? list.Count : 0;
        }

        private float GetPersistentSpeakerPitch(int speakerId, SpeakerGenderAge kind)
        {
            if (speakerPitchCache.TryGetValue(speakerId, out float p)) return p;
            uint h = (uint)(speakerId * 2654435761u);
            float u = ((h >> 16) & 0xFFFFu) / 65535f;
            float pitch = kind == SpeakerGenderAge.Child
                ? Mathf.Lerp(0.96f, 1.06f, u)
                : (kind == SpeakerGenderAge.Elderly ? Mathf.Lerp(0.93f, 1.01f, u) : Mathf.Lerp(0.93f, 1.07f, u));
            speakerPitchCache[speakerId] = pitch;
            return pitch;
        }

        /// <summary>
        /// Ensures Unity's AudioListener position & orientation always match the player's actual viewing camera
        /// (including FirstPerson, ThirdPerson, Spectator, and GunCam V!) so front/back/left/right panning is 100% accurate!
        /// </summary>
        private Vector3 GetAndSyncListenerPos()
        {
            Camera activeCam = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                ? BattleDirector.Instance.View
                : Camera.main;

            if (Time.unscaledTime >= nextListenerCheckAt || cachedListener == null || !cachedListener.isActiveAndEnabled)
            {
                nextListenerCheckAt = Time.unscaledTime + 0.5f;
                cachedListener = FindFirstObjectByType<AudioListener>();
            }

            if (activeCam != null)
            {
                // If AudioListener sits on a separate child/rig whose rotation drifted (e.g. during GunCam), align it cleanly!
                if (cachedListener != null && cachedListener.transform != activeCam.transform && CameraFx.WeaponCameraController.GunCamActive)
                {
                    cachedListener.transform.SetPositionAndRotation(activeCam.transform.position, activeCam.transform.rotation);
                }
                return activeCam.transform.position;
            }

            if (cachedListener != null) return cachedListener.transform.position;
            return Vector3.zero;
        }

        public void InterruptSpeaker(int speakerId)
        {
            director.InterruptSpeaker(speakerId);
            for (int i = 0; i < pool.Count; i++)
            {
                var slot = pool[i];
                if (slot.OwnerId == speakerId)
                {
                    if (slot.Source != null && slot.Source.isPlaying) slot.Source.Stop();
                    slot.OwnerId = 0;
                    slot.OwnerBrain = null;
                    slot.FollowTransform = null;
                    slot.PendingPlayAt = 0f;
                    slot.EndsAt = 0f;
                }
            }
        }

        public bool TryPlaySoldierVoice(CombatBrain brain, VoiceCategory category)
        {
            if (!ModConfig.EnableVoiceOverhaul.Value || !audioReady || brain == null) return false;

            int id = brain.GetInstanceID();
            bool dead = !brain.Alive || (brain.Body != null && brain.Body.Body != null && brain.Body.Body.Dead);
            bool unconscious = brain.Body != null && brain.Body.Vitals != null && brain.Body.Vitals.Consciousness < 0.24f;

            SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(brain);
            bool throatDamaged = st != null && (st.Anatomy.ThroatDamaged || st.NeckWound.Active);
            bool mouthDamaged = st != null && st.Anatomy.MouthJawDamaged;
            bool lungDamaged = st != null && st.Anatomy.LungDamaged;
            bool windOut = st != null && st.Anatomy.WindKnockedOutSec > 0f;

            Transform headTf = (brain.Body != null && brain.Body.Body != null && brain.Body.Body.Head != null)
                ? brain.Body.Body.Head.transform
                : brain.transform;
            Vector3 pos = headTf.position;

            return TryPlayInternal(id, brain, headTf, pos, category, SpeakerGenderAge.AdultMale,
                dead, unconscious, throatDamaged, mouthDamaged, lungDamaged, windOut);
        }

        public bool TryPlayCivilianVoice(int civId, Transform headTf, Vector3 pos, VoiceCategory category, CivilianKind kind, bool alive, bool throatDamaged = false, bool mouthDamaged = false, bool lungDamaged = false)
        {
            if (!ModConfig.EnableVoiceOverhaul.Value || !audioReady) return false;
            SpeakerGenderAge sga = kind == CivilianKind.Woman ? SpeakerGenderAge.AdultFemale
                : (kind == CivilianKind.Child ? SpeakerGenderAge.Child
                : (kind == CivilianKind.Elderly ? SpeakerGenderAge.Elderly : SpeakerGenderAge.AdultMale));

            return TryPlayInternal(civId, null, headTf, pos, category, sga, !alive, false, throatDamaged, mouthDamaged, lungDamaged, false);
        }

        private readonly Dictionary<VoiceCategory, int> lastPlayerCmdVariant = new Dictionary<VoiceCategory, int>();

        public bool TryPlayPlayerCommandVoice(CombatBrain player, VoiceCategory category)
        {
            if (!ModConfig.EnableVoiceOverhaul.Value || !audioReady) return false;
            string bankKey = category.ToString();
            int varCount = GetVariantCount(bankKey);
            if (varCount <= 0) return false;

            TacticalTelemetry.VoiceLinesPlayed++;
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless)
                return true;

            if (!clipBank.TryGetValue(bankKey, out List<AudioClip> list) || list.Count == 0)
                return false;

            int prev = lastPlayerCmdVariant.TryGetValue(category, out int p) ? p : -1;
            int idx = list.Count == 1 ? 0 : (prev < 0 ? UnityEngine.Random.Range(0, list.Count) : (prev + UnityEngine.Random.Range(1, list.Count)) % list.Count);
            lastPlayerCmdVariant[category] = idx;

            AudioClip clip = list[idx];
            if (clip == null) return false;

            int speakerId = player != null ? player.GetInstanceID() : -99110;
            InterruptSpeaker(speakerId);

            VoiceChannelSlot slot = AllocateSlot(speakerId, -1);
            if (slot == null || slot.Source == null) return false;

            Transform headTf = (player != null && player.Body != null && player.Body.Body != null && player.Body.Body.Head != null)
                ? player.Body.Body.Head.transform
                : (player != null ? player.transform : null);
            Vector3 worldPos = headTf != null ? headTf.position : GetAndSyncListenerPos();

            slot.OwnerId = speakerId;
            slot.OwnerBrain = player;
            slot.FollowTransform = headTf;
            slot.Category = category;
            slot.BaseGain = ModConfig.VoiceVolume.Value * Mathf.Clamp01(GameSettings.EffectsVolume) * GetCategoryGain(category);
            slot.VolumeMult = 1.0f;
            slot.RangeMult = 1.0f;

            slot.Go.transform.position = worldPos;
            slot.Source.Stop();
            slot.Source.clip = clip;
            slot.Source.pitch = player != null ? GetPersistentSpeakerPitch(speakerId, SpeakerGenderAge.AdultMale) : 1.0f;
            slot.Source.volume = Mathf.Clamp01(slot.BaseGain);
            slot.Source.spread = 35f;
            if (slot.LowPass != null) slot.LowPass.cutoffFrequency = 18500f;
            slot.PendingPlayAt = 0f;
            slot.EndsAt = Time.time + clip.length + 0.08f;
            slot.Source.Play();

            if (slot.Steam != null)
            {
                try { SteamSound.Keep(slot.Steam, slot.Source); }
                catch (Exception ex) { ModDiagnostics.LogCaught("VoiceSound.SteamKeepCmd", ex); }
            }
            return true;
        }

        private bool TryPlayInternal(
            int speakerId,
            CombatBrain brain,
            Transform followTf,
            Vector3 worldPos,
            VoiceCategory requestedCategory,
            SpeakerGenderAge speakerKind,
            bool isDead,
            bool isUnconscious,
            bool throatDamaged,
            bool mouthDamaged,
            bool lungDamaged,
            bool windKnockedOut)
        {
            // Preview physiology resolution first so we pass the exact variant count of the effective bank!
            var preReq = new VoiceRequest
            {
                SpeakerId = speakerId,
                Category = requestedCategory,
                SpeakerKind = speakerKind,
                ThroatDamaged = throatDamaged,
                MouthDamaged = mouthDamaged,
                LungDamaged = lungDamaged,
                WindKnockedOut = windKnockedOut
            };
            VoiceDirectorModel.ResolvePhysiology(in preReq, out VoiceCategory previewCat, out _, out _, out _);

            string bankKey = ResolveBankKey(previewCat, speakerKind);
            int varCount = GetVariantCount(bankKey);
            if (varCount <= 0) return false;

            Vector3 ear = DummyWarMod.TestLab.TestLabConfig.IsHeadless ? Vector3.zero : GetAndSyncListenerPos();
            float dist = DummyWarMod.TestLab.TestLabConfig.IsHeadless ? 12f : Vector3.Distance(ear, worldPos);

            var dec = director.TryRequest(new VoiceRequest
            {
                SpeakerId = speakerId,
                Category = requestedCategory,
                SpeakerKind = speakerKind,
                DistanceToListener = dist,
                NowSec = Time.time,
                IsDead = isDead,
                IsUnconscious = isUnconscious,
                ThroatDamaged = throatDamaged,
                MouthDamaged = mouthDamaged,
                LungDamaged = lungDamaged,
                WindKnockedOut = windKnockedOut,
                VariantCount = varCount,
                Seed = speakerId ^ (Time.frameCount * 31)
            });

            if (!dec.Approved)
            {
                TacticalTelemetry.VoiceLinesThrottled++;
                return false;
            }

            TacticalTelemetry.VoiceLinesPlayed++;
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless)
                return true;

            VoiceCategory finalCat = dec.EffectiveCategory;
            string finalKey = ResolveBankKey(finalCat, speakerKind);
            if (!clipBank.TryGetValue(finalKey, out List<AudioClip> list) || list.Count == 0)
                return false;

            int clipIdx = Mathf.Clamp(dec.VariantIndex, 0, list.Count - 1);
            AudioClip clip = list[clipIdx];
            if (clip == null) return false;

            VoiceChannelSlot slot = AllocateSlot(speakerId, dec.PreemptChannelIndex);
            if (slot == null || slot.Source == null) return false;

            slot.OwnerId = speakerId;
            slot.OwnerBrain = brain;
            slot.FollowTransform = followTf;
            slot.Category = finalCat;
            slot.BaseGain = ModConfig.VoiceVolume.Value * Mathf.Clamp01(GameSettings.EffectsVolume) * GetCategoryGain(finalCat);
            slot.VolumeMult = dec.VolumeMultiplier;
            slot.RangeMult = dec.RangeMultiplier;

            slot.Go.transform.position = worldPos;
            slot.Source.Stop();
            slot.Source.clip = clip;
            slot.Source.pitch = GetPersistentSpeakerPitch(speakerId, speakerKind) * UnityEngine.Random.Range(0.98f, 1.02f);

            VoiceAcoustics3D ac = ApplySpatialAcoustics(slot, ear, worldPos, checkWallRaycast: true);
            if (ac.DirectGain <= 0.002f)
            {
                director.InterruptSpeaker(speakerId);
                slot.OwnerId = 0;
                slot.OwnerBrain = null;
                slot.FollowTransform = null;
                slot.PendingPlayAt = 0f;
                slot.EndsAt = 0f;
                return false;
            }

            slot.EndsAt = Time.time + ac.PropagationDelaySec + clip.length + 0.10f;
            if (ac.PropagationDelaySec > 0.014f)
            {
                slot.PendingPlayAt = Time.time + ac.PropagationDelaySec;
            }
            else
            {
                slot.PendingPlayAt = 0f;
                slot.Source.Play();
            }

            if (slot.Steam != null)
            {
                try { SteamSound.Keep(slot.Steam, slot.Source); }
                catch (Exception ex) { ModDiagnostics.LogCaught("VoiceSound.SteamKeepStart", ex); }
            }
            return true;
        }

        private VoiceAcoustics3D ApplySpatialAcoustics(VoiceChannelSlot slot, Vector3 ear, Vector3 srcPos, bool checkWallRaycast)
        {
            Vector3 delta = ear - srcPos;
            float dist = delta.magnitude;
            bool occluded = false;
            if (checkWallRaycast && dist > 2.0f)
            {
                Vector3 dir = delta / dist;
                occluded = Physics.RaycastNonAlloc(srcPos + Vector3.up * 0.08f + dir * 0.25f, dir, occHits, dist - 0.35f, -261, QueryTriggerInteraction.Ignore) > 0;
            }

            VoiceAcoustics3D ac = VoiceDirectorModel.Compute3dVoiceAcoustics(
                slot.Category, dist, occluded, slot.VolumeMult, slot.RangeMult);

            slot.Source.volume = Mathf.Clamp01(slot.BaseGain * ac.DirectGain);
            // Slight natural spread only when standing inside 1.2m of speaker; pinpoint 4 deg at range!
            slot.Source.spread = dist < 1.5f ? Mathf.Lerp(42f, 4f, dist / 1.5f) : 4f;
            if (slot.LowPass != null)
            {
                slot.LowPass.cutoffFrequency = ac.LowPassCutoffHz;
            }
            return ac;
        }

        private static float GetCategoryGain(VoiceCategory c)
        {
            switch (c)
            {
                case VoiceCategory.BoneShatterScream:
                case VoiceCategory.CommanderNoSurrender:
                case VoiceCategory.GrenadeWarning:
                case VoiceCategory.WitnessExecutionRage:
                    return 0.96f;
                case VoiceCategory.SquadContactCallout:
                case VoiceCategory.CommanderFlankAttack:
                    return 0.88f;
                case VoiceCategory.ThroatChoke:
                case VoiceCategory.LungWheezeCough:
                    return 0.80f;
                case VoiceCategory.MouthMuffledGroan:
                case VoiceCategory.WoundAgonyGroan:
                case VoiceCategory.DefensiveCowerPlead:
                    return 0.72f;
                case VoiceCategory.SuppressionPinned:
                    return 0.78f;
                case VoiceCategory.PowDemandSurrender:
                case VoiceCategory.PowCmdFollow:
                case VoiceCategory.PowCmdKneel:
                case VoiceCategory.PowCmdProne:
                case VoiceCategory.PowCmdDisarm:
                case VoiceCategory.PowCmdRear:
                case VoiceCategory.PowCmdRelease:
                    return 0.94f;
                default:
                    return 0.85f;
            }
        }

        private VoiceChannelSlot AllocateSlot(int speakerId, int preemptIdx)
        {
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i].OwnerId == speakerId) return pool[i];
            }
            if (preemptIdx >= 0 && preemptIdx < pool.Count)
            {
                return pool[preemptIdx];
            }
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i].Source != null && !pool[i].Source.isPlaying && Time.time >= pool[i].EndsAt) return pool[i];
            }
            VoiceChannelSlot best = pool.Count > 0 ? pool[0] : null;
            for (int i = 1; i < pool.Count; i++)
            {
                if (pool[i].EndsAt < best.EndsAt) best = pool[i];
            }
            return best;
        }

        private void Update()
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || pool.Count == 0) return;

            Vector3 ear = GetAndSyncListenerPos();
            bool checkWall = Time.time >= nextOcclusionAt;
            if (checkWall) nextOcclusionAt = Time.time + 0.12f;

            for (int i = 0; i < pool.Count; i++)
            {
                var slot = pool[i];
                if (slot.Source == null) continue;
                bool active = slot.Source.isPlaying || Time.time < slot.EndsAt;
                if (!active || slot.OwnerId == 0) continue;

                if (slot.FollowTransform != null)
                {
                    slot.Go.transform.position = slot.FollowTransform.position;
                }

                // Instant cut-off on death, blackout, or sudden throat/mouth injury mid-sentence!
                if (slot.OwnerBrain != null)
                {
                    bool dead = !slot.OwnerBrain.Alive || (slot.OwnerBrain.Body != null && slot.OwnerBrain.Body.Body != null && slot.OwnerBrain.Body.Body.Dead);
                    bool unconscious = slot.OwnerBrain.Body != null && slot.OwnerBrain.Body.Vitals != null && slot.OwnerBrain.Body.Vitals.Consciousness < 0.22f;
                    SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(slot.OwnerBrain);
                    bool newlyMuted = st != null && VoiceDirectorModel.IsArticulateSpeechCategory(slot.Category)
                        && (st.Anatomy.ThroatDamaged || st.NeckWound.Active || st.Anatomy.MouthJawDamaged);

                    if (dead || unconscious || newlyMuted)
                    {
                        slot.Source.Stop();
                        director.InterruptSpeaker(slot.OwnerId);
                        slot.OwnerId = 0;
                        slot.OwnerBrain = null;
                        slot.PendingPlayAt = 0f;
                        slot.EndsAt = 0f;
                        continue;
                    }
                }

                // Continuous live 3D distance attenuation update BEFORE delayed Play() so 40m sounds never pop loud for 1 frame!
                ApplySpatialAcoustics(slot, ear, slot.Go.transform.position, checkWallRaycast: checkWall);

                if (slot.PendingPlayAt > 0f && Time.time >= slot.PendingPlayAt)
                {
                    slot.PendingPlayAt = 0f;
                    slot.Source.Play();
                }

                if (slot.Steam != null)
                {
                    try { SteamSound.Keep(slot.Steam, slot.Source); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("VoiceSound.SteamKeepUpdate", ex); }
                }
            }
        }
    }
}
