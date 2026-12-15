using System;
using System.Collections.Generic;
using System.IO;
using CombatSandbox.Demo;
using DummyWarMod.Civilians;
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
            public int SlotIndex;
            public int OwnerId;
            public CombatBrain OwnerBrain;
            public CivilianAgent OwnerCivilian;
            public bool HasOwnerTarget;
            public bool IsPlayerSelfVoice;
            public Transform FollowTransform;
            public VoiceCategory Category;
            public float BaseGain;
            public float VolumeMult;
            public float RangeMult;
            public bool Occluded;
            public float SmoothedGain;
            public float SmoothedCutoffHz;
            public float PendingPlayAt;
            public float EndsAt;
        }

        private readonly VoiceDirectorModel director = new VoiceDirectorModel();
        private readonly Dictionary<string, List<AudioClip>> clipBank = new Dictionary<string, List<AudioClip>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<VoiceChannelSlot> pool = new List<VoiceChannelSlot>(VoiceDirectorModel.MaxChannels);
        private readonly Dictionary<int, float> speakerPitchCache = new Dictionary<int, float>(256);
        private readonly RaycastHit[] occHits = new RaycastHit[1];

        private AudioListener cachedListener;
        private Camera cachedCam;
        private AudioListener overriddenGunCamListener;
        private Vector3 savedListenerLocalPos;
        private Quaternion savedListenerLocalRot;
        private float nextListenerCheckAt;
        private float nextOcclusionAt;
        private bool audioReady;
        private bool wasPaused;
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
            RestoreGunCamListener();
            cachedListener = null;
            cachedCam = null;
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
            RestoreGunCamListener();
            cachedListener = null;
            cachedCam = null;
            nextListenerCheckAt = 0f;
            ResetRuntime();
        }

        private static void ClearSlot(VoiceChannelSlot slot, bool stopSource)
        {
            if (stopSource && slot.Source != null && slot.Source.isPlaying)
                slot.Source.Stop();
            slot.OwnerId = 0;
            slot.OwnerBrain = null;
            slot.OwnerCivilian = null;
            slot.HasOwnerTarget = false;
            slot.IsPlayerSelfVoice = false;
            slot.FollowTransform = null;
            slot.Occluded = false;
            slot.SmoothedGain = 0f;
            slot.SmoothedCutoffHz = 18000f;
            slot.PendingPlayAt = 0f;
            slot.EndsAt = 0f;
        }

        public void ResetRuntime()
        {
            director.Reset();
            speakerPitchCache.Clear();
            for (int i = 0; i < pool.Count; i++)
            {
                ClearSlot(pool[i], stopSource: true);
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
                try { /* SteamAudio not ready during Plugin.Awake: attaching caused NRE spam */ steam = null; }
                catch (Exception ex) { ModDiagnostics.LogCaught("VoiceSound.SteamAttach", ex); }

                pool.Add(new VoiceChannelSlot
                {
                    Go = go,
                    Source = src,
                    LowPass = lp,
                    Steam = steam,
                    SlotIndex = i,
                    SmoothedCutoffHz = 18000f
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
            headlessCounts["PowCmdFollow"] = 3;
            headlessCounts["PowCmdKneel"] = 3;
            headlessCounts["PowCmdProne"] = 3;
            headlessCounts["PowCmdDisarm"] = 2;
            headlessCounts["PowCmdRear"] = 2;
            headlessCounts["PowCmdRelease"] = 2;
            LoadedClipCount = 185;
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
            if (speakerPitchCache.Count > 512) speakerPitchCache.Clear();
            uint h = (uint)(speakerId * 2654435761u);
            float u = ((h >> 16) & 0xFFFFu) / 65535f;
            float pitch = kind == SpeakerGenderAge.Child
                ? Mathf.Lerp(0.96f, 1.06f, u)
                : (kind == SpeakerGenderAge.Elderly ? Mathf.Lerp(0.93f, 1.01f, u) : Mathf.Lerp(0.93f, 1.07f, u));
            speakerPitchCache[speakerId] = pitch;
            return pitch;
        }

        private void RestoreGunCamListener()
        {
            if (overriddenGunCamListener != null)
            {
                overriddenGunCamListener.transform.localPosition = savedListenerLocalPos;
                overriddenGunCamListener.transform.localRotation = savedListenerLocalRot;
                overriddenGunCamListener = null;
            }
        }

        /// <summary>
        /// Ensures Unity's AudioListener position & orientation always match the player's actual viewing camera
        /// (including FirstPerson, ThirdPerson, Spectator, and GunCam V!) so front/back/left/right panning is 100% accurate!
        /// </summary>
        private Vector3 GetAndSyncListenerPos()
        {
            Camera activeCam = (BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                ? BattleDirector.Instance.View
                : ModCameraUtil.GetActiveCamera();

            if (activeCam != cachedCam || cachedListener == null || !cachedListener.isActiveAndEnabled)
            {
                cachedCam = activeCam;
                AudioListener onCam = activeCam != null ? activeCam.GetComponent<AudioListener>() : null;
                if (onCam != null && onCam.isActiveAndEnabled)
                {
                    cachedListener = onCam;
                }
                else if (cachedListener == null || !cachedListener.isActiveAndEnabled)
                {
                    if (Time.unscaledTime >= nextListenerCheckAt)
                    {
                        nextListenerCheckAt = Time.unscaledTime + 1.0f;
                        cachedListener = FindFirstObjectByType<AudioListener>();
                    }
                }
            }

            if (activeCam != null)
            {
                // If AudioListener sits on a separate child/rig whose rotation drifted during GunCam, align it and restore on exit!
                if (cachedListener != null && cachedListener.transform != activeCam.transform && CameraFx.WeaponCameraController.GunCamActive)
                {
                    if (overriddenGunCamListener != cachedListener)
                    {
                        RestoreGunCamListener();
                        overriddenGunCamListener = cachedListener;
                        savedListenerLocalPos = cachedListener.transform.localPosition;
                        savedListenerLocalRot = cachedListener.transform.localRotation;
                    }
                    cachedListener.transform.SetPositionAndRotation(activeCam.transform.position, activeCam.transform.rotation);
                    return activeCam.transform.position;
                }
                else if (overriddenGunCamListener != null)
                {
                    RestoreGunCamListener();
                }

                if (cachedListener != null && cachedListener.isActiveAndEnabled)
                    return cachedListener.transform.position;
                return activeCam.transform.position;
            }

            if (overriddenGunCamListener != null)
                RestoreGunCamListener();

            if (cachedListener != null && cachedListener.isActiveAndEnabled)
                return cachedListener.transform.position;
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
                    ClearSlot(slot, stopSource: true);
                }
            }
        }

        public bool TryPlaySoldierVoice(CombatBrain brain, VoiceCategory category, float delaySec = 0f)
        {
            if (!ModConfig.EnableVoiceOverhaul.Value || !audioReady || brain == null) return false;

            int id = brain.GetInstanceID();
            bool isSelf = brain.PlayerControlled;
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

            return TryPlayInternal(id, brain, null, headTf, pos, category, SpeakerGenderAge.AdultMale,
                dead, unconscious, throatDamaged, mouthDamaged, lungDamaged, windOut,
                isPlayerSelfVoice: isSelf, extraDelaySec: delaySec);
        }

        public bool TryPlayCivilianVoice(int civId, Transform headTf, Vector3 pos, VoiceCategory category, CivilianKind kind, bool alive, bool throatDamaged = false, bool mouthDamaged = false, bool lungDamaged = false)
        {
            if (!ModConfig.EnableVoiceOverhaul.Value || !audioReady) return false;
            SpeakerGenderAge sga = kind == CivilianKind.Woman ? SpeakerGenderAge.AdultFemale
                : (kind == CivilianKind.Child ? SpeakerGenderAge.Child
                : (kind == CivilianKind.Elderly ? SpeakerGenderAge.Elderly : SpeakerGenderAge.AdultMale));

            CivilianAgent civAgent = headTf != null ? headTf.GetComponentInParent<CivilianAgent>() : null;
            bool unconscious = civAgent != null && civAgent.Target != null && civAgent.Target.Vitals != null
                && civAgent.Target.Vitals.Consciousness < 0.24f;
            bool windOut = civAgent != null && civAgent.Anatomy != null && civAgent.Anatomy.WindKnockedOutSec > 0f;

            return TryPlayInternal(civId, null, civAgent, headTf, pos, category, sga,
                !alive, unconscious, throatDamaged, mouthDamaged, lungDamaged, windOut, isPlayerSelfVoice: false, extraDelaySec: 0f);
        }

        public bool TryPlayPlayerCommandVoice(CombatBrain player, VoiceCategory category)
        {
            if (!ModConfig.EnableVoiceOverhaul.Value || !audioReady) return false;

            int speakerId = player != null ? player.GetInstanceID() : -99110;
            bool dead = false;
            bool unconscious = false;
            bool throatDamaged = false;
            bool mouthDamaged = false;
            bool lungDamaged = false;
            bool windOut = false;
            Transform headTf = null;

            if (player != null)
            {
                dead = !player.Alive || (player.Body != null && player.Body.Body != null && player.Body.Body.Dead);
                unconscious = player.Body != null && player.Body.Vitals != null && player.Body.Vitals.Consciousness < 0.24f;
                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(player);
                throatDamaged = st != null && (st.Anatomy.ThroatDamaged || st.NeckWound.Active);
                mouthDamaged = st != null && st.Anatomy.MouthJawDamaged;
                lungDamaged = st != null && st.Anatomy.LungDamaged;
                windOut = st != null && st.Anatomy.WindKnockedOutSec > 0f;
                headTf = (player.Body != null && player.Body.Body != null && player.Body.Body.Head != null)
                    ? player.Body.Body.Head.transform
                    : player.transform;
            }

            Vector3 worldPos = headTf != null
                ? headTf.position
                : (DummyWarMod.TestLab.TestLabConfig.IsHeadless ? Vector3.zero : GetAndSyncListenerPos());

            return TryPlayInternal(speakerId, player, null, headTf, worldPos, category, SpeakerGenderAge.AdultMale,
                dead, unconscious, throatDamaged, mouthDamaged, lungDamaged, windOut, isPlayerSelfVoice: true, extraDelaySec: 0f);
        }

        private bool TryPlayInternal(
            int speakerId,
            CombatBrain brain,
            CivilianAgent civAgent,
            Transform followTf,
            Vector3 worldPos,
            VoiceCategory requestedCategory,
            SpeakerGenderAge speakerKind,
            bool isDead,
            bool isUnconscious,
            bool throatDamaged,
            bool mouthDamaged,
            bool lungDamaged,
            bool windKnockedOut,
            bool isPlayerSelfVoice,
            float extraDelaySec)
        {
            bool isHeadless = DummyWarMod.TestLab.TestLabConfig.IsHeadless;
            // Suppress stray AI combat chatter during Sandbox unit-placement editor or pause menu!
            if (!isHeadless && !isPlayerSelfVoice && (SandboxEditor.Editing || GameMenu.Blocking))
                return false;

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
            bool physOk = VoiceDirectorModel.ResolvePhysiology(in preReq, out VoiceCategory previewCat, out float previewVolMult, out float previewRangeMult, out _);

            string bankKey = ResolveBankKey(previewCat, speakerKind);
            int varCount = GetVariantCount(bankKey);
            if (varCount <= 0) return false;

            Vector3 ear = isHeadless ? Vector3.zero : GetAndSyncListenerPos();
            float dist = isHeadless ? (isPlayerSelfVoice ? 1.0f : 12f) : Vector3.Distance(ear, worldPos);

            // Pre-cull wall-occluded inaudible voices BEFORE calling director.TryRequest so they never steal slots or burn global cooldowns!
            bool preOccluded = false;
            if (!isHeadless && physOk && !isDead && !isUnconscious && !isPlayerSelfVoice)
            {
                float effMaxDist = VoiceDirectorModel.GetEffectiveMaxDistance(previewCat, previewRangeMult);
                if (dist < effMaxDist)
                {
                    preOccluded = CheckWallOccluded(ear, worldPos, dist);
                    VoiceAcoustics3D preAc = VoiceDirectorModel.Compute3dVoiceAcoustics(
                        previewCat, dist, preOccluded, previewVolMult, previewRangeMult);
                    if (preAc.DirectGain <= 0.002f)
                    {
                        TacticalTelemetry.VoiceLinesThrottled++;
                        return false;
                    }
                }
            }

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
                BypassGlobalCooldown = isPlayerSelfVoice,
                VariantCount = varCount,
                Seed = speakerId ^ UnityEngine.Random.Range(1, 0x7FFFFFFF)
            });

            if (!dec.Approved)
            {
                TacticalTelemetry.VoiceLinesThrottled++;
                return false;
            }

            if (isHeadless)
            {
                TacticalTelemetry.VoiceLinesPlayed++;
                return true;
            }

            VoiceCategory finalCat = dec.EffectiveCategory;
            string finalKey = ResolveBankKey(finalCat, speakerKind);
            if (!clipBank.TryGetValue(finalKey, out List<AudioClip> list) || list.Count == 0)
            {
                director.ReleaseChannel(dec.AssignedChannelIndex, speakerId);
                return false;
            }

            int clipIdx = Mathf.Clamp(dec.VariantIndex, 0, list.Count - 1);
            AudioClip clip = list[clipIdx];
            if (clip == null)
            {
                director.ReleaseChannel(dec.AssignedChannelIndex, speakerId);
                return false;
            }

            VoiceChannelSlot slot = AllocateSlot(speakerId, dec.AssignedChannelIndex, dec.PreemptChannelIndex);
            if (slot == null || slot.Source == null)
            {
                director.ReleaseChannel(dec.AssignedChannelIndex, speakerId);
                return false;
            }

            slot.OwnerId = speakerId;
            slot.OwnerBrain = brain;
            slot.OwnerCivilian = civAgent;
            slot.HasOwnerTarget = (brain != null || civAgent != null);
            slot.IsPlayerSelfVoice = isPlayerSelfVoice;
            slot.FollowTransform = followTf;
            slot.Category = finalCat;
            slot.BaseGain = ModConfig.VoiceVolume.Value * Mathf.Clamp01(GameSettings.EffectsVolume) * GetCategoryGain(finalCat);
            slot.VolumeMult = dec.VolumeMultiplier;
            slot.RangeMult = dec.RangeMultiplier;
            slot.Occluded = preOccluded;

            slot.Go.transform.position = worldPos;
            slot.Source.Stop();
            slot.Source.clip = clip;
            float pitch = isPlayerSelfVoice
                ? (brain != null ? GetPersistentSpeakerPitch(speakerId, speakerKind) : 1.0f)
                : GetPersistentSpeakerPitch(speakerId, speakerKind) * UnityEngine.Random.Range(0.98f, 1.02f);
            slot.Source.pitch = pitch;
            slot.Source.priority = Mathf.Clamp(128 - dec.Priority, 24, 128);

            VoiceAcoustics3D ac = ApplySpatialAcoustics(slot, ear, worldPos, checkWallRaycast: false, snapImmediate: true);
            if (!isPlayerSelfVoice && ac.DirectGain <= 0.002f)
            {
                director.ReleaseChannel(slot.SlotIndex, speakerId);
                ClearSlot(slot, stopSource: false);
                TacticalTelemetry.VoiceLinesThrottled++;
                return false;
            }

            float realClipDur = clip.length / Mathf.Max(0.25f, pitch);
            float propDelay = (isPlayerSelfVoice ? 0f : ac.PropagationDelaySec) + Mathf.Clamp(extraDelaySec, 0f, 1.5f);
            slot.EndsAt = Time.time + propDelay + realClipDur + 0.08f;
            director.UpdateChannelEndTime(slot.SlotIndex, speakerId, slot.EndsAt);

            if (propDelay > 0.014f)
            {
                slot.PendingPlayAt = Time.time + propDelay;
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

            TacticalTelemetry.VoiceLinesPlayed++;
            return true;
        }

        private bool CheckWallOccluded(Vector3 ear, Vector3 srcPos, float dist)
        {
            if (dist <= 2.0f) return false;
            Vector3 dir = (ear - srcPos) / dist;
            return Physics.RaycastNonAlloc(
                srcPos + Vector3.up * 0.08f + dir * 0.25f,
                dir, occHits, dist - 0.35f, -261, QueryTriggerInteraction.Ignore) > 0;
        }

        private VoiceAcoustics3D ApplySpatialAcoustics(VoiceChannelSlot slot, Vector3 ear, Vector3 srcPos, bool checkWallRaycast, bool snapImmediate)
        {
            Vector3 delta = ear - srcPos;
            float dist = delta.magnitude;
            if (slot.IsPlayerSelfVoice || dist <= 2.0f)
            {
                slot.Occluded = false;
            }
            else if (checkWallRaycast)
            {
                slot.Occluded = CheckWallOccluded(ear, srcPos, dist);
            }

            VoiceAcoustics3D ac = VoiceDirectorModel.Compute3dVoiceAcoustics(
                slot.Category, dist, slot.Occluded, slot.VolumeMult, slot.RangeMult);

            float targetVol = Mathf.Clamp01(slot.BaseGain * ac.DirectGain);
            float targetCutoff = ac.LowPassCutoffHz;
            if (snapImmediate)
            {
                slot.SmoothedGain = targetVol;
                slot.SmoothedCutoffHz = targetCutoff;
            }
            else
            {
                float alpha = Mathf.Clamp01(ModCameraUtil.SafeClampDt(Time.deltaTime) * 16f);
                slot.SmoothedGain = Mathf.Lerp(slot.SmoothedGain, targetVol, alpha);
                slot.SmoothedCutoffHz = Mathf.Lerp(slot.SmoothedCutoffHz, targetCutoff, alpha);
            }

            slot.Source.volume = slot.SmoothedGain;
            // Slight natural spread only when standing inside 1.5m of speaker (or player self-voice); pinpoint 4 deg at range!
            slot.Source.spread = slot.IsPlayerSelfVoice
                ? (dist < 2.5f ? Mathf.Lerp(35f, 12f, dist / 2.5f) : 8f)
                : (dist < 1.5f ? Mathf.Lerp(42f, 4f, dist / 1.5f) : 4f);
            if (slot.LowPass != null)
            {
                slot.LowPass.cutoffFrequency = slot.SmoothedCutoffHz;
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

        private VoiceChannelSlot AllocateSlot(int speakerId, int assignedIdx, int preemptIdx)
        {
            VoiceChannelSlot target = null;
            if (assignedIdx >= 0 && assignedIdx < pool.Count)
            {
                target = pool[assignedIdx];
            }
            else if (preemptIdx >= 0 && preemptIdx < pool.Count)
            {
                target = pool[preemptIdx];
            }

            if (target != null)
            {
                // Ensure this speaker never lingers on a second stale pool slot
                for (int i = 0; i < pool.Count; i++)
                {
                    if (pool[i] != target && pool[i].OwnerId == speakerId)
                        ClearSlot(pool[i], stopSource: true);
                }
                return target;
            }

            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i].OwnerId == speakerId) return pool[i];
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

            bool pausedNow = Time.timeScale <= 0.01f || GameMenu.Blocking || SandboxEditor.Editing;
            if (pausedNow)
            {
                if (!wasPaused)
                {
                    wasPaused = true;
                    // AudioSource.Pause/UnPause are stripped in Unity 2022.3.22f1: stop/clear cleanly so voices never bleed over pause/editor menus!
                    for (int i = 0; i < pool.Count; i++)
                    {
                        var s = pool[i];
                        if (s.OwnerId != 0)
                        {
                            director.ReleaseChannel(s.SlotIndex, s.OwnerId);
                            ClearSlot(s, stopSource: true);
                        }
                    }
                }
                return;
            }
            wasPaused = false;

            Vector3 ear = GetAndSyncListenerPos();
            bool checkWall = Time.time >= nextOcclusionAt;
            if (checkWall) nextOcclusionAt = Time.time + 0.12f;

            for (int i = 0; i < pool.Count; i++)
            {
                var slot = pool[i];
                if (slot.Source == null) continue;
                bool active = slot.Source.isPlaying || slot.PendingPlayAt > 0f || Time.time < slot.EndsAt;
                if (!active)
                {
                    if (slot.OwnerId != 0)
                    {
                        director.ReleaseChannel(slot.SlotIndex, slot.OwnerId);
                        ClearSlot(slot, stopSource: false);
                    }
                    continue;
                }
                if (slot.OwnerId == 0) continue;

                // Instant cut-off if owning GameObject was destroyed!
                if (slot.HasOwnerTarget && slot.OwnerBrain == null && slot.OwnerCivilian == null)
                {
                    director.InterruptSpeaker(slot.OwnerId);
                    ClearSlot(slot, stopSource: true);
                    continue;
                }

                if (slot.FollowTransform != null)
                {
                    slot.Go.transform.position = slot.FollowTransform.position;
                }

                // Instant cut-off on death, blackout, or sudden throat/mouth/lung injury mid-sentence (soldiers AND civilians)!
                if (slot.OwnerBrain != null)
                {
                    bool dead = !slot.OwnerBrain.Alive || (slot.OwnerBrain.Body != null && slot.OwnerBrain.Body.Body != null && slot.OwnerBrain.Body.Body.Dead);
                    bool unconscious = slot.OwnerBrain.Body != null && slot.OwnerBrain.Body.Vitals != null && slot.OwnerBrain.Body.Vitals.Consciousness < 0.22f;
                    SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(slot.OwnerBrain);
                    bool throatDamaged = st != null && (st.Anatomy.ThroatDamaged || st.NeckWound.Active);
                    bool mouthDamaged = st != null && st.Anatomy.MouthJawDamaged;
                    bool lungDamaged = st != null && st.Anatomy.LungDamaged;
                    bool windOut = st != null && st.Anatomy.WindKnockedOutSec > 0f;

                    if (VoiceDirectorModel.ShouldInterruptForPhysiology(
                        slot.Category, dead, unconscious, throatDamaged, mouthDamaged, lungDamaged, windOut))
                    {
                        if (dead) speakerPitchCache.Remove(slot.OwnerId);
                        director.InterruptSpeaker(slot.OwnerId);
                        ClearSlot(slot, stopSource: true);
                        continue;
                    }
                }
                else if (slot.OwnerCivilian != null)
                {
                    bool dead = !slot.OwnerCivilian.Alive;
                    bool unconscious = slot.OwnerCivilian.Target != null && slot.OwnerCivilian.Target.Vitals != null
                        && slot.OwnerCivilian.Target.Vitals.Consciousness < 0.22f;
                    AnatomyModel anat = slot.OwnerCivilian.Anatomy;
                    bool throatDamaged = anat != null && anat.ThroatDamaged;
                    bool mouthDamaged = anat != null && anat.MouthJawDamaged;
                    bool lungDamaged = anat != null && anat.LungDamaged;
                    bool windOut = anat != null && anat.WindKnockedOutSec > 0f;

                    if (VoiceDirectorModel.ShouldInterruptForPhysiology(
                        slot.Category, dead, unconscious, throatDamaged, mouthDamaged, lungDamaged, windOut))
                    {
                        if (dead) speakerPitchCache.Remove(slot.OwnerId);
                        director.InterruptSpeaker(slot.OwnerId);
                        ClearSlot(slot, stopSource: true);
                        continue;
                    }
                }

                // Continuous live 3D distance attenuation + persisted/smoothed wall occlusion BEFORE delayed Play()!
                ApplySpatialAcoustics(slot, ear, slot.Go.transform.position, checkWallRaycast: checkWall, snapImmediate: false);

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
