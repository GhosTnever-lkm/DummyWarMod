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
            public VoiceTeamRelation TeamRelation;
            public bool PlayedRadioComms;
            public bool PendingRadioSquelchStart;
            public Transform FollowTransform;
            public VoiceCategory Category;
            public float BaseGain;
            public float VolumeMult;
            public float RangeMult;
            public bool Occluded;
            public float SmoothedGain;
            public float SmoothedCutoffHz;
            public int ContextualPriority;
            public float LastDistance;
            public float PendingPlayAt;
            public float EndsAt;
        }

        private readonly VoiceDirectorModel director = new VoiceDirectorModel();
        private readonly Dictionary<VoiceCategory, float> contextualCategoryNextAt = new Dictionary<VoiceCategory, float>(48);
        private readonly Dictionary<string, List<AudioClip>> clipBank = new Dictionary<string, List<AudioClip>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<string>> clipFileIndex = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> lookupKeysScratch = new List<string>(10);
        private readonly List<VoiceChannelSlot> pool = new List<VoiceChannelSlot>(VoiceDirectorModel.MaxChannels);
        private readonly Dictionary<int, float> speakerPitchCache = new Dictionary<int, float>(256);
        private readonly RaycastHit[] occHits = new RaycastHit[1];
        private readonly VoiceBankLruCacheModel bankLruCache = new VoiceBankLruCacheModel(VoiceBankLruCacheModel.DefaultBudgetBytes);
        private readonly List<string> lruVictimsScratch = new List<string>(8);
        private bool initialVoiceLoadDone;

        private AudioListener cachedListener;
        private Camera cachedCam;
        private AudioListener overriddenGunCamListener;
        private Vector3 savedListenerLocalPos;
        private Quaternion savedListenerLocalRot;
        private float nextListenerCheckAt;
        private float nextOcclusionAt;
        private bool audioReady;
        private bool wasPaused;
        private AudioSource radioSquelchSource;
        private AudioSource foleyActionSource;
        private AudioClip radioSquelchStartClip;
        private AudioClip radioSquelchEndClip;

        private AudioClip actionMedicFoleyClip;
        private float lastRadioSquelchAt = -10f;
        public int LoadedClipCount { get; private set; }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;

            if (!DummyWarMod.TestLab.TestLabConfig.IsHeadless)
            {
                BuildChannelPool();
                BuildRadioAndActionFoleyClips();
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
            if (radioSquelchStartClip != null) Destroy(radioSquelchStartClip);
            if (radioSquelchEndClip != null) Destroy(radioSquelchEndClip);

            if (actionMedicFoleyClip != null) Destroy(actionMedicFoleyClip);
            foreach (var kv in clipBank)
            {
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    if (kv.Value[i] != null) Destroy(kv.Value[i]);
                }
            }
            clipBank.Clear();
            bankLruCache.Clear();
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
            slot.TeamRelation = VoiceTeamRelation.Unknown;
            slot.PlayedRadioComms = false;
            slot.PendingRadioSquelchStart = false;
            slot.FollowTransform = null;
            slot.Occluded = false;
            slot.SmoothedGain = 0f;
            slot.SmoothedCutoffHz = 18000f;
            slot.ContextualPriority = 0;
            slot.LastDistance = 0f;
            slot.PendingPlayAt = 0f;
            slot.EndsAt = 0f;
        }

        public void ResetRuntime()
        {
            director.Reset();
            contextualCategoryNextAt.Clear();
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

        private void BuildRadioAndActionFoleyClips()
        {
            const int sr = 22050;
            try
            {
                // 1. Tactical PTT radio squelch start (38ms crisp chirp + narrowband static burst)
                int len1 = (int)(sr * 0.038f);
                float[] d1 = new float[len1];
                uint rng = 0x51A9F321u;
                for (int i = 0; i < len1; i++)
                {
                    float t = i / (float)sr;
                    float env = Mathf.Sin(3.14159265f * (i / (float)len1));
                    rng = rng * 1664525u + 1013904223u;
                    float noise = ((rng >> 16) / 32768f) - 1f;
                    float chirp = Mathf.Sin(2f * 3.14159265f * (1620f + t * 5200f) * t);
                    d1[i] = (chirp * 0.32f + noise * 0.24f) * env * 0.55f;
                }
                radioSquelchStartClip = AudioClip.Create("DW_RadioPTT_Start", len1, 1, sr, false);
                radioSquelchStartClip.SetData(d1, 0);

                // 2. Tactical PTT release squelch tail (28ms softer descending click)
                int len2 = (int)(sr * 0.028f);
                float[] d2 = new float[len2];
                for (int i = 0; i < len2; i++)
                {
                    float t = i / (float)sr;
                    float env = Mathf.Exp(-t * 85f);
                    rng = rng * 1664525u + 1013904223u;
                    float noise = ((rng >> 16) / 32768f) - 1f;
                    float tone = Mathf.Sin(2f * 3.14159265f * 1180f * t);
                    d2[i] = (tone * 0.22f + noise * 0.28f) * env * 0.45f;
                }
                radioSquelchEndClip = AudioClip.Create("DW_RadioPTT_End", len2, 1, sr, false);
                radioSquelchEndClip.SetData(d2, 0);

                // 3. Medic velcro / bandage rip Foley (140ms soft cloth/velcro texture)
                int len4 = (int)(sr * 0.140f);
                float[] d4 = new float[len4];
                float prev = 0f;
                for (int i = 0; i < len4; i++)
                {
                    float u = i / (float)len4;
                    float env = Mathf.Sin(3.14159265f * u) * (0.75f + 0.25f * Mathf.Sin(u * 42f));
                    rng = rng * 1664525u + 1013904223u;
                    float noise = ((rng >> 16) / 32768f) - 1f;
                    float hp = noise - prev * 0.65f;
                    prev = noise;
                    d4[i] = hp * env * 0.34f;
                }
                actionMedicFoleyClip = AudioClip.Create("DW_ActionMedicFoley", len4, 1, sr, false);
                actionMedicFoleyClip.SetData(d4, 0);

                GameObject rq = new GameObject("ModRadioSquelch");
                rq.transform.SetParent(transform, false);
                radioSquelchSource = rq.AddComponent<AudioSource>();
                radioSquelchSource.playOnAwake = false;
                radioSquelchSource.loop = false;
                radioSquelchSource.spatialBlend = 0.15f;
                radioSquelchSource.dopplerLevel = 0f;
                radioSquelchSource.priority = 110;

                GameObject fa = new GameObject("ModActionFoley3D");
                fa.transform.SetParent(transform, false);
                foleyActionSource = fa.AddComponent<AudioSource>();
                foleyActionSource.playOnAwake = false;
                foleyActionSource.loop = false;
                foleyActionSource.spatialBlend = 1.0f;
                foleyActionSource.dopplerLevel = 0f;
                foleyActionSource.minDistance = 1.5f;
                foleyActionSource.maxDistance = 26f;
                foleyActionSource.priority = 115;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("VoiceSound.BuildRadioFoley", ex);
            }
        }

        private void PlayRadioSquelch(bool isStart, float scale = 1f)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || radioSquelchSource == null) return;
            AudioClip c = isStart ? radioSquelchStartClip : radioSquelchEndClip;
            if (c == null) return;
            if (isStart && Time.time - lastRadioSquelchAt < 0.22f) return;
            if (isStart) lastRadioSquelchAt = Time.time;
            float vol = Mathf.Clamp01(ModConfig.VoiceVolume.Value * Mathf.Clamp01(GameSettings.EffectsVolume) * (isStart ? 0.24f : 0.18f) * scale);
            if (vol <= 0.004f) return;
            radioSquelchSource.pitch = isStart ? UnityEngine.Random.Range(0.96f, 1.05f) : UnityEngine.Random.Range(0.95f, 1.03f);
            radioSquelchSource.PlayOneShot(c, vol);
        }

        private static VoiceTeamRelation ResolveTeamRelation(CombatBrain brain)
        {
            if (brain == null) return VoiceTeamRelation.Unknown;
            BattleDirector dir = BattleDirector.Instance;
            int listenerTeam = (dir != null && dir.Mode == BattleDirector.ViewMode.Possessed && dir.Possessed != null)
                ? dir.Possessed.Team
                : 0;
            return brain.Team == listenerTeam ? VoiceTeamRelation.Friendly : VoiceTeamRelation.Enemy;
        }

        private static string GetActionRadioSitrepRu(VoiceCategory cat, int variant)
        {
            int v = Math.Abs(variant) % 3;
            switch (cat)
            {
                case VoiceCategory.ReloadingCoverMe:
                    return v == 0 ? "[РАЦИЯ] Союзник: Перезаряжаюсь, прикрой!"
                        : (v == 1 ? "[РАЦИЯ] Союзник: Меняю магазин, держи сектор!"
                        : "[РАЦИЯ] Союзник: Пустой магазин, перезарядка!");
                case VoiceCategory.MagEmpty:
                    return v == 0 ? "[РАЦИЯ] Союзник: Пустой! Ухожу на смену!"
                        : (v == 1 ? "[РАЦИЯ] Союзник: Сухой! Прикройте!"
                        : "[РАЦИЯ] Союзник: Патроны вышли, меняю!");
                case VoiceCategory.WeaponJammed:
                    return v == 0 ? "[РАЦИЯ] Союзник: Клин! Устраняю задержку!"
                        : (v == 1 ? "[РАЦИЯ] Союзник: Ствол заклинило, прикройте!"
                        : "[РАЦИЯ] Союзник: Задержка оружия, отхожу!");
                case VoiceCategory.MedicEvacDrag:
                    return v == 0 ? "[РАЦИЯ] Медик: Держись, вытаскиваю в укрытие!"
                        : (v == 1 ? "[РАЦИЯ] Медик: Забираю трёхсотого, прикройте!"
                        : "[РАЦИЯ] Медик: Тащу раненого с линии огня!");
                case VoiceCategory.MedicTreating:
                    return v == 0 ? "[РАЦИЯ] Медик: Жгут пошёл! Терпи, брат!"
                        : (v == 1 ? "[РАЦИЯ] Медик: Останавливаю кровотечение, держись!"
                        : "[РАЦИЯ] Медик: Перевязываю раненого!");
                case VoiceCategory.KillConfirm:
                    return v == 0 ? "[РАЦИЯ] Союзник: Готов! Цель уничтожена!"
                        : (v == 1 ? "[РАЦИЯ] Союзник: Есть попадание, минус один!"
                        : "[РАЦИЯ] Союзник: Попал! Противник выведен!");
                case VoiceCategory.AllyDownCall:
                    return v == 0 ? "[РАЦИЯ] Союзник: Потеряли бойца! Санитар!"
                        : (v == 1 ? "[РАЦИЯ] Союзник: Двухсотый! Прикройте сектор!"
                        : "[РАЦИЯ] Союзник: Боец упал, нужен медик!");
                case VoiceCategory.CqbRoomClear:
                    return v == 0 ? "[РАЦИЯ] Союзник: Комната чиста!"
                        : (v == 1 ? "[РАЦИЯ] Союзник: Сектор чист, двигаемся!"
                        : "[РАЦИЯ] Союзник: Чисто!");
                case VoiceCategory.SquadOrderAck:
                    return v == 0 ? "[РАЦИЯ] Союзник: Принял! Выполняю!"
                        : (v == 1 ? "[РАЦИЯ] Союзник: Так точно, иду на точку!"
                        : "[РАЦИЯ] Союзник: Есть, работаю!");
                case VoiceCategory.FlashbangOut:
                    return "[РАЦИЯ] Союзник: Флэш пошла! Отвернитесь!";
                case VoiceCategory.ThreatSniper:
                    return "[РАЦИЯ] Союзник: Снайпер! Всем в укрытие!";
                case VoiceCategory.ThreatDrone:
                    return "[РАЦИЯ] Союзник: Дрон в воздухе! Рассредоточиться!";
                case VoiceCategory.ThreatMortar:
                    return "[РАЦИЯ] Союзник: Миномёт! Ложись!";
                case VoiceCategory.LowAmmo:
                    return "[РАЦИЯ] Союзник: Мало патронов, последний магазин!";
                case VoiceCategory.CoveringRetreat:
                    return "[РАЦИЯ] Союзник: Прикрой, отхожу!";
                case VoiceCategory.MedicThanks:
                    return "[РАЦИЯ] Союзник: Спасибо, док, я в строю!";
                default:
                    return "";
            }
        }

        private static bool IsHotPreloadBank(string key)
        {
            return string.Equals(key, "PainHit", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "SquadContactCallout", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "GrenadeWarning", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "PleadMercy", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "PowDemandSurrender", StringComparison.OrdinalIgnoreCase);
        }

        private void LoadVoiceClips()
        {
            if (string.IsNullOrEmpty(VoicesDir) || !Directory.Exists(VoicesDir))
            {
                Plugin.Log?.LogWarning($"[Voice] Voices directory not found: {VoicesDir}");
                return;
            }

            clipFileIndex.Clear();
            bankLruCache.Clear();
            initialVoiceLoadDone = false;
            int indexed = 0;
            int preloaded = 0;
            bool lazyMode = ModConfig.VoiceLazyLoad != null && ModConfig.VoiceLazyLoad.Value;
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

                    if (!clipFileIndex.TryGetValue(key, out List<string> paths))
                    {
                        paths = new List<string>(8);
                        clipFileIndex[key] = paths;
                    }
                    paths.Add(f);
                    indexed++;
                }

                foreach (var kv in clipFileIndex)
                {
                    if (!lazyMode || IsHotPreloadBank(kv.Key))
                    {
                        preloaded += EnsureBankDecoded(kv.Key);
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[Voice] Load error: {ex.Message}");
            }

            LoadedClipCount = indexed;
            audioReady = indexed > 0;
            initialVoiceLoadDone = true;
            Plugin.Log?.LogInfo($"[Voice] Indexed {indexed} WAV clips across {clipFileIndex.Count} banks (preloaded={preloaded}, lazy={lazyMode}, ~{bankLruCache.TotalDecodedBytes / (1024 * 1024)} MB decoded, budget={bankLruCache.BudgetBytes / (1024 * 1024)} MB).");
        }

        private bool IsBankCurrentlyPlaying(string bankKey)
        {
            if (!clipBank.TryGetValue(bankKey, out List<AudioClip> clips) || clips == null || clips.Count == 0)
                return false;
            for (int s = 0; s < pool.Count; s++)
            {
                AudioSource src = pool[s].Source;
                if (src != null && src.clip != null && (src.isPlaying || pool[s].PendingPlayAt > Time.time) && clips.Contains(src.clip))
                    return true;
            }
            return false;
        }

        private int EnsureBankDecoded(string bankKey)
        {
            if (string.IsNullOrEmpty(bankKey)) return 0;
            if (clipBank.TryGetValue(bankKey, out List<AudioClip> existing) && existing.Count > 0)
            {
                bankLruCache.Touch(bankKey);
                return existing.Count;
            }
            if (!clipFileIndex.TryGetValue(bankKey, out List<string> paths) || paths.Count == 0)
                return 0;

            // Estimate incoming decoded float32 size (~2x on-disk PCM16 WAV bytes) so true-LRU evicts enough cold banks BEFORE allocating!
            long incomingEstimate = 0L;
            for (int i = 0; i < paths.Count; i++)
            {
                try
                {
                    FileInfo fi = new FileInfo(paths[i]);
                    if (fi.Exists) incomingEstimate += Math.Max(4096L, fi.Length * 2L);
                }
                catch (Exception ex) { ModDiagnostics.LogCaught("VoiceSound.StatWav", ex); }
            }

            bankLruCache.SelectEvictionVictims(bankKey, incomingEstimate, IsBankCurrentlyPlaying, lruVictimsScratch);
            for (int v = 0; v < lruVictimsScratch.Count; v++)
            {
                string victimKey = lruVictimsScratch[v];
                if (clipBank.TryGetValue(victimKey, out List<AudioClip> oldClips))
                {
                    for (int i = 0; i < oldClips.Count; i++)
                    {
                        if (oldClips[i] != null) Destroy(oldClips[i]);
                    }
                    clipBank.Remove(victimKey);
                }
                bankLruCache.Remove(victimKey);
            }

            var list = new List<AudioClip>(paths.Count);
            long actualBankBytes = 0L;
            for (int i = 0; i < paths.Count; i++)
            {
                string f = paths[i];
                string name = Path.GetFileNameWithoutExtension(f);
                AudioClip clip = WavLoader.LoadFromFile(f, name);
                if (clip == null) continue;
                list.Add(clip);
                actualBankBytes += VoiceBankLruCacheModel.EstimateDecodedFloatBytes(clip.samples, clip.channels);
            }
            if (list.Count > 0)
            {
                clipBank[bankKey] = list;
                bankLruCache.RegisterLoaded(bankKey, actualBankBytes, IsHotPreloadBank(bankKey));
                if (initialVoiceLoadDone)
                {
                    TacticalTelemetry.NotifyFrameVoiceDecode(list.Count);
                }
            }
            return list.Count;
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
            headlessCounts["ReloadingCoverMe"] = 3;
            headlessCounts["MagEmpty"] = 3;
            headlessCounts["WeaponJammed"] = 3;
            headlessCounts["MedicEvacDrag"] = 3;
            headlessCounts["MedicTreating"] = 3;
            headlessCounts["PowDemandSurrenderSoft"] = 4;
            headlessCounts["PowDemandSurrenderFirm"] = 4;
            headlessCounts["PowDemandSurrenderHarsh"] = 4;
            headlessCounts["KillConfirm"] = 3;
            headlessCounts["AllyDownCall"] = 3;
            headlessCounts["CqbRoomClear"] = 3;
            headlessCounts["SquadOrderAck"] = 3;
            headlessCounts["FlashbangOut"] = 3;
            headlessCounts["ThreatSniper"] = 3;
            headlessCounts["ThreatDrone"] = 3;
            headlessCounts["ThreatMortar"] = 3;
            headlessCounts["LowAmmo"] = 3;
            headlessCounts["CoveringRetreat"] = 3;
            headlessCounts["MedicThanks"] = 3;
            headlessCounts["PowInterrogated"] = 3;
            headlessCounts["PowBoundReaction"] = 3;
            LoadedClipCount = 248;
            audioReady = true;
        }

        private string ResolveBankKey(VoiceCategory cat, SpeakerGenderAge kind, BotArchetype arch = BotArchetype.Disciplined, int teamId = -1, WoundSeverityTier woundTier = WoundSeverityTier.Normal)
        {
            VoiceDirectorModel.BuildVariantLookupChain(cat, kind, arch, teamId, woundTier, lookupKeysScratch);
            for (int i = 0; i < lookupKeysScratch.Count; i++)
            {
                string key = lookupKeysScratch[i];
                if (GetDirectFileOrHeadlessCount(key) > 0) return key;
            }
            return lookupKeysScratch.Count > 0 ? lookupKeysScratch[lookupKeysScratch.Count - 1] : cat.ToString();
        }

        private int GetDirectFileOrHeadlessCount(string bankKey)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless)
                return headlessCounts.TryGetValue(bankKey, out int c) ? c : 0;
            if (clipFileIndex.TryGetValue(bankKey, out var paths) && paths.Count > 0)
                return paths.Count;
            if (clipBank.TryGetValue(bankKey, out var list) && list.Count > 0)
                return list.Count;
            return 0;
        }

        private int GetVariantCount(string bankKey, VoiceCategory category)
        {
            int direct = GetDirectFileOrHeadlessCount(bankKey);
            if (direct > 0) return direct;
            if (VoiceDirectorModel.IsCombatActionCalloutCategory(category))
                return 3;
            return 0;
        }

        private float GetPersistentSpeakerPitch(int speakerId, SpeakerGenderAge kind, BotArchetype arch, VoiceTeamRelation rel)
        {
            int key = speakerId ^ ((int)arch << 20) ^ ((int)rel << 24);
            if (speakerPitchCache.TryGetValue(key, out float p)) return p;
            if (speakerPitchCache.Count > 512) speakerPitchCache.Clear();
            float pitch = VoiceDirectorModel.ComputeSpeakerVoicePitch(speakerId, kind, arch, rel);
            speakerPitchCache[key] = pitch;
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
                if (cachedListener != null && cachedListener.transform != activeCam.transform && (CameraFx.WeaponCameraController.GunCamActive || CameraFx.WeaponCameraController.SideCamActive))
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

        public bool TryPlaySoldierVoice(CombatBrain brain, VoiceCategory category, float delaySec = 0f, WoundSeverityTier woundTier = WoundSeverityTier.Normal)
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
            BotArchetype arch = st != null ? st.Traits.Archetype : BotArchetype.Disciplined;
            int teamId = Mathf.Clamp(brain.Team, 0, 1);

            Transform headTf = (brain.Body != null && brain.Body.Body != null && brain.Body.Body.Head != null)
                ? brain.Body.Body.Head.transform
                : brain.transform;
            Vector3 pos = headTf.position;

            return TryPlayInternal(id, brain, null, headTf, pos, category, SpeakerGenderAge.AdultMale,
                arch, teamId, woundTier,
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
                BotArchetype.Cautious, -1, WoundSeverityTier.Normal,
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
                BotArchetype.Disciplined, player != null ? Mathf.Clamp(player.Team, 0, 1) : 0, WoundSeverityTier.Normal,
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
            BotArchetype archetype,
            int teamId,
            WoundSeverityTier woundTier,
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

            string bankKey = ResolveBankKey(previewCat, speakerKind, archetype, teamId, woundTier);
            int varCount = GetVariantCount(bankKey, previewCat);
            if (varCount <= 0) return false;

            Vector3 ear = isHeadless ? Vector3.zero : GetAndSyncListenerPos();
            float dist;
            if (isHeadless)
            {
                dist = isPlayerSelfVoice ? 1.0f : 12f;
            }
            else
            {
                float distSq = (ear - worldPos).sqrMagnitude;
                if (float.IsNaN(distSq) || float.IsInfinity(distSq)) return false;
                dist = Mathf.Sqrt(distSq);
            }
            VoiceTeamRelation teamRel = ResolveTeamRelation(brain);
            VoiceTeamAcousticProfile preTeamProf = VoiceDirectorModel.ComputeTeamAcousticProfile(
                previewCat, teamRel, dist, isPlayerSelfVoice);

            // Pre-cull wall-occluded inaudible voices BEFORE calling director.TryRequest so they never steal slots or burn global cooldowns!
            bool preOccluded = false;
            if (!isHeadless && physOk && !isDead && !isUnconscious && !isPlayerSelfVoice)
            {
                float effMaxDist = VoiceDirectorModel.GetEffectiveMaxDistance(previewCat, previewRangeMult);
                if (preTeamProf.UseRadioComms) effMaxDist = Mathf.Max(effMaxDist, 82f);
                if (dist < effMaxDist)
                {
                    preOccluded = CheckWallOccluded(ear, worldPos, dist);
                    if (!preTeamProf.UseRadioComms)
                    {
                        VoiceAcoustics3D preAc = VoiceDirectorModel.Compute3dVoiceAcoustics(
                            previewCat, dist, preOccluded, previewVolMult, previewRangeMult);
                        if (preAc.DirectGain <= 0.002f)
                        {
                            TacticalTelemetry.VoiceLinesThrottled++;
                            return false;
                        }
                    }
                }
            }

            SoldierTacticalState brainSt = brain != null ? TacticalCombatManager.Instance?.GetState(brain) : null;
            bool underSuppression = brain != null && (brain.Suppression >= 0.45f || (brainSt != null && brainSt.LastSuppression.Level >= 0.45f));
            bool escortingPrisoner = brain != null && brain.EscortOf != null;
            float nowSec = Time.time;
            if (!isPlayerSelfVoice
                && contextualCategoryNextAt.TryGetValue(previewCat, out float nextCtxAt)
                && nowSec < nextCtxAt)
            {
                TacticalTelemetry.VoiceLinesThrottled++;
                return false;
            }
            int incomingCtxPriority = VoiceDirectorModel.GetContextualPriority(previewCat, underSuppression, escortingPrisoner);
            int seed = speakerId ^ UnityEngine.Random.Range(1, 0x7FFFFFFF);
            var voiceReq = new VoiceRequest
            {
                SpeakerId = speakerId,
                Category = requestedCategory,
                SpeakerKind = speakerKind,
                DistanceToListener = dist,
                NowSec = nowSec,
                IsDead = isDead,
                IsUnconscious = isUnconscious,
                ThroatDamaged = throatDamaged,
                MouthDamaged = mouthDamaged,
                LungDamaged = lungDamaged,
                WindKnockedOut = windKnockedOut,
                BypassGlobalCooldown = isPlayerSelfVoice,
                TeamRelation = teamRel,
                VariantCount = varCount,
                Seed = seed
            };

            var dec = director.TryRequest(voiceReq);

            if (!dec.Approved && string.Equals(dec.RejectReason, "channels_full", StringComparison.Ordinal))
            {
                VoiceChannelSlot victim = null;
                int lowestVictimPrio = int.MaxValue;
                for (int i = 0; i < pool.Count; i++)
                {
                    VoiceChannelSlot candidate = pool[i];
                    if (candidate.OwnerId == 0 || candidate.IsPlayerSelfVoice) continue;
                    if (VoiceDirectorModel.ShouldPreemptForTacticalRadio(
                        previewCat, incomingCtxPriority, dist,
                        candidate.Category, candidate.ContextualPriority, candidate.LastDistance))
                    {
                        if (candidate.ContextualPriority < lowestVictimPrio)
                        {
                            lowestVictimPrio = candidate.ContextualPriority;
                            victim = candidate;
                        }
                    }
                }
                if (victim != null)
                {
                    director.InterruptSpeaker(victim.OwnerId);
                    ClearSlot(victim, stopSource: true);
                    dec = director.TryRequest(voiceReq);
                }
            }

            if (!dec.Approved)
            {
                TacticalTelemetry.VoiceLinesThrottled++;
                return false;
            }

            float ctxCooldown = VoiceDirectorModel.GetContextualGlobalCooldown(dec.EffectiveCategory, underSuppression, escortingPrisoner);
            contextualCategoryNextAt[dec.EffectiveCategory] = nowSec + ctxCooldown;

            if (isHeadless)
            {
                TacticalTelemetry.VoiceLinesPlayed++;
                return true;
            }

            VoiceCategory finalCat = dec.EffectiveCategory;
            string finalKey = ResolveBankKey(finalCat, speakerKind, archetype, teamId, woundTier);
            EnsureBankDecoded(finalKey);
            VoiceTeamAcousticProfile teamProf = VoiceDirectorModel.ComputeTeamAcousticProfile(
                finalCat, teamRel, dist, isPlayerSelfVoice);

            if (!clipBank.TryGetValue(finalKey, out List<AudioClip> list) || list.Count == 0)
            {
                // Missing recordings: radio text and action-specific local cues only.
                if (VoiceDirectorModel.IsCombatActionCalloutCategory(finalCat))
                {
                    PlayCombatActionFoleyAndComms(finalCat, teamRel, worldPos, dist, dec.VariantIndex);
                    director.ReleaseChannel(dec.AssignedChannelIndex, speakerId);
                    TacticalTelemetry.VoiceLinesPlayed++;
                    return true;
                }
                director.ReleaseChannel(dec.AssignedChannelIndex, speakerId);
                return false;
            }

            int clipIdx = Mathf.Clamp(dec.VariantIndex, 0, list.Count - 1);
            // If 3-tier Y escalation fell back to shared PowDemandSurrender bank, map Soft/Firm/Harsh across distinct clips!
            if (string.Equals(finalKey, "PowDemandSurrender", StringComparison.OrdinalIgnoreCase) && list.Count >= 3)
            {
                if (finalCat == VoiceCategory.PowDemandSurrenderSoft) clipIdx = clipIdx % 2;
                else if (finalCat == VoiceCategory.PowDemandSurrenderFirm) clipIdx = Math.Min(list.Count - 1, 1 + (clipIdx % 2));
                else if (finalCat == VoiceCategory.PowDemandSurrenderHarsh) clipIdx = list.Count - 1;
            }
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
            slot.TeamRelation = teamRel;
            slot.PlayedRadioComms = teamProf.UseRadioComms;
            slot.PendingRadioSquelchStart = teamProf.PlayRadioSquelch;
            slot.FollowTransform = followTf;
            slot.Category = finalCat;
            float escGain = finalCat == VoiceCategory.PowDemandSurrenderHarsh ? 1.12f
                : (finalCat == VoiceCategory.PowDemandSurrenderSoft ? 0.92f : 1.0f);
            slot.BaseGain = GetCategoryGain(finalCat) * escGain;
            slot.VolumeMult = dec.VolumeMultiplier;
            slot.RangeMult = dec.RangeMultiplier;
            slot.Occluded = preOccluded;

            slot.Go.transform.position = worldPos;
            slot.Source.Stop();
            slot.Source.clip = clip;
            float pitch = isPlayerSelfVoice
                ? (brain != null ? GetPersistentSpeakerPitch(speakerId, speakerKind, archetype, VoiceTeamRelation.Unknown) : 1.0f)
                : GetPersistentSpeakerPitch(speakerId, speakerKind, archetype, teamRel) * UnityEngine.Random.Range(0.985f, 1.015f);
            if (finalCat == VoiceCategory.PowDemandSurrenderHarsh) pitch *= 1.04f;
            pitch = Mathf.Clamp(pitch, 0.82f, 1.15f);
            slot.Source.pitch = pitch;
            int ctxPriority = VoiceDirectorModel.GetContextualPriority(finalCat, underSuppression, escortingPrisoner);
            slot.ContextualPriority = ctxPriority;
            slot.LastDistance = dist;
            slot.Source.priority = Mathf.Clamp(128 - ctxPriority, 24, 128);

            VoiceAcoustics3D ac = ApplySpatialAcoustics(slot, ear, worldPos, checkWallRaycast: false, snapImmediate: true);
            if (!isPlayerSelfVoice && !teamProf.UseRadioComms && ac.DirectGain <= 0.002f)
            {
                director.ReleaseChannel(slot.SlotIndex, speakerId);
                ClearSlot(slot, stopSource: false);
                TacticalTelemetry.VoiceLinesThrottled++;
                return false;
            }

            float realClipDur = clip.length / Mathf.Max(0.25f, pitch);
            float propDelay = (isPlayerSelfVoice || teamProf.UseRadioComms ? 0f : ac.PropagationDelaySec) + Mathf.Clamp(extraDelaySec, 0f, 1.5f);
            slot.EndsAt = Time.time + propDelay + realClipDur + 0.08f;
            director.UpdateChannelEndTime(slot.SlotIndex, speakerId, slot.EndsAt);

            if (propDelay > 0.014f)
            {
                slot.PendingPlayAt = Time.time + propDelay;
            }
            else
            {
                slot.PendingPlayAt = 0f;
                if (slot.PendingRadioSquelchStart)
                {
                    slot.PendingRadioSquelchStart = false;
                    PlayRadioSquelch(isStart: true);
                }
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

        private void PlayCombatActionFoleyAndComms(VoiceCategory cat, VoiceTeamRelation rel, Vector3 worldPos, float dist, int variant)
        {
            float effVol = Mathf.Clamp01(ModConfig.VoiceVolume.Value * Mathf.Clamp01(GameSettings.EffectsVolume));
            if (effVol <= 0.01f) return;

            // Reload and jam sounds belong to the weapon action, not a delayed voice line.
            if (dist < 22f && cat == VoiceCategory.MagEmpty)
            {
                try { WeaponAudioManager.PlayDryFireJamClick(worldPos, Mathf.Clamp01(1f - dist / 22f) * 0.58f); }
                catch (Exception ex) { ModDiagnostics.LogCaught("VoiceSound.ActionDryClick", ex); }
            }
            else if (dist < 22f && (cat == VoiceCategory.MedicEvacDrag || cat == VoiceCategory.MedicTreating)
                && foleyActionSource != null && actionMedicFoleyClip != null)
            {
                foleyActionSource.transform.position = worldPos;
                foleyActionSource.pitch = UnityEngine.Random.Range(0.92f, 1.08f);
                foleyActionSource.PlayOneShot(actionMedicFoleyClip, effVol * Mathf.Clamp01(1f - dist / 22f) * 0.45f);
            }

            // Friendly radio comms chirp + crisp tactical sitrep feed (never for enemies!)
            if (rel == VoiceTeamRelation.Friendly && dist <= 70f)
            {
                PlayRadioSquelch(isStart: true, scale: 0.90f);
                string sitrep = GetActionRadioSitrepRu(cat, variant);
                if (!string.IsNullOrEmpty(sitrep))
                {
                    bool isPowVoice = VoiceDirectorModel.IsPowEscortVoiceCategory(cat);
                    bool urgent = isPowVoice
                        || cat == VoiceCategory.GrenadeWarning
                        || cat == VoiceCategory.AllyDownCall
                        || cat == VoiceCategory.ThreatSniper
                        || cat == VoiceCategory.ThreatDrone
                        || cat == VoiceCategory.ThreatMortar;
                    CombatImmersionSystem.Instance?.PushRadioSitrep(sitrep, isUrgent: urgent, underHeavySuppression: false, escortingPow: isPowVoice);
                }
            }
        }

        private VoiceAcoustics3D ApplySpatialAcoustics(VoiceChannelSlot slot, Vector3 ear, Vector3 srcPos, bool checkWallRaycast, bool snapImmediate)
        {
            Vector3 delta = ear - srcPos;
            float dist = delta.magnitude;
            slot.LastDistance = dist;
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
            VoiceTeamAcousticProfile teamProf = VoiceDirectorModel.ComputeTeamAcousticProfile(
                slot.Category, slot.TeamRelation, dist, slot.IsPlayerSelfVoice);

            float effGain = ac.DirectGain;
            float targetCutoff = ac.LowPassCutoffHz;
            if (teamProf.UseRadioComms)
            {
                effGain = Mathf.Max(effGain, teamProf.RadioMinGain * slot.VolumeMult);
                targetCutoff = Mathf.Min(targetCutoff, teamProf.RadioLowPassHz);
            }

            float targetVol = Mathf.Clamp01(slot.BaseGain * effGain);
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

            float master = SimMath.Clamp01(SimMath.Sanitize(GameSettings.EffectsVolume));
            float voice = SimMath.SanitizePositive(ModConfig.VoiceVolume.Value);
            float level = Mathf.Min(0.88f, slot.SmoothedGain * voice) * master;
            slot.Source.volume = level;
            if (level > 0.12f && slot.Source.isPlaying) TacticalAcousticsEngine.Instance?.ProtectCue();
            slot.Source.spatialBlend = teamProf.SpatialBlend;
            // Slight natural spread only when standing inside 1.5m of speaker (or player self-voice); pinpoint 4 deg at range!
            slot.Source.spread = slot.IsPlayerSelfVoice
                ? (dist < 2.5f ? Mathf.Lerp(35f, 12f, dist / 2.5f) : 8f)
                : (teamProf.UseRadioComms ? 22f : (dist < 1.5f ? Mathf.Lerp(42f, 4f, dist / 1.5f) : 4f));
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
                        if (slot.PlayedRadioComms)
                        {
                            PlayRadioSquelch(isStart: false, scale: 0.75f);
                        }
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
                    if (slot.PendingRadioSquelchStart)
                    {
                        slot.PendingRadioSquelchStart = false;
                        PlayRadioSquelch(isStart: true);
                    }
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
